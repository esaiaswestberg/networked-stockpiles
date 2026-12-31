using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>
/// Menus and windows that check whether the colony has an item at all. The game only looks at
/// what lies on the map: materials in the build menu and for quest monuments, wood for sky
/// lanterns (Ideology), and hemogen packs for blood transfusions (Biotech).
/// </summary>
[HarmonyPatch]
public static class StoredCountPatch
{
    public static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(Designator_Build), nameof(Designator_Build.ProcessInput)),
        AccessTools.Method(typeof(MonumentMarker), "ListFloatMenuOptions"),
        AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(RitualObligationTargetWorker_SkyLanterns), "GetBlockingIssues")),
        AccessTools.Method(typeof(Recipe_BloodTransfusion), nameof(Recipe_BloodTransfusion.AvailableOnNow)),
        AccessTools.Method(typeof(Recipe_BloodTransfusion), nameof(Recipe_BloodTransfusion.GetIngredientCount)),
    ];

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions, AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsOfDef)),
            AccessTools.Method(typeof(StoredCountPatch), nameof(OnMapAndStored)));

    public static List<Thing> OnMapAndStored(ListerThings things, ThingDef def)
    {
        var onMap = things.ThingsOfDef(def);
        if (Find.Maps.Find(m => m.listerThings == things) is not { } map) return onMap;
        var stored = map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>()
            .Where(r => r.HaulSourceEnabled).SelectMany(r => r.Contents).Where(t => t.def == def).ToList();
        return stored.Count == 0 ? onMap : [.. onMap, .. stored];
    }
}

/// <summary>For sky lanterns, each participant must also be able to get to the wood. For stored wood, that means to a terminal.</summary>
[HarmonyPatch]
public static class SkyLanternReachPatch
{
    public static MethodBase TargetMethod() =>
        AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(RitualObligationTargetWorker_SkyLanterns), "GetBlockingIssues"));

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions, AccessTools.Method(typeof(ReservationUtility), nameof(ReservationUtility.CanReserveAndReach)),
            AccessTools.Method(typeof(SkyLanternReachPatch), nameof(CanGet)));

    public static bool CanGet(Pawn p, LocalTargetInfo target, PathEndMode peMode, Danger maxDanger, int maxPawns, int stackCount,
        ReservationLayerDef layer, bool ignoreOtherReservations) =>
        StorageNetwork.RackOf(target.Thing) is { } rack
            ? StoredItemSearch.CanUseTerminals(p) && StorageNetwork.TerminalFor(p, rack) != null
                && p.CanReserve(target, maxPawns, stackCount, layer, ignoreOtherReservations)
            : p.CanReserveAndReach(target, peMode, maxDanger, maxPawns, stackCount, layer, ignoreOtherReservations);
}

/// <summary>Colonists who drink hemogen packs (Biotech).</summary>
[HarmonyPatch(typeof(JobGiver_GetHemogen), "GetHemogenPack")]
public static class HemogenSearchPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions,
            AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global_Reachable)),
            AccessTools.Method(typeof(HemogenSearchPatch), nameof(Search)));

    public static Thing? Search(IntVec3 center, Map map, IEnumerable<Thing> searchSet, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, Func<Thing, float> priorityGetter, bool canLookInHaulableSources) =>
        StoredItemSearch.Best(
            GenClosest.ClosestThing_Global_Reachable(center, map, searchSet, peMode, traverseParams, maxDistance,
                validator, priorityGetter, canLookInHaulableSources),
            traverseParams.pawn, center, maxDistance, t => t.def == ThingDefOf.HemogenPack, validator, priorityGetter);
}
