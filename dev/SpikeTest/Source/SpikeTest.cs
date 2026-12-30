using HarmonyLib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>Runs one stage at a time so pawns act through the game's normal AI, never by script.</summary>
public partial class SpikeTestComponent : GameComponent
{
    private const string SaveName = "NS_SpikeTest";
    private int stage;
    private int stageStart = -1;
    private int startMeals;
    private int lockedStacks;
    private string snapshot = "";
    private List<Building_StorageRack> racks = new();
    private List<Building_NetworkTerminal> terminals = new();
    private int errorsBefore;
    private Building? stove;
    private Building? spot;
    private bool loadedNow, finished;
    private string lastTrace = "";

    // The control run uses vanilla shelves, to tell our bugs apart from normal game behaviour.
    private static readonly string Scenario = Environment.GetEnvironmentVariable("NS_SPIKE_SCENARIO") ?? "storage";
    private static readonly bool Control = Scenario == "control";
    private static readonly bool Food = Scenario == "food";
    private static readonly bool Leisure = Scenario == "leisure";
    private static readonly bool Feeding = Scenario == "feeding";
    private Pawn A => Map.mapPawns.FreeColonists[0];
    private Pawn B => Map.mapPawns.FreeColonists[1];
    private int mealsBefore, medicineBefore;

    public SpikeTestComponent(Game game) { }

    public override void ExposeData()
    {
        Scribe_Values.Look(ref stage, "stage");
        Scribe_Values.Look(ref snapshot!, "snapshot", "");
        Scribe_Collections.Look(ref racks, "racks", LookMode.Reference);
        Scribe_Collections.Look(ref terminals, "terminals", LookMode.Reference);
        Scribe_References.Look(ref stove, "stove");
        Scribe_References.Look(ref spot, "spot");
    }

    public override void LoadedGame() => loadedNow = true;

    private static string ResultPath => Path.Combine(GenFilePaths.SaveDataFolderPath, "spike-result.txt");
    internal static void Out(string s) { Log.Message("[SpikeTest] " + s); File.AppendAllText(ResultPath, s + "\n"); }
    private static void Check(string name, bool ok, string detail) => Out($"{(ok ? "PASS" : "FAIL")} {name}: {detail}");

    private Map Map => Find.CurrentMap;
    private IEnumerable<Thing> Stored => racks.SelectMany(x => x.Contents);
    private int InRack(ThingDef d) => Stored.Where(t => t.def == d).Sum(t => t.stackCount);
    private int OnMap(ThingDef d) => Map.listerThings.ThingsOfDef(d).Sum(t => t.stackCount);
    private int Counted(ThingDef d) { Map.resourceCounter.UpdateResourceCounts(); return Map.resourceCounter.GetCount(d); }
    private static ThingDef D(string n) => DefDatabase<ThingDef>.GetNamed(n);
    // More steel than one rack can hold, so it has to spill into the second.
    private static int SteelAmount => Control ? 150 : 900;
    private const int RiceAmount = 200;
    private static ThingDef Rice => D("RawRice");
    private static ThingDef Meal => ThingDefOf.MealSimple;
    private static ThingDef Club => D("MeleeWeapon_Club");
    private int Waited => Find.TickManager.TicksGame - stageStart;
    private void Next() { stage++; stageStart = -1; }

    private string Describe() => string.Join("; ", Stored.Select(t =>
        $"{t.ThingID} x{t.stackCount} hp{t.HitPoints} {(t.TryGetQuality(out var q) ? q.ToString() : "-")} rot{t.TryGetComp<CompRottable>()?.RotProgress ?? 0:F0}").OrderBy(s => s));

    public override void GameComponentUpdate()
    {
        if (finished || Current.ProgramState != ProgramState.Playing || Map == null || LongEventHandler.AnyEventNowOrWaiting) return;
        try
        {
            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            // Wait until the devices have power before taking pictures.
            if (Scenario == "look" && stage > 0 && (lookFrames > 0 || StorageNetwork.Racks(terminals[0]).Count() == 2)) { Look(); return; }
            if (ColonistListWatch.MainThread == 0)
            {
                ColonistListWatch.MainThread = Environment.CurrentManagedThreadId;
                new HarmonyLib.Harmony("NetworkedStockpiles.SpikeTest").PatchAll(typeof(ColonistListWatch).Assembly);
            }
            for (var i = 0; i < 1000 && !finished; i++)
            {
                if (stageStart < 0) stageStart = Find.TickManager.TicksGame;
                if (Find.TickManager.TicksGame % 100 == 0 || Waited == 0)
                {
                    var before = stage;
                    if (stage > 0) { RemoveDangers(); WatchBuildings(); WatchCrew(); }
                    RunStage();
                    if (stage != before) return;
                }
                Find.TickManager.DoSingleTick();
                if (stage is 2 or 3 or 100) TraceMeals();
                if (Find.TickManager.TicksGame % 250 == 0 && !Food && !Leisure && !Feeding && keepFit) KeepPawnsFit();
            }
        }
        catch (Exception e) { Out("FAIL exception in stage " + stage + ": " + e); Finish(); }
    }

    private int Held(ThingDef d, bool inventory) => Map.mapPawns.FreeColonistsSpawned.Sum(p =>
        (inventory ? p.inventory.innerContainer : p.carryTracker.innerContainer).Where(t => t.def == d).Sum(t => t.stackCount));

    private void TraceMeals()
    {
        var now = $"rack {InRack(Meal)}, map {OnMap(Meal)}, hands {Held(Meal, false)}, inventory {Held(Meal, true)}, game counts {Map.resourceCounter.GetCount(Meal)}";
        if (now == lastTrace) return;
        lastTrace = now;
        Out($"TRACE tick {Waited}: meals in {now}");
    }

    /// <summary>What each colonist is doing and thinks of a stored meal, to explain a failed check.</summary>
    private static bool watching;

    /// <summary>Records what removed a rack or terminal, because then the test itself is no longer valid.</summary>
    private void WatchBuildings()
    {
        if (watching) return;
        watching = true;
        new HarmonyLib.Harmony("esaiaswestberg.networkedstockpiles.spiketest").Patch(
            HarmonyLib.AccessTools.Method(typeof(Building), nameof(Building.DeSpawn)),
            new HarmonyLib.HarmonyMethod(typeof(SpikeTestComponent), nameof(BeforeDeSpawn)));
    }

    private static void BeforeDeSpawn(Building __instance, DestroyMode mode)
    {
        if (__instance is not (Building_StorageRack or Building_NetworkTerminal)) return;
        Out($"WATCH {__instance.def.defName} at {__instance.Position} removed ({mode}, {__instance.HitPoints} hit points): "
            + string.Join(" < ", new System.Diagnostics.StackTrace().GetFrames().Skip(2).Take(12).Select(f => $"{f.GetMethod()?.DeclaringType?.Name}.{f.GetMethod()?.Name}")));
    }

    private void ExplainNetwork()
    {
        foreach (var b in racks.Cast<Building>().Concat(terminals))
            Out($"WHY {b.def.defName} at {b.Position}: spawned {b.Spawned}, faction {b.Faction}, powered {b.IsPowered()}, on {b.GetComp<CompPowerTrader>()?.PowerOn}, switch {b.GetComp<CompFlickable>()?.SwitchIsOn}, broken {b.GetComp<CompBreakdownable>()?.BrokenDown}, "
                + $"net gain {b.PowerComp?.PowerNet?.CurrentEnergyGainRate()}, reachable by {crew.Count(p => p.Spawned && p.CanReach(b, PathEndMode.Touch, Danger.Deadly))}");
        Out($"WHY conditions: {string.Join(",", Map.gameConditionManager.ActiveConditions.Select(x => x.def.defName))}; steel on the map {OnMap(ThingDefOf.Steel)}, forbidden {Map.listerThings.ThingsOfDef(ThingDefOf.Steel).Count(t => t.IsForbidden(Faction.OfPlayer))}, "
            + $"waiting to be hauled {Map.listerHaulables.ThingsPotentiallyNeedingHauling().Count}, center {Map.Center}, biome {Map.Biome.defName}");
        foreach (var p in crew)
            Out($"WHY {p.LabelShort}: drafted {p.Drafted}, hauling priority {p.workSettings?.GetPriority(WorkTypeDefOf.Hauling)}, hauling disabled {p.WorkTypeIsDisabled(WorkTypeDefOf.Hauling)}, area {p.playerSettings?.AreaRestrictionInPawnCurrentMap?.Label}, schedule {p.timetable?.CurrentAssignment?.defName}, needs {string.Join(",", p.needs.AllNeeds.Select(n => $"{n.def.defName} {n.CurLevelPercentage:P0}"))}");
        Explain();
    }

    private readonly Dictionary<Pawn, string> condition = new();

    /// <summary>Notes when a colonist is hurt, disappears or loses control, because later results then mean nothing.</summary>
    private void WatchCrew()
    {
        foreach (var p in crew)
        {
            var now = p.Dead ? "dead" : p.Destroyed ? "destroyed" : p.Downed ? "downed" : p.MentalStateDef?.defName ?? (p.MapHeld == null ? "gone from the map" : "fine");
            if (condition.TryGetValue(p, out var before) ? before == now : now == "fine") continue;
            condition[p] = now;
            var others = Map.mapPawns.AllPawnsSpawned.Where(x => !crew.Contains(x) && x.Position.InHorDistOf(Map.Center, 40)).Select(x => $"{x.LabelShort} ({x.Faction?.Name ?? "wild"}, {x.MentalStateDef?.defName ?? "calm"})");
            Out($"WATCH stage {stage}, after {Waited} ticks: {p.LabelShort} is {now}, held by {p.ParentHolder}, faction {p.Faction}, health {string.Join(",", p.health.hediffSet.hediffs.Select(h => h.def.defName))}, nearby: {string.Join("; ", others.Take(12))}");
            foreach (var l in Find.Archive.ArchivablesListForReading.TakeLast(6)) Out($"WATCH message: {l.ArchivedLabel}");
        }
    }

    private void Explain()
    {
        foreach (var p in crew)
        {
            var meal = Stored.FirstOrDefault(t => t.def == Meal);
            var thoughts = meal == null ? "" : string.Join(",", FoodUtility.ThoughtsFromIngesting(p, meal, Meal).Select(t => t.thought.defName));
            Out($"WHY {p.LabelShort}: spawned {p.Spawned} at {p.PositionHeld}, held by {p.ParentHolder}, faction {p.Faction}, host {p.HostFaction}, destroyed {p.Destroyed}, dead {p.Dead}, downed {p.Downed}, mental {p.MentalStateDef}, job {p.CurJob?.def} on {p.CurJob?.targetA}, "
                + $"traits {string.Join(",", p.story.traits.allTraits.Select(t => t.Label))}, meal thoughts [{thoughts}], "
                + $"doctor {p.workSettings?.GetPriority(WorkTypeDefOf.Doctor)}, health {string.Join(",", p.health.hediffSet.hediffs.Select(h => h.def.defName))}");
        }
        foreach (var l in Find.Archive.ArchivablesListForReading.Skip(Math.Max(0, Find.Archive.ArchivablesListForReading.Count - 6))) Out($"WHY message: {l.ArchivedLabel}");
    }

    private bool packingProbed;
    private readonly List<Pawn> crew = new();

    /// <summary>Asks the game whether random colonists would pack a meal, from the racks and then from a stockpile.</summary>
    private void ProbePacking()
    {
        var giver = new JobGiver_PackFood();
        var decide = HarmonyLib.AccessTools.Method(typeof(JobGiver_PackFood), "TryGiveJob");
        var zone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, Map.zoneManager);
        Map.zoneManager.RegisterZone(zone);
        var spots = Enumerable.Range(-2, 5).Select(x => Map.Center + new IntVec3(x, 0, -6)).ToList();
        foreach (var cell in spots) zone.AddCell(cell);
        // A colonist fetching a meal claims the whole stack, and nobody else would pack from it. Stack mods leave just one stack.
        bool StrangerPacks()
        {
            var p = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
            GenSpawn.Spawn(p, Map.Center + new IntVec3(2, 0, -3), Map);
            var packs = decide.Invoke(giver, [p]) != null;
            p.Destroy();
            return packs;
        }
        var claims = string.Join(", ", Stored.Where(t => t.def == Meal).Select(t => $"{t.stackCount} meals claimed by {Map.reservationManager.FirstRespectedReserver(t, A)?.LabelShort ?? "nobody"}"));
        var before = StrangerPacks();
        foreach (var p in crew) p.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
        Out($"INFO {claims}. A new colonist would pack: {before}, and with everyone else idle: {StrangerPacks()}");
        int fromRack = 0, fromStockpile = 0, differ = 0;
        for (var i = 0; i < 20; i++)
        {
            var p = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
            GenSpawn.Spawn(p, Map.Center + new IntVec3(2, 0, -3), Map);
            var rack = decide.Invoke(giver, [p]) != null;
            var moved = racks.SelectMany(x => x.Contents.Where(t => t.def == Meal).Select(t => (x, t))).ToList();
            for (var k = 0; k < moved.Count; k++)
            {
                moved[k].x.Contents.Remove(moved[k].t);
                GenSpawn.Spawn(moved[k].t, spots[k], Map);
            }
            Map.resourceCounter.UpdateResourceCounts();
            var stockpile = decide.Invoke(giver, [p]) != null;
            foreach (var (x, t) in moved) { t.DeSpawn(); x.Contents.TryAdd(t, false); }
            Map.resourceCounter.UpdateResourceCounts();
            if (rack) fromRack++;
            if (stockpile) fromStockpile++;
            if (rack != stockpile) differ++;
            p.Destroy();
        }
        Check("packing decision matches stockpile", differ == 0 && fromRack > 0, $"{fromRack} of 20 random colonists would pack from racks, {fromStockpile} from a stockpile");
        zone.Delete();
    }

    private void KeepPawnsFit()
    {
        foreach (var p in Map.mapPawns.FreeColonistsSpawned)
            foreach (var n in p.needs.AllNeeds) n.CurLevelPercentage = 1f;
    }

    private Building Build(string def, IntVec3 at)
    {
        var d = D(def);
        var b = (Building)ThingMaker.MakeThing(d, d.MadeFromStuff ? ThingDefOf.Steel : null);
        b.SetFactionDirect(Faction.OfPlayer);
        return (Building)GenSpawn.Spawn(b, at, Map, Rot4.North);
    }

    private Building_NetworkController? controller;
    private IntVec3 ControllerSpot => Map.Center + new IntVec3(4, 0, 6);

    private void Cable(params (int x, int z)[] cells)
    {
        foreach (var (x, z) in cells) Build("NS_DataCable", Map.Center + new IntVec3(x, 0, z));
    }

    private static StorageCell MakeCell(string def) => (StorageCell)ThingMaker.MakeThing(D(def));

    private Building_StorageRack BuildRack(IntVec3 at, params string[] cells)
    {
        var rack = (Building_StorageRack)Build("NS_StorageRack", at);
        foreach (var cell in cells)
            if (!rack.Install(MakeCell(cell))) throw new Exception($"no slot for {cell}");
        return rack;
    }

    private void Drop(ThingDef d, int n, IntVec3 near)
    {
        while (n > 0)
        {
            var t = ThingMaker.MakeThing(d);
            t.stackCount = Math.Min(n, d.stackLimit); n -= t.stackCount;
            GenPlace.TryPlaceThing(t, near, Map, ThingPlaceMode.Near, out var placed);
            placed.SetForbidden(false, false);
        }
    }

    private static Bill_Production AddBill(Building bench, string recipe, int target)
    {
        var bill = (Bill_Production)DefDatabase<RecipeDef>.GetNamed(recipe).MakeNewBill();
        bill.repeatMode = BillRepeatModeDefOf.TargetCount;
        bill.targetCount = target;
        ((IBillGiver)bench).BillStack.AddBill(bill);
        return bill;
    }

    private void Setup()
    {
        File.WriteAllText(ResultPath, "");
        // Ends random events so raids and weather can't change the result.
        Find.Storyteller.def = DefDatabase<StorytellerDef>.AllDefs.First();
        Find.Storyteller.storytellerComps.Clear();
        var c = Map.Center;
        foreach (var p in Map.mapPawns.AllPawnsSpawned.ToList()) p.Destroy();
        foreach (var t in Map.listerThings.AllThings.Where(t => t.def.category == ThingCategory.Item).ToList()) t.Destroy();
        foreach (var cell in CellRect.CenteredOn(c, 14))
        {
            foreach (var t in cell.GetThingList(Map).ToList()) if (t.def.destroyable) t.Destroy();
            Map.terrainGrid.SetTerrain(cell, TerrainDefOf.Concrete);
            Map.roofGrid.SetRoof(cell, null);
            Map.areaManager.Home[cell] = true;
        }
        // Side by side, so they are one power grid. One is not enough for the network and a workbench.
        for (var x = 0; x < 3; x++) Build("VanometricPowerCell", c + new IntVec3(x, 0, 4));
        if (Control) for (var i = 0; i < 4; i++) Build("Shelf", c + new IntVec3(0, 0, i - 2));
        else
        {
            // Two racks, completely bricked in. Pawns can only get at them through a terminal.
            for (var i = 0; i < 2; i++) racks.Add(BuildRack(c + new IntVec3(i, 0, 9), "NS_CellBasic"));
            controller = (Building_NetworkController)Build("NS_NetworkController", ControllerSpot);
            foreach (var cell in new CellRect(c.x - 1, c.z + 8, 4, 3).EdgeCells) Build("Wall", cell);
            terminals.Add((Building_NetworkTerminal)Build("NS_NetworkTerminal", c));
            terminals.Add((Building_NetworkTerminal)Build("NS_NetworkTerminal", c + new IntVec3(4, 0, 3)));
        }
        if (!Control)
        {
            // From the racks, under their wall, past the controller and to both terminals. Then a branch for later racks.
            Cable((1, 8), (1, 7), (2, 7), (3, 7), (3, 6), (3, 5), (3, 4), (3, 3), (3, 2), (3, 1), (3, 0), (2, 0), (1, 0));
            Cable((-1, 0), (-1, 1), (-1, 2), (-1, 3), (-1, 4), (-2, 4), (-3, 4), (-4, 4), (-4, 5));
        }
        stove = Build("ElectricStove", c + new IntVec3(5, 0, 0));
        spot = Build("CraftingSpot", c + new IntVec3(-5, 0, 0));
        for (var made = 0; made < 2;)
        {
            var p = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
            if (DefDatabase<WorkTypeDef>.AllDefs.Any(w => p.WorkTypeIsDisabled(w)) || p.health.hediffSet.hediffs.Count > 0) continue;
            if (Leisure && p.story.traits.HasTrait(TraitDefOf.DrugDesire)) continue; // teetotalers would refuse
            GenSpawn.Spawn(p, c + new IntVec3(made, 0, -3), Map);
            p.workSettings.EnableAndInitialize();
            foreach (var w in DefDatabase<WorkTypeDef>.AllDefs)
                p.workSettings.SetPriority(w, w.defName is "Doctor" or "Hauling" or "Cooking" or "Smithing" or "Crafting" ? 3 : 0);
            p.skills.GetSkill(SkillDefOf.Cooking).Level = 10;
            for (var h = 0; h < 24; h++) p.timetable.SetAssignment(h, TimeAssignmentDefOf.Work);
            crew.Add(p);
            made++;
        }
        if (Leisure) { SetupLeisure(); return; }
        if (Feeding) { SetupFeeding(); return; }
        if (Scenario == "look") return;
        if (Listed) { SetupSteps(); return; }
        if (Food)
        {
            // Random beliefs about meat or cannibalism stop a colony packing these meals at all, which is correct but not tested here.
            var ideo = Faction.OfPlayer.ideos?.PrimaryIdeo;
            foreach (var x in ideo?.PreceptsListForReading.Where(x => x.def.issue?.defName is "MeatEating" or "Cannibalism").ToList() ?? [])
            {
                Out($"INFO removed this colony's belief {x.def.defName}");
                ideo!.RemovePrecept(x);
            }
            Store(Meal, 30);
            Store(ThingDefOf.MedicineIndustrial, 10);
            Out("Racks stocked with 30 meals and 10 medicine");
            return;
        }
        Drop(ThingDefOf.Steel, SteelAmount, c + new IntVec3(-3, 0, -7));
        Drop(Rice, RiceAmount, c + new IntVec3(3, 0, -7));
        Out($"Map ready, mods: {string.Join(", ", ModsConfig.ActiveModsInLoadOrder.Select(m => m.PackageId))}");
    }

    private void RunStage()
    {
        switch (stage)
        {
            case 0:
                Setup(); Next();
                if (Leisure) stage = 300;
                if (Feeding) stage = 400;
                if (Listed) stage = 500;
                if (Food)
                {
                    A.needs.food.CurLevelPercentage = B.needs.food.CurLevelPercentage = 0.15f;
                    stage = 200;
                }
                if (Control) { AddBill(stove!, "CookMealSimple", 3); stage = 100; }
                break;

            case 300: RunLeisure(); break;
            case >= 500: RunSteps(); break;
            case >= 400: RunFeeding(); break;
            case 301: CheckLocked(crew[0]); break;

            case 200: // Hungry pawns eat.
                Rested();
                if ((A.needs.food.CurLevelPercentage < 0.6f || B.needs.food.CurLevelPercentage < 0.6f) && Waited < 6000) return;
                Check("eat from racks", A.needs.food.CurLevelPercentage >= 0.6f && B.needs.food.CurLevelPercentage >= 0.6f,
                    $"food levels {A.needs.food.CurLevelPercentage:P0} and {B.needs.food.CurLevelPercentage:P0} after {Waited} ticks, {InRack(Meal)}/30 meals left");
                StartParty();
                Next(); stage = 205; break;

            case 205: if (PartyDone()) { Next(); stage = 201; } break;

            case 201: // Pawns pack a meal to carry.
                if (!packingProbed) { packingProbed = true; ProbePacking(); }
                Rested();
                foreach (var p in Map.mapPawns.FreeColonists) p.needs.food.CurLevelPercentage = 0.9f;
                if (Held(Meal, true) < 2 && Waited < 6000) return;
                Check("pack meals from racks", Held(Meal, true) >= 2, $"{Held(Meal, true)} meals in pockets after {Waited} ticks");
                if (Held(Meal, true) < 2) Explain();
                var bed = (Building_Bed)Build("Bed", Map.Center + new IntVec3(-3, 0, -3));
                bed.Medical = true;
                EmptyPockets(A); EmptyPockets(B);
                HealthUtility.DamageLegsUntilIncapableOfMoving(B, false);
                B.needs.food.CurLevelPercentage = 0.1f;
                mealsBefore = InRack(Meal); medicineBefore = InRack(ThingDefOf.MedicineIndustrial);
                Out($"INFO patient downed: {B.Downed}, injuries to tend: {B.health.HasHediffsNeedingTend()}");
                Next(); stage = 202; break;

            case 202: // A doctor rescues, tends with stored medicine and feeds a stored meal.
                Rested();
                A.needs.food.CurLevelPercentage = 0.9f;
                EmptyPockets(A);
                var used = medicineBefore - InRack(ThingDefOf.MedicineIndustrial);
                var tended = B.health.hediffSet.hediffs.Any(h => h.IsTended()) || !B.health.HasHediffsNeedingTend();
                var fed = B.needs.food.CurLevelPercentage > 0.5f;
                if (!(tended && fed && used > 0) && Waited < 12000) return;
                Check("tend with stored medicine", tended && used > 0, $"tended: {tended}, medicine used from racks: {used}");
                if (!tended || used == 0) Explain();
                Check("feed patient from racks", fed, $"patient's food level {B.needs.food.CurLevelPercentage:P0} after {Waited} ticks, alive: {!B.Dead}");
                foreach (var t in terminals) t.GetComp<CompFlickable>().DoFlick();
                Next(); stage = 203; break;

            case 203: // Give jobs under way time to end before measuring.
                if (Waited < 600) return;
                EmptyPockets(A);
                A.needs.food.CurLevelPercentage = 0.1f;
                mealsBefore = InRack(Meal);
                Next(); stage = 204; break;

            case 204:
                Rested();
                if (Waited < 1500) return;
                Check("no party meal without a terminal", PartyMeal(A, terminals[0].Position) == null, "all terminals are off");
                Check("no food without a terminal", InRack(Meal) == mealsBefore, $"{mealsBefore} meals before and {InRack(Meal)} after with a hungry pawn");
                Check("no errors in log", Errors == 0, $"{Errors} errors. {ErrorMessages.FirstOrDefault()?.text}");
                Finish(); break;

            case 100:
                if (Waited < 5000) return;
                Out($"INFO vanilla shelves: {OnMap(Meal)} meals on shelves or ground, {Held(Meal, true)} in pawn inventories (target 3) after {Waited} ticks");
                Finish(); break;

            case 1: // Deposit through normal hauling.
                var done = InRack(ThingDefOf.Steel) == SteelAmount && InRack(Rice) == RiceAmount;
                if (!done && Waited < 20000) return;
                if (!Map.mapPawns.FreeColonistsSpawned.Any()) { Out($"WHY nobody is left after {Waited} ticks"); Explain(); }
                var pawn = Map.mapPawns.FreeColonistsSpawned.First();
                Check("racks walled off", racks.All(x => !pawn.CanReach(x, PathEndMode.Touch, Danger.Deadly)), "no pawn can reach a rack");
                Check("deposit at terminal", done, $"racks hold {InRack(ThingDefOf.Steel)}/{SteelAmount} steel and {InRack(Rice)}/{RiceAmount} rice after {Waited} ticks; stacks per rack {string.Join("+", racks.Select(x => x.Contents.Count))}");
                if (!done) ExplainNetwork();
                Check("resource count", Counted(ThingDefOf.Steel) == InRack(ThingDefOf.Steel), $"game counts {Counted(ThingDefOf.Steel)} steel");
                Map.wealthWatcher.ForceRecount();
                var worth = Stored.Sum(t => t.MarketValue * t.stackCount);
                var all = racks.ToDictionary(x => x, x => x.Contents.ToList());
                var w0 = Map.wealthWatcher.WealthItems;
                foreach (var (x, list) in all) foreach (var t in list) x.Contents.Remove(t);
                Map.wealthWatcher.ForceRecount();
                Check("wealth counted once", Mathf.Abs(w0 - Map.wealthWatcher.WealthItems - worth) < 1f, $"contents worth {worth:F0}, emptying the racks lowers item wealth by {w0 - Map.wealthWatcher.WealthItems:F0}");
                foreach (var (x, list) in all) foreach (var t in list) x.Contents.TryAdd(t, false);
                var sell = new Pawn_TraderTracker(pawn).ColonyThingsWillingToBuy(pawn).ToList();
                Check("visitor trade sees racks", Stored.All(sell.Contains), $"{Stored.Count(sell.Contains)}/{Stored.Count()} stacks offered");
                AddBill(stove!, "CookMealSimple", 3);
                AddBill(spot!, "Make_MeleeWeapon_Club", 1);
                Next(); break;

            case 2: // Bills use rack contents, products come back, targets stop the work.
                var made = InRack(Meal) >= 3 && InRack(Club) >= 1;
                if (!made && Waited < 30000) return;
                Check("bills use rack", made, $"rack holds {InRack(Meal)} meals and {InRack(Club)} clubs after {Waited} ticks; steel left {InRack(ThingDefOf.Steel)}, rice left {InRack(Rice)}");
                Next(); break;

            case 3: // Targets must not be overshot.
                if (Waited < 3000) return;
                var meals = InRack(Meal) + OnMap(Meal);
                var clubs = InRack(Club) + OnMap(Club);
                Check("targets respected", meals == 3 && clubs == 1, $"{meals} meals (target 3), {clubs} clubs (target 1) after another {Waited} ticks");
                terminals[1].GetComp<CompFlickable>().DoFlick();
                Target(5);
                Next(); break;

            case 4: // One terminal is off: the other must be enough.
                if ((InRack(Meal) < 5 && Waited < 8000) || Waited < 200) return;
                Check("one terminal is enough", InRack(Meal) == 5, $"{InRack(Meal)} meals (target 5) with one terminal off");
                terminals[0].GetComp<CompFlickable>().DoFlick();
                Target(7);
                lockedStacks = Stored.Sum(t => t.stackCount);
                Drop(ThingDefOf.WoodLog, 20, Map.Center + new IntVec3(3, 0, -7));
                Next(); break;

            case 5: // All terminals off: nothing in or out, though the racks have power.
                if (Waited < 2000) return;
                var now = Stored.Sum(t => t.stackCount);
                Check("locked without a terminal", now == lockedStacks && OnMap(ThingDefOf.WoodLog) == 20, $"{lockedStacks} items before, {now} after; {OnMap(ThingDefOf.WoodLog)}/20 wood still outside");
                foreach (var t in terminals) t.GetComp<CompFlickable>().DoFlick();
                Next(); stage = 50; break;

            case 50:
                var resumed = InRack(Meal) >= 7 && InRack(ThingDefOf.WoodLog) == 20;
                if (!resumed && Waited < 10000) return;
                Check("resumes", resumed, $"{InRack(Meal)} meals (target 7), {InRack(ThingDefOf.WoodLog)}/20 wood");
                var looseCell = MakeCell("NS_CellBasic");
                var gold = ThingMaker.MakeThing(ThingDefOf.Gold); gold.stackCount = 7;
                looseCell.Contents.TryAdd(gold);
                GenPlace.TryPlaceThing(looseCell, Map.Center + new IntVec3(-8, 0, -8), Map, ThingPlaceMode.Near);
                // A half-made shirt has to stay linked to its bill and its tailor.
                var table = Build("HandTailoringBench", Map.Center + new IntVec3(-7, 0, 1));
                var shirtBill = AddShirtBill(table);
                shirtBill.suspended = true;
                var halfMade = (UnfinishedThing)ThingMaker.MakeThing(shirtBill.recipe.unfinishedThingDef, ThingDefOf.Cloth);
                halfMade.Creator = Map.mapPawns.FreeColonistsSpawned.First();
                halfMade.ingredients = [ThingMaker.MakeThing(ThingDefOf.Cloth)];
                halfMade.BoundBill = shirtBill;
                halfMade.workLeft = 500f;
                if (!racks[1].Contents.TryAdd(halfMade) && !racks[0].Contents.TryAdd(halfMade)) Out("FAIL no room for the half-made shirt");
                snapshot = Describe();
                controller!.Records.Sample(new() { [Rice] = 12 }); controller.Records.Sample(new() { [Rice] = 34 });
                NetworkRecords.Set(controller.Records.Reserves, ThingDefOf.Gold, 5); NetworkRecords.Set(controller.Records.Warnings, ThingDefOf.Gold, 6);
                terminals[0].Eject(ThingDefOf.Uranium, null, 8);
                Drop(ThingDefOf.Jade, 5, terminals[0].Position);
                Map.GetComponent<DataGrid>().KeepOut(Map.listerThings.ThingsOfDef(ThingDefOf.Jade).Single());
                Next(); stage = 6; loadedNow = false;
                ((Building_WirelessRelay)Build("NS_WirelessRelay", Map.Center + new IntVec3(9, 0, 9))).Channel = 3;
                terminals[1].StartFault(NetworkFault.Runaway);
                var kitchen = (Building_Machine)Build("NS_AutoKitchen", Map.Center + new IntVec3(12, 0, 9));
                kitchen.InstallModule();
                AddBill(kitchen, "CookMealSimple", 7);
                AccessTools.Field(typeof(Building_Machine), "recipe").SetValue(kitchen, kitchen.BillStack[0].recipe);
                AccessTools.Field(typeof(Building_Machine), "bill").SetValue(kitchen, kitchen.BillStack[0]);
                AccessTools.Field(typeof(Building_Machine), "workLeft").SetValue(kitchen, 123f);
                var inside = ThingMaker.MakeThing(Rice); inside.stackCount = 10;
                kitchen.GetDirectlyHeldThings().TryAdd(inside);
                var processor = (Building_CraftingProcessor)Build("NS_CraftingProcessor", Map.Center + new IntVec3(15, 0, 9));
                var craft = processor.Order(Meal, null, 5); craft.Made = 2;
                AccessTools.Field(typeof(Building_Machine), "plannedBy").SetValue(kitchen, processor);
                AccessTools.Field(typeof(Building_Machine), "plannedOrder").SetValue(kitchen, craft.Id);
                var dock = (Building_DroneDock)Build("NS_DroneDock", Map.Center + new IntVec3(9, 0, -9));
                Drop(ThingDefOf.Plasteel, 7, dock.Position + new IntVec3(-3, 0, 0));
                AccessTools.Method(typeof(Building_DroneDock), "Launch").Invoke(dock, [dock.Docked[0]]);
                var plasteel = Map.listerThings.ThingsOfDef(ThingDefOf.Plasteel).Single();
                dock.Flying[0].StartCollecting(plasteel, dock.Flying[0].PathTo(dock.Position, Map, plasteel)!);
                var load = ThingMaker.MakeThing(ThingDefOf.Uranium); load.stackCount = 3;
                dock.Flying[0].Cargo.TryAdd(load);
                dock.Collects = false;
                var links = new[] { 0, 3 }.Select(x => (Building_QuantumLink)Build("NS_QuantumLink", Map.Center + new IntVec3(x, 0, -12))).ToArray();
                links[0].ConnectTo(links[1]); links[0].Keep[ThingDefOf.Gold] = 9; links[1].Requests[ThingDefOf.Jade] = 4;
                GameDataSaveLoader.SaveGame(SaveName);
                GameDataSaveLoader.LoadGame(SaveName);
                break;

            case 6: // Same contents after a real save and load.
                if (!loadedNow) return;
                var loose = Map.listerThings.AllThings.OfType<StorageCell>().FirstOrDefault();
                Check("cells after loading", racks.All(r => r.Cells.Count == 1 && r.Capacity == 10 && r.Cells[0].Claimed.Count == r.Contents.Count && r.Contents.All(r.Cells[0].Claimed.Contains))
                    && loose is { Contents.Count: 1 } && loose.Contents[0].stackCount == 7,
                    $"stacks and claimed per rack {string.Join(", ", racks.Select(r => $"{r.Contents.Count}/{r.Capacity} claimed {r.Cells.Sum(x => x.Claimed.Count)}"))}; loose cell holds {loose?.Contents.ContentsString}");
                var records = Map.listerBuildings.AllBuildingsColonistOfClass<Building_NetworkController>().Single().Records;
                var jade = Map.listerThings.ThingsOfDef(ThingDefOf.Jade).SingleOrDefault();
                var relay = Map.listerBuildings.AllBuildingsColonistOfClass<Building_WirelessRelay>().Single();
                Check("faults and channels after loading", terminals[1].Fault == NetworkFault.Runaway && relay.Channel == 3 && Map.GetComponent<DataGrid>().Faulty.Single() == terminals[1],
                    $"fault {terminals[1].Fault}, channel {relay.Channel}");
                foreach (var d in Map.GetComponent<DataGrid>().Faulty.ToList()) d.EndFault();
                var machine = Map.listerBuildings.AllBuildingsColonistOfClass<Building_Machine>().Single();
                Check("a machine after loading", machine.HasModule && machine.IsMaking && machine.BillStack.Count == 1 && ((Bill_Production)machine.BillStack[0]).targetCount == 7
                    && AccessTools.Field(typeof(Building_Machine), "bill").GetValue(machine) == machine.BillStack[0] && machine.GetDirectlyHeldThings().Single().stackCount == 10
                    && (float)AccessTools.Field(typeof(Building_Machine), "workLeft").GetValue(machine) == 123f, machine.GetInspectString().Replace("\n", " | "));
                var orders = Map.listerBuildings.AllBuildingsColonistOfClass<Building_CraftingProcessor>().Single();
                Check("an order after loading", orders.Orders.Single() is { Count: 5, Made: 2 } kept && kept.Product == Meal && machine.PlannedBy == orders && orders.WorkingOn(kept).Single() == machine, orders.GetInspectString().Replace("\n", " | "));
                orders.Destroy();
                var home = Map.listerBuildings.AllBuildingsColonistOfClass<Building_DroneDock>().Single();
                Check("drones after loading", home.Docked.Count == 1 && home.Flying.Single() is { Target: { } to } flyer && to.def == ThingDefOf.Plasteel && flyer.Dock == home && flyer.Cargo.TotalStackCountOfDef(ThingDefOf.Uranium) == 3 && !home.Collects,
                    $"{home.Docked.Count} docked, {home.Flying.Count} flying");
                var pair = Map.listerBuildings.AllBuildingsColonistOfClass<Building_QuantumLink>().ToList();
                Check("quantum links after loading", pair.Count == 2 && pair[0].Partner == pair[1] && pair[1].Partner == pair[0] && pair.Sum(l => l.Keep.GetValueOrDefault(ThingDefOf.Gold)) == 9 && pair.Sum(l => l.Requests.GetValueOrDefault(ThingDefOf.Jade)) == 4, $"{pair.Count} links");
                foreach (var l in pair) l.Destroy();
                home.Flying[0].Cargo.ClearAndDestroyContents(); home.Destroy();
                foreach (var t in Map.listerThings.ThingsOfDef(ThingDefOf.Plasteel).ToList()) t.Destroy();
                machine.Destroy();
                Check("network settings after loading", records.Reserves.GetValueOrDefault(ThingDefOf.Gold) == 5 && records.Warnings.GetValueOrDefault(ThingDefOf.Gold) == 6
                    && records.History.TryGetValue(Rice, out var rice) && rice.TakeLast(2).SequenceEqual([12, 34])
                    && terminals[0].Orders.SingleOrDefault() is { Count: 8 } order && order.Def == ThingDefOf.Uranium && jade != null && !terminals[0].Accepts(jade),
                    $"reserve {records.Reserves.GetValueOrDefault(ThingDefOf.Gold)}, history {string.Join(",", records.History.GetValueOrDefault(Rice) ?? [])}, orders {string.Join(", ", terminals[0].Orders.Select(o => o.Label))}, jade left out {jade != null}");
                terminals[0].Orders.Clear();
                jade?.Destroy();
                var after = Describe();
                // Rot goes up in steps of 250 ticks, and one step can pass while saving.
                static string[] Parts(string s) => s.Split("; ");
                static float Rot(string s) => float.Parse(s[(s.LastIndexOf("rot") + 3)..]);
                var same = Parts(snapshot).Length == Parts(after).Length && Parts(snapshot).Zip(Parts(after)).All(x =>
                    x.First[..x.First.LastIndexOf("rot")] == x.Second[..x.Second.LastIndexOf("rot")] && Rot(x.Second) - Rot(x.First) is >= 0 and <= 250);
                Check("save and load", same, same ? after : $"\n  before {snapshot}\n  after  {after}");
                var shirt = Stored.OfType<UnfinishedThing>().FirstOrDefault();
                Check("half-made item after loading", shirt is { workLeft: 500f, BoundBill: not null, Creator.Spawned: true } && shirt.BoundBill.BoundUft == shirt,
                    $"in a rack: {shirt != null}, work left {shirt?.workLeft}, bill {shirt?.BoundBill?.Label}, tailor {shirt?.Creator?.LabelShort}");
                Target(startMeals = InRack(Meal) + 1);
                Next(); break;

            case 7:
                if ((InRack(Meal) < startMeals && Waited < 20000) || Waited < 3000) return;
                Check("works after loading", InRack(Meal) == startMeals, $"{InRack(Meal)} meals (target {startMeals}), {InRack(Rice)} rice left");
                // The terminal is within the bill's search radius, but the racks are not.
                ((IBillGiver)stove!).BillStack[0].ingredientSearchRadius = 6;
                Target(++startMeals);
                Next(); stage = 70; break;

            case 70:
                if (InRack(Meal) < startMeals && Waited < 2500) return;
                Check("search radius uses terminal", InRack(Meal) == startMeals, $"{InRack(Meal)} meals (target {startMeals}), {InRack(Rice)} rice left");
                ((IBillGiver)stove!).BillStack[0].ingredientSearchRadius = 999;
                Map.areaManager.TryMakeNewAllowed(out var area);
                foreach (var cell in Map.AllCells) area[cell] = cell.z < Map.Center.z + 7;
                foreach (var p in Map.mapPawns.FreeColonistsSpawned.ToList()) p.playerSettings.AreaRestrictionInPawnCurrentMap = area;
                startMeals = Math.Max(startMeals, InRack(Meal)) + 1;
                Target(startMeals);
                Next(); stage = 71; break;

            case 71:
                if (InRack(Meal) < startMeals && Waited < 2500) return;
                Check("allowed area uses terminal", InRack(Meal) == startMeals, $"{InRack(Meal)} meals (target {startMeals}) with the racks outside the allowed area");
                foreach (var p in Map.mapPawns.FreeColonistsSpawned.ToList()) p.playerSettings.AreaRestrictionInPawnCurrentMap = null;
                startMeals = InRack(Meal);
                stage = 7;
                // Brick in the terminals too. Pawns must leave the bill alone, not fail at it over and over.
                foreach (var t in terminals)
                    foreach (var cell in t.OccupiedRect().ExpandedBy(1).EdgeCells)
                        if (cell.GetEdifice(Map) == null) Build("Wall", cell);
                errorsBefore = Errors;
                Target(startMeals + 1);
                Next(); break;

            case 8:
                if (Waited < 1500) return;
                Check("unreachable terminals", InRack(Meal) == startMeals && Errors == errorsBefore, $"{InRack(Meal)} meals, {Errors - errorsBefore} new errors");
                Check("no errors in log", Errors == 0, $"{Errors} errors. {ErrorMessages.FirstOrDefault()?.text}");
                Finish(); break;
        }
    }

    private void Store(ThingDef d, int n)
    {
        while (n > 0)
        {
            var t = ThingMaker.MakeThing(d);
            t.stackCount = Math.Min(n, d.stackLimit); n -= t.stackCount;
            racks[0].Contents.TryAdd(t);
        }
    }

    private static void EmptyPockets(Pawn p) => p.inventory.innerContainer.ClearAndDestroyContents();

    private void Rested()
    {
        foreach (var p in Map.mapPawns.FreeColonists) p.needs.rest.CurLevelPercentage = 1f;
    }

    // The test deletes visitors and attackers while the game plans their routes in the background, which can fail there. No mod code runs in it.
    private static bool CausedByRemovingPawns(LogMessage m) => m.text.Contains("PathGridDoorsBlockedJob");
    private static IEnumerable<LogMessage> ErrorMessages => Log.Messages.Where(m => m.type == LogMessageType.Error && !CausedByRemovingPawns(m));
    private static int Errors => ErrorMessages.Sum(m => m.repeats);
    private void Target(int n) => ((Bill_Production)((IBillGiver)stove!).BillStack[0]).targetCount = n;

    private void Finish()
    {
        finished = true;
        Out("DONE");
        Root.Shutdown();
    }
}

/// <summary>Reports who reads the game's shared colonist list from another thread or while it is being read.</summary>
[HarmonyLib.HarmonyPatch(typeof(MapPawns), nameof(MapPawns.FreeHumanlikesSpawnedOfFaction))]
public static class ColonistListWatch
{
    public static int MainThread;
    private static int reports;

    public static void Prefix()
    {
        if (MainThread == 0 || Environment.CurrentManagedThreadId == MainThread || reports++ >= 2) return;
        SpikeTestComponent.Out($"INFO colonist list read on thread {Environment.CurrentManagedThreadId}: {string.Join(" < ", new System.Diagnostics.StackTrace().ToString().Split('\n').Skip(1).Take(9).Select(x => x.Trim()))}");
    }
}

/// <summary>Random fights injure the crew and make unrelated steps fail.</summary>
[HarmonyLib.HarmonyPatch(typeof(Pawn_InteractionsTracker), nameof(Pawn_InteractionsTracker.StartSocialFight))]
public static class NoSocialFights
{
    public static bool Prefix() => false;
}
