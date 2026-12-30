using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"machines": automated machines that run bills straight from the racks. "modules": quality modules, and what can go wrong.</summary>
public partial class SpikeTestComponent
{
    private static float WattsOf(Building b) => -((CompPowerTrader)b.PowerComp).PowerOutput;

    private List<Step> MachineSteps()
    {
        var c = Map.Center;
        Building_Machine refinery = null!, kitchen = null!, fabricator = null!, tailor = null!, lab = null!;
        Building_Machine[] all = [];
        ThingDef chunk = D("ChunkGranite"), blocks = D("BlocksGranite"), shirt = D("Apparel_BasicShirt"), module = D("NS_QualityModule"),
            component = ThingDefOf.ComponentIndustrial, lavish = D("MealLavish"), flake = D("Flake"), leaves = D("PsychoidLeaves"), meat = D("Meat_Muffalo");
        var peak = 0f;
        var raid = DefDatabase<IncidentDef>.GetNamed("NS_MachineRaid");
        IncidentParms Parms() { var p = StorytellerUtility.DefaultParmsNow(raid.category, Map); p.points = 500f; return p; }
        var mechs = 0;
        Settings.Reset();

        void Rest(bool rest) { foreach (var p in crew) { p.jobs.EndCurrentJob(JobCondition.InterruptForced, false); p.drafter.Drafted = rest; } }
        Building_Machine Make(string def, int x) => (Building_Machine)Build(def, c + new IntVec3(x, 0, 7));
        // Every step starts with empty racks and no other bills.
        void Fresh() { foreach (var m in all) foreach (var b in m.BillStack.Bills.ToList()) m.BillStack.Delete(b); Clear(); foreach (var m in all) m.GetDirectlyHeldThings().ClearAndDestroyContents(); }
        Bill_Production Order(Building_Machine m, string recipe, int count)
        {
            var bill = (Bill_Production)DefDatabase<RecipeDef>.GetNamed(recipe).MakeNewBill();
            bill.repeatMode = BillRepeatModeDefOf.RepeatCount;
            bill.repeatCount = count;
            m.BillStack.AddBill(bill);
            return bill;
        }
        string Says(Building_Machine m) => m.GetInspectString().Replace("\n", " | ");
        int Held(Building_Machine m, ThingDef d) => m.GetDirectlyHeldThings().Where(t => t.def == d).Sum(t => t.stackCount);
        IEnumerable<QualityCategory> Qualities(ThingDef d) => Stored.Where(t => t.def == d).Select(t => t.TryGetComp<CompQuality>().Quality);
        string List(IEnumerable<QualityCategory> q) => string.Join(", ", q.GroupBy(x => x).OrderBy(g => g.Key).Select(g => $"{g.Count()} {g.Key}"));

        List<Step> steps =
        [
            new("machines get power and join the network", 1500, () =>
            {
                foreach (var p in DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(p => !p.IsFinished && p.techprintCount == 0)) Find.ResearchManager.FinishProject(p, false, null, false);
                foreach (var cell in new CellRect(c.x + 6, c.z + 3, 18, 7)) foreach (var t in cell.GetThingList(Map).Where(t => t is not Pawn and not NetworkBuilding).ToList()) if (!t.Destroyed && t.def.destroyable) t.Destroy();
                Cable(Enumerable.Range(6, 16).Select(x => (x, 6)).ToArray());
                for (var x = 8; x < 18; x++) Build("VanometricPowerCell", c + new IntVec3(x, 0, 4));
                all = [refinery = Make("NS_AutoRefinery", 8), kitchen = Make("NS_AutoKitchen", 11), fabricator = Make("NS_AutoFabricator", 14), tailor = Make("NS_AutoTailor", 17), lab = Make("NS_AutoDrugLab", 20)];
                // Or they would put on the shirts made here.
                foreach (var p in crew) p.outfits.CurrentApparelPolicy.filter.SetDisallowAll();
                Clear();
                Rest(true);
            }, () => all.All(m => m.IsPowered() && StorageNetwork.ActiveController(m) != null), () => string.Join("; ", all.Select(m => $"{m.def.label}: {m.def.AllRecipes.Count} recipes, {WattsOf(m):F0} W"))),
            new("recipes come from the workbenches", 1, () => { }, () => kitchen.def.AllRecipes.Any(r => r.defName == "CookMealFine") && refinery.def.AllRecipes.Any(r => r.defName == "SmeltWeapon")
                && refinery.def.AllRecipes.Any(r => r.defName == "Make_StoneBlocksAny") && fabricator.def.AllRecipes.Contains(DefDatabase<RecipeDef>.GetNamed("Make_NS_CellBasic"))
                && all.SelectMany(m => m.def.AllRecipes).All(r => r.specialProducts?.Contains(SpecialProductType.Butchery) != true)
                && all.All(m => BillUtility.GetWorkgiver(m) != null), () => "cooking, smelting, stonecutting and storage cells are there, butchering isn't"),
            new("the kitchen keeps 3 meals in stock", 6000, () => { StoreIn(0, Rice, 60); AddBill(kitchen, "CookMealSimple", 3); peak = 0f; },
                () => { peak = Math.Max(peak, WattsOf(kitchen)); return InRack(Meal) == 3; }, () => $"{InRack(Meal)}/3 meals in racks, {InRack(Rice)}/30 rice left, used up to {peak:F0} W"),
            new("and no more than that", 2500, () => { }, () => InRack(Meal) == 3 && InRack(Rice) == 30 && OnMap(Meal) == 0 && peak == 700f && WattsOf(kitchen) == 70f, () => $"{InRack(Meal)} meals, {InRack(Rice)} rice, now {WattsOf(kitchen):F0} W. {Says(kitchen)}", true),
            new("the reserve is left alone", 2500, () => { controller!.Records.Reserves[Rice] = 25; ((Bill_Production)kitchen.BillStack[0]).targetCount = 10; }, () => InRack(Meal) == 3 && InRack(Rice) == 30, () => $"{InRack(Meal)} meals, {InRack(Rice)} rice with a reserve of 25. {Says(kitchen)}", true),
            new("without a reserve it goes on", 6000, () => controller!.Records.Reserves.Clear(), () => InRack(Meal) == 6 && InRack(Rice) == 0, () => $"{InRack(Meal)}/6 meals, {InRack(Rice)} rice. {Says(kitchen)}"),
            new("cutting stone", 6000, () =>
            {
                Fresh();
                for (var i = 0; i < 2; i++) racks[0].Contents.TryAdd(ThingMaker.MakeThing(chunk));
                Order(refinery, "Make_StoneBlocksAny", 2);
            }, () => InRack(blocks) == 40, () => $"{InRack(blocks)}/40 blocks, {InRack(chunk)} chunks left. {Says(refinery)}"),
            new("smelting", 6000, () => { Fresh(); racks[0].Contents.TryAdd(ThingMaker.MakeThing(D("MeleeWeapon_LongSword"), Steel)); Order(refinery, "SmeltWeapon", 1); },
                () => InRack(Steel) > 0 && InRack(D("MeleeWeapon_LongSword")) == 0, () => $"{InRack(Steel)} steel from a longsword. {Says(refinery)}"),
            new("tailoring, without a module", 20000, () => { Fresh(); StoreIn(0, ThingDefOf.Cloth, 450); Order(tailor, "Make_Apparel_BasicShirt", 5); },
                () => InRack(shirt) == 5 && Qualities(shirt).All(q => q <= QualityCategory.Normal), () => $"{InRack(shirt)}/5 shirts: {List(Qualities(shirt))}, material {Stored.FirstOrDefault(t => t.def == shirt)?.Stuff?.label}. {OnMap(shirt)} on the floor. {Says(tailor)}"),
            new("drugs", 9000, () => { Fresh(); StoreIn(0, leaves, 40); Order(lab, "Make_Flake", 2); }, () => InRack(flake) >= 2 && Held(lab, flake) == 0, () => $"{InRack(flake)} flake, {InRack(leaves)} leaves left. {Says(lab)}"),
            new("difficult work needs a module", 2000, () => { Fresh(); StoreIn(0, Steel, 150); Order(fabricator, "Make_ComponentIndustrial", 1); StoreIn(0, component, 10); },
                () => !fabricator.IsMaking && InRack(Steel) == 150 && Says(fabricator).Contains("quality module"), () => Says(fabricator), true),
            new("a colonist installs the module", 6000, () =>
            {
                Rest(false);
                racks[1].Contents.TryAdd(ThingMaker.MakeThing(module));
                fabricator.GetGizmos().OfType<Command_Toggle>().Single(g => g.icon == module.uiIcon).toggleAction();
            }, () => fabricator.HasModule && InRack(module) + OnMap(module) == 0, () => $"installed {fabricator.HasModule}, {InRack(module)} modules left"),
            new("then it can do it", 15000, () => Rest(true), () =>
            {
                // A colonist who repairs a random breakdown would use up a component.
                foreach (var b in Map.listerBuildings.allBuildingsColonist) if (b.IsBrokenDown()) b.GetComp<CompBreakdownable>().Notify_Repaired();
                return InRack(component) == 11;
            }, () => $"{InRack(component)}/11 components. {Says(fabricator)}"),
            new("better quality with a module, but not the best", 25000, () => { Fresh(); tailor.InstallModule(); StoreIn(0, ThingDefOf.Cloth, 675); Order(tailor, "Make_Apparel_BasicShirt", 6); },
                () => InRack(shirt) == 6 && Qualities(shirt).All(q => q <= QualityCategory.Good) && Qualities(shirt).Any(q => q == QualityCategory.Good), () => $"{InRack(shirt)}/6 shirts: {List(Qualities(shirt))}"),
            new("taking the module out", 1, () => { var g = tailor.GetGizmos().OfType<Command_Toggle>().Single(x => x.icon == module.uiIcon); g.toggleAction(); g.toggleAction(); },
                () => !tailor.HasModule && OnMap(module) + InRack(module) + crew.Sum(p => p.inventory.innerContainer.TotalStackCountOfDef(module) + p.carryTracker.innerContainer.TotalStackCountOfDef(module)) == 1, () => $"module in machine {tailor.HasModule}, on the floor {OnMap(module)}"),
            new("a cancelled bill gives everything back", 1500, () => { Fresh(); StoreIn(0, ThingDefOf.Cloth, 75); Order(tailor, "Make_Apparel_BasicShirt", 1); },
                () => { if (tailor.IsMaking) tailor.BillStack.Delete(tailor.BillStack[0]); return tailor.BillStack.Count == 0 && InRack(ThingDefOf.Cloth) == 75; }, () => $"{InRack(ThingDefOf.Cloth)}/75 cloth in racks, {Held(tailor, ThingDefOf.Cloth)} in the machine"),
            new("products wait while the racks are full", 6000, () =>
            {
                Fresh(); StoreIn(0, Rice, 10); Order(kitchen, "CookMealSimple", 1);
                foreach (var r in racks) while (r.Contents.Count < r.Capacity) r.Contents.TryAdd(ThingMaker.MakeThing(D("MeleeWeapon_Club"), ThingDefOf.WoodLog), false);
            }, () =>
            {
                // The rice made room, so take that again.
                if (kitchen.IsMaking) foreach (var r in racks) while (r.Contents.Count < r.Capacity) r.Contents.TryAdd(ThingMaker.MakeThing(D("MeleeWeapon_Club"), ThingDefOf.WoodLog), false);
                return Held(kitchen, Meal) == 1 && Says(kitchen).Contains("room");
            }, () => $"{Held(kitchen, Meal)} meals in the machine. {Says(kitchen)}"),
            new("and go in when there is room", 1000, () => racks[0].Contents.First().Destroy(), () => InRack(Meal) == 1 && Held(kitchen, Meal) == 0, () => $"{InRack(Meal)} meals in racks"),
            new("a broken machine stops", 1000, () => { Fresh(); StoreIn(0, Rice, 40); StoreIn(0, component, 2); Order(kitchen, "CookMealSimple", 4); kitchen.GetComp<CompBreakdownable>().DoBreakdown(); },
                () => InRack(Meal) == 0 && !kitchen.IsPowered(), () => $"{InRack(Meal)} meals. {Says(kitchen)}", true),
            new("a colonist repairs it", 9000, () => { Rest(false); foreach (var p in crew) { p.workSettings.SetPriority(WorkTypeDefOf.Construction, 1); p.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed("Cooking"), 0); p.skills.GetSkill(SkillDefOf.Construction).Level = 15; } },
                () => ((Bill_Production)kitchen.BillStack[0]).repeatCount == 0, () => $"{4 - ((Bill_Production)kitchen.BillStack[0]).repeatCount}/4 meals made, {InRack(component)} components left. {Says(kitchen)}"),
            new("the controller goes off", 1500, () => { Rest(true); Fresh(); StoreIn(0, Rice, 40); Order(kitchen, "CookMealSimple", 4); controller!.GetComp<CompFlickable>().DoFlick(); },
                () => InRack(Meal) == 0 && InRack(Rice) == 40, () => $"{InRack(Meal)} meals, {InRack(Rice)} rice. {Says(kitchen)}", true),
            new("a machine taken down drops what is inside", 3000, () => controller!.GetComp<CompFlickable>().DoFlick(), () =>
            {
                if (kitchen.Spawned && kitchen.IsMaking) kitchen.Destroy(DestroyMode.Deconstruct);
                return !kitchen.Spawned && OnMap(Rice) + InRack(Rice) + 10 * InRack(Meal) == 40 && OnMap(Rice) == 10;
            }, () => $"{OnMap(Rice)} rice on the floor, {InRack(Rice)} in racks, {InRack(Meal)} meals"),
            new("no mechanoids in the first weeks", 1, () => { foreach (var m in all.Where(m => m.Spawned)) AccessTools.Field(typeof(Building_Machine), "lastWorked").SetValue(m, Find.TickManager.TicksGame); },
                () => !raid.Worker.CanFireNow(Parms()), () => $"can happen {raid.Worker.CanFireNow(Parms())} on day {GenDate.DaysPassed}, the game's limit is {Faction.OfMechanoids.def.earliestRaidDays}"),
            new("later they take an interest", 1, () => { Faction.OfMechanoids.def.earliestRaidDays = 0; Find.Storyteller.difficulty.allowBigThreats = true; Find.GameEnder.newWanderersCreatedTick = -999999; /* no big threats in the first days */ },
                () => raid.Worker.CanFireNow(Parms()) && raid.Worker.ChanceFactorNow(Map) == 0.8f, () => $"can happen {raid.Worker.CanFireNow(Parms())}, chance x{raid.Worker.ChanceFactorNow(Map)} with 4 machines"),
            new("not if turned off", 1, () => Settings.Mechanoids = false, () => !raid.Worker.CanFireNow(Parms()), () => $"can happen {raid.Worker.CanFireNow(Parms())}"),
            new("not with only two machines", 1, () =>
            {
                Settings.Reset();
                foreach (var m in all.Where(m => m.Spawned).Take(2)) AccessTools.Field(typeof(Building_Machine), "lastWorked").SetValue(m, -1);
            }, () => !raid.Worker.CanFireNow(Parms()), () => $"can happen {raid.Worker.CanFireNow(Parms())}"),
            new("they attack", 1, () =>
            {
                for (var i = 0; i < 10; i++)
                {
                    var parms = Parms();
                    var letters = Find.LetterStack.LettersListForReading.Count;
                    var worked = raid.Worker.TryExecute(parms) && parms.faction == Faction.OfMechanoids && Find.LetterStack.LettersListForReading.Count > letters;
                    if (worked) mechs++;
                    else Out($"INFO raid {i} failed: {parms.faction?.def.defName}, {parms.raidStrategy?.defName}, {parms.raidArrivalMode?.defName}, {parms.points} points, center {parms.spawnCenter}");
                }
            }, () => mechs >= 5, () => // the game's own mechanoid raids sometimes come to nothing too
                 $"{mechs}/10 raids by mechanoids, letter: {Find.LetterStack.LettersListForReading.LastOrDefault()?.Label}"),
        ];
        // Machines wear out at random. Only the step about that should have to deal with it.
        for (var i = 1; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step.Name is "a broken machine stops" or "a colonist repairs it") continue;
            steps[i] = step with { Done = () =>
            {
                foreach (var worn in all.Where(m => m.Spawned && m.IsBrokenDown()))
                {
                    Out($"INFO {worn.def.label} broke down by itself");
                    worn.GetComp<CompBreakdownable>().Notify_Repaired();
                }
                return step.Done();
            } };
        }
        // Both start by building the machines.
        var second = steps.FindIndex(s => s.Name == "difficult work needs a module");
        return Scenario == "machines" ? steps[..second] : [steps[0], .. steps[second..]];
    }
}
