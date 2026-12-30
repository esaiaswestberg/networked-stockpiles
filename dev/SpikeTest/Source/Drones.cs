using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;

namespace SpikeTest;

/// <summary>"drones": the drone dock.</summary>
public partial class SpikeTestComponent
{
    private List<Step> DroneSteps()
    {
        var c = Map.Center;
        Building_DroneDock dock = null!;
        DeliveryDrone? watched = null;
        Thing? site = null, item = null;
        Building? door = null;
        var far = c + new IntVec3(-11, 0, -11);
        var spot = c + new IntVec3(-9, 0, 9);
        var moved = false;
        var hitAt = 0;
        Settings.Reset();

        int Loose(ThingDef d) => Map.listerThings.ThingsOfDef(d).Where(t => t.Spawned).Sum(t => t.stackCount);
        int InSites(ThingDef d) => Map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame).Sum(f => ((Frame)f).GetDirectlyHeldThings().TotalStackCountOfDef(d));
        int Carried(ThingDef d) => dock.Flying.Sum(x => x.Cargo.TotalStackCountOfDef(d));
        int All(ThingDef d) => InRack(d) + Loose(d) + InSites(d) + Carried(d);
        void Work(bool on) { foreach (var p in crew) { if (on) { p.workSettings.EnableAndInitialize(); p.workSettings.SetPriority(WorkTypeDefOf.Construction, 1); p.workSettings.SetPriority(WorkTypeDefOf.Hauling, 1); } else p.workSettings.DisableAll(); } }
        void Fresh()
        {
            foreach (var t in Map.listerThings.AllThings.Where(t => t is Frame or Blueprint).ToList()) t.Destroy();
            Clear();
            foreach (var x in dock.Flying) x.Cargo.ClearAndDestroyContents();
        }
        void Charge() { foreach (var x in dock.Docked) AccessTools.Field(typeof(DeliveryDrone), "charge").SetValue(x, 1f); }
        void Plan(ThingDef what, IntVec3 at) => site = GenConstruct.PlaceBlueprintForBuild(what, at, Map, Rot4.North, Faction.OfPlayer, what.MadeFromStuff ? ThingDefOf.Steel : null);
        Frame? FrameAt(IntVec3 at) => at.GetThingList(Map).OfType<Frame>().FirstOrDefault();
        string Tell() => $"{dock.GetInspectString().Replace("\n", " | ")}; flying: {string.Join(", ", dock.Flying.Select(x => $"at {x.Position - c} to {x.Target?.LabelShort ?? "dock"} with {x.Cargo.ContentsString}"))}";
        bool Home() => dock.Flying.Count == 0;

        List<Step> steps =
        [
            new("the dock joins the network", 1500, () =>
            {
                Work(false);
                Cable((6, 6), (7, 6), (8, 6), (9, 6));
                for (var x = 8; x < 14; x++) Build("VanometricPowerCell", c + new IntVec3(x, 0, 4));
                dock = (Building_DroneDock)Build("NS_DroneDock", c + new IntVec3(9, 0, 7));
                Clear();
            }, () => StorageNetwork.ActiveController(dock) != null && StorageNetwork.Racks(dock).Count > 0 && dock.Docked.Count == 2, () => Tell()),
            new("they collect loose items", 5000, () => Drop(Steel, 75, far), () => InRack(Steel) == 75 && Loose(Steel) == 0 && Home(), () => $"{InRack(Steel)}/75 steel. {Tell()}"),
            new("they charge at the dock", 3500, () => { }, () => dock.Docked.InnerListForReading.All(x => x.Charge >= 1f), () => Tell()),
            new("forbidden items stay", 1500, () => { Fresh(); Drop(Steel, 20, far); foreach (var t in Map.listerThings.ThingsOfDef(Steel)) t.SetForbidden(true); }, () => Home() && Loose(Steel) == 20, () => $"{Loose(Steel)}/20 lie there. {Tell()}", true),
            new("so do items when collecting is off", 1500, () => { Fresh(); dock.Collects = false; Drop(Steel, 20, far); }, () => Home() && Loose(Steel) == 20, () => $"{Loose(Steel)}/20 lie there. {Tell()}", true),
            new("nothing too heavy", 1, () => { dock.Collects = true; Fresh(); }, () => DeliveryDrone.CanCarry(ThingMaker.MakeThing(D("ChunkGranite"))) == (D("ChunkGranite").BaseMass > 25f ? 0 : 1) && DeliveryDrone.CanCarry(new Func<Thing>(() => { var t = ThingMaker.MakeThing(ThingDefOf.Uranium); t.stackCount = 75; return t; })()) == 25, () => $"granite weighs {D("ChunkGranite").BaseMass} kg, uranium {ThingDefOf.Uranium.BaseMass} kg"),
            new("items behind walls are left alone", 1500, () =>
            {
                foreach (var x in CellRect.CenteredOn(far + new IntVec3(1, 0, 1), 2).EdgeCells) if (Map.thingGrid.ThingAt<Building>(x) == null) Build("Wall", x);
                Drop(Steel, 20, far + new IntVec3(1, 0, 1));
            }, () => Home() && Loose(Steel) == 20, () => $"{Loose(Steel)}/20 lie there. {Tell()}", true),
            new("they use doors", 5000, () =>
            {
                var at = far + new IntVec3(3, 0, 1);
                at.GetEdifice(Map)?.Destroy();
                door = Build("Door", at);
            }, () => InRack(Steel) == 20 && Home(), () => $"{InRack(Steel)}/20 steel. {Tell()}"),
            new("materials for a building", 6000, () =>
            {
                foreach (var x in CellRect.CenteredOn(far + new IntVec3(1, 0, 1), 2).EdgeCells) x.GetEdifice(Map)?.Destroy();
                Fresh(); Charge(); StoreIn(0, Steel, 200); StoreIn(0, Component, 10);
                Plan(D("TableMachining"), spot);
            }, () => FrameAt(spot)?.IsCompleted() == true && Home(), () => $"frame {FrameAt(spot) != null}, steel there {InSites(Steel)}, components {InSites(Component)}. {Tell()}"),
            new("nothing is lost", 1, () => { }, () => All(Steel) == 200 && All(Component) == 10, () => $"{All(Steel)}/200 steel, {All(Component)}/10 components"),
            new("the reserve is left alone", 2000, () =>
            {
                Fresh(); Charge(); StoreIn(0, Steel, 60); controller!.Records.Reserves[Steel] = 58;
                Plan(ThingDefOf.Wall, spot);
            }, () => InRack(Steel) == 58 && InSites(Steel) == 2, () => $"{InRack(Steel)} steel stored, {InSites(Steel)} at the wall. {Tell()}", true),
            new("no delivery when it is off", 1500, () => { controller!.Records.Reserves.Clear(); dock.Delivers = false; }, () => InSites(Steel) == 2 && Home(), () => $"{InSites(Steel)} steel at the wall", true),
            new("together with colonists", 15000, () =>
            {
                dock.Delivers = true; Fresh(); Charge(); StoreIn(0, Steel, 200);
                for (var i = 0; i < 8; i++) Plan(ThingDefOf.Wall, spot + new IntVec3(i, 0, 0));
                Work(true);
            }, () => Enumerable.Range(0, 8).All(i => (spot + new IntVec3(i, 0, 0)).GetEdifice(Map)?.def == ThingDefOf.Wall) && Home() && Loose(Steel) == 0 && All(Steel) + crew.Sum(p => p.carryTracker.innerContainer.TotalStackCountOfDef(Steel)) is <= 160 and > 120,
                () => $"{All(Steel)} of 160 steel left (less if building failed), {Loose(Steel)} loose, forbidden {Map.listerThings.ThingsOfDef(Steel).Count(t => t.IsForbidden(Faction.OfPlayer))}; at the spots: {string.Join(", ", Enumerable.Range(0, 8).Select(i => string.Join("+", (spot + new IntVec3(i, 0, 0)).GetThingList(Map).Select(t => t.def.defName))))}. {Tell()}"),
            new("a drone stunned by EMP", 3000, () =>
            {
                Work(false);
                for (var i = 0; i < 8; i++) (spot + new IntVec3(i, 0, 0)).GetEdifice(Map)?.Destroy();
                Fresh(); Charge(); moved = false; watched = null; Drop(Steel, 30, far);
            }, () =>
            {
                // A colonist may still have taken the steel first.
                if (watched == null && Home() && InRack(Steel) > 0) { Fresh(); Drop(Steel, 30, far); return false; }
                if (watched == null)
                {
                    if (dock.Flying.FirstOrDefault(x => !x.Position.InHorDistOf(dock.Position, 5f)) is not { } x) return false;
                    watched = x; far = x.Position; hitAt = Find.TickManager.TicksGame;
                    x.TakeDamage(new DamageInfo(DamageDefOf.EMP, 20f));
                    return false;
                }
                if (!moved && watched.Position == far && Find.TickManager.TicksGame >= hitAt + 150) { moved = true; return false; }
                return moved && InRack(Steel) == 30 && Home();
            }, () => $"stood still {moved}, {InRack(Steel)}/30 steel. {Tell()}"),
            new("a destroyed drone drops its cargo", 5000, () => { far = c + new IntVec3(-11, 0, -11); Fresh(); Charge(); watched = null; Drop(Steel, 30, far); }, () =>
            {
                if (watched != null) return watched.Destroyed && Loose(Steel) + InRack(Steel) + Carried(Steel) == 30;
                watched = dock.Flying.FirstOrDefault(x => x.Cargo.Count > 0);
                if (watched != null) { dock.Collects = false; watched.Destroy(DestroyMode.KillFinalize); }
                return false;
            }, () => $"{Loose(Steel)} steel on the ground. {Tell()}"),
            new("and is replaced", 1000, () => { Fresh(); Out($"INFO rack 0: {racks[0].Spawned}, capacity {racks[0].Capacity}, {racks[0].Contents.Count} stacks, steel allowed {racks[0].GetStoreSettings().AllowedToAccept(Steel)}, component allowed {racks[0].GetStoreSettings().AllowedToAccept(Component)}"); StoreIn(0, Steel, 100); StoreIn(0, Component, 5); }, () =>
            {
                var left = AccessTools.Field(typeof(Building_DroneDock), "replacing");
                if ((int)left.GetValue(dock)! > 0) left.SetValue(dock, 14990);
                return dock.Docked.Count + dock.Flying.Count == 2 && InRack(Steel) == 60 && InRack(Component) == 3;
            }, () => $"{InRack(Steel)}/60 steel, {InRack(Component)}/3 components. {Tell()}"),
            new("no room in the racks", 5000, () => { dock.Collects = true; Fresh(); Charge(); watched = null; Drop(Steel, 30, far); }, () =>
            {
                if (watched == null)
                {
                    watched = dock.Flying.FirstOrDefault(x => x.Cargo.Count > 0);
                    if (watched != null) foreach (var r in racks) r.GetStoreSettings().filter.SetAllow(Steel, false);
                    return false;
                }
                return Home() && Loose(Steel) == 30 && Map.listerThings.ThingsOfDef(Steel).All(t => t.Position.InHorDistOf(dock.Position, 5f));
            }, () => $"{Loose(Steel)}/30 beside the dock. {Tell()}"),
            new("a wall on the way back", 5000, () =>
            {
                foreach (var r in racks) r.GetStoreSettings().filter.SetAllow(Steel, true);
                Fresh(); Charge(); watched = null; item = null; Drop(Steel, 30, far);
            }, () =>
            {
                if (watched == null)
                {
                    watched = dock.Flying.FirstOrDefault(x => x.Cargo.Count > 0);
                    if (watched == null) return false;
                    var path = (List<IntVec3>)AccessTools.Field(typeof(DeliveryDrone), "path").GetValue(watched)!;
                    item = Build("Wall", path[path.Count / 2]);
                    return false;
                }
                return Home() && InRack(Steel) == 30;
            }, () => $"wall {item != null}, {InRack(Steel)}/30 steel. {Tell()}"),
            new("losing the dock", 5000, () => { item?.Destroy(); Fresh(); Charge(); watched = null; Drop(Steel, 30, far); }, () =>
            {
                if (watched != null) return watched.Destroyed && Loose(Steel) >= 30 && // the dock leaves some steel too
                     !Map.listerThings.ThingsOfDef(D("NS_DeliveryDrone")).Any();
                watched = dock.Flying.FirstOrDefault(x => x.Cargo.Count > 0);
                if (watched != null) dock.Destroy(DestroyMode.KillFinalize);
                return false;
            }, () => $"{Loose(Steel)} steel on the ground, at least 30 expected, {Map.listerThings.ThingsOfDef(D("NS_DeliveryDrone")).Count} drones"),
        ];
        return steps;
    }
}

/// <summary>Barrels aren't filled in the cold, and colonists get ill from it. So these tests have the same weather every time.</summary>
[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.OutdoorTemp), MethodType.Getter)]
public static class MildWeather
{
    public static void Postfix(ref float __result)
    {
        if (SpikeTestComponent.Mild) __result = 18f;
    }
}
