using System;
using System.Collections.Generic;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"extras": trade ships, dyeing and painting, biosculpter ingredients, and searches used by other DLC.</summary>
public partial class SpikeTestComponent
{
    /// <summary>Ticks from standing at the terminal until the item is in hand.</summary>
    private int CollectTime(bool interrupted)
    {
        Clear(); StoreIn(0, Steel, 75);
        var p = crew[1];
        p.drafter.Drafted = false;
        p.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
        p.Position = terminals[0].Position + IntVec3.South;
        p.Notify_Teleported();
        var job = JobMaker.MakeJob(JobDefOf.HaulToCell, Stored.First(), p.Position + new IntVec3(0, 0, -4));
        job.count = 10;
        p.jobs.StartJob(job, JobCondition.InterruptForced);
        for (var ticks = 1; ticks < 400; ticks++)
        {
            Find.TickManager.DoSingleTick();
            if (p.carryTracker.CarriedThing != null) return ticks;
            // Loading makes the step anew, with its original setting.
            if (interrupted && ticks == 20)
                ((Toil)HarmonyLib.AccessTools.PropertyGetter(typeof(JobDriver), "CurToil").Invoke(p.jobs.curDriver, null)).defaultCompleteMode = ToilCompleteMode.PatherArrival;
        }
        return -1;
    }

    private List<Step> ExtraSteps()
    {
        var c = Map.Center;
        ThingDef silver = ThingDefOf.Silver, dye = ThingDefOf.Dye, ultra = D("MedicineUltratech");
        var a = crew[0];
        Building? beacon = null, pod = null, wall = null;
        TradeShip? ship = null;
        Apparel? shirt = null;
        var deal = "";
        var collect = 0;
        var floor = c + new IntVec3(-8, 0, -7);
        var blue = DefDatabase<ColorDef>.AllDefs.First(d => d.colorType == ColorType.Structure);
        bool Offers(ThingDef d) => TradeUtility.AllLaunchableThingsForTrade(Map, ship).Any(t => t.def == d);
        void Only(Pawn p) { foreach (var x in crew) if (x != p) x.drafter.Drafted = true; }

        return
        [
            new("trade ship: no beacon, no trade", 1500, () =>
            {
                Clear(); StoreIn(0, Steel, 300); StoreIn(1, silver, 900);
                ship = new TradeShip(DefDatabase<TraderKindDef>.GetNamed("Orbital_BulkGoods"));
                Map.passingShipManager.AddShip(ship);
                ship.GenerateThings();
            }, () => racks.All(r => r.HaulSourceEnabled) && !Offers(Steel), () => $"steel offered {Offers(Steel)}"),
            new("trade ship: beacon far from the racks", 1500, () => { Build("VanometricPowerCell", c + new IntVec3(-8, 0, -10)); beacon = Build("OrbitalTradeBeacon", c + new IntVec3(-10, 0, -10)); },
                () => Offers(Steel) && Offers(silver) && TradeUtility.ColonyHasEnoughSilver(Map, 900) && !TradeUtility.ColonyHasEnoughSilver(Map, 901), () => $"steel offered {Offers(Steel)}, beacon on {beacon!.IsPowered()}"),
            new("trade ship: sell steel, pay with stored silver", 1, () =>
            {
                TradeSession.SetupWith(ship, a, false);
                var trade = TradeSession.deal;
                var steel = trade.AllTradeables.FirstOrDefault(t => t.ThingDef == Steel && t.CountHeldBy(Transactor.Colony) > 0);
                var buy = trade.AllTradeables.Where(t => !t.IsCurrency && t.CountHeldBy(Transactor.Trader) > 0 && t.TraderWillTrade && t.ThingDef != Steel && t.AnyThing is not Pawn)
                    .OrderByDescending(t => t.CountHeldBy(Transactor.Trader) * t.GetPriceFor(TradeAction.PlayerBuys)).First();
                if (steel is { TraderWillTrade: true }) steel.AdjustTo(-100); else deal = "ship doesn't want steel, ";
                buy.AdjustTo(Math.Min(buy.CountHeldBy(Transactor.Trader), (int)(700f / buy.GetPriceFor(TradeAction.PlayerBuys))));
                trade.UpdateCurrencyCount();
                deal += $"bought {buy.CountToTransfer} {buy.ThingDef.defName}, silver change {trade.CurrencyTradeable.CountToTransfer}, accepted {trade.TryExecute(out var traded) && traded}";
                TradeSession.Close();
            }, () => InRack(Steel) == 200 && InRack(silver) is > 0 and < 900 && Counted(silver) == InRack(silver), () => $"{deal}; steel 300 -> {InRack(Steel)}, silver 900 -> {InRack(silver)}"),
            new("fees use stored silver, then the beacon's", 1, () =>
            {
                Clear(); StoreIn(0, silver, 100);
                var t = ThingMaker.MakeThing(silver); t.stackCount = 50;
                GenSpawn.Spawn(t, beacon!.Position + IntVec3.North, Map);
                TradeUtility.LaunchSilver(Map, 120);
            }, () => InRack(silver) + OnMap(silver) + Held(silver, true) + Held(silver, false) == 30, () => $"{InRack(silver)} stored, {OnMap(silver)} at the beacon and {Held(silver, true) + Held(silver, false)} carried left of 100 and 50 after paying 120"),
            new("locked racks can't trade", 1, () => { Clear(); StoreIn(0, Steel, 75); foreach (var t in terminals) t.GetComp<CompFlickable>().DoFlick(); }, () => !Offers(Steel), () => $"steel offered {Offers(Steel)}"),
            new("dye hair with stored dye", 6000, () =>
            {
                foreach (var t in terminals) t.GetComp<CompFlickable>().DoFlick();
                Only(a);
                StoreIn(0, dye, 10);
                Build("StylingStation", c + new IntVec3(-7, 0, -2));
                a.style.nextHairColor = Color.magenta;
            }, () =>
            {
                if (a.story.HairColor == Color.magenta) return true;
                if (a.CurJobDef?.defName != "DyeHair" && racks[0].HaulSourceEnabled)
                {
                    var job = (Job?)HarmonyLib.AccessTools.Method(typeof(JobGiver_DyeHair), "TryGiveJob").Invoke(new JobGiver_DyeHair(), [a]);
                    if (job != null) a.jobs.StartJob(job, JobCondition.InterruptForced);
                }
                return false;
            }, () => $"dyed {a.story.HairColor == Color.magenta}, dye left {InRack(dye)}/10"),
            new("dye clothes with stored dye", 6000, () =>
            {
                Clear(); StoreIn(1, dye, 10);
                shirt = (Apparel)ThingMaker.MakeThing(D("Apparel_BasicShirt"), ThingDefOf.Cloth);
                a.apparel.Wear(shirt, false);
                shirt.DesiredColor = Color.green;
            }, () =>
            {
                if (shirt!.DrawColor == Color.green) return true;
                if (a.CurJobDef != JobDefOf.RecolorApparel && racks[0].HaulSourceEnabled)
                {
                    if (JobGiver_OptimizeApparel.TryCreateRecolorJob(a, out var job)) a.jobs.StartJob(job, JobCondition.InterruptForced);
                }
                return false;
            }, () => $"dyed {shirt!.DrawColor == Color.green}, dye left {InRack(dye)}/10"),
            new("paint a wall with stored dye", 6000, () =>
            {
                Clear(); StoreIn(0, dye, 10);
                a.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed("Art"), 1);
                wall = Build("Wall", c + new IntVec3(-8, 0, -5));
                Map.designationManager.AddDesignation(new Designation(wall, DesignationDefOf.PaintBuilding, blue));
            }, () => wall!.PaintColorDef == blue, () => $"painted {wall!.PaintColorDef?.label ?? "no"}, dye left {InRack(dye)}/10"),
            new("paint a floor with stored dye", 6000, () =>
            {
                Clear(); StoreIn(1, dye, 10);
                Map.terrainGrid.SetTerrain(floor, TerrainDefOf.MetalTile);
                Map.designationManager.AddDesignation(new Designation(floor, DesignationDefOf.PaintFloor, blue));
            }, () => Map.terrainGrid.ColorAt(floor) == blue, () => $"painted {Map.terrainGrid.ColorAt(floor)?.label ?? "no"}, dye left {InRack(dye)}/10"),
            new("biosculpter cycle with stored medicine", 9000, () =>
            {
                Clear(); StoreIn(1, ultra, 5); StoreIn(0, Meal, 10);
                foreach (var p in DefDatabase<ResearchProjectDef>.AllDefs.Where(p => p.defName is "Biosculpting" or "Bioregeneration")) Find.ResearchManager.FinishProject(p, false, null, false);
                pod = Build("BiosculpterPod", c + new IntVec3(-6, 0, 6));
                pod.GetComp<CompBiosculpterPod>().autoLoadNutrition = true;
            }, () =>
            {
                var comp = pod!.GetComp<CompBiosculpterPod>();
                if (comp.Occupant != null) return InRack(ultra) == 3;
                if (comp.RequiredNutritionRemaining > 0f || a.CurJobDef?.defName == "EnterBiosculpterPod") return false;
                var cycle = comp.AvailableCycles.First(x => x.Props.key == "bioregeneration");
                var chosen = new List<ThingCount>();
                if (!WorkGiver_DoBill.TryFindBestFixedIngredients(cycle.Props.extraRequiredIngredients.Select(x => new ThingDefCountClass(x.thingDef, x.count).ToIngredientCount()).ToList(), a, pod, chosen)) return false;
                var job = JobMaker.MakeJob(JobDefOf.EnterBiosculpterPod, pod);
                comp.ConfigureJobForCycle(job, cycle, chosen);
                a.jobs.StartJob(job, JobCondition.InterruptForced);
                return false;
            }, () => $"in the pod: {pod!.GetComp<CompBiosculpterPod>().Occupant?.LabelShort ?? "nobody"}, nutrition needed {pod.GetComp<CompBiosculpterPod>().RequiredNutritionRemaining:F1}, medicine left {InRack(ultra)}/5"),
            new("collecting takes a moment", 1, () => collect = CollectTime(false), () => collect is >= 60 and <= 70, () => $"{collect} ticks at the terminal"),
            new("also when loaded halfway through", 1, () => collect = CollectTime(true), () => collect is >= 60 and <= 100, () => $"{collect} ticks at the terminal"),
            new("fixed amounts are found", 1, () => { Clear(); StoreIn(0, Steel, 75); StoreIn(1, Steel, 75); }, () => HaulAIUtility.FindFixedIngredientCount(crew[1], Steel, 100).Count == 2 && HaulAIUtility.FindFixedIngredientCount(crew[1], Steel, 40).Count == 1,
                () => $"{HaulAIUtility.FindFixedIngredientCount(crew[1], Steel, 100).Sum(t => t.stackCount)} steel for 100"),
        ];
    }
}
