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
        var id = Storage(menu);
        bool wanted = menu.IsOpen && id != null && !MoonCrew.Joined && card != null && card.vehicle == Fleet.CrawlerIndex
            && menu.vehiclesPage.gameObject.activeInHierarchy;
        if (button == null || owner != menu)
        {
            if (!wanted || menu.action == null) return;
            button = UnityEngine.Object.Instantiate(menu.action.gameObject, menu.action.transform.parent).GetComponent<Button>();
            button.name = "Buy trailer";
            var rect = button.GetComponent<RectTransform>();
            var from = menu.action.GetComponent<RectTransform>();
            rect.anchoredPosition = from.anchoredPosition + new Vector2(0f, from.rect.height + 8f);
            owner = menu;
        }
        button.gameObject.SetActive(wanted);
        if (!wanted) return;

        var world = menu.World;
        var fleet = Fleet.Of(id);
        bool full = fleet.Owned >= Patch.Count;
        button.interactable = !full;
        var label = button.GetComponentInChildren<TMP_Text>();
        if (label != null)
            label.text = full ? $"TRAILERS {fleet.Owned}/{Patch.Count}"
                : $"BUY TRAILER {fleet.Owned}/{Patch.Count}  {world.PriceTag(world.VehiclePrice(Fleet.CrawlerIndex))}";
    }

    static string Storage(MoonGarageMenu menu)
    {
        var world = menu.World;
        if (world == null || menu.Player == null) return null;
        var id = MoonWorld.GarageVehicleStorage(menu.Garage, Fleet.CrawlerIndex, menu.Player);
        // Trailers are sold for a Crawler that is already owned.
        return id != null && world.OwnedVehicleAt(id) != null ? id : null;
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
        var id = Storage(menu);
        if (id == null) return;
        var fleet = Fleet.Of(id);
        if (fleet.Owned >= Patch.Count) return;
        var garage = MoonGarage.Find(world, menu.Garage);
        if (garage == null) return;
        if (!world.wallets.TrySpend(menu.Player, world.VehiclePrice(Fleet.CrawlerIndex)))
        {
            menu.ShowStatus("Not enough money for a trailer.", false);
            return;
        }
        // Parked side by side next to the Crawler's parking spot, facing the same way.
        var spot = garage.Spot(Fleet.CrawlerIndex);
        var side = spot.rotation * Vector3.right;
        fleet.Parked.Add((spot.position + side * 5f * (fleet.Owned + 1) + Vector3.up, spot.rotation));
        world.progressDirty = true;
        Fleet.Save();
        menu.ShowStatus("Trailer bought. Back up to it and press H.", true);
        Plugin.Logger.LogInfo($"trailer bought, now {fleet.Owned}");
    }
}
