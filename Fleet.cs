using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using HarmonyLib;
using MoonCleaners;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CrawlerTrailers;

// Which trailers each Crawler owns: the first Hitched ones are towed, the rest stand where they were left.
internal class Fleet
{
    public const int CrawlerIndex = 9;
    const float SpeedPerContainer = 0.1f;
    const float HitchReach = 2.5f;

    public int Hitched;
    public readonly List<(Vector3 pin, Quaternion turn)> Parked = new();
    public (int slot, Vector3 pin, Quaternion turn)? JustHitched;
    public Vector3 End;          // where the next trailer's pin would sit
    float factor, applied = -1f;

    public int Owned => Hitched + Parked.Count;

    static readonly string SavePath = Path.Combine(Paths.ConfigPath, "CrawlerTrailers.fleet.txt");
    static Dictionary<string, Fleet> fleets;
    static readonly Dictionary<int, Fleet> views = new();
    static IntPtr driven;

    // Trailers bought as a guest are kept apart, so their parking places stay with that kind of game.
    public static Fleet Mine
    {
        get
        {
            fleets ??= Read();
            if (!fleets.TryGetValue("own", out var own)) fleets["own"] = own = new Fleet();
            if (!MoonCrew.Joined) return own;
            if (!fleets.TryGetValue("guest", out var guest)) fleets["guest"] = guest = new Fleet { Hitched = own.Owned };
            return guest;
        }
    }

    public static Fleet OnView(MoonVehicleTrailers follow) =>
        views.TryGetValue(follow.GetInstanceID(), out var fleet) ? fleet : Net.OnView(follow);

    [HarmonyPatch(typeof(MoonPrototypeVehicle), "Update")]
    [HarmonyPostfix]
    static void AfterUpdate(MoonPrototypeVehicle __instance)
    {
        if (__instance.Index != CrawlerIndex) return;
        try
        {
            var view = __instance.AuthoredView;
            if (view == null || !__instance.IsDriven && __instance.Pointer != driven) return;
            driven = __instance.Pointer;
            var follow = view.GetComponent<MoonVehicleTrailers>();
            if (follow == null) return;
            var fleet = Mine;
            // The trailers belong to the one Crawler you drove last.
            views.Clear();
            views[follow.GetInstanceID()] = fleet;
            fleet.Slow(__instance);
            Net.Post(__instance.StorageId, fleet.Hitched, MoonCrew.Joined ? Net.HostPods(__instance.StorageId) : Cargo.Pods(__instance.StorageId));
            if (__instance.IsDriven && Keyboard.current != null && Keyboard.current.kKey.wasPressedThisFrame)
                fleet.ToggleHitch(follow);
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }

    void Slow(MoonPrototypeVehicle vehicle)
    {
        float now = vehicle.SpeedFactor;
        // The game rewrites the factor when upgrades change; that value is the new one to scale.
        if (applied < 0f || !Mathf.Approximately(now, applied)) factor = now;
        applied = factor * (1f - SpeedPerContainer * Cargo.Carried(vehicle));
        vehicle.SpeedFactor = applied;
    }

    void ToggleHitch(MoonVehicleTrailers follow)
    {
        int near = -1;
        float best = HitchReach;
        for (int i = 0; i < Parked.Count; i++)
        {
            float distance = Vector3.Distance(Parked[i].pin, End);
            if (distance < best) { best = distance; near = i; }
        }
        if (near >= 0)
        {
            JustHitched = (Hitched, Parked[near].pin, Parked[near].turn);
            Parked.RemoveAt(near);
            Hitched++;
        }
        else if (Hitched > 0)
        {
            var last = follow.trailers[Hitched - 1].part;
            Parked.Insert(0, (last.position, last.rotation));
            Hitched--;
        }
        else return;
        Save();
        Plugin.Logger.LogInfo($"trailers hitched {Hitched}, parked {Parked.Count}");
    }

    static Dictionary<string, Fleet> Read()
    {
        var result = new Dictionary<string, Fleet>();
        if (!File.Exists(SavePath)) return result;
        foreach (var line in File.ReadAllLines(SavePath))
        {
            var f = line.Split('\t');
            if (f.Length < 2) continue;
            var fleet = result[f[0]] = new Fleet { Hitched = int.Parse(f[1]) };
            for (int i = 2; i + 6 < f.Length; i += 7)
            {
                float N(int k) => float.Parse(f[i + k], CultureInfo.InvariantCulture);
                fleet.Parked.Add((new Vector3(N(0), N(1), N(2)), new Quaternion(N(3), N(4), N(5), N(6))));
            }
        }
        return result;
    }

    public static void Save()
    {
        var lines = new List<string>();
        foreach (var entry in fleets)
        {
            var line = entry.Key + "\t" + entry.Value.Hitched;
            foreach (var (p, q) in entry.Value.Parked)
                foreach (var v in new[] { p.x, p.y, p.z, q.x, q.y, q.z, q.w })
                    line += "\t" + v.ToString("R", CultureInfo.InvariantCulture);
            lines.Add(line);
        }
        File.WriteAllLines(SavePath, lines);
    }
}
