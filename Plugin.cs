using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using MoonCleaners;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace CrawlerTrailers;

[BepInPlugin("sterl.crawlertrailers", "Crawler Trailers", "0.1.0")]
public class Plugin : BasePlugin
{
    internal static ManualLogSource Logger;

    public override void Load()
    {
        Logger = Log;
        var harmony = new Harmony("sterl.crawlertrailers");
        harmony.PatchAll(typeof(Patch));
        harmony.PatchAll(typeof(Cargo));
        harmony.PatchAll(typeof(Follow));
        harmony.PatchAll(typeof(Fleet));
        harmony.PatchAll(typeof(Garage));
        harmony.PatchAll(typeof(Net));
        Log.LogInfo("Crawler Trailers loaded");
    }
}

internal static class Patch
{
    internal const int Count = 4;
    // In the body model: the trailer's own pin, and the middle of the U hook it drops into.
    static readonly Vector3 NosePin = new(0f, 0.804f, 0.10f);
    static readonly Vector3 Hook = new(0f, 0.804f, -7.271f);

    static readonly HashSet<int> done = new();
    static readonly Dictionary<int, (MoonVehicleTrailers follow, Transform vehicle, Transform body)> built = new();

    [HarmonyPatch(typeof(MoonCrawlerSteering), nameof(MoonCrawlerSteering.Ride))]
    [HarmonyPostfix]
    static void AfterRide(MoonCrawlerSteering __instance)
    {
        // The body moves on its suspension, so the first pin is kept on the hook.
        if (built.TryGetValue(__instance.GetInstanceID(), out var rig) && rig.follow != null && rig.body != null)
            rig.follow.trailers[0].pin = rig.vehicle.InverseTransformPoint(rig.body.TransformPoint(Hook));
        if (!done.Add(__instance.GetInstanceID())) return;
        try { Build(__instance.GetInstanceID(), __instance.transform); }
        catch (Exception e)
        {
            Plugin.Logger.LogError(e);
            Dump(__instance.transform, 0);
        }
    }

    static void Build(int id, Transform vehicle)
    {
        var body = FindDeep(vehicle, "Body");
        if (body == null) throw new Exception("Body not found on " + vehicle.name);

        var parts = new GameObject[Count];
        var wheels = new List<Transform>[Count];
        for (int i = 0; i < Count; i++)
        {
            parts[i] = new GameObject("Trailer " + (i + 1));
            parts[i].transform.SetParent(vehicle, false);
            var copy = UnityEngine.Object.Instantiate(body.gameObject, parts[i].transform).transform;
            // Level, with the trailer's own pin on the part's origin, whatever tilt the body has right now.
            copy.localRotation = Quaternion.identity;
            copy.localPosition = -NosePin;
            var cab = FindDeep(copy, "Cab");
            if (cab != null) UnityEngine.Object.DestroyImmediate(cab.gameObject);
            // These reach from the back half to the cab, which a trailer does not have.
            foreach (var name in new[] { "Piston_L", "Piston_R", "Ram_L", "Ram_R", "Telescoping link L", "Telescoping link R" })
            {
                var rod = FindDeep(copy, name);
                if (rod != null) UnityEngine.Object.DestroyImmediate(rod.gameObject);
            }
            wheels[i] = new List<Transform>();
            SetUpCopy(copy, wheels[i]);
            FindDeep(copy, "Body_LOD0").GetComponent<MeshFilter>().sharedMesh = EditedBody.Get();
            var freight = FindDeep(copy, "Freight");
            if (freight != null) freight.gameObject.SetActive(false);
        }

        // Size of one trailer, measured from its pin.
        var space = parts[0].transform;
        var min = Vector3.one * float.MaxValue;
        var max = Vector3.one * float.MinValue;
        foreach (var filter in parts[0].GetComponentsInChildren<MeshFilter>(true))
            if (!filter.name.Contains("_LOD") || filter.name.EndsWith("_LOD0"))
            Grow(space, filter, ref min, ref max);
        if (min.x > max.x) throw new Exception("no meshes found in the back half");

        float axleZ = 0f, radius = 0f;
        foreach (var wheel in wheels[0])
        {
            axleZ += space.InverseTransformPoint(wheel.position).z / wheels[0].Count;
            var lo = Vector3.one * float.MaxValue;
            var hi = Vector3.one * float.MinValue;
            foreach (var filter in wheel.GetComponentsInChildren<MeshFilter>())
                Grow(space, filter, ref lo, ref hi);
            radius = Mathf.Max(radius, (hi.y - lo.y) / 2f);
        }
        if (wheels[0].Count == 0) throw new Exception("no rear wheels found");

        var hook = vehicle.InverseTransformPoint(body.TransformPoint(Hook));
        float length = max.z - min.z;
        var trailers = new Il2CppReferenceArray<MoonVehicleTrailers.Trailer>(Count);
        for (int i = 0; i < Count; i++)
        {
            var trailer = new MoonVehicleTrailers.Trailer();
            trailer.part = parts[i].transform;
            trailer.pin = i == 0 ? hook : Vector3.zero;
            trailer.bogie = new Vector3(0f, min.y, axleZ);
            trailer.tail = Hook - NosePin;
            trailer.wheels = new Il2CppReferenceArray<Transform>(wheels[i].ToArray());
            trailer.wheelRadius = radius;
            trailer.hullCenter = (min + max) / 2f;
            trailer.hullSize = max - min;
            trailers[i] = trailer;

            var box = parts[i].AddComponent<BoxCollider>();
            box.center = trailer.hullCenter;
            box.size = trailer.hullSize;
        }

        var follow = vehicle.gameObject.AddComponent(Il2CppType.Of<MoonVehicleTrailers>()).Cast<MoonVehicleTrailers>();
        follow.trailers = trailers;
        built[id] = (follow, vehicle, body);
        Plugin.Logger.LogInfo($"{Count} trailers added: length {length:0.00}, wheels {wheels[0].Count}, radius {radius:0.00}");
        var tilt = (Quaternion.Inverse(vehicle.rotation) * body.rotation).eulerAngles;
        Plugin.Logger.LogInfo($"hook {hook.x:0.000} {hook.y:0.000} {hook.z:0.000}, body tilt {tilt.x:0.00} {tilt.y:0.00} {tilt.z:0.00}, bottom {min.y:0.000}");
    }

    internal static Transform FindDeep(Transform node, string name)
    {
        for (int i = 0; i < node.childCount; i++)
        {
            var child = node.GetChild(i);
            if (child.name == name) return child;
            var found = FindDeep(child, name);
            if (found != null) return found;
        }
        return null;
    }

    static void Dump(Transform node, int depth)
    {
        Plugin.Logger.LogInfo(new string(' ', depth * 2) + node.name);
        if (depth < 3)
            for (int i = 0; i < node.childCount; i++)
                Dump(node.GetChild(i), depth + 1);
    }

    static void SetUpCopy(Transform node, List<Transform> wheels)
    {
        // The copies are outside the vehicle's LODGroup, so only the most detailed mesh stays.
        if (node.name.EndsWith("_LOD1") || node.name.EndsWith("_LOD2") || node.name.EndsWith("_LOD3"))
        {
            node.gameObject.SetActive(false);
            return;
        }
        node.gameObject.SetActive(true);
        var renderer = node.GetComponent<Renderer>();
        if (renderer != null) renderer.enabled = true;
        if (node.name.StartsWith("TrackWheel_R")) wheels.Add(node);
        for (int i = 0; i < node.childCount; i++)
            SetUpCopy(node.GetChild(i), wheels);
    }

    static void Grow(Transform vehicle, MeshFilter filter, ref Vector3 min, ref Vector3 max)
    {
        var mesh = filter.sharedMesh;
        if (mesh == null) return;
        var b = mesh.bounds;
        for (int i = 0; i < 8; i++)
        {
            var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            var p = vehicle.InverseTransformPoint(filter.transform.TransformPoint(corner));
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
    }
}
