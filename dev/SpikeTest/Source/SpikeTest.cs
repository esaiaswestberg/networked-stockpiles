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
                    RunStage();
                    if (stage != before) return;
                }
                Find.TickManager.DoSingleTick();
                if (stage is 2 or 3 or 100) TraceMeals();
                if (Find.TickManager.TicksGame % 250 == 0 && !Food && !Leisure && !Feeding) KeepPawnsFit();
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
        Build("VanometricPowerCell", c + new IntVec3(0, 0, 4));
        if (Control) for (var i = 0; i < 4; i++) Build("Shelf", c + new IntVec3(0, 0, i - 2));
        else
        {
            // Two racks, completely bricked in. Pawns can only get at them through a terminal.
            for (var i = 0; i < 2; i++) racks.Add((Building_StorageRack)Build("NS_StorageRack", c + new IntVec3(i, 0, 9)));
            foreach (var cell in new CellRect(c.x - 1, c.z + 8, 4, 3).EdgeCells) Build("Wall", cell);
            terminals.Add((Building_NetworkTerminal)Build("NS_NetworkTerminal", c));
            terminals.Add((Building_NetworkTerminal)Build("NS_NetworkTerminal", c + new IntVec3(4, 0, 3)));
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
                if (Food)
                {
                    A.needs.food.CurLevelPercentage = B.needs.food.CurLevelPercentage = 0.15f;
                    stage = 200;
                }
                if (Control) { AddBill(stove!, "CookMealSimple", 3); stage = 100; }
                break;

            case 300: RunLeisure(); break;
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
                Check("no errors in log", Errors == 0, $"{Errors} errors. {Log.Messages.FirstOrDefault(m => m.type == LogMessageType.Error)?.text}");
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
                snapshot = Describe();
                Next(); stage = 6; loadedNow = false;
                GameDataSaveLoader.SaveGame(SaveName);
                GameDataSaveLoader.LoadGame(SaveName);
                break;

            case 6: // Same contents after a real save and load.
                if (!loadedNow) return;
                var after = Describe();
                Check("save and load", after == snapshot, after == snapshot ? after : $"\n  before {snapshot}\n  after  {after}");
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
                Check("no errors in log", Errors == 0, $"{Errors} errors. {Log.Messages.FirstOrDefault(m => m.type == LogMessageType.Error)?.text}");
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

    private static int Errors => Log.Messages.Where(m => m.type == LogMessageType.Error).Sum(m => m.repeats);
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
