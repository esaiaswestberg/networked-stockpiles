using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"planner": orders that take several steps, made by automated machines.</summary>
public partial class SpikeTestComponent
{
    private List<Step> PlannerSteps()
    {
        var c = Map.Center;
        Building_Machine fabricator = null!, tailor = null!, kitchen = null!;
        Building_CraftingProcessor processor = null!;
        Building_Machine[] all = [];
        ThingDef cell = D("NS_CellBasic"), component = ThingDefOf.ComponentIndustrial, shirt = D("Apparel_BasicShirt"), cloth = ThingDefOf.Cloth, wool = D("WoolSheep"),
            plasteel = ThingDefOf.Plasteel, uranium = ThingDefOf.Uranium, fine = D("MealFine"), meat = D("Meat_Muffalo");
        CraftOrder? first = null, second = null;
        CraftPlan plan = null!;
        var time = 0f;
        Settings.Reset();

        CraftPlan Plan(ThingDef d, int n, ThingDef? stuff = null) => new CraftPlanner(processor).For(d, stuff, n);
        string Tell(CraftPlan p) => $"{string.Join(", ", p.Steps.Select(s => $"{s.Runs}x {s.Recipe.defName}{(s.Final ? "*" : "")}"))}; missing: {CraftOrder.List(p.Missing)}; loops: {string.Join(", ", p.Loops)}";
        void Fresh()
        {
            foreach (var o in processor.Orders.ToList()) processor.Cancel(o);
            Clear();
            foreach (var m in all) { m.GetDirectlyHeldThings().ClearAndDestroyContents(); m.GetComp<CompBreakdownable>().Notify_Repaired(); }
        }
        string Doing() => $"{processor.GetInspectString().Replace("\n", " | ")}; " + string.Join("; ", all.Select(m => $"{m.def.label}: {m.PlannedRecipe?.defName ?? (m.IsMaking ? "own work" : "idle")}"));
        ThingDef? Material(ThingDef d) => Stored.FirstOrDefault(t => t.def == d)?.Stuff;
        RecipeDef Fake(string name, ThingDef from, ThingDef to)
        {
            var ingredient = new IngredientCount(); ingredient.filter.SetAllow(from, true); ingredient.SetBaseCount(10);
            var recipe = new RecipeDef { defName = name, label = name, workAmount = 100, ingredients = [ingredient], products = [new ThingDefCountClass(to, 10)], fixedIngredientFilter = new ThingFilter(), defaultIngredientFilter = new ThingFilter() };
            recipe.fixedIngredientFilter.SetAllow(from, true);
            recipe.defaultIngredientFilter.SetAllow(from, true);
            return recipe;
        }

        List<Step> steps =
        [
            new("the processor joins the network", 1500, () =>
            {
                foreach (var p in DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(p => !p.IsFinished && p.techprintCount == 0)) Find.ResearchManager.FinishProject(p, false, null, false);
                foreach (var x in new CellRect(c.x + 6, c.z + 3, 18, 7)) foreach (var t in x.GetThingList(Map).Where(t => t is not Pawn and not NetworkBuilding).ToList()) if (!t.Destroyed && t.def.destroyable) t.Destroy();
                Cable(Enumerable.Range(6, 16).Select(x => (x, 6)).ToArray());
                for (var x = 8; x < 18; x++) Build("VanometricPowerCell", c + new IntVec3(x, 0, 4));
                all = [fabricator = (Building_Machine)Build("NS_AutoFabricator", c + new IntVec3(8, 0, 7)), tailor = (Building_Machine)Build("NS_AutoTailor", c + new IntVec3(11, 0, 7)), kitchen = (Building_Machine)Build("NS_AutoKitchen", c + new IntVec3(14, 0, 7))];
                processor = (Building_CraftingProcessor)Build("NS_CraftingProcessor", c + new IntVec3(17, 0, 7));
                Clear();
                foreach (var p in crew) { p.outfits.CurrentApparelPolicy.filter.SetDisallowAll(); p.foodRestriction.CurrentFoodPolicy.filter.SetDisallowAll(); }
            }, () => StorageNetwork.Processors(fabricator).Count == 1 && StorageNetwork.Machines(processor).Count == 3, () => Doing()),
            new("it needs a module for the parts", 1, () => { StoreIn(0, Steel, 300); plan = Plan(cell, 2); },
                () => plan.Steps.Single().Recipe.defName == "Make_NS_CellBasic" && plan.Missing.Count == 1 && plan.Missing[component] == 4, () => Tell(plan)),
            new("with one it makes the parts first", 1, () => { fabricator.InstallModule(); plan = Plan(cell, 2); },
                () => plan.Missing.Count == 0 && plan.Steps.Count == 2 && plan.Steps[0].Recipe.products[0].thingDef == component && plan.Steps[1] is { Final: true, Runs: 2 }, () => Tell(plan)),
            new("an order in two steps", 40000, () => first = processor.Order(cell, null, 2), () => InRack(cell) == 2 && processor.Orders.Count == 0 && InRack(component) == 0 && InRack(Steel) == 300 - 60 - 48,
                () => $"{InRack(cell)}/2 cells, {InRack(component)} components and {InRack(Steel)}/192 steel left. {Doing()}"),
            new("what is missing", 1, () => { Fresh(); StoreIn(0, Steel, 70); plan = Plan(cell, 2); }, () => plan.Missing.Count == 1 && plan.Missing[Steel] == 38, () => Tell(plan)),
            new("parts in stock are used", 1, () => { StoreIn(0, component, 3); plan = Plan(cell, 2); }, () => plan.Missing.Count == 1 && plan.Missing[Steel] == 2 && plan.Steps[0].Runs == 1, () => Tell(plan)),
            new("but not the reserve", 1, () => { controller!.Records.Reserves[component] = 3; plan = Plan(cell, 2); controller.Records.Reserves.Clear(); }, () => plan.Missing[Steel] == 38, () => Tell(plan)),
            new("two orders don't count on the same steel", 1, () =>
            {
                Fresh(); StoreIn(0, Steel, 100); StoreIn(0, component, 10);
                var planner = new CraftPlanner(processor);
                planner.For(cell, null, 2);
                plan = planner.For(cell, null, 2);
            }, () => plan.Missing.GetValueOrDefault(Steel) == 20, () => Tell(plan)),
            new("recipes that go in circles", 1, () =>
            {
                Fresh();
                fabricator.def.recipes.Add(Fake("TestA", uranium, plasteel)); fabricator.def.recipes.Add(Fake("TestB", plasteel, uranium));
                AccessTools.Field(typeof(ThingDef), "allRecipesCached").SetValue(fabricator.def, null);
                plan = Plan(plasteel, 10);
            }, () => plan.Loops.Count == 1 && plan.Missing.Values.Sum() == 10, () => Tell(plan)),
            new("no work is started for them", 1500, () => first = processor.Order(plasteel, null, 10), () => !fabricator.IsMaking && first!.Missing.Count == 1 && new Alert_OrderStuck().GetReport().active, () => $"{Doing()}. Alert: {new Alert_OrderStuck().GetReport().active}", true),
            new("until the first one is there", 3000, () => { StoreIn(0, uranium, 10); }, () => processor.Orders.Count == 0 && InRack(plasteel) == 10 && !new Alert_OrderStuck().GetReport().active, () => $"{InRack(plasteel)} plasteel. {Doing()}"),
            new("the chosen material", 9000, () => { Fresh(); fabricator.def.recipes.RemoveAll(r => r.defName.StartsWith("Test")); AccessTools.Field(typeof(ThingDef), "allRecipesCached").SetValue(fabricator.def, null); StoreIn(0, cloth, 300); StoreIn(0, wool, 60); processor.Order(shirt, wool, 1); },
                () => InRack(shirt) == 1 && Material(shirt) == wool && InRack(cloth) == 300, () => $"shirt of {Material(shirt)?.label}, {InRack(cloth)}/300 cloth left. {Doing()}"),
            new("a choice of materials", 1, () => { }, () => new CraftPlanner(processor).Materials(shirt).Contains(wool) && !new CraftPlanner(processor).Materials(component).Any(), () => $"{new CraftPlanner(processor).Materials(shirt).Count()} for a shirt"),
            new("orders come before a machine's own bills", 2000, () => { Fresh(); StoreIn(0, Rice, 100); StoreIn(0, meat, 50); AddBill(kitchen, "CookMealSimple", 9); processor.Order(fine, null, 1); },
                () => InRack(fine) == 1, () => $"{InRack(fine)} fine and {InRack(Meal)} simple meals. {Doing()}"),
            new("then it goes on with them", 3000, () => { }, () => InRack(Meal) >= 2 && InRack(fine) == 1, () => $"{InRack(Meal)} simple meals"),
            new("a cancelled order gives everything back", 2000, () => { kitchen.BillStack.Clear(); Fresh(); StoreIn(0, cloth, 100); second = processor.Order(shirt, null, 2); },
                () => { if (tailor.IsMaking) processor.Cancel(second!); return processor.Orders.Count == 0 && !tailor.IsMaking && InRack(cloth) == 100; }, () => $"{InRack(cloth)}/100 cloth. {Doing()}"),
            new("losing the processor stops its work", 2000, () => { Fresh(); StoreIn(0, cloth, 100); processor.Order(shirt, null, 2); },
                () => { if (tailor.IsMaking && processor.Spawned) processor.Destroy(DestroyMode.KillFinalize); return !processor.Spawned && !tailor.IsMaking && InRack(cloth) == 100 && tailor.PlannedBy == null; }, () => $"{InRack(cloth)}/100 cloth, processor there {processor.Spawned}"),
            new("planning is fast enough", 1500, () => { processor = (Building_CraftingProcessor)Build("NS_CraftingProcessor", c + new IntVec3(17, 0, 7)); Fresh(); StoreIn(0, Steel, 600); }, () =>
            {
                if (!processor.IsPowered()) return false;
                Plan(cell, 10);
                var watch = Stopwatch.StartNew();
                plan = Plan(cell, 400);
                time = (float)watch.Elapsed.TotalMilliseconds;
                return time < 50f;
            }, () => $"{time:F1} ms for 400 cells"),
        ];
        return steps;
    }
}
