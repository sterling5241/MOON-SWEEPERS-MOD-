using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using MoonCleaners;
using Steamworks;
using UnityEngine;

namespace CrawlerTrailers;

// Players with the mod talk through Steam lobby member data, so the game's own networking is untouched
// and players without the mod are unaffected. A guest asks; the host's mod does it and answers.
internal static class Net
{
    const string Towing = "ct_tow";   // storage;hitched;containers  (every player)
    const string Host = "ct_host";    // storage=containers|...      (host)
    const string Ask = "ct_ask";      // number;action;storage       (guest)
    const string Answer = "ct_ans";   // member:number:1or0|...      (host)

    static readonly Dictionary<string, (int hitched, int full)> towing = new();
    static readonly Dictionary<string, int> hostPods = new();
    static readonly Dictionary<int, Fleet> views = new();
    static readonly Dictionary<ulong, int> handled = new();
    static readonly Dictionary<ulong, string> answers = new();
    static readonly Dictionary<string, string> posted = new();
    static int number = (int)(DateTime.Now.Ticks / TimeSpan.TicksPerSecond % 100000000);
    static (int number, Action<bool> done, float until)? waiting;
    static ulong postedTo;
    static float nextTick;
    static MoonWorld world;

    public static bool HostHasMod { get; private set; }
    public static bool Busy => waiting != null;

    public static int HostPods(string storage) => hostPods.TryGetValue(storage, out int n) ? n : 0;

    public static Fleet OnView(MoonVehicleTrailers follow) =>
        views.TryGetValue(follow.GetInstanceID(), out var fleet) ? fleet : null;

    static void Put(string key, string value)
    {
        ulong lobby = MoonSteamLobby.LobbyId;
        if (lobby == 0) return;
        if (lobby != postedTo) { posted.Clear(); postedTo = lobby; }
        if (posted.TryGetValue(key, out var old) && old == value) return;
        SteamMatchmaking.SetLobbyMemberData(new CSteamID(lobby), key, value);
        posted[key] = value;
    }

    public static void Post(string storage, int hitched, int full) => Put(Towing, $"{storage};{hitched};{full}");

    // Sends a guest's request to the host; done is told whether the host carried it out.
    public static void Request(string action, string storage, Action<bool> done)
    {
        if (waiting != null) return;
        number++;
        waiting = (number, done, Time.unscaledTime + 8f);
        Put(Ask, $"{number};{action};{storage}");
        Plugin.Logger.LogInfo($"asked the host to {action} {storage}");
    }

    [HarmonyPatch(typeof(MoonWalker), "Update")]
    [HarmonyPostfix]
    static void Tick()
    {
        if (Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + 0.5f;
        try { Read(); }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }

    static void Read()
    {
        towing.Clear();
        hostPods.Clear();
        HostHasMod = false;
        ulong id = MoonSteamLobby.LobbyId;
        if (id == 0) return;
        var lobby = new CSteamID(id);
        var owner = SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID;
        var me = SteamUser.GetSteamID().m_SteamID;
        int members = SteamMatchmaking.GetNumLobbyMembers(lobby);
        for (int i = 0; i < members; i++)
        {
            var member = SteamMatchmaking.GetLobbyMemberByIndex(lobby, i);
            if (member.m_SteamID == me) continue;
            string Get(string key) => SteamMatchmaking.GetLobbyMemberData(lobby, member, key) ?? "";

            var tow = Get(Towing).Split(';');
            if (tow.Length == 3 && int.TryParse(tow[1], out int hitched) && int.TryParse(tow[2], out int full))
                towing[tow[0]] = (Mathf.Clamp(hitched, 0, Patch.Count), Mathf.Clamp(full, 0, Patch.Count));

            if (member.m_SteamID == owner) FromHost(Get, me);
            else if (me == owner) Serve(member.m_SteamID, Get(Ask));
        }
        if (me == owner) PostHost();
        if (waiting is { } late && Time.unscaledTime > late.until) Finish(false);
    }

    static void FromHost(Func<string, string> get, ulong me)
    {
        var pods = get(Host);
        if (pods.Length == 0) return;
        HostHasMod = true;
        foreach (var entry in pods.Split('|'))
        {
            int split = entry.LastIndexOf('=');
            if (split > 0 && int.TryParse(entry.Substring(split + 1), out int n)) hostPods[entry.Substring(0, split)] = n;
        }
        if (waiting is not { } asked) return;
        foreach (var entry in get(Answer).Split('|'))
        {
            var f = entry.Split(':');
            if (f.Length == 3 && f[0] == me.ToString() && f[1] == asked.number.ToString()) { Finish(f[2] == "1"); return; }
        }
    }

    static void Finish(bool ok)
    {
        if (waiting is not { } asked) return;
        waiting = null;
        asked.done(ok);
    }

    static void Serve(ulong member, string ask)
    {
        var f = ask.Split(';');
        if (f.Length != 3 || !int.TryParse(f[0], out int asked)) return;
        if (handled.TryGetValue(member, out int last) && last == asked) return;
        handled[member] = asked;

        if (world == null) world = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<MoonWorld>())?.Cast<MoonWorld>();
        var player = "steam-" + member;
        bool ok = false;
        if (world != null)
        {
            if (f[1] == "buy") ok = world.wallets.TrySpend(player, world.VehiclePrice(Fleet.CrawlerIndex));
            // A player can only have their own Crawler's containers moved.
            else if (f[2].EndsWith(player)) ok = Cargo.Move(world, f[2], f[1] == "stow");
            if (ok) world.progressDirty = true;
        }
        answers[member] = $"{member}:{asked}:{(ok ? 1 : 0)}";
        Plugin.Logger.LogInfo($"{player} asked to {f[1]} {f[2]}: {ok}");
    }

    static void PostHost()
    {
        // The containers go out first, so they are current by the time a guest sees the answer.
        Put(Host, "here=0" + Cargo.Summary());
        Put(Answer, string.Join("|", answers.Values));
    }

    [HarmonyPatch(typeof(MoonRemoteVehicle), nameof(MoonRemoteVehicle.ShowAt))]
    [HarmonyPostfix]
    static void AfterRemote(MoonRemoteVehicle __instance)
    {
        if (__instance.Index != Fleet.CrawlerIndex) return;
        try
        {
            var view = __instance.AuthoredView;
            var follow = view == null ? null : view.GetComponent<MoonVehicleTrailers>();
            if (follow == null) return;
            int id = follow.GetInstanceID();
            var storage = __instance.Storage;
            if (storage == null || !towing.TryGetValue(storage, out var theirs)) { views.Remove(id); return; }
            if (!views.TryGetValue(id, out var fleet)) views[id] = fleet = new Fleet();
            fleet.Hitched = theirs.hitched;
            Cargo.Show(view.transform, theirs.full);
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }
}
