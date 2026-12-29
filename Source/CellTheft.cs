using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>Raiders who turn to stealing also look at racks, and take the most valuable cell with everything in it.</summary>
public static class CellTheft
{
    public static StorageCell? BestCell(Building_StorageRack rack) => rack.Cells.Count == 0 ? null : rack.Cells.MaxBy(Value);

    public static float Value(StorageCell cell) => cell.MarketValue + cell.Claimed.Sum(t => t.MarketValue * t.stackCount);
}

/// <summary>The game compares what thieves could take with this. It stands for the best cell when asked about a rack.</summary>
[HarmonyPatch(typeof(StealAIUtility), nameof(StealAIUtility.GetValue))]
public static class RackLootValuePatch
{
    public static bool Prefix(Thing thing, ref float __result)
    {
        if (thing is not Building_StorageRack rack) return true;
        __result = CellTheft.BestCell(rack) is { } cell ? CellTheft.Value(cell) : 0f;
        return false;
    }
}

[HarmonyPatch(typeof(StealAIUtility), nameof(StealAIUtility.TryFindBestItemToSteal))]
public static class FindRackToRobPatch
{
    private const float WorthTaking = 320f; // the same as for other items

    public static void Postfix(IntVec3 root, Map map, float maxDist, ref Thing? item, Pawn? thief, List<Thing>? disallowed, ref bool __result)
    {
        if (!NetworkedStockpilesMod.Settings.Theft || map == null || thief is not { Spawned: true }
            || !thief.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return;
        var best = item == null ? WorthTaking : StealAIUtility.GetValue(item);
        foreach (var rack in map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>())
        {
            if (!rack.Position.InHorDistOf(root, maxDist) || disallowed?.Contains(rack) == true || !rack.HostileTo(thief)) continue;
            var value = StealAIUtility.GetValue(rack);
            if (value <= best || !thief.CanReserveAndReach(rack, PathEndMode.Touch, Danger.Some)
                || !map.reachability.CanReachMapEdge(thief.Position, TraverseParms.For(thief, Danger.Some))) continue;
            (item, best, __result) = (rack, value, true);
        }
    }
}

[HarmonyPatch(typeof(JobGiver_Steal), "TryGiveJob")]
public static class RobRackPatch
{
    public static void Postfix(ref Job? __result)
    {
        if (__result?.targetA.Thing is not Building_StorageRack rack) return;
        var job = JobMaker.MakeJob(NetworkedStockpilesDefOf.NS_StealCell, rack, __result.targetB);
        job.canBashDoors = __result.canBashDoors;
        job.canBashFences = __result.canBashFences;
        __result = job;
    }
}

public class JobDriver_StealCell : JobDriver
{
    private const int Ticks = 240;

    private Building_StorageRack? Rack => job.targetA.Thing as Building_StorageRack;

    public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch).FailOnDespawnedOrNull(TargetIndex.A);
        yield return Toils_General.Wait(Ticks, TargetIndex.A).WithProgressBarToilDelay(TargetIndex.A)
            .FailOnDespawnedOrNull(TargetIndex.A).FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() =>
        {
            if (Rack is not { } rack || CellTheft.BestCell(rack) is not { } cell || !rack.Uninstall(cell, pawn)
                || !pawn.carryTracker.TryStartCarry(cell))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }
            Messages.Message("NS_CellStolen".Translate(pawn.LabelShort, cell.LabelNoParenthesis, cell.StacksUsed), pawn, MessageTypeDefOf.ThreatSmall);
        });
        var flee = Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.OnCell);
        flee.AddPreTickAction(() => { if (Map.exitMapGrid.IsExitCell(pawn.Position)) Leave(); });
        flee.FailOn(() => pawn.carryTracker.CarriedThing == null);
        yield return flee;
        yield return Toils_General.Do(() => { if (pawn.Position.OnEdge(Map) || Map.exitMapGrid.IsExitCell(pawn.Position)) Leave(); });
    }

    private void Leave() => pawn.ExitMap(true, CellRect.WholeMap(Map).GetClosestEdge(pawn.Position));
}
