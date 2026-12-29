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
/// Building materials, fuel, repair components, wort, shells, biosculpter food, gifts, carried stock,
/// half-made items, and items for caravans, transport pods and map portals.
/// </summary>
[HarmonyPatch]
public static class MaterialSearchPatch
{
    public static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(WorkGiver_ConstructDeliverResources), "ResourceDeliverJobFor"),
        AccessTools.Method(typeof(RefuelWorkGiverUtility), "FindBestFuel"),
        AccessTools.Method(typeof(WorkGiver_FixBrokenDownBuilding), "FindClosestComponent"),
        AccessTools.Method(typeof(WorkGiver_FillFermentingBarrel), "FindWort"),
        AccessTools.Method(typeof(GatherItemsForCaravanUtility), nameof(GatherItemsForCaravanUtility.FindThingToHaul)),
        AccessTools.Method(typeof(LoadTransportersJobUtility), nameof(LoadTransportersJobUtility.FindThingToLoad)),
        AccessTools.Method(typeof(EnterPortalUtility), nameof(EnterPortalUtility.FindThingToLoad)),
        AccessTools.Method(typeof(JobDriver_ManTurret), "FindAmmoForTurret"),
        AccessTools.Method(typeof(JobDriver_ManTurret), "FindFuelForTurret"),
        AccessTools.Method(typeof(WorkGiver_HaulToBiosculpterPod), "FindNutrition"),
        AccessTools.Method(typeof(GiveItemsToPawnUtility), nameof(GiveItemsToPawnUtility.FindItemToGive)),
        AccessTools.Method(typeof(JobGiver_TakeForInventoryStock), "FindThingFor"),
        AccessTools.Method(typeof(JobGiver_TakeCountToInventory), "TryGiveJob"),
        AccessTools.Method(typeof(WorkGiver_DoBill), "ClosestUnfinishedThingForBill"),
        // Biotech and Anomaly
        AccessTools.Method(typeof(WorkGiver_HaulToGrowthVat), "FindNutrition"),
        AccessTools.Method(typeof(WorkGiver_HaulToSubcoreScanner), "FindIngredients"),
        AccessTools.Method(typeof(WorkGiver_CreateXenogerm), "FindArchiteCapsule"),
        AccessTools.Method(typeof(Workgiver_AdministerHemogen), "HasJobOnThing"),
        AccessTools.Method(typeof(Workgiver_AdministerHemogen), "JobOnThing"),
        AccessTools.Method(typeof(WorkGiver_Warden_DeliverHemogen), "JobOnThing"),
        AccessTools.Method(typeof(JobGiver_GatherOfferingsForPsychicRitual), "TryGiveJob"),
    ];

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
        StoredItemSearch.ReplaceCall(instructions, AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable)),
            AccessTools.Method(typeof(MaterialSearchPatch), original.Name is "ResourceDeliverJobFor" or "FindBestFuel" ? nameof(SearchSpare) : nameof(Search)));

    /// <summary>For building and refuelling, which leave the network's reserve alone.</summary>
    public static Thing? SearchSpare(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, IEnumerable<Thing> customGlobalSearchSet, int searchRegionsMin,
        int searchRegionsMax, bool forceAllowGlobalSearch, RegionType traversableRegionTypes, bool ignoreEntirelyForbiddenRegions,
        bool lookInHaulSources) =>
        Search(root, map, thingReq, peMode, traverseParams, maxDistance, t => NetworkStock.Spare(t) > 0 && (validator == null || validator(t)),
            customGlobalSearchSet, searchRegionsMin, searchRegionsMax, forceAllowGlobalSearch, traversableRegionTypes,
            ignoreEntirelyForbiddenRegions, lookInHaulSources);

    public static Thing? Search(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, IEnumerable<Thing> customGlobalSearchSet, int searchRegionsMin,
        int searchRegionsMax, bool forceAllowGlobalSearch, RegionType traversableRegionTypes, bool ignoreEntirelyForbiddenRegions,
        bool lookInHaulSources) =>
        StoredItemSearch.Best(
            GenClosest.ClosestThingReachable(root, map, thingReq, peMode, traverseParams, maxDistance, validator, customGlobalSearchSet,
                searchRegionsMin, searchRegionsMax, forceAllowGlobalSearch, traversableRegionTypes, ignoreEntirelyForbiddenRegions, lookInHaulSources),
            traverseParams.pawn, root, maxDistance, thingReq.Accepts, validator, null);
}

/// <summary>Builders first ask whether there is enough material on the map at all.</summary>
[HarmonyPatch(typeof(ItemAvailability), nameof(ItemAvailability.ThingsAvailableAnywhere))]
public static class MaterialAvailablePatch
{
    public static void Postfix(ThingDef need, int amount, Pawn pawn, ref bool __result)
    {
        if (__result) return;
        var stored = StoredItemSearch.Available(pawn).Where(x => x.thing.def == need && !x.thing.IsForbidden(pawn)).Sum(x => x.thing.stackCount);
        if (stored == 0) return;
        __result = stored + pawn.Map.listerThings.ThingsOfDef(need).Where(t => !t.IsForbidden(pawn)).Sum(t => t.stackCount) >= amount;
    }
}

/// <summary>The game sells items from bookcases and outfit stands, but not from other containers.</summary>
[HarmonyPatch(typeof(TradeDeal), "InSellablePosition")]
public static class SellStoredThingPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions, AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Spawned)),
            AccessTools.Method(typeof(StoredLeisureItems), nameof(StoredLeisureItems.IsOnMapOrStored)));
}

/// <summary>
/// When an item should move out of a rack to better storage, the game checks the way there from
/// the rack's own cell. Pawns pick it up at a terminal, so check from there.
/// </summary>
[HarmonyPatch]
public static class MoveOutOfRackPatch
{
    public static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(StoreUtility), nameof(StoreUtility.IsGoodStoreCell)),
        AccessTools.Method(typeof(StoreUtility), "TryFindBestBetterStoreCellForWorker"),
        AccessTools.Method(typeof(StoreUtility), nameof(StoreUtility.TryFindBestBetterNonSlotGroupStorageFor)),
    ];

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var held = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.PositionHeld));
        var parent = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.SpawnedParentOrMe));
        var carrier = Array.FindIndex(original.GetParameters(), p => p.ParameterType == typeof(Pawn));
        var replaced = 0;
        foreach (var i in instructions)
        {
            var substitute = i.Calls(held) ? nameof(CellOf) : i.Calls(parent) ? nameof(HolderOf) : null;
            if (substitute == null) { yield return i; continue; }
            replaced++;
            yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)carrier).MoveLabelsFrom(i);
            yield return CodeInstruction.Call(typeof(MoveOutOfRackPatch), substitute);
        }
        if (replaced == 0) throw new InvalidOperationException($"Networked Stockpiles: the game's {original.Name} has changed.");
    }

    private static Building_NetworkTerminal? TerminalOf(Thing thing, Pawn? carrier) =>
        StorageNetwork.RackOf(thing) is not { } rack ? null
        : carrier is { Spawned: true } ? StorageNetwork.TerminalFor(carrier, rack)
        : StorageNetwork.Terminals(rack).FirstOrDefault();

    public static IntVec3 CellOf(Thing thing, Pawn? carrier) => TerminalOf(thing, carrier)?.Position ?? thing.PositionHeld;

    public static Thing? HolderOf(Thing thing, Pawn? carrier) => TerminalOf(thing, carrier) ?? thing.SpawnedParentOrMe;
}
