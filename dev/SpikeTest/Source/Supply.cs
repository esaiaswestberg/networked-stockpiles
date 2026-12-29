using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace SpikeTest;

/// <summary>"supply": jobs that fetch something for a person or a machine, such as shells, reloads, gifts and clothes.</summary>
public partial class SpikeTestComponent
{
    private sealed class WaitForGift(Pawn asker, ThingDef def, int count, IntVec3 spot) : LordJob
    {
        public override StateGraph CreateGraph()
        {
            var graph = new StateGraph();
            graph.AddToil(new LordToil_WaitForItems(asker, def, count, spot));
            return graph;
        }
    }

    private List<Step> SupplySteps()
    {
        var c = Map.Center;
        Pawn a = crew[0], b = crew[1];
        Building_TurretGun? mortar = null;
        CompApparelReloadable? jetpack = null;
        CompBiosculpterPod? pod = null;
        Pawn? asker = null;
        Apparel? parka = null;
        Thing? forPortal = null;
        var portalCount = 0;
        ThingDef fuel = ThingDefOf.Chemfuel, shell = D("Shell_HighExplosive"), medicine = ThingDefOf.MedicineIndustrial, wood = ThingDefOf.WoodLog;
        int Charges() => jetpack!.RemainingCharges;
        void Only(Pawn worker)
        {
            Clear();
            foreach (var p in crew) p.drafter.Drafted = p != worker;
        }
        int Carried(Pawn p, ThingDef def) => p.inventory.innerContainer.Where(t => t.def == def).Sum(t => t.stackCount);
        void Man()
        {
            if (a.CurJobDef != JobDefOf.ManTurret) a.jobs.StartJob(JobMaker.MakeJob(JobDefOf.ManTurret, mortar), JobCondition.InterruptForced);
        }
        CompChangeableProjectile Gun() => mortar!.gun.TryGetComp<CompChangeableProjectile>();

        return
        [
            new("mortar crew fetches a stored shell", 4000, () =>
            {
                Only(a);
                StoreIn(0, shell, 5);
                mortar = (Building_TurretGun)Build("Turret_Mortar", c + new IntVec3(-7, 0, -4));
                Man();
            }, () => { if (Gun().Loaded) return true; Man(); return false; }, () => $"loaded: {Gun().LoadedShell?.defName ?? "nothing"}, shells left {InRack(shell)}/5"),
            new("mortar crew fetches a stored barrel", 4000, () =>
            {
                Only(a);
                a.workSettings.DisableAll(); // otherwise the separate rearming job brings the barrel
                StoreIn(1, D("ReinforcedBarrel"), 2);
                var barrel = mortar!.GetComp<CompRefuelable>();
                barrel.ConsumeFuel(barrel.Fuel);
                Man();
            }, () => { if (mortar!.GetComp<CompRefuelable>().HasFuel) return true; Man(); return false; },
                () => $"barrel wear left {mortar!.GetComp<CompRefuelable>().Fuel:F0}, barrels left {InRack(D("ReinforcedBarrel"))}/2"),
            new("reload a jump pack from two racks", 5000, () =>
            {
                Only(a);
                a.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed("Hauling"), 3);
                var pack = (Apparel)ThingMaker.MakeThing(D("Apparel_PackJump"));
                a.apparel.Wear(pack, false);
                jetpack = pack.GetComp<CompApparelReloadable>();
                AccessTools.Field(typeof(CompApparelVerbOwner_Charged), "remainingCharges").SetValue(jetpack, 0);
                StoreIn(0, fuel, jetpack.MaxAmmoNeeded(true) / 2);
                StoreIn(1, fuel, jetpack.MaxAmmoNeeded(true) - jetpack.MaxAmmoNeeded(true) / 2);
            }, () => Charges() == jetpack!.MaxCharges, () => $"{Charges()}/{jetpack!.MaxCharges} charges, chemfuel left {InRack(fuel)}"),
            new("reload with fuel from a rack and the floor", 5000, () =>
            {
                Only(a);
                foreach (var t in terminals) t.GetStoreSettings().filter.SetAllow(fuel, false); // keep it on the floor
                AccessTools.Field(typeof(CompApparelVerbOwner_Charged), "remainingCharges").SetValue(jetpack, jetpack!.MaxCharges - 2);
                var perCharge = jetpack.MaxAmmoNeeded(true) / 2;
                StoreIn(0, fuel, perCharge);
                Drop(fuel, perCharge, c + new IntVec3(-3, 0, -5));
            }, () => Charges() == jetpack!.MaxCharges, () => $"{Charges()}/{jetpack!.MaxCharges} charges, chemfuel left {InRack(fuel)} in racks and {OnMap(fuel)} on the floor"),
            new("fill a biosculpter pod with stored meals", 6000, () =>
            {
                Only(a);
                foreach (var t in terminals) t.GetStoreSettings().filter.SetAllow(fuel, true);
                StoreIn(0, Meal, 10);
                var building = Build("BiosculpterPod", c + new IntVec3(-6, 0, 6));
                pod = building.GetComp<CompBiosculpterPod>();
                pod.autoLoadNutrition = true;
            }, () => pod!.PowerOn && pod.RequiredNutritionRemaining <= 0f,
                () => $"power on: {pod!.PowerOn}, nutrition still needed {pod.RequiredNutritionRemaining:F1}, meals left {InRack(Meal)}/10"),
            new("give stored items to a visitor who asks", 5000, () =>
            {
                Only(a);
                StoreIn(0, Steel, 60);
                var faction = Find.FactionManager.AllFactionsVisible.First(f => f.def.defName == "OutlanderCivil");
                asker = PawnGenerator.GeneratePawn(PawnKindDef.Named("Villager"), faction);
                var spot = c + new IntVec3(-2, 0, -6);
                GenSpawn.Spawn(asker, spot, Map);
                LordMaker.MakeNewLord(faction, new WaitForGift(asker, Steel, 40, spot), Map, [asker]);
                var job = JobMaker.MakeJob(D2("GiveToPawn"), Stored.First(t => t.def == Steel), asker);
                job.count = 40;
                a.jobs.StartJob(job, JobCondition.InterruptForced);
            }, () => Carried(asker!, Steel) == 40, () => $"visitor has {Carried(asker!, Steel)}/40 steel, {InRack(Steel)} left in racks"),
            new("carry medicine from racks", 5000, () =>
            {
                asker?.Destroy();
                Only(a);
                StoreIn(1, medicine, 10);
                a.inventoryStock.SetCountForGroup(InventoryStockGroupDefOf.Medicine, 3);
                a.mindState.nextInventoryStockTick = 0;
            }, () => Carried(a, medicine) == 3, () => $"carries {Carried(a, medicine)}/3 medicine, {InRack(medicine)}/10 left in racks"),
            new("fetch wood for a sky lantern", 4000, () =>
            {
                a.inventoryStock.SetCountForGroup(InventoryStockGroupDefOf.Medicine, 0);
                Only(a);
                StoreIn(0, wood, 20);
            }, () =>
            {
                if (Carried(a, wood) == 4) return true;
                if (a.CurJobDef?.defName == "TakeCountToInventory") return false;
                var giver = new JobGiver_TakeCountToInventory();
                AccessTools.Field(typeof(JobGiver_TakeCountToInventory), "def").SetValue(giver, wood);
                AccessTools.Field(typeof(JobGiver_TakeCountToInventory), "count").SetValue(giver, 4);
                if (AccessTools.Method(typeof(JobGiver_TakeCountToInventory), "TryGiveJob").Invoke(giver, [a]) is Job job)
                    a.jobs.StartJob(job, JobCondition.InterruptForced);
                return false;
            }, () => $"carries {Carried(a, wood)}/4 wood, {InRack(wood)}/20 left in racks"),
            new("put on a stored parka", 5000, () =>
            {
                Only(a);
                a.apparel.DestroyAll();
                parka = (Apparel)ThingMaker.MakeThing(D("Apparel_Parka"), ThingDefOf.Cloth);
                racks[0].Contents.TryAdd(parka);
                a.mindState.nextApparelOptimizeTick = 0;
            }, () => a.apparel.Contains(parka!), () => $"wearing it: {a.apparel.Contains(parka!)}, still in a rack: {StorageNetwork.RackOf(parka) != null}"),
            // No installed expansion has a map portal, so this checks only that the search finds the item.
            new("find a stored item for a map portal", 1, () =>
            {
                Only(a);
                StoreIn(0, Steel, 40);
                var portal = new MapPortal { def = D("Stool") };
                portal.SetStuffDirect(Steel);
                portal.PostMake();
                GenSpawn.Spawn(portal, c + new IntVec3(-3, 0, -5), Map);
                var one = new TransferableOneWay();
                one.things.Add(Stored.First(t => t.def == Steel));
                portal.AddToTheToLoadList(one, 30);
                var found = EnterPortalUtility.FindThingToLoad(a, portal);
                (forPortal, portalCount) = (found.Thing, found.Count);
                portal.Destroy();
            }, () => StorageNetwork.RackOf(forPortal) != null && portalCount == 30, () => $"found {portalCount}/30 {forPortal?.def.defName ?? "nothing"}, search only"),
        ];
    }

    private static JobDef D2(string job) => DefDatabase<JobDef>.GetNamed(job);
}
