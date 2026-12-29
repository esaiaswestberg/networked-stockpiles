using System;
using System.Collections.Generic;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using Verse;

namespace SpikeTest;

/// <summary>"threats": heat, fire, EMP, destroyed racks, and the mod settings for them.</summary>
public partial class SpikeTestComponent
{
    private static NetworkSettings Settings => NetworkedStockpilesMod.Settings;

    private List<Step> ThreatSteps()
    {
        var c = Map.Center;
        var middle = c + new IntVec3(-8, 0, 9);
        Building_StorageRack? hot = null, doomed = null;
        var hits = 0;
        var start = 0f;
        Room Inside() => hot!.GetRoom();
        bool Burning() => Map.listerThings.ThingsOfDef(ThingDefOf.Fire).Count > 0;
        void PutOut() { foreach (var f in Map.listerThings.ThingsOfDef(ThingDefOf.Fire).ToList()) f.Destroy(); }
        void Reset() { PutOut(); hot!.HitPoints = hot.MaxHitPoints; hits = hot.HitPoints; }
        bool Keep(float degrees) { Inside().Temperature = degrees; return true; }
        void Emp(Thing t) => t.TakeDamage(new DamageInfo(DamageDefOf.EMP, 10f));
        float RackWatts() => -((CompPowerTrader)racks[0].PowerComp).PowerOutput;

        return
        [
            new("racks heat their room", 3000, () =>
            {
                Clear();
                Settings.Reset();
                foreach (var p in crew) p.drafter.Drafted = true; // so nobody repairs or puts out fires
                var room = CellRect.CenteredOn(middle, 2);
                foreach (var cell in room.EdgeCells) Build("Wall", cell);
                foreach (var cell in room) Map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
                Build("VanometricPowerCell", middle + new IntVec3(1, 0, 0));
                hot = BuildRack(middle, "NS_CellAdvanced", "NS_CellAdvanced", "NS_CellAdvanced", "NS_CellAdvanced");
                start = hot.AmbientTemperature;
            }, () => !Inside().PsychologicallyOutdoors && hot!.AmbientTemperature > Map.mapTemperature.OutdoorTemp + 8f, () => $"started at {start:F0}, now {hot!.AmbientTemperature:F0} degrees with {hot.IsPowered()} power, outdoors {Map.mapTemperature.OutdoorTemp:F0}"),
            new("no heat with the setting at 0", 5000, () => { Settings.Heat = 0f; }, () => hot!.AmbientTemperature < Map.mapTemperature.OutdoorTemp + 4f, () => $"{hot!.AmbientTemperature:F0} degrees, outdoors {Map.mapTemperature.OutdoorTemp:F0}"),
            new("alert before any damage", 2000, () => { Reset(); Keep(50f); }, () => Keep(50f) && hot!.HitPoints == hits && new Alert_Overheating().GetReport().active,
                () => { var a = new Alert_Overheating(); a.GetReport(); return $"{hot!.HitPoints}/{hits} hit points, says: {((string)a.GetExplanation()).Replace("\n", " ")}"; }, true),
            new("no alert when cool", 1, () => Keep(30f), () => !new Alert_Overheating().GetReport().active, () => $"{hot!.AmbientTemperature:F0} degrees"),
            new("heat damages devices", 5000, () => { Reset(); Keep(65f); }, () => Keep(65f) && hits - hot!.HitPoints is >= 6 and <= 30 && !Burning(), () => $"{hot!.HitPoints}/{hits} hit points after {Waited} ticks at 65 degrees, burning {Burning()}", true),
            new("extreme heat starts a fire", 60000, () => { Reset(); Keep(95f); }, () => { Keep(95f); hot!.HitPoints = hits; return Burning(); }, () => $"burning {Burning()}"),
            new("no fire if turned off", 8000, () => { Settings.Fire = false; Reset(); }, () => { Keep(95f); return !Burning() && hot!.HitPoints < hits; }, () => $"burning {Burning()}, {hot!.HitPoints}/{hits} hit points", true),
            new("no damage if turned off", 3000, () => { Settings.Overheating = false; Reset(); }, () => { Keep(95f); return hot!.HitPoints == hits && !new Alert_Overheating().GetReport().active; }, () => $"{hot!.HitPoints}/{hits} hit points", true),
            new("EMP locks a rack", 100, () => { Settings.Reset(); PutOut(); Keep(20f); foreach (var p in crew) p.drafter.Drafted = false; StoreIn(0, Steel, 50); StoreIn(1, Steel, 30); Emp(racks[0]); },
                () => !racks[0].IsPowered() && racks[1].HaulSourceEnabled && Counted(Steel) == 30 && racks[0].Contents.Count == 1, () => $"game counts {Counted(Steel)} steel, says: {racks[0].GetInspectString().Replace("\n", " | ")}"),
            new("it recovers by itself", 1500, () => { }, () => racks[0].HaulSourceEnabled && Counted(Steel) == 80, () => $"game counts {Counted(Steel)} steel"),
            new("EMP on the controller locks everything", 100, () => Emp(controller!), () => racks.All(r => !r.HaulSourceEnabled) && Counted(Steel) == 0, () => $"game counts {Counted(Steel)} steel"),
            new("EMP does nothing if turned off", 100, () => { Settings.Emp = false; Emp(racks[1]); }, () => racks.All(r => r.HaulSourceEnabled) && Counted(Steel) == 80, () => $"game counts {Counted(Steel)} steel"),
            new("a destroyed rack loses about half", 1, () =>
            {
                Settings.Reset(); Clear();
                doomed = BuildRack(c + new IntVec3(-5, 0, -4), "NS_CellAdvanced", "NS_CellAdvanced");
                for (var i = 0; i < 40; i++) { var t = ThingMaker.MakeThing(i < 20 ? Steel : ThingDefOf.Cloth); t.stackCount = 75; doomed.Contents.TryAdd(t, false); }
                doomed.TakeDamage(new DamageInfo(DamageDefOf.Bomb, 99999f));
            }, () => doomed!.Destroyed && OnMap(Steel) - RackScrap is >= 740 and <= 760 && OnMap(ThingDefOf.Cloth) is >= 740 and <= 760 && Map.listerThings.ThingsOfDef(ThingDefOf.Cloth).All(t => t.HitPoints < t.MaxHitPoints),
                () => $"{OnMap(Steel) - RackScrap}/1500 steel and {OnMap(ThingDefOf.Cloth)}/1500 cloth left, cells left {Map.listerThings.AllThings.OfType<StorageCell>().Count()}/2, cloth at {Map.listerThings.ThingsOfDef(ThingDefOf.Cloth).Average(t => t.HitPoints):F0} of 100 hit points"),
            new("a destroyed rack keeps everything if set", 1, () =>
            {
                Settings.Survival = 1f; Clear();
                doomed = BuildRack(c + new IntVec3(-5, 0, -4), "NS_CellBasic");
                doomed.Contents.TryAdd(ThingMaker.MakeThing(ThingDefOf.Gold));
                doomed.TakeDamage(new DamageInfo(DamageDefOf.Bomb, 99999f));
            }, () => InLooseCells(ThingDefOf.Gold) == 1, () => $"{InLooseCells(ThingDefOf.Gold)}/1 gold"),
            new("capacity and power settings", 100, () => { Clear(); Settings.Reset(); Settings.Capacity = 2f; Settings.Power = 0.5f; NetworkSettings.Apply(); }, () => racks[0].Capacity == 20 && Math.Abs(RackWatts() - 50f) < 0.1f,
                () => $"capacity {racks[0].Capacity}, {RackWatts()} W"),
            new("lower capacity loses nothing", 100, () => { for (var i = 0; i < 15; i++) racks[0].Contents.TryAdd(ThingMaker.MakeThing(ThingDefOf.Gold), false); Settings.Reset(); NetworkSettings.Apply(); },
                () => racks[0].Contents.Count == 15 && racks[0].Capacity == 10 && !racks[0].HasRoomFor(ThingMaker.MakeThing(Steel)), () => $"{racks[0].Contents.Count} stacks in {racks[0].Capacity}"),
            new("solar flare ignored if turned off", 400, () =>
            {
                Clear(); StoreIn(0, Steel, 75); Settings.SolarFlares = false;
                Map.gameConditionManager.RegisterCondition(GameConditionMaker.MakeCondition(DefDatabase<GameConditionDef>.GetNamed("SolarFlare"), 5000));
            }, () => Map.gameConditionManager.ElectricityDisabled(Map) && racks.All(r => r.HaulSourceEnabled) && Counted(Steel) == 75, () => $"flare {Map.gameConditionManager.ElectricityDisabled(Map)}, racks open {racks.Count(r => r.HaulSourceEnabled)}, controller power on {((CompPowerTrader)controller!.PowerComp).PowerOn}", true),
            new("solar flare locks by default", 200, () => Settings.Reset(), () => racks.All(r => !r.HaulSourceEnabled), () => $"racks open {racks.Count(r => r.HaulSourceEnabled)}", true),
        ];
    }
}
