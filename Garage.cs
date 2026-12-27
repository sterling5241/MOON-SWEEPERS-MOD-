using System;
using HarmonyLib;
using MoonCleaners;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CrawlerTrailers;

// A buy button on the Crater Crawler's page in the garage menu.
internal static class Garage
{
    static Button button;
    static MoonGarageMenu owner;

    [HarmonyPatch(typeof(MoonGarageMenu), "Update")]
    [HarmonyPostfix]
    static void AfterMenu(MoonGarageMenu __instance)
    {
        try { Show(__instance); }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }

    static void Show(MoonGarageMenu menu)
    {
        var card = menu.shown;
        bool wanted = menu.IsOpen && card != null && card.vehicle == Fleet.CrawlerIndex
            && menu.vehiclesPage.gameObject.activeInHierarchy;
        if (button == null || owner != menu)
        {
            if (!wanted || menu.action == null || menu.second == null) return;
            // The second button (Store) has the enabled look; the copy goes in the empty space under the message line.
            button = UnityEngine.Object.Instantiate(menu.second.gameObject, menu.action.transform.parent).GetComponent<Button>();
            button.name = "Buy trailer";
            var rect = button.GetComponent<RectTransform>();
            var from = menu.action.GetComponent<RectTransform>();
            rect.anchorMin = from.anchorMin;
            rect.anchorMax = from.anchorMax;
            rect.pivot = from.pivot;
            rect.sizeDelta = new Vector2(520f, 84f);
            rect.anchoredPosition = new Vector2(292f, -660f);
            owner = menu;
            Plugin.Logger.LogInfo($"buy button made at {rect.anchoredPosition}, size {rect.rect.size}, in {rect.parent.name}");
        }
        button.gameObject.SetActive(wanted);
        if (!wanted) return;

        var world = menu.World;
        var fleet = Fleet.Mine;
        bool full = fleet.Owned >= Patch.Count;
        button.interactable = !full;
        var label = Label(button);
        if (label != null)
            label.text = full ? $"TRAILERS {fleet.Owned}/{Patch.Count}"
                : $"BUY TRAILER {fleet.Owned}/{Patch.Count}  {world.PriceTag(world.VehiclePrice(Fleet.CrawlerIndex))}";
    }

    // The copy also carries the controller hint; only the largest text is the button's own label.
    static TMP_Text Label(Button from)
    {
        var texts = from.GetComponentsInChildren<TMP_Text>(true);
        TMP_Text main = null;
        foreach (var text in texts)
            if (main == null || text.fontSize > main.fontSize) main = text;
        foreach (var text in texts)
        {
            if (text == main) continue;
            var part = text.transform;
            while (part.parent != from.transform) part = part.parent;
            if (!main.transform.IsChildOf(part)) part.gameObject.SetActive(false);
        }
        if (main != null)
        {
            main.gameObject.SetActive(true);
            main.enableAutoSizing = true;
            main.fontSizeMin = 14f;
        }
        return main;
    }

    [HarmonyPatch(typeof(Button), nameof(Button.OnPointerClick))]
    [HarmonyPostfix]
    static void AfterClick(Button __instance)
    {
        if (button == null || owner == null || __instance.Pointer != button.Pointer || !button.interactable) return;
        try { Buy(owner); }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }

    static void Buy(MoonGarageMenu menu)
    {
        var world = menu.World;
        var fleet = Fleet.Mine;
        if (fleet.Owned >= Patch.Count) return;
        var garage = MoonGarage.Find(world, menu.Garage);
        if (garage == null) return;
        // Parked side by side next to the Crawler's parking spot, facing the same way.
        var spot = garage.Spot(Fleet.CrawlerIndex);
        var side = spot.rotation * Vector3.right;
        var place = (spot.position + side * 5f * (fleet.Owned + 1) + spot.rotation * Vector3.up, spot.rotation);
        void Deliver(bool paid)
        {
            if (!paid)
            {
                menu.ShowStatus("Not enough money for a trailer.", false);
                return;
            }
            fleet.Parked.Add(place);
            world.progressDirty = true;
            Fleet.Save();
            menu.ShowStatus("Trailer bought. Back up to it and press K.", true);
            Plugin.Logger.LogInfo($"trailer bought, now {fleet.Owned}");
        }

        // As a guest the money is the host's: a host with the mod takes it.
        if (MoonCrew.Joined && Net.HostHasMod)
        {
            if (Net.Busy) return;
            menu.ShowStatus("Asking the host...", true);
            Net.Request("buy", "-", Deliver);
        }
        else Deliver(world.wallets.TrySpend(menu.Player, world.VehiclePrice(Fleet.CrawlerIndex)));
    }
}
