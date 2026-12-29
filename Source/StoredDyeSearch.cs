using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>Dye for hair, clothes, walls and floors. These jobs go through all dye lying on the map.</summary>
[HarmonyPatch]
public static class DyeSearchPatch
{
    public static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(JobGiver_DyeHair), "TryGiveJob"),
        AccessTools.Method(typeof(JobGiver_OptimizeApparel), "TryCreateRecolorJob"),
        AccessTools.Method(typeof(PaintUtility), nameof(PaintUtility.FindNearbyDyes)),
        AccessTools.Method(typeof(WorkGiver_PaintBuilding), "ShouldPaintThing"),
        AccessTools.Method(typeof(WorkGiver_PaintFloor), "ShouldPaintCell"),
    ];

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var thingsOfDef = AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsOfDef));
        var pawn = Array.FindIndex(original.GetParameters(), p => p.ParameterType == typeof(Pawn)) + (original.IsStatic ? 0 : 1);
        var replaced = 0;
        foreach (var i in instructions)
        {
            yield return i;
            if (!i.Calls(thingsOfDef)) continue;
            replaced++;
            yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)pawn);
            yield return CodeInstruction.Call(typeof(DyeSearchPatch), nameof(WithStored));
        }
        if (replaced == 0) throw new InvalidOperationException($"Networked Stockpiles: the game's {original.Name} has changed.");
    }

    public static List<Thing> WithStored(List<Thing> onMap, Pawn pawn) =>
        onMap.Concat(StoredItemSearch.Available(pawn).Select(x => x.thing).Where(t => t.def == ThingDefOf.Dye)).ToList();
}

/// <summary>Choosing the closest dye for hair skips anything that isn't lying on the map.</summary>
[HarmonyPatch(typeof(JobGiver_DyeHair), "TryGiveJob")]
public static class HairDyeDistancePatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions,
            AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global_Reachable)),
            AccessTools.Method(typeof(HairDyeDistancePatch), nameof(Search)));

    // Also used here to find the styling station.
    public static Thing? Search(IntVec3 center, Map map, IEnumerable<Thing> searchSet, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, Func<Thing, float> priorityGetter, bool canLookInHaulableSources)
    {
        var choices = searchSet.ToList();
        return StoredItemSearch.Best(
            GenClosest.ClosestThing_Global_Reachable(center, map, choices, peMode, traverseParams, maxDistance,
                validator, priorityGetter, canLookInHaulableSources),
            traverseParams.pawn, center, maxDistance, choices.Contains, validator, priorityGetter);
    }
}

/// <summary>A fixed amount of one item, for example for a mech carrier (Biotech) or an obelisk (Anomaly).</summary>
[HarmonyPatch(typeof(HaulAIUtility), nameof(HaulAIUtility.FindFixedIngredientCount))]
public static class FixedIngredientPatch
{
    public static void Postfix(List<Thing> __result, Pawn pawn, ThingDef def, int maxCount)
    {
        var found = __result.Sum(t => t.stackCount);
        foreach (var (thing, _) in StoredItemSearch.Available(pawn))
        {
            if (found >= maxCount) return;
            if (thing.def != def || thing.IsForbidden(pawn) || !pawn.CanReserve(thing)) continue;
            __result.Add(thing);
            found += thing.stackCount;
        }
    }
}
