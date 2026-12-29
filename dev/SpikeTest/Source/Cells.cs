using System.Collections.Generic;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"cells": the controller, and storage cells that pawns craft, install and remove.</summary>
public partial class SpikeTestComponent
{
    private List<Step> CellSteps()
    {
        var c = Map.Center;
        var rackSpot = c + new IntVec3(-3, 0, 4);
        Building_StorageRack? open = null, other = null;
        Building_NetworkController? spare = null;
        StorageCell? cell = null;
        ThingDef gold = ThingDefOf.Gold, basic = D("NS_CellBasic"), cloth = ThingDefOf.Cloth;
        float wealthBefore = 0, wealthAfter = 0, rot = 0;
        Thing? meat = null;
        int stopped = 0;
        void Flick(Building b) => b.GetComp<CompFlickable>().DoFlick();
        float Wealth() { Map.wealthWatcher.ForceRecount(); return Map.wealthWatcher.WealthItems; }
        // Chooses from the menu the player sees.
        void Order(IEnumerable<FloatMenuOption> options, string label) => options.First(o => o.Label.Contains(label, System.StringComparison.OrdinalIgnoreCase) && !o.Disabled).action();

        return
        [
            new("racks are open with a controller", 1500, () => { Clear(); StoreIn(0, Steel, 75); }, () => racks.All(r => r.HaulSourceEnabled) && controller!.Active && Counted(Steel) == 75,
                () => $"racks open {racks.Count(r => r.HaulSourceEnabled)}/2, controller: {controller!.GetInspectString()}"),
            new("locked without a controller", 300, () => Flick(controller!), () => racks.All(r => !r.HaulSourceEnabled) && Counted(Steel) == 0 && InRack(Steel) == 75,
                () => $"racks open {racks.Count(r => r.HaulSourceEnabled)}/2, game counts {Counted(Steel)}, {InRack(Steel)}/75 steel inside; rack says: {racks[0].GetInspectString().Replace("\n", " | ")}", true),
            new("alert without a controller", 1, () => { }, () => new Alert_NoController().GetReport().active, () => $"alert on: {new Alert_NoController().GetReport().active}"),
            new("a second controller is a spare", 1500, () =>
            {
                spare = (Building_NetworkController)Build("NS_NetworkController", c + new IntVec3(-5, 0, 6));
                Flick(controller!);
            }, () => controller!.Active && spare!.IsPowered() && !spare.Active && racks.All(r => r.HaulSourceEnabled) && new Alert_ControllerConflict().GetReport().active,
                () => $"first active {controller!.Active}, second powered {spare!.IsPowered()} and active {spare.Active}, conflict alert {new Alert_ControllerConflict().GetReport().active}, grid {spare!.PowerComp?.PowerNet?.CurrentEnergyGainRate()}, no-controller alert {new Alert_NoController().GetReport().active}"),
            new("the spare takes over", 600, () => Flick(controller!), () => spare!.Active && racks.All(r => r.HaulSourceEnabled), () => $"second active {spare!.Active}"),
            new("craft a cell from stored materials", 25000, () =>
            {
                Flick(controller!); spare!.Destroy();
                Find.ResearchManager.FinishProject(DefDatabase<ResearchProjectDef>.GetNamed("NS_NetworkedStorage"), false, null, false);
                Clear(); StoreIn(0, Steel, 75); StoreIn(0, Component, 5);
                var bench = Build("TableMachining", c + new IntVec3(-5, 0, 2));
                foreach (var p in crew) p.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed("Smithing"), 3);
                AddBill(bench, "Make_NS_CellBasic", 1);
            }, () => InRack(basic) == 1, () => $"cells in racks {InRack(basic)}, on the floor {OnMap(basic)}, steel left {InRack(Steel)}/75"),
            new("a rack without cells holds nothing", 1, () => open = (Building_StorageRack)Build("NS_StorageRack", rackSpot),
                () => open!.Capacity == 0 && !open.Contents.TryAdd(ThingMaker.MakeThing(gold)), () => $"capacity {open!.Capacity}, says: {open.GetInspectString().Replace("\n", " | ")}"),
            new("pawn installs the stored cell", 4000, () => { cell = (StorageCell)Stored.First(t => t.def == basic); Order(open!.InstallOptions(), "basic"); },
                () => open!.Capacity == 10 && open.Cells.Contains(cell!) && open.ToInstall.Count == 0,
                () => $"capacity {open!.Capacity}, orders left {open.ToInstall.Count}, buttons: {string.Join(", ", open.GetGizmos().OfType<Command>().Select(g => g.Label))}"),
            new("a full rack takes no more", 1, () => { Clear(); for (var i = 0; i < 10; i++) open!.Contents.TryAdd(ThingMaker.MakeThing(gold), false); },
                () => open!.Contents.Count == 10 && !open.HasRoomFor(ThingMaker.MakeThing(Steel)) && open.HasRoomFor(ThingMaker.MakeThing(gold)),
                () => $"{open!.Contents.Count} stacks, room for steel {open.HasRoomFor(ThingMaker.MakeThing(Steel))}, room to merge gold {open.HasRoomFor(ThingMaker.MakeThing(gold))}"),
            new("a second cell adds room", 4000, () =>
            {
                Clear();
                GenPlace.TryPlaceThing(MakeCell("NS_CellAdvanced"), c + new IntVec3(-3, 0, -5), Map, ThingPlaceMode.Near);
                foreach (var t in Map.listerThings.ThingsOfDef(D("NS_CellAdvanced"))) t.SetForbidden(false, false);
                Order(open!.InstallOptions(), "advanced");
            }, () => open!.Capacity == 40 && open.Cells.Count == 2, () => $"capacity {open!.Capacity} with {open.Cells.Count} cells"),
            new("a removed cell keeps its own items", 4000, () =>
            {
                Clear();
                for (var i = 0; i < 10; i++) { var t = ThingMaker.MakeThing(gold); t.stackCount = 5; open!.Contents.TryAdd(t, false); }
                var more = ThingMaker.MakeThing(Steel); more.stackCount = 30; open!.Contents.TryAdd(more);
                wealthBefore = Wealth();
                cell = open.Cells[0];
                Order(open.RemoveOptions(), "basic");
            }, () =>
            {
                if (!cell!.Spawned) return false;
                if (wealthAfter == 0) wealthAfter = Wealth();
                return InLooseCells(gold) == 50 && open!.Contents.Count == 1 && open.Capacity == 30 && Counted(gold) == 0 && Counted(Steel) == 30;
            }, () => $"cell has {InLooseCells(gold)}/50 gold, rack keeps {string.Join(", ", open!.Contents.Select(t => t.LabelCap))}, capacity {open.Capacity}, game counts {Counted(gold)} gold and {Counted(Steel)} steel, label '{cell!.LabelCap}'"),
            new("wealth includes a removed cell once", 1, () => { }, () => System.Math.Abs(wealthAfter - wealthBefore) < 1f && wealthBefore > cell!.MarketValue + 50 * gold.BaseMarketValue,
                () => $"item wealth {wealthBefore:F0} installed and {wealthAfter:F0} removed; the cell itself is worth {cell!.MarketValue:F0}"),
            new("a filled cell weighs more and can't be sold", 1, () => { }, () => cell!.GetStatValue(StatDefOf.Mass) > 2.3f && !TradeUtility.PlayerSellableNow(cell, null) && TradeUtility.PlayerSellableNow(MakeCell("NS_CellBasic"), null),
                () => $"weighs {cell!.GetStatValue(StatDefOf.Mass):F2} kg, sellable {TradeUtility.PlayerSellableNow(cell, null)}, an empty one {TradeUtility.PlayerSellableNow(MakeCell("NS_CellBasic"), null)}"),
            new("a filled cell doesn't go into a rack", 1500, () => cell!.SetForbidden(false, false), () => cell!.Spawned && racks.Concat([open!]).All(r => !r.HasRoomFor(cell)),
                () => $"still on the floor {cell!.Spawned}", true),
            new("a filled cell works in another rack", 5000, () => { other = BuildRack(c + new IntVec3(-5, 0, 4)); Order(other.InstallOptions(), "10/10"); },
                () => other!.Contents.Count == 10 && cell!.StacksUsed == 10 && cell.Contents.Count == 0 && Counted(gold) == 50, () => $"other rack has {other!.Contents.Count} stacks, cell remembers {cell!.Claimed.Count}, game counts {Counted(gold)} gold"),
            new("food in a removed cell keeps rotting", 2500, () =>
            {
                Clear();
                meat = ThingMaker.MakeThing(Rice); other!.Contents.TryAdd(meat);
                other.Uninstall(cell!); GenPlace.TryPlaceThing(cell!, c + new IntVec3(-3, 0, -5), Map, ThingPlaceMode.Near);
                rot = meat.TryGetComp<CompRottable>().RotProgress;
            }, () => meat!.TryGetComp<CompRottable>().RotProgress - rot is > 100 and < 4000, () => $"rot went from {rot:F0} to {meat!.TryGetComp<CompRottable>().RotProgress:F0} in {Waited} ticks at {meat.AmbientTemperature:F0} degrees", true),
            new("taking a cell out stops jobs that need its items", 3000, () =>
            {
                Clear();
                stopped = 0;
                StoreIn(0, cloth, 75);
                var zone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, Map.zoneManager);
                Map.zoneManager.RegisterZone(zone);
                foreach (var x in Enumerable.Range(-9, 4)) zone.AddCell(c + new IntVec3(x, 0, -8));
                zone.settings.Priority = StoragePriority.Critical;
                racks[0].Notify_SettingsChanged();
                // Far away, so there is time to act before anyone reaches a terminal.
                foreach (var p in crew) { p.Position = c + new IntVec3(-12, 0, -12); p.Notify_Teleported(); }
            }, () =>
            {
                if (stopped == 0 && crew.Any(p => p.CurJob is { } j && Stored.Any(t => t.def == cloth && j.AnyTargetIs(t))))
                {
                    var taken = racks[0].Cells[0];
                    racks[0].Uninstall(taken);
                    GenPlace.TryPlaceThing(taken, c + new IntVec3(-3, 0, -5), Map, ThingPlaceMode.Near);
                    stopped = 1;
                }
                return stopped == 1 && InLooseCells(cloth) == 75 && OnMap(cloth) == 0;
            }, () => $"taken out mid-job {stopped}, cell has {InLooseCells(cloth)}/75 cloth, {OnMap(cloth)} on the floor", true),
            new("a destroyed cell takes its items with it", 1, () => { foreach (var x in Map.listerThings.AllThings.OfType<StorageCell>().ToList()) x.Destroy(); },
                () => InLooseCells(cloth) == 0 && OnMap(cloth) == 0, () => $"{OnMap(cloth)} cloth left"),
        ];
    }
}
