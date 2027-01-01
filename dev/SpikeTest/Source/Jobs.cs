using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace SpikeTest;

/// <summary>
/// Scenarios written as a list of steps. "build": construction, fuel, repairs, brewing, losing racks, solar flares.
/// "rules": filters, priorities, unusual items, slaves. "travel": trade, concerts, transport pods, caravans. "supply" is in Supply.cs.
/// </summary>
public partial class SpikeTestComponent
{
    /// <summary>Starts, then waits until it is done or out of time. Quiet steps are meant to run the full time.</summary>
    private sealed record Step(string Name, int Ticks, Action Start, Func<bool> Done, Func<string> Detail, bool FullTime = false);

    private static bool Listed => Scenario is "othermods" or "care" or "build" or "rules" or "travel" or "supply" or "cells" or "network" or "bench" or "interface" or "threats" or "extras" or "speed" or "wireless" or "raids" or "machines" or "modules" or "planner" or "drones" or "quantum";
    internal static bool Mild => Scenario != "speed";
    private List<Step>? steps;
    private bool stepStarted;
    private string stepJobs = "";
    private int stepTrips;
    private readonly HashSet<int> tripIds = new();
    private int maxCarriedKinds;

    /// <summary>The game leaves a quarter of a destroyed building's steel.</summary>
    private static int RackScrap => D("NS_StorageRack").costList.First(x => x.thingDef == Steel).count / 4;
    private static ThingDef Steel => ThingDefOf.Steel;
    private static ThingDef Component => ThingDefOf.ComponentIndustrial;

    private void SetupSteps()
    {
        foreach (var p in crew)
        {
            foreach (var w in new[] { "Construction", "Hauling", "Crafting" })
                p.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed(w), 3);
            p.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed("Cooking"), 0);
            foreach (var s in p.skills.skills) s.Level = 20; // no failed construction
            EmptyPockets(p);
        }
        steps = Scenario switch { "build" => BuildSteps(), "rules" => RuleSteps(), "care" => CareSteps(), "othermods" => OtherModSteps(), "supply" => [.. SupplySteps(), .. CraftSteps()], "cells" => CellSteps(), "network" => NetworkSteps(), "bench" => BenchSteps(), "interface" => InterfaceSteps(), "threats" => ThreatSteps(), "extras" => ExtraSteps(), "speed" => SpeedSteps(), "wireless" => WirelessSteps(), "raids" => RaidSteps(), "quantum" => QuantumSteps(), "drones" => DroneSteps(), "planner" => PlannerSteps(), "machines" or "modules" => MachineSteps(), _ => TravelSteps() };
        steps.Add(new Step("no errors in log", 1, () => { }, () => Errors == 0,
            () => $"{Errors} errors. {ErrorMessages.FirstOrDefault()?.text}"));
        Out($"Ready, mods: {string.Join(", ", ModsConfig.ActiveModsInLoadOrder.Select(m => m.PackageId))}");
    }

    private void RunSteps()
    {
        var step = steps![stage - 500];
        if (!stepStarted)
        {
            stepStarted = true;
            stepJobs = "";
            stepTrips = maxCarriedKinds = 0;
            tripIds.Clear();
            step.Start();
            return;
        }
        foreach (var p in Map.mapPawns.FreeColonistsSpawned)
        {
            var name = $" {p.CurJobDef?.defName}";
            if (!stepJobs.Contains(name) && stepJobs.Length < 300) stepJobs += name;
            if (p.CurJob is { } job && job.def == JobDefOf.HaulToContainer && tripIds.Add(job.loadID)) stepTrips++;
            maxCarriedKinds = Math.Max(maxCarriedKinds, p.inventory.innerContainer.Count);
        }
        var ok = step.Done();
        if (Waited < step.Ticks && (step.FullTime || !ok)) return;
        Check(step.Name, ok, $"{step.Detail()} (after {Waited} ticks, jobs:{stepJobs})");
        if (!ok) Explain();
        stepStarted = false;
        if (stage - 500 == steps.Count - 1) { Finish(); return; }
        Next();
    }

    /// <summary>Wild animals wander in, and clearing the map can open an ancient vault full of mechanoids. Prisoners stay.</summary>
    private void RemoveDangers()
    {
        foreach (var p in Map.mapPawns.AllPawnsSpawned.Where(p => !raiders.Contains(p) && !p.IsPrisonerOfColony && (p.Faction == null || p.Faction.HostileTo(Faction.OfPlayer))).ToList())
        {
            Out($"INFO removed {p.LabelShort} ({p.Faction?.Name ?? "wild"})");
            Remove(p);
        }
    }

    private void StoreIn(int rack, ThingDef def, int n)
    {
        while (n > 0)
        {
            var t = ThingMaker.MakeThing(def);
            t.stackCount = Math.Min(n, def.stackLimit);
            n -= t.stackCount;
            if (!racks[rack].Contents.TryAdd(t)) throw new Exception($"rack {rack} is full");
        }
    }

    private int InLooseCells(ThingDef d) => Map.listerThings.AllThings.OfType<StorageCell>().Sum(x => x.Contents.Where(t => t.def == d).Sum(t => t.stackCount));

    private void Clear()
    {
        // Pawns first: ending a job can drop what they carry.
        foreach (var p in Map.mapPawns.FreeColonistsSpawned)
        {
            p.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
            p.carryTracker.DestroyCarriedThing();
            EmptyPockets(p);
        }
        foreach (var r in Map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>().ToList()) r.Contents.ClearAndDestroyContents();
        foreach (var t in Map.listerThings.AllThings.Where(t => t.def.category == ThingCategory.Item).ToList()) t.Destroy();
    }

    private List<Step> BuildSteps()
    {
        var c = Map.Center;
        Building? campfire = null;
        Building_FermentingBarrel? barrel = null;
        Building_StorageRack? extra = null;
        var research = false;
        var spotForRack = c + new IntVec3(-3, 0, 4);
        GameCondition? flare = null;
        var stored = 0;
        Building? mending = null;
        Thing? shirt = null;
        var nutrition = 0f;
        string menu = "", monument = "", empty = "";
        // Opens a menu, reads its choices and closes it.
        string MenuFor(Action open)
        {
            Find.WindowStack.TryRemove(typeof(FloatMenu), false);
            open();
            var options = Find.WindowStack.WindowOfType<FloatMenu>() is { } m ? (List<FloatMenuOption>)AccessTools.Field(typeof(FloatMenu), "options").GetValue(m) : null;
            Find.WindowStack.TryRemove(typeof(FloatMenu), false);
            Find.DesignatorManager.Deselect();
            return options == null ? "none" : string.Join(", ", options.Select(o => o.Label));
        }
        T? At<T>(IntVec3 cell) where T : Building => cell.GetThingList(Map).OfType<T>().FirstOrDefault();

        var list = new List<Step>
        {
            new("needs networked storage research", 1, () =>
            {
                StoreIn(0, Steel, 225); StoreIn(0, Component, 20); StoreIn(0, ThingDefOf.WoodLog, 60); StoreIn(0, D("Wort"), 25);
                Find.ResearchManager.ResetAllProgress();
                var locked = !D("NS_NetworkController").IsResearchFinished && !D("NS_StorageRack").IsResearchFinished && !D("NS_NetworkTerminal").IsResearchFinished;
                Find.ResearchManager.FinishProject(DefDatabase<ResearchProjectDef>.GetNamed("NS_NetworkedStorage"), false, null, false);
                research = locked && D("NS_StorageRack").IsResearchFinished && D("NS_NetworkTerminal").IsResearchFinished;
            }, () => research, () => "locked before the research and available after it"),
            new("build a rack from stored materials", 8000, () => GenConstruct.PlaceBlueprintForBuild(D("NS_StorageRack"), spotForRack, Map, Rot4.North, Faction.OfPlayer, null),
                () => (extra = At<Building_StorageRack>(spotForRack)) != null && StorageNetwork.Terminals(extra).Any(),
                () => $"rack built: {extra != null}, stored steel left {InRack(Steel)}/225, components {InRack(Component)}/20"),
            new("build menu offers stored materials", 1, () =>
            {
                Clear();
                StoreIn(0, Steel, 150); StoreIn(0, Component, 10); StoreIn(0, ThingDefOf.WoodLog, 60);
                menu = MenuFor(() => new Designator_Build(D("Turret_MiniTurret")).ProcessInput(new Event()));
                var marker = (MonumentMarker)ThingMaker.MakeThing(ThingDefOf.MonumentMarker);
                marker.sketch = new Sketch();
                GenSpawn.Spawn(marker, c + new IntVec3(-12, 0, -10), Map);
                Action<ThingDef> nothing = _ => { };
                monument = MenuFor(() => AccessTools.Method(typeof(MonumentMarker), "ListFloatMenuOptions").Invoke(marker, [new List<ThingDef> { Steel, D("Plasteel") }, nothing]));
                marker.Destroy();
                racks[0].Contents.ClearAndDestroyContents();
                empty = MenuFor(() => new Designator_Build(D("Turret_MiniTurret")).ProcessInput(new Event()));
                StoreIn(0, Steel, 150); StoreIn(0, Component, 10); StoreIn(0, ThingDefOf.WoodLog, 60); StoreIn(0, D("Wort"), 25);
            }, () => Map.listerThings.ThingsOfDef(Steel).Count == 0 && menu.Contains("teel") && monument.Contains("teel") && !monument.Contains("lasteel") && empty == "none",
                () => $"mini-turret: {menu}; monument: {monument}; with empty racks: {empty}"),
            new("build a mini-turret from stored materials", 8000, () => GenConstruct.PlaceBlueprintForBuild(D("Turret_MiniTurret"), c + new IntVec3(-3, 0, -6), Map, Rot4.North, Faction.OfPlayer, Steel),
                () => At<Building_TurretGun>(c + new IntVec3(-3, 0, -6)) != null, () => $"built: {At<Building_TurretGun>(c + new IntVec3(-3, 0, -6)) != null}, stored steel left {InRack(Steel)}/150"),
            new("refuel from racks", 5000, () =>
            {
                campfire = Build("Campfire", c + new IntVec3(-6, 0, -3));
                var fuel = campfire.GetComp<CompRefuelable>();
                fuel.ConsumeFuel(fuel.Fuel);
            }, () => campfire!.GetComp<CompRefuelable>().Fuel > 5, () => $"campfire has {campfire!.GetComp<CompRefuelable>().Fuel:F1} fuel, stored wood left {InRack(ThingDefOf.WoodLog)}/60"),
            new("repair with a stored component", 6000, () => { stored = InRack(Component); stove!.GetComp<CompBreakdownable>().DoBreakdown(); },
                () => !stove!.GetComp<CompBreakdownable>().BrokenDown, () => $"stove broken: {stove!.GetComp<CompBreakdownable>().BrokenDown}, components {stored} before and {InRack(Component)} after"),
            new("brew with stored wort", 6000, () => barrel = (Building_FermentingBarrel)Build("FermentingBarrel", c + new IntVec3(6, 0, -4)),
                () => barrel!.SpaceLeftForWort == 0, () => $"room left in barrel {barrel!.SpaceLeftForWort}, stored wort left {InRack(D("Wort"))}/25, temperature {barrel.AmbientTemperature:F0}"),
            new("destroyed rack leaves some items", 1, () =>
            {
                Clear();
                foreach (var p in crew) p.drafter.Drafted = true;
                extra ??= (Building_StorageRack)Build("NS_StorageRack", spotForRack);
                extra.Install(MakeCell("NS_CellBasic"));
                extra.Contents.TryAdd(ThingMaker.MakeThing(D("Gold")));
                var steel = ThingMaker.MakeThing(Steel); steel.stackCount = 75; extra.Contents.TryAdd(steel);
                extra.Destroy(DestroyMode.KillFinalize);
            }, () => OnMap(Steel) - RackScrap is 37 or 38, () => $"{OnMap(Steel) - RackScrap}/75 steel and {OnMap(D("Gold"))}/1 gold left"),
            new("deconstructed rack drops everything", 1, () =>
            {
                Clear();
                var rack = BuildRack(spotForRack, "NS_CellBasic");
                rack.Contents.TryAdd(ThingMaker.MakeThing(D("Gold")));
                rack.Destroy(DestroyMode.Deconstruct);
            }, () => InLooseCells(D("Gold")) == 1, () => $"{InLooseCells(D("Gold"))}/1 gold in the cell that fell out"),
            new("solar flare locks the racks", 300, () =>
            {
                Clear();
                StoreIn(0, Steel, 75);
                flare = GameConditionMaker.MakeCondition(DefDatabase<GameConditionDef>.GetNamed("SolarFlare"), 600);
                Map.gameConditionManager.RegisterCondition(flare);
            }, () => racks.All(r => !r.HaulSourceEnabled) && InRack(Steel) == 75 && Counted(Steel) == 0,
                () => $"racks open: {racks.Count(r => r.HaulSourceEnabled)}, {InRack(Steel)}/75 steel inside, game counts {Counted(Steel)}", true),
            new("racks open again after the flare", 3000, () => { }, () => racks.All(r => r.HaulSourceEnabled) && Counted(Steel) == 75,
                () => $"flare over: {flare!.Expired}, racks open: {racks.Count(r => r.HaulSourceEnabled)}"),
        };
        if (DefDatabase<ThingDef>.GetNamedSilentFail("TableMending") == null) return list;
        Step Mend(string name, bool store) => new(name, 8000, () =>
        {
            Clear();
            foreach (var p in crew) p.drafter.Drafted = false;
            shirt = ThingMaker.MakeThing(D("Apparel_BasicShirt"), ThingDefOf.Cloth);
            shirt.HitPoints = shirt.MaxHitPoints / 2;
            if (store) racks[0].Contents.TryAdd(shirt);
            else
            {
                foreach (var t in terminals) t.GetStoreSettings().filter.SetAllow(shirt.def, false);
                GenPlace.TryPlaceThing(shirt, c + new IntVec3(-4, 0, -5), Map, ThingPlaceMode.Near);
                shirt.SetForbidden(false, false);
            }
            if (mending != null) return;
            mending = Build("TableMending", c + new IntVec3(-6, 0, 4));
            mending.GetComp<CompRefuelable>()?.Refuel(20f);
            var bill = (Bill_Production)DefDatabase<RecipeDef>.GetNamed("MendSimpleApparel").MakeNewBill();
            bill.repeatMode = BillRepeatModeDefOf.Forever;
            ((IBillGiver)mending).BillStack.AddBill(bill);
        }, () => shirt!.HitPoints == shirt.MaxHitPoints,
            () => $"shirt {shirt!.HitPoints}/{shirt.MaxHitPoints} hit points, destroyed: {shirt.Destroyed}, table powered: {mending!.GetComp<CompPowerTrader>()?.PowerOn}, usable: {((IBillGiver)mending).CurrentlyUsableForBills()}, fuel: {mending.GetComp<CompRefuelable>()?.Fuel}");
        list.Add(Mend("comparison: mend a shirt on the floor", false));
        list.Add(Mend("mending bill uses a stored shirt", true));
        list.Add(new("food total for Food Alert", 1, () => { Clear(); StoreIn(0, Meal, 10); Map.resourceCounter.UpdateResourceCounts(); nutrition = Map.resourceCounter.TotalHumanEdibleNutrition; },
            () => Math.Abs(nutrition - 9f) < 0.1f, () => $"the game reports {nutrition:F1} nutrition for 10 stored meals worth 9.0"));
        return list;
    }

    private List<Step> RuleSteps()
    {
        var c = Map.Center;
        Zone_Stockpile? zone = null;
        Corpse? corpse = null;
        Thing? statue = null, pulser = null;
        var quality = QualityCategory.Awful;
        Pawn? slave = null;
        var fullness = 0f;
        int listed = 0, stale = 0;
        void Allow(IStoreSettingsParent at, ThingDef def, bool allow) => at.GetStoreSettings().filter.SetAllow(def, allow);
        void Priority(IStoreSettingsParent at, StoragePriority p) => at.GetStoreSettings().Priority = p;
        int InZone() => zone!.AllContainedThings.Where(t => t.def == Steel).Sum(t => t.stackCount);
        int In(int rack) => racks[rack].Contents.Where(t => t.def == Steel).Sum(t => t.stackCount);

        return
        [
            new("terminal filter keeps items out", 1500, () => { foreach (var t in terminals) Allow(t, Steel, false); Drop(Steel, 75, c + new IntVec3(-3, 0, -5)); },
                () => InRack(Steel) == 0, () => $"{InRack(Steel)}/75 steel stored while terminals refuse it", true),
            new("rack filter picks the other rack", 4000, () => { foreach (var t in terminals) Allow(t, Steel, true); Allow(racks[0], Steel, false); },
                () => In(1) == 75, () => $"racks hold {In(0)} and {In(1)} steel, the first one refuses it"),
            new("items leave a rack that stops allowing them", 4000, () => { Allow(racks[0], Steel, true); Allow(racks[1], Steel, false); },
                () => In(0) == 75, () => $"racks hold {In(0)} and {In(1)} steel, now the second one refuses it"),
            new("higher priority stockpile empties racks", 4000, () =>
            {
                Allow(racks[1], Steel, true);
                zone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, Map.zoneManager);
                Map.zoneManager.RegisterZone(zone);
                for (var x = -2; x <= 2; x++) zone.AddCell(c + new IntVec3(x, 0, -8));
                Priority(zone, StoragePriority.Critical);
            }, () => InZone() == 75, () => $"{InZone()}/75 steel moved to the stockpile"),
            new("racks empty a lower priority stockpile", 4000, () => Priority(zone!, StoragePriority.Low),
                () => InRack(Steel) == 75, () => $"{InRack(Steel)}/75 steel moved back to racks"),
            new("no endless moving when terminals have higher priority", 3000, () => { zone!.Delete(); zone = null; foreach (var t in terminals) Priority(t, StoragePriority.Critical); },
                () => stepTrips == 0 && InRack(Steel) == 75, () => $"{stepTrips} trips moving steel from racks to the same racks", true),
            new("items move to a rack with higher priority", 4000, () => { foreach (var t in terminals) Priority(t, StoragePriority.Important); Priority(racks[0], StoragePriority.Low); Priority(racks[1], StoragePriority.Normal); },
                () => In(1) == 75, () => $"racks hold {In(0)} (low) and {In(1)} (normal) steel"),
            new("new items go to the rack with higher priority", 4000, () => { Clear(); Priority(racks[0], StoragePriority.Critical); Drop(Steel, 75, c + new IntVec3(-3, 0, -5)); },
                () => In(0) == 75, () => $"racks hold {In(0)} (critical) and {In(1)} (normal) steel"),
            new("several kinds of items at once", 5000, () =>
            {
                foreach (var r in racks) Priority(r, StoragePriority.Important);
                Clear();
                foreach (var d in new[] { "Gold", "Silver", "Plasteel", "Cloth", "WoodLog", "Uranium" }) Drop(D(d), 5, c + new IntVec3(-3, 0, -6));
            }, () => Stored.Sum(t => t.stackCount) == 30, () => $"{Stored.Sum(t => t.stackCount)}/30 items stored, one colonist carried up to {maxCarriedKinds} kinds in its inventory"),
            new("used-up items leave the haul list", 300, () =>
            {
                Clear();
                StoreIn(0, Steel, 75);
                Allow(racks[0], Steel, false);
                Allow(racks[1], Steel, false);
                Map.listerHaulables.Notify_HaulSourceChanged(racks[0]);
                listed = Map.listerHaulables.ThingsPotentiallyNeedingHauling().Count(t => t.def == Steel);
                racks[0].Contents.ClearAndDestroyContents();
                stale = Map.listerHaulables.ThingsPotentiallyNeedingHauling().Count(t => t.Destroyed);
                Allow(racks[0], Steel, true);
                Allow(racks[1], Steel, true);
            }, () => listed == 1 && stale == 0, () => $"{listed} item on the list while stored, {stale} left on it after being used up", true),
            new("store a corpse, art and an artifact", 6000, () =>
            {
                Clear();
                var rat = PawnGenerator.GeneratePawn(PawnKindDef.Named("Rat"));
                GenSpawn.Spawn(rat, c + new IntVec3(-3, 0, -5), Map);
                rat.Kill(null);
                corpse = rat.Corpse;
                corpse.SetForbidden(false, false);
                var art = ThingMaker.MakeThing(D("SculptureSmall"), Steel);
                art.TryGetComp<CompQuality>().SetQuality(QualityCategory.Legendary, ArtGenerationContext.Colony);
                art.SetFactionDirect(Faction.OfPlayer);
                statue = MinifyUtility.MakeMinified(art);
                pulser = ThingMaker.MakeThing(D("PsychicAnimalPulser"));
                foreach (var t in new[] { statue, pulser }) { GenPlace.TryPlaceThing(t, c + new IntVec3(-2, 0, -5), Map, ThingPlaceMode.Near); t.SetForbidden(false, false); }
            }, () => new[] { corpse!, statue!, pulser! }.All(t => StorageNetwork.RackOf(t) != null) && corpse!.InnerPawn != null
                     && statue!.GetInnerIfMinified().TryGetQuality(out quality) && quality == QualityCategory.Legendary,
                () => $"in racks: corpse {StorageNetwork.RackOf(corpse) != null}, art {StorageNetwork.RackOf(statue) != null} ({quality}), artifact {StorageNetwork.RackOf(pulser) != null}"),
            new("slave stores items", 5000, () =>
            {
                Clear();
                slave = crew[1];
                slave.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
                slave.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed("Hauling"), 1);
                crew[0].drafter.Drafted = true;
                Drop(Steel, 75, c + new IntVec3(-3, 0, -5));
            }, () => InRack(Steel) == 75, () => $"is a slave: {slave!.IsSlave}, {InRack(Steel)}/75 steel stored"),
            new("slave eats a stored meal", 5000, () => { keepFit = false; StoreIn(1, Meal, 10); slave!.needs.food.CurLevelPercentage = 0.1f; },
                () => (fullness = slave!.needs.food.CurLevelPercentage) > 0.6f && InRack(Meal) < 10, () => $"food level {fullness:P0}, {InRack(Meal)}/10 meals left"),
        ];
    }

    private bool keepFit = true;

    private Pawn? NewTrader()
    {
        foreach (var kind in DefDatabase<TraderKindDef>.AllDefs.Where(k => k.defName.StartsWith("Caravan_Outlander")))
        {
            var faction = Find.FactionManager.AllFactionsVisible.FirstOrDefault(f => f.def.defName == "OutlanderCivil" && !f.HostileTo(Faction.OfPlayer));
            var parms = new IncidentParms { target = Map, traderKind = kind, forced = true, faction = faction };
            if (IncidentDefOf.TraderCaravanArrival.Worker.TryExecute(parms)
                && Map.mapPawns.AllPawnsSpawned.FirstOrDefault(p => p.trader is { CanTradeNow: true } && p.TraderKind != null) is { } trader) return trader;
        }
        return null;
    }

    private void RemoveVisitors()
    {
        foreach (var p in Map.mapPawns.AllPawnsSpawned.Where(p => p.Faction != Faction.OfPlayer).ToList()) Remove(p);
    }

    /// <summary>Stops the pawn first, because the game may still be planning its route in the background.</summary>
    private static void Remove(Pawn p)
    {
        p.pather?.StopDead();
        p.Destroy();
    }

    private string DescribeTrader(Pawn trader, TradeDeal deal)
    {
        var thing = Stored.First(t => t.def == Steel);
        var args = new object?[] { thing, null };
        var position = HarmonyLib.AccessTools.Method(typeof(TradeDeal), "InSellablePosition").Invoke(deal, args);
        int Count(Func<Building_NetworkTerminal, bool> test) => terminals.Count(test);
        return $"trader at {trader.Position}, spawned {trader.Spawned}, duty {trader.mindState.duty?.def}, flag distance {trader.mindState.maxDistToSquadFlag}, racks powered {racks.Count(r => r.IsPowered())}, terminals powered {Count(t => t.IsPowered())}, "
            + $"reachable {Count(t => trader.CanReach(t, PathEndMode.Touch, Danger.Deadly))}, forbidden {Count(t => t.IsForbidden(trader))}, reachable for colonist {Count(t => crew[0].CanReach(t, PathEndMode.Touch, Danger.Deadly))}, "
            + $"offered {trader.trader.ColonyThingsWillingToBuy(crew[0]).Count(x => x.def == Steel)}, sellable {TradeUtility.PlayerSellableNow(thing, trader)}, position ok {position} {args[1]}, fogged {thing.Fogged()}";
    }

    private List<Step> TravelSteps()
    {
        var c = Map.Center;
        Pawn? trader = null;
        var deal = "";
        Lord? concert = null;
        Pawn? eater = null;
        CompTransporter? pod = null;
        Caravan? caravan = null;
        Pawn? seller = null;
        int traders = 0, looks = 0, blind = 0;
        List<TransferableOneWay> Pack(ThingDef def, int count)
        {
            var one = new TransferableOneWay();
            one.things.AddRange(CaravanFormingUtility.AllReachableColonyItems(Map, false, false, false).Where(t => t.def == def));
            one.AdjustTo(count);
            return [one];
        }

        return
        [
            new("a trader arrives", 1500, () =>
            {
                StoreIn(0, Steel, 225); StoreIn(0, ThingDefOf.Silver, 1000); StoreIn(1, Meal, 20);
                trader = NewTrader();
            // Machines switch on one by one, and a rack without power has nothing to sell.
            }, () => trader != null && racks.All(r => r.HaulSourceEnabled), () => $"trader: {trader?.TraderKind?.defName ?? "none"}"),
            new("buy with stored silver, sell stored steel", 1, () =>
            {
                TradeSession.SetupWith(trader!, crew[0], false);
                var trade = TradeSession.deal;
                var steel = trade.AllTradeables.FirstOrDefault(t => t.ThingDef == Steel && t.CountHeldBy(Transactor.Colony) > 0);
                var buy = trade.AllTradeables.Where(t => !t.IsCurrency && t.CountHeldBy(Transactor.Trader) > 0 && t.TraderWillTrade && t.AnyThing is not Pawn && t.GetPriceFor(TradeAction.PlayerBuys) > 1f)
                    .OrderBy(t => t.GetPriceFor(TradeAction.PlayerBuys)).FirstOrDefault();
                if (steel == null) Out("INFO " + DescribeTrader(trader!, trade));
                deal = $"the trader buys steel: {steel?.TraderWillTrade}, ";
                if (steel is { TraderWillTrade: true }) steel.AdjustTo(-100);
                if (buy == null || steel == null) { deal += "nothing suitable to trade"; return; }
                // Buy enough that the colony has to pay.
                buy.AdjustTo(Math.Min(buy.CountHeldBy(Transactor.Trader), (int)Math.Ceiling(400f / buy.GetPriceFor(TradeAction.PlayerBuys))));
                trade.UpdateCurrencyCount();
                deal += $"bought {buy.CountToTransfer} {buy.ThingDef.defName}, silver change {trade.CurrencyTradeable.CountToTransfer}, ";
                var done = trade.TryExecute(out var traded);
                deal += $"accepted {done && traded}, ";
                TradeSession.Close();
            }, () => InRack(Steel) == 125 && InRack(ThingDefOf.Silver) < 1000, () => $"{deal}steel 225 -> {InRack(Steel)}, silver 1000 -> {InRack(ThingDefOf.Silver)}"),
            new("every trader sees stored items", 4500, () => { },
                () =>
                {
                    // One look right after a trader arrives, and more while it walks to the colony.
                    if (Waited % 900 <= 100 || seller is not { Spawned: true })
                    {
                        RemoveVisitors();
                        seller = NewTrader();
                        if (seller != null) traders++;
                    }
                    if (seller != null)
                    {
                        looks++;
                        TradeSession.SetupWith(seller, crew[0], false);
                        if (!TradeSession.deal.AllTradeables.Any(t => t.ThingDef == Steel && t.CountHeldBy(Transactor.Colony) > 0))
                        {
                            blind++;
                            Out("INFO " + DescribeTrader(seller, TradeSession.deal));
                        }
                        TradeSession.Close();
                    }
                    return traders > 3 && blind == 0;
                }, () => $"{traders} traders, {looks} looks, stored steel missing {blind} times", true),
            new("eat at a concert", 4000, () =>
            {
                RemoveVisitors();
                keepFit = false;
                foreach (var node in crew[0].thinker.MainThinkNodeRoot.ThisAndChildrenRecursive.OfType<ThinkNode_ConditionalRandom>())
                    if (node.subNodes.Any(n => n is JobGiver_EatInGatheringArea)) node.chance = 1f;
                Schedule(TimeAssignmentDefOf.Anything);
                foreach (var p in crew) { p.jobs.EndCurrentJob(JobCondition.InterruptForced, false); EmptyPockets(p); p.needs.food.CurLevelPercentage = 0.6f; }
                var def = DefDatabase<GatheringDef>.GetNamed("Concert");
                concert = LordMaker.MakeNewLord(Faction.OfPlayer, new LordJob_Joinable_Concert(c + new IntVec3(0, 0, -1), crew[0], def), Map, crew);
            }, () =>
            {
                Rested();
                foreach (var p in crew) if (p.CurJob?.jobGiver is JobGiver_EatInGatheringArea && p.mindState.duty?.def.defName == "Concert") eater ??= p;
                return eater != null && eater.needs.food.CurLevelPercentage > 0.8f && InRack(Meal) < 20;
            }, () => $"guest ate during the concert: {eater != null}, meals left {InRack(Meal)}/20"),
            new("load a transport pod from racks", 6000, () =>
            {
                if (concert != null && Map.lordManager.lords.Contains(concert)) Map.lordManager.RemoveLord(concert);
                keepFit = true;
                Schedule(TimeAssignmentDefOf.Work);
                foreach (var p in crew) { p.jobs.EndCurrentJob(JobCondition.InterruptForced); EmptyPockets(p); }
                foreach (var t in Map.listerThings.AllThings.Where(t => t.def.category == ThingCategory.Item).ToList()) t.Destroy();
                var launcher = Build("PodLauncher", c + new IntVec3(-7, 0, -4));
                pod = Build("TransportPod", FuelingPortUtility.GetFuelingPortCell(launcher)).GetComp<CompTransporter>();
                TransporterUtility.InitiateLoading([pod]);
                pod.AddToTheToLoadList(Pack(Steel, 40)[0], 40);
            }, () => pod!.innerContainer.Sum(t => t.def == Steel ? t.stackCount : 0) == 40, () => $"{pod!.innerContainer.Sum(t => t.stackCount)}/40 steel in the pod, {InRack(Steel)} left in racks"),
            new("caravan leaves with stored items", 25000, () =>
            {
                // The game doesn't offer a stack that someone is just picking up from.
                foreach (var p in crew) p.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
                var steel = Pack(Steel, 20);
                var meals = Pack(Meal, 5);
                RCellFinder.TryFindRandomExitSpot(crew[0], out var exit);
                CaravanFormingUtility.StartFormingCaravan([crew[0]], [], Faction.OfPlayer, [.. steel, .. meals], c + new IntVec3(0, 0, -6), exit,
                    CaravanExitMapUtility.RandomBestExitTileFrom(Map), PlanetTile.Invalid);
            }, () => (caravan = Find.WorldObjects.Caravans.FirstOrDefault(x => x.ContainsPawn(crew[0]))) != null
                     && caravan.AllThings.Where(t => t.def == Steel).Sum(t => t.stackCount) == 20 && caravan.AllThings.Where(t => t.def == Meal).Sum(t => t.stackCount) >= 4,
                () => $"on the road: {caravan != null}, carrying {string.Join(", ", (caravan?.AllThings ?? crew[0].inventory.innerContainer).Select(t => $"{t.stackCount} {t.def.defName}"))}, {InRack(Steel)} steel left in racks"),
        ];
    }
}
