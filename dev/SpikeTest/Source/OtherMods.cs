using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>A building from "another mod", which wants some materials.</summary>
public class StandInMachine : Building, IThingHolder
{
    private ThingOwner<Thing> held;
    public readonly Dictionary<ThingDef, int> Needs = new();

    public StandInMachine() => held = new ThingOwner<Thing>(this);

    public int Missing(ThingDef d) => Needs.GetValueOrDefault(d) - held.TotalStackCountOfDef(d);
    public bool Full => Needs.Keys.All(d => Missing(d) <= 0);
    public ThingOwner GetDirectlyHeldThings() => held;
    public void GetChildHolders(List<IThingHolder> outChildren) { }
}

/// <summary>Written the way other mods do it: with the game's search, and without knowing about networks.</summary>
public class WorkGiver_StandIn : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;
    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn) => pawn.Map.listerBuildings.AllBuildingsColonistOfClass<StandInMachine>();

    public override Job? JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        var machine = (StandInMachine)t;
        if (!pawn.CanReserve(t)) return null;
        foreach (var need in machine.Needs.Keys.Where(d => machine.Missing(d) > 0))
        {
            if (Find(pawn, ThingRequest.ForDef(need)) is not { } found) continue;
            var job = JobMaker.MakeJob(JobDefOf.HaulToContainer, found, t, t);
            job.count = Math.Min(machine.Missing(need), found.stackCount);
            job.haulMode = HaulMode.ToContainer;
            return job;
        }
        return null;
    }

    public static Thing? Find(Pawn pawn, ThingRequest request) =>
        GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, request, PathEndMode.ClosestTouch, TraverseParms.For(pawn), 9999f,
            x => !x.IsForbidden(pawn) && pawn.CanReserve(x));
}

/// <summary>"othermods": jobs from other mods take materials from racks. Also upgrades a generator if Powered Further is loaded.</summary>
public partial class SpikeTestComponent
{
    private List<Step> OtherModSteps()
    {
        StandInMachine? machine = null;
        Thing? steel = null, anything = null;
        var medicine = ThingDefOf.MedicineIndustrial;
        IntVec3 floor = Map.Center + new IntVec3(-2, 0, -4);
        var settings = NetworkedStockpilesMod.Settings;

        Dictionary<ThingDef, int> Reserves() => NetworkStock.Records(racks[0])!.Reserves;
        void Terminals(bool on) { foreach (var t in terminals) t.GetComp<CompFlickable>().SwitchIsOn = on; }
        Thing? Ask(ThingRequest request) => WorkGiver_StandIn.Find(A, request);
        // Materials on the floor must stay there until the job fetches them.
        void Fresh(Action materials)
        {
            Clear();
            foreach (var t in terminals) foreach (var d in new[] { Steel, Component, medicine }) t.GetStoreSettings().filter.SetAllow(d, false);
            machine?.Destroy();
            materials();
            machine = (StandInMachine)Build("NSTest_Machine", Map.Center + new IntVec3(-7, 0, -5));
            machine.Needs[Steel] = 100;
            machine.Needs[Component] = 2;
        }
        string Result() => $"still missing {machine!.Missing(Steel)} steel and {machine.Missing(Component)} components, racks hold {InRack(Steel)} and {InRack(Component)}, map {OnMap(Steel)} and {OnMap(Component)}";

        List<Step> steps =
        [
            new("other mods: network ready", 2500, () => Clear(), () => racks[0].HaulSourceEnabled, () => $"rack usable: {racks[0].HaulSourceEnabled}"),
            new("other mods: materials on the floor", 4000, () => Fresh(() => { Drop(Steel, 100, floor); Drop(Component, 2, floor); }), () => machine!.Full, Result),
            new("other mods: materials in racks", 4000, () => Fresh(() => { StoreIn(0, Steel, 300); StoreIn(0, Component, 10); }),
                () => machine!.Full && InRack(Steel) == 200 && InRack(Component) == 8, Result),
            new("other mods: some in each rack, some on the floor", 4000, () => Fresh(() => { StoreIn(0, Steel, 30); StoreIn(1, Steel, 30); StoreIn(1, Component, 2); Drop(Steel, 40, floor); }), () => machine!.Full, Result),
            new("other mods: reserve is left alone", 4000, () => { Reserves()[Steel] = 250; Fresh(() => { StoreIn(0, Steel, 300); StoreIn(0, Component, 10); }); },
                () => machine!.Missing(Steel) == 50 && InRack(Steel) == 250 && machine.Missing(Component) == 0, Result, true),
            new("other mods: reserve never holds back medicine", 1, () =>
            {
                Fresh(() => StoreIn(0, medicine, 5));
                Reserves()[medicine] = 20;
            }, () => StorageNetwork.RackOf(Ask(ThingRequest.ForDef(medicine))) != null, () => $"found {Ask(ThingRequest.ForDef(medicine))?.ToString() ?? "nothing"}"),
            new("other mods: a search for anything to haul skips racks", 1, () =>
            {
                Reserves().Clear();
                Fresh(() => StoreIn(0, Steel, 75));
                // Ask right away, before the other colonist claims the steel.
                (steel, anything) = (Ask(ThingRequest.ForDef(Steel)), Ask(ThingRequest.ForGroup(ThingRequestGroup.HaulableEver)));
            }, () => steel != null && anything == null,
                () => $"steel: {steel?.ToString() ?? "nothing"}, anything: {anything?.ToString() ?? "nothing"}"),
            new("other mods: turned off in the settings", 1500, () => { settings.OtherMods = false; Fresh(() => { StoreIn(0, Steel, 300); StoreIn(0, Component, 10); }); },
                () => machine!.Missing(Steel) == 100 && InRack(Steel) == 300, Result, true),
            new("other mods: locked racks are not used", 1500, () => { settings.Reset(); Terminals(false); },
                () => !racks[0].HaulSourceEnabled && machine!.Missing(Steel) == 100 && InRack(Steel) == 300, Result, true),
            new("other mods: starts when the terminals are back on", 4000, () => Terminals(true), () => machine!.Full, Result),
        ];
        if (DefDatabase<ThingDef>.GetNamedSilentFail("PF_Geothermal2") is not { } upgraded) return steps;

        var at = Map.Center + new IntVec3(-9, 0, -8);
        Thing? Plant() => at.GetThingList(Map).FirstOrDefault(t => t is Building && t.def != ThingDefOf.SteamGeyser);
        void Upgrade(Action materials)
        {
            Fresh(materials);
            machine!.Destroy(); machine = null;
            Plant()?.Destroy();
            if (at.GetFirstThing(Map, ThingDefOf.SteamGeyser) == null) GenSpawn.Spawn(ThingDefOf.SteamGeyser, at, Map);
            var comp = ((ThingWithComps)Build("GeothermalGenerator", at)).AllComps.First(x => x.GetType().Name == "CompUpgradable");
            AccessTools.Method(comp.GetType(), "Begin").Invoke(comp, []);
        }
        string State() => $"now {Plant()?.def.defName}, racks hold {InRack(Steel)} steel and {InRack(Component)} components";
        steps.AddRange(
        [
            new("Powered Further: upgrade with materials on the floor", 6000, () =>
            {
                upgraded.SetStatBaseValue(StatDefOf.WorkToBuild, 1500); // the building work is not what's tested
                foreach (var r in DefDatabase<ResearchProjectDef>.AllDefs.Where(r => r.defName.StartsWith("PF_"))) Find.ResearchManager.FinishProject(r, false, null, false);
                Upgrade(() => { Drop(Steel, 100, floor); Drop(Component, 2, floor); });
            }, () => Plant()?.def == upgraded, State),
            new("Powered Further: upgrade with stored materials", 6000, () => Upgrade(() => { StoreIn(0, Steel, 300); StoreIn(0, Component, 10); }),
                () => Plant()?.def == upgraded && InRack(Steel) == 200 && InRack(Component) == 8, State),
            new("Powered Further: reserve is left alone", 4000, () => { Reserves()[Steel] = 250; Upgrade(() => { StoreIn(0, Steel, 300); StoreIn(0, Component, 10); }); },
                () => Plant()?.def != upgraded && InRack(Steel) == 250, State, true),
        ]);
        return steps;
    }
}
