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

/// <summary>"wireless": relays and spacer cells. "raids": stolen cells and network faults.</summary>
public partial class SpikeTestComponent
{
    /// <summary>Raiders the test sent itself, which aren't removed as dangers.</summary>
    private readonly HashSet<Pawn> raiders = new();

    private List<Step> WirelessSteps()
    {
        var c = Map.Center;
        Building_StorageRack? far = null;
        Building_WirelessRelay? here = null, there = null, away = null;
        void Flick(Building b) => b.GetComp<CompFlickable>().DoFlick();
        string State() => $"far rack powered {far!.IsPowered()}, open {far.HaulSourceEnabled}, same network {far.Net == racks[0].Net}, game counts {Counted(Steel)} steel";

        return
        [
            new("a far rack without relays is locked", 1500, () =>
            {
                Clear();
                StoreIn(0, Steel, 20);
                far = BuildRack(c + new IntVec3(-16, 0, -4), "NS_CellSpacer");
                Build("VanometricPowerCell", c + new IntVec3(-18, 0, -4));
                var t = ThingMaker.MakeThing(Steel); t.stackCount = 60; far.Contents.TryAdd(t);
            }, () => far!.IsPowered() && racks[0].HaulSourceEnabled && !far.HaulSourceEnabled && Counted(Steel) == 20, State),
            new("two relays join it", 1500, () =>
            {
                there = (Building_WirelessRelay)Build("NS_WirelessRelay", c + new IntVec3(-16, 0, -3));
                here = (Building_WirelessRelay)Build("NS_WirelessRelay", c + new IntVec3(-2, 0, 1));
            }, () => far!.HaulSourceEnabled && far.Net == racks[0].Net && Counted(Steel) == 80, State),
            new("pawns use it from the usual terminal", 6000, () =>
            {
                foreach (var r in racks) r.Contents.ClearAndDestroyContents();
                foreach (var r in racks) r.GetStoreSettings().filter.SetAllow(ThingDefOf.WoodLog, false);
                Drop(ThingDefOf.WoodLog, 40, c + new IntVec3(3, 0, -6));
            }, () => far!.Contents.Where(t => t.def == ThingDefOf.WoodLog).Sum(t => t.stackCount) == 40, () => $"{far!.Contents.Where(t => t.def == ThingDefOf.WoodLog).Sum(t => t.stackCount)}/40 wood in the far rack"),
            new("another channel keeps them apart", 1, () => there!.Channel = 2, () => !far!.HaulSourceEnabled && racks[0].HaulSourceEnabled && far.Net != racks[0].Net, State),
            new("the same channel joins them again", 1, () => here!.Channel = 2, () => far!.HaulSourceEnabled, State),
            new("a relay without power", 200, () => Flick(here!), () => !far!.HaulSourceEnabled && racks[0].HaulSourceEnabled, State),
            new("power comes back", 1500, () => Flick(here!), () => far!.HaulSourceEnabled, State),
            new("EMP cuts the link", 200, () => there!.TakeDamage(new DamageInfo(DamageDefOf.EMP, 30f)), () => !far!.HaulSourceEnabled, State),
            new("until it wears off", 5000, () => { }, () => far!.HaulSourceEnabled, State),
            new("out of range", 1500, () =>
            {
                Build("VanometricPowerCell", c + new IntVec3(28, 0, 3));
                away = (Building_WirelessRelay)Build("NS_WirelessRelay", c + new IntVec3(27, 0, 1));
                away.Channel = 2;
            }, () => away!.IsPowered() && !away.Reaches(here!) && away.Net != here!.Net, () => $"powered {away!.IsPowered()}, distance {(away.Position - here!.Position).LengthHorizontal:F0}, range {here.Range}"),
            new("a relay in between extends it", 1500, () => { Build("VanometricPowerCell", c + new IntVec3(10, 0, 3)); ((Building_WirelessRelay)Build("NS_WirelessRelay", c + new IntVec3(9, 0, 3))).Channel = 2; },
                () => away!.Net == far!.Net, () => $"end to end {away!.Net == far!.Net}"),
            new("spacer cell", 1, () => { }, () => far!.Capacity == 80 && Math.Abs(((CompPowerTrader)far.PowerComp).PowerOutput + 250f) < 0.1f, () => $"{far!.Capacity} stacks, {-((CompPowerTrader)far.PowerComp).PowerOutput} W"),
            new("a destroyed relay", 1, () => there!.Destroy(DestroyMode.KillFinalize), () => !far!.HaulSourceEnabled, State),
        ];
    }

    private List<Step> RaidSteps()
    {
        var c = Map.Center;
        ThingDef gold = ThingDefOf.Gold;
        var spot = c + new IntVec3(-14, 0, -6);
        Building_StorageRack? open = null;
        Building_NetworkController? spare = null;
        Pawn? thief = null;
        var letters = 0;
        int steel = Steel.stackLimit * 12, rice = Rice.stackLimit * 12; // a mod can change these
        var incident = DefDatabase<IncidentDef>.GetNamed("NS_NetworkFault");
        IncidentParms Parms() => StorytellerUtility.DefaultParmsNow(incident.category, Map);
        DataGrid Grid() => Map.GetComponent<DataGrid>();
        Settings.Reset();

        void Fill()
        {
            Clear();
            foreach (var cell in open!.Cells.ToList()) { open.Uninstall(cell); cell.Destroy(); }
            open.Install(MakeCell("NS_CellBasic"));
            for (var i = 0; i < 3; i++) { var t = ThingMaker.MakeThing(gold); t.stackCount = 100; open.Contents.TryAdd(t, false); }
        }
        Pawn SendThief()
        {
            foreach (var p in crew) p.drafter.Drafted = false;
            var faction = Find.FactionManager.AllFactionsVisible.First(f => f.HostileTo(Faction.OfPlayer) && f.def.humanlikeFaction);
            var p2 = PawnGenerator.GeneratePawn(PawnKindDef.Named("Pirate"), faction);
            raiders.Add(p2);
            GenSpawn.Spawn(p2, spot + new IntVec3(-3, 0, 0), Map);
            LordMaker.MakeNewLord(faction, new LordJob_Steal(), Map, [p2]);
            return p2;
        }
        // The colonists would fight the raider, which isn't what this is about.
        void Hide() { foreach (var p in crew) { p.jobs.EndCurrentJob(JobCondition.InterruptForced, false); p.Position = c + new IntVec3(6, 0, 12); p.playerSettings.hostilityResponse = HostilityResponseMode.Ignore; p.drafter.Drafted = true; p.drafter.FireAtWill = false; } }

        return
        [
            new("an open rack", 1500, () =>
            {
                open = BuildRack(spot, "NS_CellBasic");
                Build("VanometricPowerCell", spot + new IntVec3(-1, 0, 2));
                Fill();
            }, () => open!.IsPowered(), () => $"powered {open!.IsPowered()}, best cell worth {CellTheft.Value(CellTheft.BestCell(open)!):F0}"),
            new("a thief leaves with a full cell", 8000, () => { Hide(); thief = SendThief(); },
                () => open!.Cells.Count == 0 && !thief!.Spawned && !Map.listerThings.AllThings.OfType<StorageCell>().Any(), () => $"cells left {open!.Cells.Count}, thief on map {thief!.Spawned}, job {thief.CurJobDef}, carries {thief.carryTracker?.CarriedThing?.LabelCap ?? "nothing"}"),
            new("a thief on the run", 5000, () => { Fill(); Hide(); thief = SendThief(); }, () => thief!.carryTracker.CarriedThing is StorageCell, () => $"job {thief!.CurJobDef}, carries {thief.carryTracker.CarriedThing?.LabelCap ?? "nothing"}"),
            new("a dead thief drops the cell and its items", 1, () => thief!.Kill(null), () => InLooseCells(gold) == 300, () => $"{InLooseCells(gold)}/300 gold in cells on the floor"),
            new("not if turned off", 6000, () => { Settings.Theft = false; Fill(); Hide(); thief = SendThief(); }, () => { if (!thief!.Spawned) return open!.Cells.Count == 1; return false; }, () => $"cells left {open!.Cells.Count}, thief on map {thief!.Spawned}, job {thief.CurJobDef}"),
            new("walls keep thieves out", 1, () =>
            {
                Settings.Reset(); Fill(); open!.Contents.ClearAndDestroyContents();
                for (var i = 0; i < 3; i++) StoreIn(0, gold, 300);
                thief = SendThief();
            }, () => !StealAIUtility.TryFindBestItemToSteal(racks[0].Position + new IntVec3(0, 0, -3), Map, 12f, out var item, thief) || item is not Building_StorageRack, () => "a walled-in rack isn't a target"),
            new("no faults in a small network", 1500, () =>
            {
                thief!.Destroy(); raiders.Clear();
                foreach (var p in crew) p.drafter.Drafted = false;
                Clear(); StoreIn(0, Steel, Steel.stackLimit * 5);
            }, () => racks[0].HaulSourceEnabled && !incident.Worker.CanFireNow(Parms()), () => $"can happen: {incident.Worker.CanFireNow(Parms())}"),
            new("faults in a larger one", 1, () =>
            {
                Clear(); foreach (var r in racks) while (r.Capacity < 30) r.Install(MakeCell("NS_CellBasic"));
                StoreIn(0, Steel, steel); StoreIn(1, Rice, rice);
                (c + new IntVec3(0, 0, 8)).GetEdifice(Map).Destroy(); // or nobody could get to the racks to fix them
            }, () => incident.Worker.CanFireNow(Parms()) && IncidentWorker_NetworkFault.Options(Map).Select(x => x.fault).Distinct().Count() == 3,
                () => $"can happen: {incident.Worker.CanFireNow(Parms())}, {string.Join(", ", IncidentWorker_NetworkFault.Options(Map).Select(x => x.fault).Distinct())}"),
            new("not if turned off", 1, () => Settings.Incidents = false, () => !incident.Worker.CanFireNow(Parms()), () => $"can happen: {incident.Worker.CanFireNow(Parms())}"),
            new("the incident starts one fault", 1, () =>
            {
                Settings.Reset();
                letters = Find.LetterStack.LettersListForReading.Count;
                foreach (var p in crew) p.workSettings.SetPriority(WorkTypeDefOf.Construction, 0);
                incident.Worker.TryExecute(Parms());
            }, () => Grid().Faulty.Count == 1 && Find.LetterStack.LettersListForReading.Count == letters + 1 && new Alert_NetworkFault().GetReport().active && !incident.Worker.CanFireNow(Parms()),
                () => $"{string.Join(", ", Grid().Faulty.Select(d => $"{d.def.label} {d.Fault}"))}, letter: {Find.LetterStack.LettersListForReading.LastOrDefault()?.Label}"),
            new("a corrupted rack is locked", 1, () => { foreach (var d in Grid().Faulty.ToList()) d.EndFault(); racks[0].StartFault(NetworkFault.Corrupted); },
                () => !racks[0].HaulSourceEnabled && racks[1].HaulSourceEnabled && racks[0].Contents.Count >= 11 && // a runaway terminal may have thrown one out before
                     Counted(Steel) == 0, () => $"game counts {Counted(Steel)} steel; {racks[0].GetInspectString().Replace("\n", " | ")}"),
            new("a colonist fixes it", 5000, () => { foreach (var p in crew) p.workSettings.SetPriority(WorkTypeDefOf.Construction, 1); }, () => racks[0].Fault == NetworkFault.None && racks[0].HaulSourceEnabled && Counted(Steel) == steel,
                () => $"fault {racks[0].Fault}, game counts {Counted(Steel)} steel"),
            new("a hacked controller", 1, () => { foreach (var p in crew) p.workSettings.SetPriority(WorkTypeDefOf.Construction, 0); controller!.StartFault(NetworkFault.Hacked); },
                () => racks.All(r => !r.HaulSourceEnabled), () => $"{racks.Count(r => r.HaulSourceEnabled)} racks open"),
            new("a spare controller takes over", 1500, () => spare = (Building_NetworkController)Build("NS_NetworkController", c + new IntVec3(2, 0, 5)), () => racks.All(r => r.HaulSourceEnabled) && spare!.Active,
                () => $"{racks.Count(r => r.HaulSourceEnabled)} racks open, spare active {spare!.Active}, joined {spare.Net == controller!.Net}"),
            new("faults pass by themselves", 400, () => AccessTools.Field(typeof(NetworkBuilding), "faultEnds").SetValue(controller, Find.TickManager.TicksGame + 50), () => controller!.Fault == NetworkFault.None && Grid().Faulty.Count == 0, () => $"fault {controller!.Fault}"),
            new("a runaway terminal", 3000, () =>
            {
                foreach (var p in crew) p.drafter.Drafted = true;
                terminals[0].StartFault(NetworkFault.Runaway);
            }, () => OnMap(Steel) + OnMap(Rice) >= 3 * Math.Min(Steel.stackLimit, Rice.stackLimit) && racks[0].HaulSourceEnabled, () => $"{OnMap(Steel)} steel and {OnMap(Rice)} rice on the floor, {InRack(Steel) + InRack(Rice)} stored"),
            new("fixed, and tidied up", 9000, () => { foreach (var p in crew) { p.drafter.Drafted = false; p.workSettings.SetPriority(WorkTypeDefOf.Construction, 1); } },
                () => terminals[0].Fault == NetworkFault.None && InRack(Steel) == steel && InRack(Rice) == rice, () => $"fault {terminals[0].Fault}, stored {InRack(Steel)}/{steel} steel and {InRack(Rice)}/{rice} rice"),
        ];
    }
}
