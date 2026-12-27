using System.Collections.Generic;
using HarmonyLib;
using MoonCleaners;
using UnityEngine;

namespace CrawlerTrailers;

// Replaces the game's trailer following, which lays the whole train out straight when it loses track.
internal static class Follow
{
    const float MaxFold = 62f;
    const float Teleport = 6f;
    const float MaxStep = 1f;    // How far the wheels may sit above or below level with the pin's ride height.
    const float Settle = 8f;     // How quickly a trailer takes up a change in ground height.

    class State
    {
        public bool SetUp, Ignored;
        public Vector3[] Axle;
        public float[] Rise, Spin;
        public List<(Transform wheel, Quaternion rest)>[] Wheels;
    }

    static readonly Dictionary<int, State> states = new();

    [HarmonyPatch(typeof(MoonVehicleTrailers), "OnEnable")]
    [HarmonyPrefix]
    static bool BeforeEnable(MoonVehicleTrailers __instance)
    {
        // Unity forgets ignored collisions when objects are switched off.
        if (states.TryGetValue(__instance.GetInstanceID(), out var state)) state.Ignored = false;
        return false;
    }

    [HarmonyPatch(typeof(MoonVehicleTrailers), "LateUpdate")]
    [HarmonyPrefix]
    static bool Instead(MoonVehicleTrailers __instance)
    {
        var trailers = __instance.trailers;
        if (trailers == null || trailers.Length == 0) return false;

        int id = __instance.GetInstanceID();
        if (!states.TryGetValue(id, out var state)) states[id] = state = New(trailers.Length);
        if (!state.SetUp) SetUpTrailers(__instance, state);
        if (!state.Ignored) Ignore(__instance, state);

        var vehicle = __instance.transform;
        var up = vehicle.up;
        var fleet = Fleet.OnView(__instance);
        int towed = fleet?.Hitched ?? 0;
        var leader = vehicle;
        var pin = vehicle.TransformPoint(trailers[0].pin);
        float blend = 1f - Mathf.Exp(-Settle * Time.deltaTime);

        for (int i = 0; i < trailers.Length; i++)
        {
            var trailer = trailers[i];
            bool owned = fleet != null && i < fleet.Owned;
            if (trailer.part.gameObject.activeSelf != owned)
            {
                trailer.part.gameObject.SetActive(owned);
                state.Ignored = false;
            }
            if (i >= towed)
            {
                state.Axle[i] = Vector3.zero;
                // Kept where it is drawn, so hitching checks the same place.
                if (owned) fleet.Parked[i - towed] = Stand(vehicle, trailer, fleet.Parked[i - towed]);
                continue;
            }
            float length = -trailer.bogie.z;
            float height = -trailer.bogie.y;
            var behind = -Vector3.ProjectOnPlane(leader.forward, up).normalized;

            if (fleet.JustHitched is { } hitched && hitched.slot == i)
            {
                // Start from the angle it was parked at.
                state.Axle[i] = pin + hitched.turn * new Vector3(0f, -height, -length);
                state.Rise[i] = -height;
                fleet.JustHitched = null;
            }
            var old = state.Axle[i];
            bool fresh = old == Vector3.zero || Vector3.Distance(old, pin) > length + Teleport;
            if (fresh) state.Rise[i] = -height;

            // The wheels are dragged along behind the pin: keep the direction to where they were.
            var drag = fresh ? behind : Vector3.ProjectOnPlane(old - pin, up).normalized;
            if (drag.sqrMagnitude < 0.5f) drag = behind;
            float fold = Vector3.SignedAngle(behind, drag, up);
            if (Mathf.Abs(fold) > MaxFold) drag = Quaternion.AngleAxis(Mathf.Sign(fold) * MaxFold, up) * behind;

            float rise = Ground(vehicle, pin + drag * length, up, out var found)
                ? Mathf.Clamp(Vector3.Dot(found - pin, up), -height - MaxStep, -height + MaxStep)
                : -height;
            state.Rise[i] = fresh ? rise : Mathf.Lerp(state.Rise[i], rise, blend);
            float reach = Mathf.Sqrt(Mathf.Max(0.1f, length * length - state.Rise[i] * state.Rise[i] + height * height));
            var axle = pin + drag * reach + up * state.Rise[i];
            state.Axle[i] = axle;

            var turn = Quaternion.LookRotation(pin - axle, up)
                * Quaternion.Inverse(Quaternion.LookRotation(new Vector3(0f, height, length), Vector3.up));
            trailer.part.SetPositionAndRotation(pin, turn);

            if (!fresh)
            {
                float moved = Vector3.Dot(axle - old, -drag);
                state.Spin[i] = (state.Spin[i] + moved / Mathf.Max(0.05f, trailer.wheelRadius) * Mathf.Rad2Deg) % 360f;
                foreach (var (wheel, rest) in state.Wheels[i])
                    wheel.localRotation = Quaternion.Euler(state.Spin[i], 0f, 0f) * rest;
            }

            leader = trailer.part;
            pin = leader.TransformPoint(trailer.tail);
        }
        if (fleet != null) fleet.End = pin;
        return false;
    }

    static (Vector3, Quaternion) Stand(Transform vehicle, MoonVehicleTrailers.Trailer trailer, (Vector3 pin, Quaternion turn) parked)
    {
        var pin = parked.pin;
        // The moon is round: up is the trailer's own up, not a fixed direction.
        var up = parked.turn * Vector3.up;
        if (Ground(vehicle, pin, up, out var floor)) pin += up * (Vector3.Dot(floor - pin, up) - trailer.bogie.y);
        trailer.part.SetPositionAndRotation(pin, parked.turn);
        return (pin, parked.turn);
    }

    static State New(int count) => new()
    {
        Axle = new Vector3[count],
        Rise = new float[count],
        Spin = new float[count],
        Wheels = new List<(Transform, Quaternion)>[count],
    };

    static void SetUpTrailers(MoonVehicleTrailers follow, State state)
    {
        for (int i = 0; i < follow.trailers.Length; i++)
        {
            var trailer = follow.trailers[i];
            trailer.part.gameObject.SetActive(true);
            state.Wheels[i] = new List<(Transform, Quaternion)>();
            foreach (var wheel in trailer.wheels)
                if (!wheel.name.EndsWith("_LOD0"))
                    state.Wheels[i].Add((wheel, wheel.localRotation));
        }
        // The game's own setup gives each trailer a body that cannot push anything about.
        follow.Setup();
        state.SetUp = true;
    }

    static void Ignore(MoonVehicleTrailers follow, State state)
    {
        var colliders = follow.GetComponentsInChildren<Collider>();
        foreach (var trailer in follow.trailers)
        {
            var box = trailer.part.GetComponent<BoxCollider>();
            if (box == null) continue;
            foreach (var other in colliders)
                if (other.transform != box.transform)
                    Physics.IgnoreCollision(box, other, true);
        }
        state.Ignored = true;
    }

    static bool Ground(Transform vehicle, Vector3 at, Vector3 up, out Vector3 point)
    {
        point = default;
        float best = float.MaxValue;
        foreach (var hit in Physics.RaycastAll(at + up * 0.8f, -up, 5f, ~0, QueryTriggerInteraction.Ignore))
        {
            var collider = hit.collider;
            if (collider == null || hit.distance >= best || collider.transform.IsChildOf(vehicle)) continue;
            if (collider.attachedRigidbody != null) continue;
            best = hit.distance;
            point = hit.point;
        }
        return best < float.MaxValue;
    }
}
