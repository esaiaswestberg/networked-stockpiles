using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>Buildings joined by data cable, or by standing next to each other.</summary>
public class DataNet
{
    public readonly List<NetworkBuilding> Parts = new();
    public readonly List<Building_StorageRack> Racks = new();
    public readonly List<Building_NetworkTerminal> Terminals = new();
    public readonly List<Building_NetworkController> Controllers = new();
    public readonly List<Building_BenchLink> Links = new();

    public void Add(NetworkBuilding part)
    {
        Parts.Add(part);
        switch (part)
        {
            case Building_StorageRack rack: Racks.Add(rack); break;
            case Building_NetworkTerminal terminal: Terminals.Add(terminal); break;
            case Building_NetworkController controller: Controllers.Add(controller); break;
            case Building_BenchLink link: Links.Add(link); break;
        }
    }
}

/// <summary>Works out which buildings are joined. Only does so again after one was added or removed.</summary>
public class DataGrid : MapComponent
{
    private readonly HashSet<NetworkBuilding> parts = new();
    private Dictionary<NetworkBuilding, DataNet>? nets;

    public DataGrid(Map map) : base(map) { }

    public void Add(NetworkBuilding part) { parts.Add(part); Changed(part); }
    public void Remove(NetworkBuilding part) { parts.Remove(part); Changed(part); }

    private void Changed(NetworkBuilding part)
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
            }
        }
        return result;
    }
}

/// <summary>Anything that belongs to a data network.</summary>
public abstract class NetworkBuilding : Building
{
    private DataGrid? grid;

    public DataNet? Net => Spawned ? grid?.NetOf(this) : null;

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        grid = map.GetComponent<DataGrid>();
        grid.Add(this);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        grid?.Remove(this);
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
