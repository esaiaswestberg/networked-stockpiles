using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>The devices of a network that work at a certain moment. Never changes once made.</summary>
public class WorkingDevices
{
    private readonly int tick = Find.TickManager.TicksGame, frame = RealTime.frameCount;
    /// <summary>The clock stands still while the game is paused, but power can still be connected then. So the frame counts too.</summary>
    public bool UpToDate => tick == Find.TickManager.TicksGame && frame == RealTime.frameCount;
    /// <summary>The oldest one is in charge.</summary>
    public readonly Building_NetworkController? Controller;
    public readonly Building_StorageRack[] Racks;
    public readonly Building_NetworkTerminal[] Terminals;
    private readonly DataNet net;
    private Building_Machine[]? machines;
    private Building_CraftingProcessor[]? processors;
    // Rarely asked for, so not worked out every tick.
    public Building_Machine[] Machines => machines ??= net.Machines.Where(StorageNetwork.IsWorking).ToArray();
    public Building_CraftingProcessor[] Processors => processors ??= net.Processors.Where(StorageNetwork.IsWorking).ToArray();
    public readonly bool HasLink;

    public WorkingDevices(DataNet net)
    {
        Controller = net.Controllers.Where(StorageNetwork.IsWorking).OrderBy(c => c.thingIDNumber).FirstOrDefault();
        Racks = net.Racks.Where(StorageNetwork.IsWorking).ToArray();
        Terminals = net.Terminals.Where(StorageNetwork.IsWorking).ToArray();
        this.net = net;
        HasLink = net.Links.Any(StorageNetwork.IsWorking);
    }
}

/// <summary>Buildings joined by data cable, or by standing next to each other.</summary>
public class DataNet
{
    public readonly List<NetworkBuilding> Parts = new();
    public readonly List<Building_StorageRack> Racks = new();
    public readonly List<Building_NetworkTerminal> Terminals = new();
    public readonly List<Building_NetworkController> Controllers = new();
    public readonly List<Building_BenchLink> Links = new();
    public readonly List<Building_Machine> Machines = new();
    public readonly List<Building_CraftingProcessor> Processors = new();

    private WorkingDevices? now;

    /// <summary>The game asks hundreds of times per tick, so look only once in each.</summary>
    public WorkingDevices Now => now is { UpToDate: true } known ? known : now = new WorkingDevices(this);

    /// <summary>Look again, even in the same tick.</summary>
    public void Forget() => now = null;

    public void Add(NetworkBuilding part)
    {
        Parts.Add(part);
        switch (part)
        {
            case Building_StorageRack rack: Racks.Add(rack); break;
            case Building_NetworkTerminal terminal: Terminals.Add(terminal); break;
            case Building_NetworkController controller: Controllers.Add(controller); break;
            case Building_BenchLink link: Links.Add(link); break;
            case Building_Machine machine: Machines.Add(machine); break;
            case Building_CraftingProcessor processor: Processors.Add(processor); break;
        }
    }
}

/// <summary>Works out which buildings are joined. Only does so again after one was added or removed.</summary>
public class DataGrid : MapComponent
{
    private readonly HashSet<NetworkBuilding> parts = new();
    private Dictionary<NetworkBuilding, DataNet>? nets;

    // Items the player brought out, and until when pawns should leave them out.
    private Dictionary<Thing, int> keptOut = new();

    public DataGrid(Map map) : base(map) { }

    public void KeepOut(Thing item) => keptOut[item] = Find.TickManager.TicksGame + GenDate.TicksPerDay;

    /// <summary>Whether the player brought this out less than a day ago and it still lies there.</summary>
    public bool IsKeptOut(Thing item) =>
        keptOut.Count > 0 && item.Spawned && keptOut.TryGetValue(item, out var until) && Find.TickManager.TicksGame < until;

    public override void MapComponentTick()
    {
        if (keptOut.Count == 0 || Find.TickManager.TicksGame % 2500 != 0) return;
        foreach (var item in keptOut.Keys.ToList())
        {
            if (item.Spawned && Find.TickManager.TicksGame < keptOut[item]) continue;
            keptOut.Remove(item);
            if (item.Spawned) map.listerHaulables.Notify_Unforbidden(item); // look at it again
        }
    }

    public override void ExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving) keptOut.RemoveAll(x => !x.Key.Spawned);
        var items = keptOut.Keys.ToList();
        var until = keptOut.Values.ToList();
        Scribe_Collections.Look(ref items, "keptOut", LookMode.Reference);
        Scribe_Collections.Look(ref until, "keptOutUntil", LookMode.Value);
        if (Scribe.mode == LoadSaveMode.LoadingVars) loadedUntil = until;
        if (Scribe.mode != LoadSaveMode.ResolvingCrossRefs || items == null || loadedUntil == null) return;
        keptOut = new();
        for (var i = 0; i < items.Count && i < loadedUntil.Count; i++)
            if (items[i] != null) keptOut[items[i]] = loadedUntil[i];
        loadedUntil = null;
    }

    private List<int>? loadedUntil;

    public void Add(NetworkBuilding part) { parts.Add(part); Changed(part); }
    public void Remove(NetworkBuilding part) { parts.Remove(part); Changed(part); }

    /// <summary>Devices waiting for a colonist to fix them.</summary>
    public List<NetworkBuilding> Faulty { get; } = new();

    /// <summary>Works out the networks anew when they are next needed.</summary>
    public void Changed(NetworkBuilding part)
    {
        nets = null;
        // Cables next to it are drawn differently now.
        foreach (var cell in part.OccupiedRect().ExpandedBy(1))
            if (cell.InBounds(map)) map.mapDrawer.MapMeshDirty(cell, MapMeshFlagDefOf.Buildings);
    }

    public IEnumerable<DataNet> Nets => Current.Values.Distinct();

    public DataNet? NetOf(NetworkBuilding part) => Current.TryGetValue(part, out var net) ? net : null;

    public bool HasPartAt(IntVec3 cell) => cell.InBounds(map) && cell.GetThingList(map).Any(t => t is NetworkBuilding);

    private Dictionary<NetworkBuilding, DataNet> Current
    {
        get
        {
            // Finish the new one before anyone can see it.
            if (nets is { } ready) return ready;
            var built = Build();
            nets = built;
            return built;
        }
    }

    private Dictionary<NetworkBuilding, DataNet> Build()
    {
        var at = new Dictionary<IntVec3, List<NetworkBuilding>>();
        foreach (var part in parts)
            foreach (var cell in part.OccupiedRect())
            {
                if (!at.TryGetValue(cell, out var list)) at[cell] = list = new List<NetworkBuilding>();
                list.Add(part);
            }
        var result = new Dictionary<NetworkBuilding, DataNet>();
        var open = new Stack<NetworkBuilding>();
        foreach (var start in parts)
        {
            if (result.ContainsKey(start)) continue;
            var net = new DataNet();
            result[start] = net;
            open.Push(start);
            while (open.Count > 0)
            {
                var part = open.Pop();
                net.Add(part);
                foreach (var cell in part.OccupiedRect())
                    foreach (var offset in GenAdj.CardinalDirectionsAndInside)
                        if (at.TryGetValue(cell + offset, out var neighbors))
                            foreach (var next in neighbors)
                                if (next.Faction == part.Faction && result.TryAdd(next, net)) open.Push(next);
                if (part is Building_WirelessRelay relay)
                    foreach (var other in parts)
                        if (other is Building_WirelessRelay far && relay.Reaches(far) && result.TryAdd(far, net)) open.Push(far);
            }
        }
        return result;
    }
}

/// <summary>Anything that belongs to a data network.</summary>
public abstract class NetworkBuilding : Building
{
    private DataGrid? grid;
    private CompStunnable? stun;

    /// <summary>Knocked out by an EMP.</summary>
    public bool Stunned => stun is { StunHandler.Stunned: true } && NetworkedStockpilesMod.Settings.Emp;

    public DataNet? Net => Spawned ? grid?.NetOf(this) : null;

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        grid = map.GetComponent<DataGrid>();
        grid.Add(this);
        stun = GetComp<CompStunnable>();
        if (Fault != NetworkFault.None) grid.Faulty.Add(this);
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned || !this.IsHashIntervalTick(DeviceHeat.Interval)) return;
        DeviceHeat.Update(this);
        if (Fault != NetworkFault.None && Find.TickManager.TicksGame >= faultEnds) EndFault();
    }

    private NetworkFault fault;
    private int faultEnds;

    public NetworkFault Fault => fault;

    /// <summary>Has power, but can't be used until it is fixed.</summary>
    public bool Disabled => fault is NetworkFault.Corrupted or NetworkFault.Hacked;

    public void StartFault(NetworkFault kind)
    {
        fault = kind;
        faultEnds = Find.TickManager.TicksGame + IncidentWorker_NetworkFault.LastsTicks;
        if (grid?.Faulty.Contains(this) == false) grid.Faulty.Add(this);
        Net?.Forget();
    }

    public void EndFault()
    {
        fault = NetworkFault.None;
        grid?.Faulty.Remove(this);
        Net?.Forget();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref fault, "fault");
        Scribe_Values.Look(ref faultEnds, "faultEnds");
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (fault == NetworkFault.None) return text;
        return (text.NullOrEmpty() ? "" : text + "\n") + $"NS_Fault{fault}".Translate();
    }

    public virtual void SettingsChanged()
    {
        (PowerComp as CompPowerTrader)?.SetUpPowerVars();
        Net?.Forget();
    }

    /// <summary>Power was switched on or off, or an EMP hit.</summary>
    protected override void ReceiveCompSignal(string signal)
    {
        base.ReceiveCompSignal(signal);
        Net?.Forget();
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        grid?.Remove(this);
        grid?.Faulty.Remove(this);
        grid = null;
        base.DeSpawn(mode);
    }

    public override void DrawExtraSelectionOverlays()
    {
        base.DrawExtraSelectionOverlays();
        if (Net is { } net) GenDraw.DrawFieldEdges(net.Parts.SelectMany(p => p.OccupiedRect().Cells).Distinct().ToList());
    }
}

public class Building_DataCable : NetworkBuilding
{
    private Graphic? linked;

    public override Graphic Graphic => linked ??= new Graphic_DataCable(
        GraphicDatabase.Get<Graphic_Single>(def.graphicData.texPath, def.graphicData.shaderType?.Shader ?? ShaderDatabase.Cutout, def.graphicData.drawSize, def.graphicData.color));
}

/// <summary>Joins up with every network building, not only with other cables.</summary>
public class Graphic_DataCable : Graphic_Linked
{
    public Graphic_DataCable(Graphic subGraphic) : base(subGraphic) { }

    public override bool ShouldLinkWith(IntVec3 c, Thing parent) =>
        parent.Spawned && parent.Map.GetComponent<DataGrid>().HasPartAt(c);
}

/// <summary>Allows one cable per cell, and shows the existing networks while placing.</summary>
public class PlaceWorker_DataCable : PlaceWorker
{
    public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing? thingToIgnore = null, Thing? thing = null) =>
        !loc.GetThingList(map).Any(t => t != thingToIgnore && (t.def == checkingDef || t.def.entityDefToBuild == checkingDef));
}

public class PlaceWorker_ShowNetworks : PlaceWorker
{
    public override void DrawGhost(ThingDef def, IntVec3 center, Rot4 rot, UnityEngine.Color ghostCol, Thing? thing = null)
    {
        foreach (var net in Find.CurrentMap.GetComponent<DataGrid>().Nets)
            GenDraw.DrawFieldEdges(net.Parts.SelectMany(p => p.OccupiedRect().Cells).Distinct().ToList());
    }
}
