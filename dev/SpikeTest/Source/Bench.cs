using System.Collections.Generic;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"bench": workbenches that use the network through a bench link.</summary>
public partial class SpikeTestComponent
{
    private List<Step> BenchSteps()
    {
        var c = Map.Center;
        Building_BenchLink? link = null;
        Building? butcher = null, tailor = null;
        Zone_Stockpile? zone = null;
        ThingDef meatDef = ThingDefOf.Meat_Human;
        var bills = ((IBillGiver)stove!).BillStack;
        void Flick(Building b) => b.GetComp<CompFlickable>().DoFlick();
        void Priority(string work, int p) { foreach (var x in crew) x.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed(work), p); }

        return
        [
            new("bench link needs research and power", 1500, () =>
            {
                Clear();
                Priority("Cooking", 1);
                link = (Building_BenchLink)Build("NS_BenchLink", c + new IntVec3(4, 0, 1));
            }, () => link!.IsPowered() && link.Benches.Single() == stove && D("NS_BenchLink").researchPrerequisites.Single().defName == "NS_LinkedWorkbenches",
                () => $"powered {link!.IsPowered()}, says: {link.GetInspectString().Replace("\n", " | ")}"),
            new("cook with every terminal off", 8000, () =>
            {
                foreach (var t in terminals) Flick(t);
                StoreIn(0, Rice, 60);
                AddBill(stove!, "CookMealSimple", 3);
            }, () => InRack(Meal) == 3, () => $"{InRack(Meal)}/3 meals in racks, {OnMap(Meal)} on the floor, {InRack(Rice)}/60 rice left, racks open {racks.Count(r => r.HaulSourceEnabled)}"),
            new("the target is not overshot", 2000, () => { }, () => InRack(Meal) == 3 && OnMap(Meal) == 0, () => $"{InRack(Meal)} meals in racks, {OnMap(Meal)} on the floor", true),
            new("nothing works with the link off too", 2500, () => { Flick(link!); ((Bill_Production)bills[0]).targetCount = 5; }, () => InRack(Meal) == 3 && racks.All(r => !r.HaulSourceEnabled),
                () => $"{InRack(Meal)} meals in racks, racks open {racks.Count(r => r.HaulSourceEnabled)}", true),
            new("only that bench is linked", 3000, () =>
            {
                bills.Clear();
                Flick(link!);
                AddBill(spot!, "Make_MeleeWeapon_Club", 1);
                StoreIn(0, Steel, 75); StoreIn(0, ThingDefOf.WoodLog, 75);
            }, () => InRack(Club) == 0 && OnMap(Club) == 0 && link!.IsPowered(), () => $"clubs made at an unlinked bench: {InRack(Club) + OnMap(Club)}, link powered {link!.IsPowered()}", true),
            new("a preferred stockpile still gets the products", 8000, () =>
            {
                ((IBillGiver)spot!).BillStack.Clear();
                Clear(); StoreIn(0, Rice, 60);
                zone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, Map.zoneManager);
                Map.zoneManager.RegisterZone(zone);
                foreach (var x in Enumerable.Range(-9, 4)) zone.AddCell(c + new IntVec3(x, 0, -8));
                zone.settings.filter.SetDisallowAll();
                zone.settings.filter.SetAllow(Meal, true);
                zone.settings.Priority = StoragePriority.Critical;
                AddBill(stove!, "CookMealSimple", 2);
            }, () => zone!.AllContainedThings.Where(t => t.def == Meal).Sum(t => t.stackCount) >= 2, () => $"{OnMap(Meal)} meals on the map, {InRack(Meal)} in racks"),
            new("several products are all stored", 8000, () =>
            {
                bills.Clear(); zone!.Delete(); Clear();
                foreach (var t in terminals) Flick(t);
                spot!.Destroy();
                butcher = Build("TableButcher", c + new IntVec3(-7, 0, 0));
                Build("NS_BenchLink", c + new IntVec3(-5, 0, 0));
                for (var x = -4; x < -1; x++) Cable((x, 0));
                for (var x = -6; x < 0; x++) Build("PowerConduit", c + new IntVec3(x, 0, 2));
                Build("PowerConduit", c + new IntVec3(0, 0, 2)); Build("PowerConduit", c + new IntVec3(0, 0, 3));
                var animal = PawnGenerator.GeneratePawn(DefDatabase<PawnKindDef>.GetNamed("Muffalo"));
                GenSpawn.Spawn(animal, c + new IntVec3(-3, 0, -6), Map);
                animal.Kill(null);
                racks[0].Contents.TryAddOrTransfer(animal.Corpse);
                var bill = (Bill_Production)DefDatabase<RecipeDef>.GetNamed("ButcherCorpseFlesh").MakeNewBill();
                bill.repeatMode = BillRepeatModeDefOf.RepeatCount; bill.repeatCount = 1;
                ((IBillGiver)butcher).BillStack.AddBill(bill);
            }, () => Stored.Any(t => t.def.IsLeather) && Stored.Any(t => t.def.IsMeat) && !Map.listerThings.AllThings.Any(t => t.def.IsLeather || t.def.IsMeat),
                () => $"racks: {string.Join(", ", Stored.Select(t => t.LabelCap))}; floor: {string.Join(", ", Map.listerThings.AllThings.Where(t => t.def.IsLeather || t.def.IsMeat).Select(t => t.LabelCap))}"),
            new("full racks: products are left at the bench", 8000, () =>
            {
                Clear();
                ((IBillGiver)butcher!).BillStack.Clear();
                foreach (var r in racks) for (var i = 0; i < 10; i++) r.Contents.TryAdd(ThingMaker.MakeThing(r == racks[0] && i == 0 ? Rice : ThingDefOf.Gold), false);
                Stored.First(t => t.def == Rice).stackCount = 70;
                AddBill(stove!, "CookMealSimple", 1);
            }, () => OnMap(Meal) >= 1, () => $"{OnMap(Meal)} meals on the floor, {InRack(Meal)} in racks, {Stored.Count()} stacks stored"),
            new("an outfit made from stored cloth", 9000, () =>
            {
                bills.Clear(); Clear();
                StoreIn(1, ThingDefOf.Cloth, 75);
                butcher!.Destroy();
                tailor = Build("HandTailoringBench", c + new IntVec3(-7, 0, 0));
                Priority("Tailoring", 1);
                AddShirtBill(tailor);
            }, () => InRack(D("Apparel_BasicShirt")) == 1, () => $"shirts in racks {InRack(D("Apparel_BasicShirt"))}, cloth {InRack(ThingDefOf.Cloth)}/75, half-made {Map.listerThings.AllThings.OfType<UnfinishedThing>().Count()}"),
        ];
    }
}
