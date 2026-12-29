using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

// Items are physically in the racks, but pawns use them from a terminal. These patches
// only act on things stored in a rack. Pawns still walk to the rack itself to repair it.

/// <summary>Sends a pawn that is fetching a stored item to the nearest terminal.</summary>
[HarmonyPatch(typeof(Toils_Goto), nameof(Toils_Goto.GotoThing), typeof(TargetIndex), typeof(PathEndMode), typeof(bool))]
public static class GotoStoredThingPatch
{
    /// <summary>Taking something out keeps a terminal busy as long as storing it does.</summary>
    public const int CollectTicks = 60;

    public static void Postfix(Toil __result, TargetIndex ind)
    {
        var original = __result.initAction;
        var waited = 0;
        __result.initAction = () =>
        {
            var pawn = __result.actor;
            waited = 0;
            __result.defaultCompleteMode = ToilCompleteMode.PatherArrival;
            if (StorageNetwork.RackOf(pawn.CurJob.GetTarget(ind).Thing) is not { } rack)
            {
                original();
                return;
            }
            if (Building_BenchLink.BenchFor(pawn, pawn.CurJob.GetTarget(ind).Thing) is { } bench)
                pawn.pather.StartPath(bench, PathEndMode.InteractionCell);
            else if (StorageNetwork.TerminalFor(pawn, rack) is { } terminal)
            {
                __result.defaultCompleteMode = ToilCompleteMode.Never; // ended below
                pawn.pather.StartPath(terminal, PathEndMode.Touch);
            }
            else
                pawn.jobs.EndCurrentJob(JobCondition.Incompletable);
        };
        __result.AddPreTickAction(() =>
        {
            var pawn = __result.actor;
            // A game saved during the wait no longer has the mode set, but the item is still in its rack.
            if (pawn.pather.Moving || (__result.defaultCompleteMode != ToilCompleteMode.Never
                && StorageNetwork.RackOf(pawn.CurJob?.GetTarget(ind).Thing) == null)) return;
            if (++waited >= CollectTicks) pawn.jobs.curDriver.ReadyForNextToil();
        });
    }
}

/// <summary>A stored item can be reached if one of its network's terminals can.</summary>
[HarmonyPatch(typeof(Reachability), nameof(Reachability.CanReach),
    typeof(IntVec3), typeof(LocalTargetInfo), typeof(PathEndMode), typeof(TraverseParms))]
public static class ReachStoredThingPatch
{
    public static bool Prefix(Reachability __instance, IntVec3 start, LocalTargetInfo dest, TraverseParms traverseParams, ref bool __result)
    {
        if (StorageNetwork.RackOf(dest.Thing) is not { } rack) return true;
        __result = Building_BenchLink.BenchFor(traverseParams.pawn, dest.Thing) is { } bench
            && __instance.CanReach(start, bench, PathEndMode.InteractionCell, traverseParams);
        if (__result) return false;
        foreach (var terminal in StorageNetwork.Terminals(rack))
            if (__instance.CanReach(start, terminal, PathEndMode.Touch, traverseParams)) { __result = true; break; }
        return false;
    }
}

/// <summary>Clothes can't be worn while they are still in a container, so take them out first.</summary>
[HarmonyPatch(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.Wear))]
public static class WearStoredApparelPatch
{
    public static void Prefix(Apparel newApparel)
    {
        if (StorageNetwork.RackOf(newApparel) is { } rack) rack.Contents.Remove(newApparel);
    }
}

/// <summary>
/// Changes the ingredient search for racks in two ways. It skips racks with no reachable
/// terminal, because the game never checks that and pawns would keep starting jobs they
/// can't do. It also measures the bill's search radius from the terminals.
/// </summary>
[HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestIngredientsHelper")]
public static class IngredientSearchPatch
{
    public static void Prefix(ref Predicate<Thing> thingValidator, Pawn pawn, Thing billGiver)
    {
        Building_BenchLink.StartSearch(billGiver);
        var original = thingValidator;
        thingValidator = t => original(t) && BillReservePatch.MayUse(t)
            && (StorageNetwork.RackOf(t) is not { } rack || Building_BenchLink.BenchFor(pawn, t) != null || StorageNetwork.TerminalFor(pawn, rack) != null);
    }

    // Runs after an error too, so a failed search can't affect the next one.
    public static void Finalizer() => Building_BenchLink.EndSearch();

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var inRange = AccessTools.Method(typeof(IntVec3), nameof(IntVec3.InHorDistOf));
        var position = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Position));
        var isForbidden = AccessTools.Method(typeof(ForbidUtility), nameof(ForbidUtility.IsForbidden), new[] { typeof(Thing), typeof(Pawn) });

        // In the loop over containers: container.Position, the range check, then container.IsForbidden(pawn).
        var range = code.FindIndex(i => i.Calls(inRange));
        var source = range;
        while (source >= 0 && !(code[source].Calls(position) && code[source + 1].IsStloc())) source--;
        var forbidden = range < 0 ? -1 : code.FindIndex(range, i => i.Calls(isForbidden));
        if (source < 0 || forbidden < 0)
            throw new InvalidOperationException("Networked Stockpiles: the game's ingredient search has changed.");

        code[forbidden] = CodeInstruction.Call(typeof(IngredientSearchPatch), nameof(IsSourceForbidden));
        code[source] = CodeInstruction.Call(typeof(IngredientSearchPatch), nameof(SourcePosition));
        code.Insert(source, new CodeInstruction(OpCodes.Ldarg_S, (byte)4)); // billGiver
        return code;
    }

    public static IntVec3 SourcePosition(Thing source, Thing billGiver) =>
        source is Building_StorageRack rack
            ? Building_BenchLink.Between(billGiver, rack) != null ? billGiver.Position : StorageNetwork.Terminals(rack).Select(t => t.Position)
                .OrderBy(c => c.DistanceToSquared(billGiver.Position)).FirstOrFallback(source.Position)
            : source.Position;

    // The items inside are checked one by one, against the terminals.
    public static bool IsSourceForbidden(Thing source, Pawn pawn) =>
        source is not Building_StorageRack && source.IsForbidden(pawn);
}

/// <summary>A pawn's allowed area applies to the terminal it would use, not to where the rack stands.</summary>
[HarmonyPatch(typeof(ForbidUtility), nameof(ForbidUtility.IsForbidden), typeof(Thing), typeof(Pawn))]
public static class AllowedAreaPatch
{
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var held = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.PositionHeld));
        var replaced = 0;
        foreach (var i in instructions)
        {
            if (!i.Calls(held)) { yield return i; continue; }
            replaced++;
            yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(i);
            yield return CodeInstruction.Call(typeof(AllowedAreaPatch), nameof(AccessPosition));
        }
        if (replaced == 0) throw new InvalidOperationException("Networked Stockpiles: the game's allowed area check has changed.");
    }

    public static IntVec3 AccessPosition(Thing thing, Pawn pawn)
    {
        if (StorageNetwork.RackOf(thing) is not { } rack) return thing.PositionHeld;
        if (Building_BenchLink.BenchFor(pawn, thing) is { } bench) return bench.Position;
        var terminals = StorageNetwork.Terminals(rack).ToList();
        var usable = terminals.Find(t => !t.IsForbidden(pawn)) ?? terminals.FirstOrDefault();
        return usable?.Position ?? thing.PositionHeld;
    }
}

/// <summary>
/// While a job runs, the game checks only the target's cell. For an item in a rack, that is the
/// rack's cell, so check the terminal instead. Applies only to jobs using that rack's contents.
/// </summary>
[HarmonyPatch(typeof(ForbidUtility), nameof(ForbidUtility.IsForbidden), typeof(IntVec3), typeof(Pawn))]
public static class AllowedAreaCellPatch
{
    public static void Postfix(IntVec3 c, Pawn pawn, ref bool __result)
    {
        if (!__result || pawn.CurJob is not { } job || pawn.MapHeld is not { } map || !c.InBounds(map)
            || c.GetEdifice(map) is not Building_StorageRack rack)
            return;
        if (StorageNetwork.RackOf(job.targetA.Thing) == rack || StorageNetwork.RackOf(job.targetB.Thing) == rack
            || StorageNetwork.RackOf(job.targetC.Thing) == rack)
            __result = Building_BenchLink.BenchFor(pawn, job.targetB.Thing) is not { } bench || bench.IsForbidden(pawn)
                ? !StorageNetwork.Terminals(rack).Any(t => !t.IsForbidden(pawn))
                : false;
    }
}

/// <summary>Visiting traders need to reach a terminal, not the rack.</summary>
[HarmonyPatch(typeof(Pawn_TraderTracker), "ReachableForTrade")]
public static class TradeReachPatch
{
    public static bool Prefix(Pawn ___pawn, Thing thing, ref bool __result)
    {
        if (thing is not Building_StorageRack rack) return true;
        __result = StorageNetwork.TerminalFor(___pawn, rack) != null;
        return false;
    }
}
