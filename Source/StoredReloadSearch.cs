using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>
/// Reloading gathers several stacks, area by area, and gives up if the floor and shelves don't hold
/// enough. This adds stored stacks and uses the closest ones, wherever they are.
/// </summary>
[HarmonyPatch(typeof(RefuelWorkGiverUtility), nameof(RefuelWorkGiverUtility.FindEnoughReservableThings))]
public static class ReloadSearchPatch
{
    private static bool searchingMap;

    public static void Postfix(ref List<Thing>? __result, Pawn pawn, IntVec3 rootCell, IntRange desiredQuantity, Predicate<Thing>? validThing)
    {
        if (searchingMap) return;
        var found = StoredItemSearch.Available(pawn)
            .Where(x => !x.thing.IsForbidden(pawn) && (validThing == null || validThing(x.thing)) && pawn.CanReserve(x.thing))
            .Select(x => (x.thing, at: x.terminal)).ToList();
        if (found.Count == 0) return;

        // Ask again for whatever is on the map, even if it is not enough by itself.
        searchingMap = true;
        try
        {
            var onMap = __result ?? RefuelWorkGiverUtility.FindEnoughReservableThings(pawn, rootCell, new IntRange(1, desiredQuantity.max), validThing);
            if (onMap != null) found.AddRange(onMap.Select(t => (t, t.Position)));
        }
        finally { searchingMap = false; }

        var chosen = new List<Thing>();
        var total = 0;
        foreach (var (thing, _) in found.OrderBy(x => x.at.DistanceToSquared(rootCell)))
        {
            if (total >= desiredQuantity.max) break;
            chosen.Add(thing);
            total += thing.stackCount;
        }
        __result = total >= desiredQuantity.min ? chosen : null;
    }
}
