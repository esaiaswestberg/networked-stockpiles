using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"speed": a large colony with everything in a stockpile, and then the same with everything in racks.</summary>
public partial class SpikeTestComponent
{
    private const int SpeedColonists = 12, SpeedStacks = 1000, SpeedTicks = 6000;

    private List<Step> SpeedSteps()
    {
        var c = Map.Center;
        double floor = 0, stored = 0;
        var many = new List<Building_StorageRack>();
        Zone_Stockpile? zone = null;
        var kinds = new[] { "Steel", "WoodLog", "Cloth", "RawRice", "RawPotatoes", "Meat_Cow", "Leather_Plain", "ComponentIndustrial", "MealSimple", "MedicineIndustrial", "Beer", "Silver", "Gold", "Plasteel", "BlocksGranite", "Chemfuel", "MedicineHerbal", "Hay", "Uranium", "Jade" }.Select(D).ToArray();
        IEnumerable<Thing> Items()
        {
            for (var i = 0; i < SpeedStacks; i++)
            {
                // A quarter are clothes and weapons, which never stack.
                var t = i % 4 == 0
                    ? ThingMaker.MakeThing(i % 8 == 0 ? D("Apparel_BasicShirt") : Club, i % 8 == 0 ? ThingDefOf.Cloth : Steel)
                    : ThingMaker.MakeThing(kinds[i % kinds.Length]);
                t.stackCount = i % 4 == 0 ? 1 : Math.Max(1, t.def.stackLimit - 2);
                yield return t;
            }
        }
        var ground = new CellRect(c.x - 40, c.z - 50, 80, 30);

        double Measure(string what, bool details = false)
        {
            foreach (var p in Map.mapPawns.FreeColonistsSpawned.ToList()) p.jobs.EndCurrentJob(JobCondition.InterruptForced);
            for (var i = 0; i < 500; i++) Find.TickManager.DoSingleTick();
            var cost = details ? Costs.Start() : null;
            var times = new List<double>();
            var watch = new Stopwatch();
            for (var i = 0; i < SpeedTicks; i++)
            {
                if (i % 300 == 0) // keeps haulers busy
                {
                    var t = ThingMaker.MakeThing(ThingDefOf.WoodLog); t.stackCount = 30;
                    GenPlace.TryPlaceThing(t, c + new IntVec3(6, 0, -8), Map, ThingPlaceMode.Near);
                }
                if (i % 250 == 0) { KeepPawnsFit(); RemoveDangers(); }
                var collections = GC.CollectionCount(0);
                watch.Restart();
                Find.TickManager.DoSingleTick();
                times.Add(watch.Elapsed.TotalMilliseconds);
                if (times[^1] > 8) Out($"INFO   tick {i} took {times[^1]:F1} ms, garbage collected: {GC.CollectionCount(0) > collections}, jobs just started: {string.Join(" ", Map.mapPawns.FreeColonistsSpawned.Where(p => p.CurJob?.startTick == Find.TickManager.TicksGame).Select(p => p.CurJobDef))}");
            }
            times.Sort();
            Out($"INFO {what}: {times.Average():F3} ms per tick, slowest 1% {times[(int)(times.Count * 0.99)]:F2} ms, worst {times[^1]:F1} ms");
            if (cost != null) foreach (var line in cost()) Out("INFO   " + line);
            return times.Average();
        }

        return
        [
            new("a large colony", 2500, () =>
            {
                Clear();
                for (var made = 2; made < SpeedColonists;)
                {
                    var p = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                    if (DefDatabase<WorkTypeDef>.AllDefs.Any(w => p.WorkTypeIsDisabled(w))) continue;
                    GenSpawn.Spawn(p, c + new IntVec3(made, 0, -4), Map);
                    p.workSettings.EnableAndInitialize();
                    foreach (var w in DefDatabase<WorkTypeDef>.AllDefs) p.workSettings.SetPriority(w, 3);
                    crew.Add(p);
                    made++;
                }
                foreach (var cell in ground)
                {
                    foreach (var t in cell.GetThingList(Map).ToList()) if (t is not Pawn && t.def.destroyable) t.Destroy();
                    Map.roofGrid.SetRoof(cell, null);
                    Map.terrainGrid.SetTerrain(cell, TerrainDefOf.Concrete);
                }
                for (var i = 0; i < 10; i++)
                {
                    many.Add(BuildRack(c + new IntVec3(-4, 0, 5 + i), "NS_CellAdvanced"));
                    if (i > 0) Cable((-5, 4 + i));
                }
                Cable((-5, 4), (-5, 14));
                for (var i = 0; i < 9; i++) Build("VanometricPowerCell", c + new IntVec3(-8 - i, 0, 8));
                foreach (var rack in many)
                    while (rack.HasFreeSlot) rack.Install((StorageCell)ThingMaker.MakeThing(D("NS_CellAdvanced")));
                foreach (var b in Map.listerBuildings.allBuildingsColonist.OfType<IBillGiver>())
                    foreach (var recipe in ((Thing)b).def.AllRecipes.Where(r => r.AvailableNow).Take(6))
                    {
                        // Never satisfied, so the search for ingredients goes on all the time.
                        var bill = (Bill_Production)recipe.MakeNewBill();
                        bill.repeatMode = BillRepeatModeDefOf.Forever;
                        b.BillStack.AddBill(bill);
                    }
            }, () => many.All(r => r.HaulSourceEnabled), () => $"{many.Count(r => r.HaulSourceEnabled)} of {many.Count} racks open, {many.Sum(r => r.Capacity)} stacks"),
            new("everything in a stockpile", 1, () =>
            {
                Clear();
                foreach (var t in terminals) t.GetStoreSettings().filter.SetDisallowAll();
                zone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, Map.zoneManager);
                Map.zoneManager.RegisterZone(zone);
                foreach (var cell in ground) { foreach (var t in cell.GetThingList(Map).ToList()) if (t is not Pawn && t.def.destroyable) t.Destroy(); zone.AddCell(cell); }
                var cells = ground.Cells.GetEnumerator();
                foreach (var t in Items()) { cells.MoveNext(); GenSpawn.Spawn(t, cells.Current, Map); }
                floor = Measure("stockpile");
            }, () => floor > 0, () => $"{floor:F3} ms per tick"),
            new("everything in racks", 1, () =>
            {
                Clear();
                zone!.Delete();
                foreach (var t in terminals) t.GetStoreSettings().filter.SetAllowAll(null);
                var i = 0;
                foreach (var t in Items()) many[i++ / 110].Contents.TryAdd(t, false);
                stored = Measure("racks");
                Measure("racks, while timing our own methods", true); // which itself takes time
            }, () => stored < floor * 1.3, () => $"{stored:F3} ms per tick, {stored / floor:F2} times a stockpile"),
        ];
    }

    /// <summary>How much time our own methods take.</summary>
    private static class Costs
    {
        private static readonly Dictionary<MethodBase, (long ticks, int calls, long worst)> total = new();
        private static bool patched;

        public static Func<List<string>> Start()
        {
            if (!patched)
            {
                patched = true;
                var harmony = new Harmony("NetworkedStockpiles.Costs");
                var types = typeof(StorageNetwork).Assembly.GetTypes().Where(t => t.Namespace == "NetworkedStockpiles" && !t.Name.Contains('<') && !t.ContainsGenericParameters);
                foreach (var m in types.SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)))
                {
                    if (m.IsAbstract || m.ContainsGenericParameters || m.Name.Contains('<') || m.Name is "Transpiler" or "TargetMethods" or "TargetMethod" or "Prepare" || m.GetMethodBody() == null) continue;
                    try { harmony.Patch(m, new HarmonyMethod(typeof(Costs), nameof(Before)), new HarmonyMethod(typeof(Costs), nameof(After))); }
                    catch (Exception) { /* a few can't be patched, and their time shows up in their callers */ }
                }
            }
            total.Clear();
            return () => total.OrderByDescending(x => x.Value.ticks).Take(8).Concat(total.OrderByDescending(x => x.Value.worst).Take(8))
                .Select(x => $"{x.Value.ticks * 1000.0 / Stopwatch.Frequency / SpeedTicks:F4} ms per tick, {x.Value.calls} calls, longest {x.Value.worst * 1000.0 / Stopwatch.Frequency:F2} ms: {x.Key.DeclaringType!.Name}.{x.Key.Name}").ToList();
        }

        private static void Before(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void After(long __state, MethodBase __originalMethod)
        {
            var spent = Stopwatch.GetTimestamp() - __state;
            if (Environment.CurrentManagedThreadId != ColonistListWatch.MainThread) return;
            total.TryGetValue(__originalMethod, out var x);
            total[__originalMethod] = (x.ticks + spent, x.calls + 1, Math.Max(x.worst, spent));
        }
    }
}
