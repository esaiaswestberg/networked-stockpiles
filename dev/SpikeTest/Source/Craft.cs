using System.Collections.Generic;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>Part of "supply": half-made items that wait in a rack until their crafter continues.</summary>
public partial class SpikeTestComponent
{
    private static Bill_ProductionWithUft AddShirtBill(Building bench)
    {
        var bill = (Bill_ProductionWithUft)DefDatabase<RecipeDef>.GetNamed("Make_Apparel_BasicShirt").MakeNewBill();
        bill.repeatMode = BillRepeatModeDefOf.RepeatCount;
        bill.repeatCount = 1;
        ((IBillGiver)bench).BillStack.AddBill(bill);
        return bill;
    }

    private List<Step> CraftSteps()
    {
        var c = Map.Center;
        Pawn tailor = crew[0], hauler = crew[1];
        var tailoring = DefDatabase<WorkTypeDef>.GetNamed("Tailoring");
        Building? bench = null;
        Bill_ProductionWithUft? bill = null;
        UnfinishedThing? half = null;
        ThingDef shirt = D("Apparel_BasicShirt");
        var workLeft = 0f;
        int cloth = 0, others = 0;
        int Shirts() => InRack(shirt) + OnMap(shirt) + crew.Sum(p => p.apparel.WornApparel.Count(x => x.def == shirt) + (p.carryTracker.CarriedThing?.def == shirt ? 1 : 0));
        void Only(Pawn worker) { foreach (var p in crew) p.drafter.Drafted = p != worker; }
        IEnumerable<UnfinishedThing> Unfinished() => Map.listerThings.AllThings.Concat(Stored).OfType<UnfinishedThing>();

        void StartShirt()
        {
            Clear();
            foreach (var p in crew) p.apparel.DestroyAll();
            StoreIn(0, ThingDefOf.Cloth, 150); // enough to wrongly start a second shirt
            hauler.workSettings.SetPriority(tailoring, 0);
            hauler.workSettings.SetPriority(WorkTypeDefOf.Hauling, 1);
            tailor.workSettings.SetPriority(tailoring, 1);
            bench ??= Build("HandTailoringBench", c + new IntVec3(-7, 0, 1));
            foreach (var b in ((IBillGiver)bench).BillStack.Bills.ToList()) ((IBillGiver)bench).BillStack.Delete(b);
            bill = AddShirtBill(bench);
            half = null;
            Only(tailor);
        }

        // True once the tailor has done part of the work and was then sent away.
        bool Interrupted()
        {
            if (half != null) return true;
            var item = Unfinished().FirstOrDefault(u => u.Initialized && u.workLeft < 0.8f * u.Recipe.WorkAmountTotal(u));
            if (item == null) return false;
            half = item;
            workLeft = item.workLeft;
            Only(hauler);
            return true;
        }

        Step Finish(string name, System.Action start) => new(name, 8000, () =>
            {
                start();
                cloth = InRack(ThingDefOf.Cloth);
                others = 0;
                Only(tailor);
            },
            () =>
            {
                others = System.Math.Max(others, Unfinished().Count(u => u != half));
                return half!.Destroyed && Shirts() == 1 && others == 0 && InRack(ThingDefOf.Cloth) == cloth;
            },
            () => $"half-made shirt used up: {half!.Destroyed}, finished shirts {Shirts()}, new ones started {others}, stored cloth {cloth} -> {InRack(ThingDefOf.Cloth)}");

        return
        [
            new("half-made shirt goes into a rack", 9000, StartShirt, () =>
            {
                if (half == null)
                {
                    if (!Interrupted()) return false;
                    // Beside its bench the game would leave it lying there.
                    half!.DeSpawn();
                    GenPlace.TryPlaceThing(half, c + new IntVec3(3, 0, -7), Map, ThingPlaceMode.Near);
                    half.SetForbidden(false, false);
                }
                return StorageNetwork.RackOf(half) != null;
            }, () => $"made: {half != null}, work left {workLeft:F0}, in a rack: {StorageNetwork.RackOf(half) != null}, still belongs to its bill: {half?.BoundBill != null}"),
            Finish("tailor continues the bill's stored shirt", () => { }),
            new("another half-made shirt is stored", 9000, StartShirt, () =>
            {
                if (!Interrupted()) return false;
                if (half!.Spawned) { half.DeSpawn(); racks[1].Contents.TryAdd(half); }
                return StorageNetwork.RackOf(half) != null;
            }, () => $"made: {half != null}, work left {workLeft:F0}"),
            Finish("tailor finds it again after the bill was replaced", () =>
            {
                bill!.billStack.Delete(bill);
                bill = AddShirtBill(bench!);
            }),
        ];
    }
}
