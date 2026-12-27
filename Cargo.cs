using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using HarmonyLib;
using MoonCleaners;
using UnityEngine;

namespace CrawlerTrailers;

internal static class Cargo
{
    const int CrawlerIndex = 9;
    const float Settle = 2f;

    record struct Pod(double Kg, double Capacity, bool Compressed);

    static readonly string SavePath = Path.Combine(Paths.ConfigPath, "CrawlerTrailers.cargo.txt");
    static Dictionary<string, List<Pod>> loads;
    static string pending;
    static float since;

    [HarmonyPatch(typeof(MoonPrototypeVehicle), "Update")]
    [HarmonyPostfix]
    static void AfterUpdate(MoonPrototypeVehicle __instance)
    {
        if (__instance.Index != CrawlerIndex || !__instance.IsDriven) return;
        try { Run(__instance); }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }

    static void Run(MoonPrototypeVehicle vehicle)
    {
        var world = vehicle.World;
        var view = vehicle.AuthoredView;
        var id = vehicle.StorageId;
        if (world == null || view == null || id == null || world.Legacy) return;
        bool guest = MoonCrew.Joined;

        int full = guest ? Net.HostPods(id) : Pods(id);
        Show(view.transform, full);
        // A guest's containers can only be moved by a host with the mod.
        if (guest && (!Net.HostHasMod || Net.Busy)) return;

        var owned = world.OwnedVehicleAt(id);
        if (owned == null || !world.vehicleStorage.TryGetValue(id, out var bed)) return;

        bool loaded = !owned.containerRemoved && bed.kilograms > 0;
        bool podNearby = world.NearbyFreight(view.transform.position, out _) > 0;
        string action = loaded && podNearby && full < Fleet.Mine.Hitched ? "stow"
            : !loaded && !podNearby && full > 0 ? "load"
            : null;

        // Wait for the state to hold, so a half-loaded save or a crane swap is not acted on.
        if (action == null || pending != action + id)
        {
            pending = action == null ? null : action + id;
            since = Time.unscaledTime;
            return;
        }
        if (Time.unscaledTime - since < Settle) return;
        pending = null;

        if (guest) Net.Request(action, id, ok => Plugin.Logger.LogInfo($"host answered {action}: {ok}"));
        else if (Move(world, id, action == "stow")) Show(view.transform, Pods(id));
    }

    public static int Pods(string id)
    {
        loads ??= Read();
        return loads.TryGetValue(id, out var pods) ? pods.Count : 0;
    }

    // Every Crawler's trailer containers, as the host tells them to guests.
    public static string Summary()
    {
        loads ??= Read();
        var text = "";
        foreach (var entry in loads) text += $"|{entry.Key}={entry.Value.Count}";
        return text;
    }

    public static bool Move(MoonWorld world, string id, bool stow)
    {
        loads ??= Read();
        if (!loads.TryGetValue(id, out var pods)) loads[id] = pods = new List<Pod>();
        var owned = world.OwnedVehicleAt(id);
        if (owned == null || !world.vehicleStorage.TryGetValue(id, out var bed)) return false;
        bool loaded = !owned.containerRemoved && bed.kilograms > 0;

        if (stow)
        {
            if (!loaded || pods.Count >= Patch.Count) return false;
            pods.Add(new Pod(bed.kilograms, bed.capacity, owned.compressedContainer));
            bed.kilograms = 0;
            owned.containerRemoved = true;
            owned.compressedContainer = false;
        }
        else
        {
            if (loaded || pods.Count == 0) return false;
            var pod = pods[^1];
            pods.RemoveAt(pods.Count - 1);
            bed.capacity = pod.Capacity;
            bed.kilograms = pod.Kg;
            owned.containerRemoved = false;
            owned.compressedContainer = pod.Compressed;
        }
        world.OwnedVehiclesRevision++;
        world.progressDirty = true;
        world.parkedViewsDirty = true;
        Write();
        Plugin.Logger.LogInfo($"{(stow ? "stow" : "load")}: {pods.Count} containers in trailers of {id}");
        return true;
    }

    // Containers being hauled: the one on the bed and, outside a guest game, those in the trailers.
    public static int Carried(MoonPrototypeVehicle vehicle)
    {
        var world = vehicle.World;
        var id = vehicle.StorageId;
        if (world == null || id == null) return 0;

        var owned = world.OwnedVehicleAt(id);
        int count = owned != null && !owned.containerRemoved
            && world.vehicleStorage.TryGetValue(id, out var bed) && bed.kilograms > 0 ? 1 : 0;
        return count + (MoonCrew.Joined ? Net.HostPods(id) : Pods(id));
    }

    public static void Show(Transform vehicle, int full)
    {
        for (int i = 0; i < Patch.Count; i++)
        {
            var trailer = vehicle.Find("Trailer " + (i + 1));
            if (trailer == null) return;
            var freight = Patch.FindDeep(trailer.GetChild(0), "Freight");
            if (freight != null) freight.gameObject.SetActive(i < full);
        }
    }

    static Dictionary<string, List<Pod>> Read()
    {
        var result = new Dictionary<string, List<Pod>>();
        if (!File.Exists(SavePath)) return result;
        foreach (var line in File.ReadAllLines(SavePath))
        {
            var f = line.Split('\t');
            if (f.Length != 4) continue;
            if (!result.TryGetValue(f[0], out var pods)) result[f[0]] = pods = new List<Pod>();
            pods.Add(new Pod(double.Parse(f[1], CultureInfo.InvariantCulture), double.Parse(f[2], CultureInfo.InvariantCulture), bool.Parse(f[3])));
        }
        return result;
    }

    static void Write()
    {
        var lines = new List<string>();
        foreach (var vehicle in loads)
            foreach (var p in vehicle.Value)
                lines.Add(vehicle.Key + "\t" + p.Kg.ToString("R", CultureInfo.InvariantCulture) + "\t"
                    + p.Capacity.ToString("R", CultureInfo.InvariantCulture) + "\t" + p.Compressed);
        File.WriteAllLines(SavePath, lines);
    }
}
