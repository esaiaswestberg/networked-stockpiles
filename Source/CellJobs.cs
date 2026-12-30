using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

[DefOf]
public static class NetworkedStockpilesDefOf
{
    public static JobDef NS_InstallCell = null!;
    public static JobDef NS_RemoveCell = null!;
    public static JobDef NS_StealCell = null!;
    public static JobDef NS_FixFault = null!;
    public static JobDef NS_InstallModule = null!;
    public static ThingDef NS_QualityModule = null!;

    static NetworkedStockpilesDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(NetworkedStockpilesDefOf));
}

/// <summary>Haulers carry out the player's orders to install and remove cells, at the rack itself.</summary>
public class WorkGiver_StorageCells : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn) =>
        pawn.Map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>()
            .Where(r => r.ToInstall.Count + r.ToRemove.Count > 0);

    public override Job? JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (t is not Building_StorageRack rack || rack.IsForbidden(pawn)
            || !pawn.CanReserveAndReach(rack, PathEndMode.Touch, Danger.Some, ignoreOtherReservations: forced)) return null;
        if (rack.ToRemove.FirstOrDefault() is { } old)
            return JobMaker.MakeJob(NetworkedStockpilesDefOf.NS_RemoveCell, rack, old);
        rack.ToInstall.RemoveAll(c => c.Destroyed || c.MapHeld != rack.Map);
        if (!rack.HasFreeSlot) return null;
        var cell = rack.ToInstall.Find(c => (c.Spawned || StorageNetwork.RackOf(c) != null) && !c.IsForbidden(pawn)
            && pawn.CanReserveAndReach(c, PathEndMode.ClosestTouch, Danger.Some, ignoreOtherReservations: forced));
        if (cell == null) return null;
        var job = JobMaker.MakeJob(NetworkedStockpilesDefOf.NS_InstallCell, cell, rack);
        job.count = 1;
        return job;
    }
}

public class JobDriver_InstallCell : JobDriver
{
    private const int Ticks = 180;

    private StorageCell? Cell => job.targetA.Thing as StorageCell;
    private Building_StorageRack Rack => (Building_StorageRack)job.targetB.Thing;

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed) && pawn.Reserve(job.targetB, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.B);
        this.FailOn(() => Cell == null || !Rack.ToInstall.Contains(Cell));
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch).FailOnForbidden(TargetIndex.A);
        yield return Toils_Haul.StartCarryThing(TargetIndex.A, canTakeFromInventory: true);
        yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
        yield return Toils_General.Wait(Ticks, TargetIndex.B).WithProgressBarToilDelay(TargetIndex.B)
            .FailOnCannotTouch(TargetIndex.B, PathEndMode.Touch);
        var install = ToilMaker.MakeToil("InstallCell");
        install.initAction = () =>
        {
            if (pawn.carryTracker.CarriedThing is not StorageCell cell || !Rack.Install(cell)) EndJobWith(JobCondition.Incompletable);
        };
        install.defaultCompleteMode = ToilCompleteMode.Instant;
        yield return install;
    }
}

public class JobDriver_RemoveCell : JobDriver
{
    private const int Ticks = 180;

    private Building_StorageRack Rack => (Building_StorageRack)job.targetA.Thing;
    private StorageCell? Cell => job.targetB.Thing as StorageCell;

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => Cell == null || !Rack.ToRemove.Contains(Cell));
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(Ticks, TargetIndex.A).WithProgressBarToilDelay(TargetIndex.A)
            .FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        var remove = ToilMaker.MakeToil("RemoveCell");
        remove.initAction = () =>
        {
            var cell = Cell!;
            if (Rack.Uninstall(cell, pawn)) GenPlace.TryPlaceThing(cell, pawn.Position, Map, ThingPlaceMode.Near);
        };
        remove.defaultCompleteMode = ToilCompleteMode.Instant;
        yield return remove;
    }
}

/// <summary>The price of a cell doesn't include its contents, so selling a full one would give them away.</summary>
[HarmonyPatch(typeof(TradeUtility), nameof(TradeUtility.PlayerSellableNow))]
public static class SellFilledCellPatch
{
    public static void Postfix(Thing t, ref bool __result)
    {
        if (t is StorageCell { StacksUsed: > 0 }) __result = false;
    }
}
