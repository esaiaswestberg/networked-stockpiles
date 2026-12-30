using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"interface": the item browser's data, bringing items out, reserves, stock history and alerts.</summary>
public partial class SpikeTestComponent
{
    private NetworkRecords Records => controller!.Records;

    private List<Step> InterfaceSteps()
    {
        var c = Map.Center;
        ThingDef silver = ThingDefOf.Silver, mace = D("MeleeWeapon_Mace"), gold = ThingDefOf.Gold, corn = D("RawCorn");
        var t0 = terminals[0];
        Building_NetworkController? spare = null;
        Thing? best = null;
        var bills = ((IBillGiver)stove!).BillStack;
        List<CatalogRow> Rows(string search = "", CatalogOrder order = CatalogOrder.Name, bool down = false, ThingCategoryDef? category = null) =>
            CatalogRow.Arrange(CatalogRow.For(t0), search, category, order, down);
        string Names(IEnumerable<CatalogRow> rows) => string.Join(", ", rows.Select(r => $"{r.Label} {r.Amount}"));
        bool Near(Thing t) => t.Position.InHorDistOf(t0.Position, 6f);
        void Weapon(ThingDef stuff, QualityCategory quality)
        {
            var weapon = ThingMaker.MakeThing(mace, stuff);
            weapon.TryGetComp<CompQuality>().SetQuality(quality, ArtGenerationContext.Colony);
            racks[0].Contents.TryAdd(weapon);
            if (quality == QualityCategory.Masterwork) best = weapon;
        }

        return
        [
            new("the browser lists what is stored", 1500, () =>
            {
                Clear();
                StoreIn(0, Steel, 150); StoreIn(1, Steel, 75); StoreIn(1, gold, 40);
                Weapon(silver, QualityCategory.Poor); Weapon(silver, QualityCategory.Masterwork); Weapon(Steel, QualityCategory.Normal);
            }, () =>
            {
                var steel = Rows("steel").Find(r => r.Def == Steel);
                return Rows().Count == 4 && steel is { Amount: 225 } && steel.Items.Count == racks.Sum(x => x.Contents.Count(t => t.def == Steel)) && Rows().Single(r => r.Def == mace && r.Stuff == silver).Items.Count == 2;
            }, () => string.Join(", ", Rows().Select(r => $"{r.Label} {r.Amount} in {r.Items.Count}"))),
            new("search, sorting and categories", 1, () => { }, () => Rows("MACE silver").Count == 1 && Rows("nothing like this").Count == 0
                    && Rows(order: CatalogOrder.Amount, down: true)[0].Def == Steel && Rows(order: CatalogOrder.Value).Last().Value >= Rows(order: CatalogOrder.Value)[0].Value
                    && Rows(category: ThingCategoryDefOf.Weapons).All(r => r.Def == mace) && Rows(category: ThingCategoryDefOf.Weapons).Count == 2,
                () => $"weapons: {Names(Rows(category: ThingCategoryDefOf.Weapons))}; most: {Rows(order: CatalogOrder.Amount, down: true)[0].Label}"),
            new("bring items out", 1500, () => t0.Eject(Steel, null, 100), () => OnMap(Steel) == 100 && t0.Orders.Count == 0 && Map.listerThings.ThingsOfDef(Steel).All(Near),
                () => $"{OnMap(Steel)}/100 on the floor, {InRack(Steel)}/125 stored, orders left {t0.Orders.Count}"),
            new("pawns leave them out", 3000, () => { }, () => OnMap(Steel) == 100 && InRack(Steel) == 125, () => $"{OnMap(Steel)} on the floor, {InRack(Steel)} stored", true),
            new("bring out one chosen item", 1500, () => t0.Eject(best!), () => best!.Spawned && InRack(mace) == 2, () => $"{best!.LabelCap} out: {best.Spawned}, maces stored {InRack(mace)}"),
            new("an order waits for more items", 1500, () => { t0.Eject(gold, null, 60); }, () => OnMap(gold) == 40 && t0.Orders.Single().Count == 20, () => $"{OnMap(gold)} out, still wanted: {string.Join(", ", t0.Orders.Select(o => o.Label))}", true),
            new("a waiting order is completed", 1500, () => { StoreIn(0, gold, 50); }, () => OnMap(gold) == 60 && t0.Orders.Count == 0 && InRack(gold) == 30, () => $"{OnMap(gold)} out, {InRack(gold)} stored"),
            new("no orders without power", 1500, () => { controller!.GetComp<CompFlickable>().DoFlick(); t0.Eject(gold, null, 5); }, () => OnMap(gold) == 60, () => $"{OnMap(gold)} out", true),
            new("bills leave the reserve", 9000, () =>
            {
                controller!.GetComp<CompFlickable>().DoFlick();
                Clear(); t0.Orders.Clear();
                foreach (var t in Map.listerThings.AllThings.Where(t => t.def.category == ThingCategory.Item).ToList()) t.Destroy();
                foreach (var p in crew) p.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed("Cooking"), 1);
                StoreIn(0, Rice, 50);
                NetworkRecords.Set(Records.Reserves, Rice, 25);
                AddBill(stove!, "CookMealSimple", 10);
            }, () => InRack(Rice) == 30, () => $"{InRack(Meal)} meals from 50 rice with 25 reserved, {InRack(Rice)} rice left", true),
            new("bills use something else instead", 4000, () => StoreIn(1, corn, 20), () => InRack(Rice) == 30 && InRack(corn) == 0,
                () => $"{InRack(Meal)} meals, {InRack(Rice)} rice and {InRack(corn)}/20 corn left"),
            new("without a reserve the rest is used", 9000, () => NetworkRecords.Set(Records.Reserves, Rice, 0), () => InRack(Rice) == 0, () => $"{InRack(Meal)} meals, {InRack(Rice)} rice left"),
            new("builders leave the reserve", 4000, () =>
            {
                bills.Clear(); Clear();
                StoreIn(0, Steel, 12);
                NetworkRecords.Set(Records.Reserves, Steel, 9);
                GenConstruct.PlaceBlueprintForBuild(ThingDefOf.Wall, c + new IntVec3(-8, 0, -3), Map, Rot4.North, Faction.OfPlayer, Steel);
            }, () => InRack(Steel) == 9, () => $"{InRack(Steel)} steel left of 12 with 9 reserved, wall built {Map.listerThings.ThingsOfDef(ThingDefOf.Wall).Any(w => w.Position == c + new IntVec3(-8, 0, -3))}", true),
            new("the wall is finished afterwards", 5000, () => NetworkRecords.Set(Records.Reserves, Steel, 0), () => Map.listerThings.ThingsOfDef(ThingDefOf.Wall).Any(w => w.Position == c + new IntVec3(-8, 0, -3)),
                () => $"{InRack(Steel)} steel left"),
            new("low stock alert", 1, () => { Clear(); StoreIn(0, Steel, 40); NetworkRecords.Set(Records.Warnings, Steel, 50); NetworkRecords.Set(Records.Warnings, gold, 5); StoreIn(0, gold, 5); }, () =>
            {
                var alert = new Alert_LowNetworkStock();
                return alert.GetReport().active && ((string)alert.GetExplanation()).Contains("40 / 50") && !((string)alert.GetExplanation()).Contains("Gold");
            }, () => { var alert = new Alert_LowNetworkStock(); alert.GetReport(); return ((string)alert.GetExplanation()).Replace("\n", " | "); }),
            new("alert ends with enough stock", 1, () => StoreIn(0, Steel, 10), () => !new Alert_LowNetworkStock().GetReport().active, () => $"{InRack(Steel)} steel"),
            new("full network alert", 1, () => { foreach (var r in racks) while (r.Contents.Count < r.Capacity) r.Contents.TryAdd(ThingMaker.MakeThing(gold), false); },
                () => new Alert_NetworkFull().GetReport().active, () => $"{Stored.Count()} stacks"),
            new("not full with a free slot", 1, Clear, () => !new Alert_NetworkFull().GetReport().active, () => $"{Stored.Count()} stacks"),
            new("stock history", 16500, () => { Records.History.Clear(); Records.NextSample = 0; StoreIn(0, Steel, 75); },
                () => Records.History.GetValueOrDefault(Steel) is { Count: >= 2 } h && h.All(n => n == 75), () => $"steel: {string.Join(", ", Records.History.GetValueOrDefault(Steel) ?? [])}"),
            new("history is limited and forgets", 1, () =>
            {
                for (var i = 0; i < 200; i++) Records.Sample(new() { [Steel] = i });
                Records.Sample(new() { [gold] = 1 });
                for (var i = 0; i < 120; i++) Records.Sample(new() { [Steel] = 5 });
            }, () => Records.History[Steel].Count == NetworkRecords.MaxSamples && !Records.History.ContainsKey(gold), () => $"{Records.History[Steel].Count} samples, gold remembered {Records.History.ContainsKey(gold)}"),
            new("a spare controller takes over the limits", 2000, () =>
            {
                spare = (Building_NetworkController)Build("NS_NetworkController", c + new IntVec3(-5, 0, 6));
                NetworkRecords.Set(Records.Reserves, Steel, 33);
            }, () => spare!.Records.Reserves.GetValueOrDefault(Steel) == 33 && spare.Records.Warnings.GetValueOrDefault(Steel) == 50 && !spare.Active,
                () => $"spare has reserve {spare!.Records.Reserves.GetValueOrDefault(Steel)}, active {spare.Active}"),
            new("browsing a big network is fast", 1, () =>
            {
                spare!.Destroy(); Clear();
                foreach (var d in DefDatabase<ThingDef>.AllDefs.Where(d => d.category == ThingCategory.Item && !d.IsCorpse && !d.MadeFromStuff && d.thingClass == typeof(ThingWithComps)).Take(400))
                {
                    ((StackLimitedThingOwner)racks[0].Contents).Capacity = 9999;
                    racks[0].Contents.TryAdd(ThingMaker.MakeThing(d), false);
                }
            }, () => Time(() => Rows()) < 20, () => $"{Rows().Count} kinds listed in {Time(() => Rows()):F1} ms"),
        ];
    }

    private static double Time(Action action)
    {
        action();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 5; i++) action();
        return watch.Elapsed.TotalMilliseconds / 5;
    }

    // "look": opens the window in a visible copy of the game and saves pictures of it.
    private int lookFrames;
    private Building_Machine? lookedAt;

    /// <summary>One of everything, from every side, joined by cable.</summary>
    private void SetUpGallery(IntVec3 c)
    {
        Find.Selector.ClearSelection();
        var o = c + new IntVec3(-8, 0, 9);
        foreach (var cell in new CellRect(o.x - 1, o.z - 6, 18, 13)) foreach (var t in cell.GetThingList(Map).Where(t => t is not Pawn).ToList()) t.Destroy();
        for (var i = 0; i < 3; i++)
        {
            var x = 0;
            foreach (var name in new[] { "NS_StorageRack", "NS_NetworkTerminal", "NS_BenchLink" })
                foreach (var rot in new[] { new[] { Rot4.South, Rot4.North }, [Rot4.East], [Rot4.West] }[i])
                {
                    var b = ThingMaker.MakeThing(D(name), D(name).MadeFromStuff ? Steel : null);
                    b.SetFactionDirect(Faction.OfPlayer);
                    GenSpawn.Spawn(b, o + new IntVec3(x, 0, i * 2), Map, rot);
                    x += 2;
                }
        }
        Build("NS_NetworkController", o + new IntVec3(13, 0, 2));
        for (var x = 0; x <= 13; x++) Build("NS_DataCable", o + new IntVec3(x, 0, 1));
        for (var z = -1; z <= 5; z++) if (z != 1) Build("NS_DataCable", o + new IntVec3(9, 0, z));
        for (var x = 10; x <= 11; x++) Build("NS_DataCable", o + new IntVec3(x, 0, 4));
        for (var x = 0; x < 3; x++) GenConstruct.PlaceBlueprintForBuild(D("NS_DataCable"), o + new IntVec3(12 + x, 0, 5), Map, Rot4.North, Faction.OfPlayer, null);
        GenConstruct.PlaceBlueprintForBuild(D("NS_StorageRack"), o + new IntVec3(15, 0, 0), Map, Rot4.South, Faction.OfPlayer, D("NS_StorageRack").MadeFromStuff ? Steel : null);
        Build("NS_WirelessRelay", o + new IntVec3(12, 0, 0));
        var i3 = 0;
        foreach (var name in new[] { "NS_AutoRefinery", "NS_AutoKitchen", "NS_AutoFabricator", "NS_AutoTailor", "NS_AutoDrugLab" })
        {
            var machine = (Building_Machine)Build(name, o + new IntVec3(i3++ * 3, 0, -5));
            if (name != "NS_AutoKitchen") continue;
            foreach (var p in DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(p => !p.IsFinished && p.techprintCount == 0)) Find.ResearchManager.FinishProject(p, false, null, false);
            AddBill(machine, "CookMealSimple", 10); AddBill(machine, "CookMealFine", 5);
            lookedAt = machine;
        }
        Build("NS_CraftingProcessor", o + new IntVec3(15, 0, -5));
        var dock = (Building_DroneDock)Build("NS_DroneDock", o + new IntVec3(15, 0, -8));
        Build("NS_QuantumLink", o + new IntVec3(12, 0, -8));
        for (var i = 0; i < 2; i++)
        {
            AccessTools.Method(typeof(Building_DroneDock), "Launch").Invoke(dock, [dock.Docked[0]]);
            dock.Flying[i].Position = dock.Position + new IntVec3(3 + 2 * i, 0, i);
        }
        var load = ThingMaker.MakeThing(Steel); load.stackCount = 50;
        dock.Flying[1].Cargo.TryAdd(load);
        var i2 = 0;
        foreach (var name in new[] { "NS_CellBasic", "NS_CellAdvanced", "NS_CellStasis", "NS_CellSpacer", "NS_QualityModule" }) GenSpawn.Spawn(ThingMaker.MakeThing(D(name)), o + new IntVec3(10 + i2++, 0, -1), Map);
        Find.CameraDriver.SetRootPosAndSize((o + new IntVec3(7, 0, 2)).ToVector3Shifted(), 7f);
    }

    private void Look()
    {
        var c = Map.Center;
        if (lookFrames++ == 0)
        {
            Clear();
            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            foreach (var (d, n) in new[] { (Steel, 700), (Component, 32), (ThingDefOf.Gold, 90), (Rice, 340), (Meal, 24), (ThingDefOf.MedicineIndustrial, 18), (ThingDefOf.WoodLog, 210), (ThingDefOf.Cloth, 160) })
                StoreIn(d == Steel || d == Rice || d == ThingDefOf.WoodLog ? 0 : 1, d, Math.Min(n, 75 * 3));
            for (var i = 0; i < 40; i++) Records.Sample(new() { [Steel] = 120 + (int)(80 * Math.Sin(i / 5f)) + i * 3, [Rice] = 200 });
            NetworkRecords.Set(Records.Reserves, Steel, 100);
            terminals[0].Eject(ThingDefOf.WoodLog, null, 50);
            var window = new Dialog_Network(terminals[0]);
            Find.WindowStack.Add(window);
            window.Select(Steel, null);
            Find.CameraDriver.SetRootPosAndSize((c + new IntVec3(2, 0, 4)).ToVector3Shifted(), 14f);
        }
        if (lookFrames == 60) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(GenFilePaths.SaveDataFolderPath, "window.png"));
        if (lookFrames == 90) { Find.WindowStack.TryRemove(typeof(Dialog_Network)); Find.Selector.ClearSelection(); Find.Selector.Select(racks[0]); }
        if (lookFrames == 150) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(GenFilePaths.SaveDataFolderPath, "map.png"));
        if (lookFrames == 105)
        {
            // The order window needs machines that work.
            foreach (var p in DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(p => !p.IsFinished && p.techprintCount == 0)) Find.ResearchManager.FinishProject(p, false, null, false);
            var maker = (Building_Machine)Build("NS_AutoFabricator", c + new IntVec3(6, 0, 7));
            maker.InstallModule();
            var orders = (Building_CraftingProcessor)Build("NS_CraftingProcessor", c + new IntVec3(8, 0, 7));
            Build("VanometricPowerCell", c + new IntVec3(11, 0, 7));
            var link = Build("NS_QuantumLink", c + new IntVec3(9, 0, 7));
            foreach (var b in new Building[] { maker, orders, link }) b.GetComp<CompPowerTrader>().PowerOn = true;
            orders.Order(D("NS_CellAdvanced"), null, 3); orders.Order(D("Gun_Revolver"), null, 2).Made = 1;
            var window = new Dialog_Orders(orders);
            Find.WindowStack.Add(window);
            window.Select(D("NS_CellBasic"));
        }
        if (lookFrames == 140) Check("a device powered while the game is paused", StorageNetwork.Machines(racks[0]).Count == 1, $"{StorageNetwork.Machines(racks[0]).Count} machine");
        if (lookFrames == 150) { ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(GenFilePaths.SaveDataFolderPath, "orders.png")); }
        if (lookFrames == 152)
        {
            Find.WindowStack.TryRemove(typeof(Dialog_Orders));
            var link = Map.listerBuildings.AllBuildingsColonistOfClass<Building_QuantumLink>().First();
            link.Keep[Steel] = 200; link.Requests[Component] = 5;
            Find.WindowStack.Add(new Dialog_QuantumLink(link));
        }
        if (lookFrames == 156) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(GenFilePaths.SaveDataFolderPath, "quantum.png"));
        if (lookFrames == 159) Find.WindowStack.TryRemove(typeof(Dialog_QuantumLink));
        if (lookFrames == 160) SetUpGallery(c);
        if (lookFrames == 220) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(GenFilePaths.SaveDataFolderPath, "gallery.png"));
        if (lookFrames == 225) { Find.Selector.Select(lookedAt!); InspectPaneUtility.OpenTab(typeof(ITab_MachineBills)); }
        if (lookFrames == 260) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(GenFilePaths.SaveDataFolderPath, "machine.png"));
        if (lookFrames == 270) Find.WindowStack.Add(new Dialog_ModSettings(LoadedModManager.GetMod<NetworkedStockpilesMod>()));
        if (lookFrames == 330) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(GenFilePaths.SaveDataFolderPath, "settings.png"));
        if (lookFrames < 370) return;
        Check("no errors in log", Errors == 0, $"{Errors} errors. {ErrorMessages.FirstOrDefault()?.text}");
        Finish();
    }
}
