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

/// <summary>
/// Pawns look for food and medicine among items lying on the map. These patches also offer
/// them what is stored in racks, judged by the distance to the terminal they would use.
/// </summary>
public static class StoredItemSearch
{
    /// <summary>Animals and visitors can't operate terminals. Colonists, slaves and prisoners can.</summary>
    public static bool CanUseTerminals(Pawn? pawn) =>
        pawn is { Spawned: true } && pawn.RaceProps.Humanlike
        && (pawn.Faction == Faction.OfPlayer || pawn.HostFaction == Faction.OfPlayer);

    public static IEnumerable<(Thing thing, IntVec3 terminal)> Available(Pawn? pawn)
    {
        if (!CanUseTerminals(pawn)) yield break;
        foreach (var rack in pawn!.Map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>())
        {
            if (rack.Contents.Count == 0 || StorageNetwork.TerminalFor(pawn, rack) is not { } terminal) continue;
            foreach (var thing in rack.Contents) yield return (thing, terminal.Position);
        }
    }

    /// <summary>Best stored item: highest priority first, then the closest terminal.</summary>
    public static Thing? Best(Thing? onMap, Pawn? pawn, IntVec3 root, float maxDistance,
        Func<Thing, bool> matches, Predicate<Thing>? validator, Func<Thing, float>? priority)
    {
        var best = onMap;
        var bestPriority = onMap == null ? float.MinValue : priority?.Invoke(onMap) ?? 0f;
        float bestDistance = onMap == null ? float.MaxValue : (onMap.PositionHeld - root).LengthHorizontalSquared;
        foreach (var (thing, terminal) in Available(pawn))
        {
            float distance = (terminal - root).LengthHorizontalSquared;
            if (distance > maxDistance * maxDistance || !matches(thing)) continue;
            var p = priority?.Invoke(thing) ?? 0f;
            if (p < bestPriority || (p == bestPriority && distance >= bestDistance)) continue;
            if (validator != null && !validator(thing)) continue;
            (best, bestPriority, bestDistance) = (thing, p, distance);
        }
        return best;
    }

    public static IEnumerable<CodeInstruction> ReplaceCall(IEnumerable<CodeInstruction> code, MethodInfo from, MethodInfo to)
    {
        var replaced = 0;
        foreach (var i in code)
        {
            if (i.Calls(from)) { i.opcode = OpCodes.Call; i.operand = to; replaced++; }
            yield return i;
        }
        if (replaced == 0) throw new InvalidOperationException($"Networked Stockpiles: the game no longer calls {from.Name} here.");
    }
}

/// <summary>Eating, feeding patients and bringing food to prisoners all use this search.</summary>
[HarmonyPatch(typeof(FoodUtility), "SpawnedFoodSearchInnerScan")]
public static class FoodSearchPatch
{
    public static void Postfix(ref Thing? __result, Pawn eater, IntVec3 root, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing>? validator)
    {
        float Score(Thing t, IntVec3 at) =>
            FoodUtility.FoodOptimality(eater, t, FoodUtility.GetFinalIngestibleDef(t), (root - at).LengthManhattan);

        var best = __result == null ? float.MinValue : Score(__result, __result.Position);
        foreach (var (thing, terminal) in StoredItemSearch.Available(traverseParams.pawn))
        {
            if (!thing.def.IsNutritionGivingIngestible || (root - terminal).LengthManhattan > maxDistance) continue;
            var score = Score(thing, terminal);
            if (score <= best || (validator != null && !validator(thing))) continue;
            (__result, best) = (thing, score);
        }
    }
}

/// <summary>When comparing food on the map with food in a pawn's pockets, use the terminal's position.</summary>
[HarmonyPatch(typeof(FoodUtility), nameof(FoodUtility.TryFindBestFoodSourceFor))]
public static class FoodDistancePatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions, AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Position)),
            AccessTools.Method(typeof(FoodDistancePatch), nameof(PositionOf)));

    public static IntVec3 PositionOf(Thing thing) =>
        StorageNetwork.RackOf(thing) is { } rack && StorageNetwork.Terminals(rack).FirstOrDefault() is { } terminal
            ? terminal.Position
            : thing.Position;
}

/// <summary>Packing a meal to carry along.</summary>
[HarmonyPatch(typeof(JobGiver_PackFood), "TryGiveJob")]
public static class PackFoodPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions,
            AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Regionwise_ReachablePrioritized)),
            AccessTools.Method(typeof(PackFoodPatch), nameof(Search)));

    public static Thing? Search(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, Func<Thing, float> priorityGetter, int minRegions, int maxRegions, bool lookInHaulSources) =>
        StoredItemSearch.Best(
            GenClosest.ClosestThing_Regionwise_ReachablePrioritized(root, map, thingReq, peMode, traverseParams, maxDistance,
                validator, priorityGetter, minRegions, maxRegions, lookInHaulSources),
            traverseParams.pawn, root, maxDistance, thingReq.Accepts, validator, priorityGetter);
}

/// <summary>Wardens needn't bring meals to a prisoner who can get them from a terminal, like with a paste dispenser in the cell.</summary>
[HarmonyPatch(typeof(WorkGiver_Warden_DeliverFood), "FoodAvailableInRoomTo")]
public static class PrisonerHasFoodPatch
{
    public static void Postfix(Pawn prisoner, ref bool __result)
    {
        if (__result) return;
        var nutrition = 0f;
        foreach (var (thing, _) in StoredItemSearch.Available(prisoner))
            if (thing.def.IsNutritionGivingIngestible && thing.def.ingestible.preferability > FoodPreferability.RawBad && FoodUtility.WillEat(prisoner, thing))
                nutrition += thing.stackCount * thing.GetStatValue(StatDefOf.Nutrition);
        __result = nutrition >= 0.5f;
    }
}

/// <summary>Medicine for tending.</summary>
[HarmonyPatch(typeof(HealthAIUtility), nameof(HealthAIUtility.FindBestMedicine))]
public static class MedicineSearchPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions,
            AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global_Reachable)),
            AccessTools.Method(typeof(MedicineSearchPatch), nameof(Search)));

    public static Thing? Search(IntVec3 center, Map map, IEnumerable<Thing> searchSet, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, Func<Thing, float> priorityGetter, bool canLookInHaulableSources) =>
        StoredItemSearch.Best(
            GenClosest.ClosestThing_Global_Reachable(center, map, searchSet, peMode, traverseParams, maxDistance,
                validator, priorityGetter, canLookInHaulableSources),
            traverseParams.pawn, center, maxDistance, t => t.def.IsMedicine, validator, priorityGetter);
}

/// <summary>Many jobs stop if their item isn't lying on the map. An item in a usable rack is fine.</summary>
[HarmonyPatch(typeof(ToilFailConditions), nameof(ToilFailConditions.DespawnedOrNull))]
public static class StoredThingIsAvailablePatch
{
    public static void Postfix(LocalTargetInfo target, Pawn actor, ref bool __result)
    {
        if (__result && StorageNetwork.RackOf(target.Thing) is { } rack && rack.Map == actor.Map && rack.HaulSourceEnabled)
            __result = false;
    }
}

/// <summary>Some jobs walk straight to their item without the usual step, so redirect those too.</summary>
[HarmonyPatch(typeof(Pawn_PathFollower), nameof(Pawn_PathFollower.StartPath))]
public static class PathToStoredThingPatch
{
    public static void Prefix(Pawn ___pawn, ref LocalTargetInfo dest, ref PathEndMode peMode)
    {
        if (StorageNetwork.RackOf(dest.Thing) is not { } rack
            || StorageNetwork.TerminalFor(___pawn, rack) is not { } terminal) return;
        dest = terminal;
        peMode = PathEndMode.Touch;
    }
}

/// <summary>Lets the pickup step take items out of a rack, as it already can for some containers.</summary>
[HarmonyPatch(typeof(Toils_Haul), nameof(Toils_Haul.ErrorCheckForCarry))]
public static class PickUpStoredThingPatch
{
    public static void Prefix(Thing haulThing, ref bool canTakeFromInventory)
    {
        if (StorageNetwork.RackOf(haulThing) != null) canTakeFromInventory = true;
    }
}

/// <summary>Smart Medicine replaces the game's medicine search with its own, so give that one the racks as well.</summary>
[HarmonyPatch]
public static class SmartMedicineSearchPatch
{
    private static MethodBase? Find => AccessTools.TypeByName("SmartMedicine.FindBestMedicine") is { } type ? AccessTools.Method(type, "Find") : null;

    public static bool Prepare() => Find != null;

    public static MethodBase TargetMethod() => Find!;

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var search = AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsInGroup));
        foreach (var i in instructions)
        {
            yield return i;
            if (!i.Calls(search)) continue;
            yield return new CodeInstruction(OpCodes.Ldarg_0); // the healer
            yield return CodeInstruction.Call(typeof(SmartMedicineSearchPatch), nameof(WithStored));
        }
    }

    public static List<Thing> WithStored(List<Thing> onMap, Pawn healer) =>
        onMap.Concat(StoredItemSearch.Available(healer).Select(x => x.thing).Where(t => t.def.IsMedicine)).ToList();
}

/// <summary>Smart Medicine measures distances itself, so point it at the terminal.</summary>
[HarmonyPatch]
public static class SmartMedicineDistancePatch
{
    private static IEnumerable<MethodBase> Methods => AccessTools.TypeByName("SmartMedicine.FieldTendingUtility") is { } type
        ? AccessTools.GetDeclaredMethods(type).Where(m => m.Name == "DistanceTo"
            && PatchProcessor.ReadMethodBody(m).Any(i => i.Value is MethodInfo { Name: "get_Position" }))
        : [];

    public static bool Prepare() => Methods.Any();

    public static IEnumerable<MethodBase> TargetMethods() => Methods;

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions, AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Position)),
            AccessTools.Method(typeof(FoodDistancePatch), nameof(FoodDistancePatch.PositionOf)));
}
