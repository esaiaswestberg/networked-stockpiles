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

/// <summary>Shared pieces for the searches that find drugs, treats, drinks and books.</summary>
public static class StoredLeisureItems
{
    /// <summary>The game skips these checks for items that aren't on the map, so do them here.</summary>
    public static bool IsFree(Pawn pawn, Thing thing) => !thing.IsForbidden(pawn) && pawn.CanReserve(thing) && thing.IngestibleNow;

    public static List<Thing> WithStored(List<Thing> onMap, ThingDef def, Pawn pawn) =>
        [.. onMap, .. StoredItemSearch.Available(pawn).Select(x => x.thing).Where(t => t.def == def)];

    public static List<Thing> WithStoredBooks(List<Thing> onMap, Pawn pawn) =>
        [.. onMap, .. StoredItemSearch.Available(pawn).Select(x => x.thing).Where(t => t is Book)];

    public static bool IsOnMapOrStored(Thing thing) => thing.Spawned || StorageNetwork.RackOf(thing) != null;

    /// <summary>Compiler-generated methods that hold a check written inside <paramref name="outer"/>.</summary>
    public static MethodBase Check(Type type, string outer) => type.GetNestedTypes(AccessTools.all)
        .SelectMany(t => t.GetMethods(AccessTools.all)).Single(m => m.Name.StartsWith($"<{outer}>"));

    /// <summary>In such a check, judge a stored item by the terminal its pawn would use, not by the rack.</summary>
    public static IEnumerable<CodeInstruction> UseTerminalPosition(IEnumerable<CodeInstruction> code, MethodBase check)
    {
        var position = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Position));
        var pawn = check.DeclaringType!.GetFields(AccessTools.all).Single(f => f.FieldType == typeof(Pawn));
        var replaced = 0;
        foreach (var i in code)
        {
            if (!i.Calls(position)) { yield return i; continue; }
            replaced++;
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(i);
            yield return new CodeInstruction(OpCodes.Ldfld, pawn);
            yield return CodeInstruction.Call(typeof(StoredLeisureItems), nameof(PositionFor));
        }
        if (replaced == 0) throw new InvalidOperationException($"Networked Stockpiles: the game no longer checks positions in {check.Name}.");
    }

    public static IntVec3 PositionFor(Thing thing, Pawn pawn) =>
        StorageNetwork.RackOf(thing) is { } rack && StorageNetwork.TerminalFor(pawn, rack) is { } terminal
            ? terminal.Position
            : thing.Position;
}

/// <summary>Addiction, genetic dependency, scheduled drugs, drugs to carry, and binges.</summary>
[HarmonyPatch]
public static class DrugSearchPatch
{
    public static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(JobGiver_SatisfyChemicalNeed), "FindDrugFor"),
        AccessTools.Method(typeof(JobGiver_SatifyChemicalDependency), "FindDrugFor"),
        AccessTools.Method(typeof(JobGiver_TakeDrugsForDrugPolicy), "FindDrugFor"),
        AccessTools.Method(typeof(JobGiver_MoveDrugsToInventory), "FindDrugFor"),
        AccessTools.Method(typeof(JobGiver_BingeDrug), "BestIngestTarget"),
    ];

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions, AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable)),
            AccessTools.Method(typeof(DrugSearchPatch), nameof(Search)));

    public static Thing? Search(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, IEnumerable<Thing> customGlobalSearchSet, int searchRegionsMin,
        int searchRegionsMax, bool forceAllowGlobalSearch, RegionType traversableRegionTypes, bool ignoreEntirelyForbiddenRegions,
        bool lookInHaulSources) =>
        StoredItemSearch.Best(
            GenClosest.ClosestThingReachable(root, map, thingReq, peMode, traverseParams, maxDistance, validator, customGlobalSearchSet,
                searchRegionsMin, searchRegionsMax, forceAllowGlobalSearch, traversableRegionTypes, ignoreEntirelyForbiddenRegions, lookInHaulSources),
            traverseParams.pawn, root, maxDistance,
            t => thingReq.Accepts(t) && StoredLeisureItems.IsFree(traverseParams.pawn, t), validator, null);
}

/// <summary>A binge looks for drugs near the pawn, under a roof or at home. Use the terminal's position for that.</summary>
[HarmonyPatch]
public static class BingePlacePatch
{
    public static MethodBase TargetMethod() => StoredLeisureItems.Check(typeof(JobGiver_BingeDrug), "BestIngestTarget");

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
        StoredItemSearch.ReplaceCall(
            StoredLeisureItems.UseTerminalPosition(instructions, original),
            AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Map)),
            AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.MapHeld)));
}

/// <summary>Binges only start if the game sees a suitable drug. Without this, racks would prevent them.</summary>
[HarmonyPatch(typeof(AddictionUtility), nameof(AddictionUtility.CanBingeOnNow))]
public static class CanBingePatch
{
    public static void Postfix(Pawn pawn, ChemicalDef chemical, DrugCategory drugCategory, ref bool __result)
    {
        if (__result || !chemical.canBinge) return;
        __result = StoredItemSearch.Available(pawn).Any(x => x.thing.def.IsDrug
            && x.thing.TryGetComp<CompDrug>()?.Props.chemical == chemical
            && x.thing.def.ingestible.drugCategory.IncludedIn(drugCategory));
    }
}

/// <summary>Treats, recreational drugs, and drinks with friends.</summary>
[HarmonyPatch]
public static class JoySearchPatch
{
    public static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(JoyGiver_Ingest), "BestIngestItem"),
        AccessTools.Method(typeof(JoyGiver_TakeDrug), "BestIngestItem"),
        AccessTools.Method(typeof(JoyGiver_SocialRelax), "TryFindIngestibleToNurse"),
    ];

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var ofDef = AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsOfDef));
        var searchSet = AccessTools.Method(typeof(JoyGiver), "GetSearchSet");
        var sources = 0;
        foreach (var i in StoredItemSearch.ReplaceCall(instructions,
                     AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global_Reachable)),
                     AccessTools.Method(typeof(JoySearchPatch), nameof(Search))))
        {
            if (i.Calls(ofDef) || i.Calls(searchSet))
            {
                sources++;
                if (i.Calls(ofDef)) yield return new CodeInstruction(OpCodes.Ldarg_1); // the pawn, in all three methods
                i.operand = AccessTools.Method(typeof(JoySearchPatch), i.Calls(ofDef) ? nameof(ThingsOfDef) : nameof(GetSearchSet));
                i.opcode = OpCodes.Call;
            }
            yield return i;
        }
        if (sources == 0) throw new InvalidOperationException("Networked Stockpiles: the game no longer lists joy items here.");
    }

    public static List<Thing> ThingsOfDef(ListerThings things, ThingDef def, Pawn pawn) =>
        StoredLeisureItems.WithStored(things.ThingsOfDef(def), def, pawn);

    public static void GetSearchSet(JoyGiver giver, Pawn pawn, List<Thing> candidates)
    {
        AccessTools.Method(typeof(JoyGiver), "GetSearchSet").Invoke(giver, [pawn, candidates]);
        if (giver.def.thingDefs is { } defs)
            candidates.AddRange(StoredItemSearch.Available(pawn).Select(x => x.thing).Where(t => defs.Contains(t.def)));
    }

    public static Thing? Search(IntVec3 center, Map map, IEnumerable<Thing> searchSet, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, Func<Thing, float> priorityGetter, bool canLookInHaulableSources)
    {
        var set = searchSet.ToHashSet();
        return StoredItemSearch.Best(
            GenClosest.ClosestThing_Global_Reachable(center, map, set.Where(t => t.Spawned).ToList(), peMode, traverseParams,
                maxDistance, validator, priorityGetter, canLookInHaulableSources),
            traverseParams.pawn, center, maxDistance,
            t => set.Contains(t) && StoredLeisureItems.IsFree(traverseParams.pawn, t), validator, priorityGetter);
    }
}

/// <summary>At a party, only use a terminal that is part of the party.</summary>
[HarmonyPatch]
public static class PartyTreatPatch
{
    public static MethodBase TargetMethod() => StoredLeisureItems.Check(typeof(JoyGiver_Ingest), "TryGiveJobInGatheringArea");

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
        StoredItemSearch.ReplaceCall(
            StoredLeisureItems.UseTerminalPosition(instructions, original),
            AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Spawned)),
            AccessTools.Method(typeof(StoredLeisureItems), nameof(StoredLeisureItems.IsOnMapOrStored)));
}

/// <summary>Meals at parties, concerts and other gatherings.</summary>
[HarmonyPatch(typeof(JobGiver_EatInGatheringArea), "FindFood")]
public static class PartyMealPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var search = AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable));
        var replaced = 0;
        foreach (var i in instructions)
        {
            if (i.Calls(search))
            {
                replaced++;
                yield return new CodeInstruction(OpCodes.Ldarg_1); // the guest, because this search doesn't pass it along
                i.opcode = OpCodes.Call;
                i.operand = AccessTools.Method(typeof(PartyMealPatch), nameof(Search));
            }
            yield return i;
        }
        if (replaced == 0) throw new InvalidOperationException("Networked Stockpiles: the game no longer searches for party meals here.");
    }

    public static Thing? Search(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, IEnumerable<Thing> customGlobalSearchSet, int searchRegionsMin,
        int searchRegionsMax, bool forceAllowGlobalSearch, RegionType traversableRegionTypes, bool ignoreEntirelyForbiddenRegions,
        bool lookInHaulSources, Pawn guest) =>
        StoredItemSearch.Best(
            GenClosest.ClosestThingReachable(root, map, thingReq, peMode, traverseParams, maxDistance, validator, customGlobalSearchSet,
                searchRegionsMin, searchRegionsMax, forceAllowGlobalSearch, traversableRegionTypes, ignoreEntirelyForbiddenRegions, lookInHaulSources),
            guest, root, maxDistance, thingReq.Accepts, validator, null);
}

/// <summary>At a party, only use a terminal that is part of the party.</summary>
[HarmonyPatch]
public static class PartyMealPlacePatch
{
    public static MethodBase TargetMethod() => StoredLeisureItems.Check(typeof(JobGiver_EatInGatheringArea), "FindFood");

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
        StoredLeisureItems.UseTerminalPosition(instructions, original);
}

/// <summary>Reading for fun, and children learning from books.</summary>
[HarmonyPatch(typeof(BookUtility), nameof(BookUtility.TryGetRandomBookToRead))]
public static class BookSearchPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var search = AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsInGroup));
        foreach (var i in instructions)
        {
            yield return i;
            if (!i.Calls(search)) continue;
            yield return new CodeInstruction(OpCodes.Ldarg_0); // the reader
            yield return CodeInstruction.Call(typeof(StoredLeisureItems), nameof(StoredLeisureItems.WithStoredBooks));
        }
    }
}

/// <summary>Readers walk to the book's own position instead of using the usual step, so give them the terminal's.</summary>
[HarmonyPatch]
public static class FetchBookPatch
{
    public static MethodBase TargetMethod() =>
        AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(JobDriver_Reading), "PrepareToReadBook"));

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var held = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.PositionHeld));
        var driver = original.DeclaringType!.GetFields(AccessTools.all).Single(f => f.FieldType == typeof(JobDriver_Reading));
        var replaced = 0;
        foreach (var i in instructions)
        {
            if (!i.Calls(held)) { yield return i; continue; }
            replaced++;
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(i);
            yield return new CodeInstruction(OpCodes.Ldfld, driver);
            yield return CodeInstruction.Call(typeof(FetchBookPatch), nameof(WhereToFetch));
        }
        if (replaced == 0) throw new InvalidOperationException("Networked Stockpiles: the game no longer walks to a book's position here.");
    }

    public static IntVec3 WhereToFetch(Thing book, JobDriver_Reading driver) =>
        StorageNetwork.RackOf(book) is { } rack && StorageNetwork.TerminalFor(driver.pawn, rack) is { } terminal
            ? terminal.Position
            : book.PositionHeld;
}
