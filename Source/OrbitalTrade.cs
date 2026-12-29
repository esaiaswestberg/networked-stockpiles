using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>
/// With one powered trade beacon anywhere on the map, a network with a working terminal can send
/// its contents to a trade ship. The racks needn't be near the beacon.
/// </summary>
public static class OrbitalTrade
{
    public static IEnumerable<Thing> Launchable(Map map)
    {
        if (!Building_OrbitalTradeBeacon.AllPowered(map).Any()) yield break;
        foreach (var rack in map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>().ToList())
            if (StorageNetwork.Terminals(rack).Any())
                foreach (var t in rack.Contents.ToList()) yield return t;
    }
}

[HarmonyPatch(typeof(TradeUtility), nameof(TradeUtility.AllLaunchableThingsForTrade))]
public static class SellFromOrbitPatch
{
    public static IEnumerable<Thing> Postfix(IEnumerable<Thing> __result, Map map, ITrader? trader)
    {
        foreach (var t in __result) yield return t;
        foreach (var t in OrbitalTrade.Launchable(map))
            if (TradeUtility.PlayerSellableNow(t, trader)) yield return t;
    }
}

/// <summary>Pays with what is in the racks first. The game's own code then takes the rest from around the beacons.</summary>
[HarmonyPatch(typeof(TradeUtility), nameof(TradeUtility.LaunchThingsOfType))]
public static class PayFromRacksPatch
{
    public static bool Prefix(ThingDef resDef, ref int debt, Map map, TradeShip? trader)
    {
        foreach (var t in OrbitalTrade.Launchable(map).Where(t => t.def == resDef).ToList())
        {
            if (debt <= 0) break;
            var count = Math.Min(debt, t.stackCount);
            debt -= count;
            if (trader != null) trader.GiveSoldThingToTrader(t, count, TradeSession.playerNegotiator);
            else t.SplitOff(count).Destroy();
        }
        map.resourceCounter.UpdateResourceCounts();
        return debt > 0;
    }
}
