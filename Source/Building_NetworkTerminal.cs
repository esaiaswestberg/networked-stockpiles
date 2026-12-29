using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>
/// Where pawns deliver and collect items. It holds nothing itself: deliveries go
/// straight to a rack on the same network.
/// </summary>
public class Building_NetworkTerminal : NetworkBuilding, IHaulDestination, IHaulEnroute, IThingHolder
{
    private readonly TerminalInbox inbox;
    private StorageSettings? settings;
    private List<EjectOrder> orders = new();

    public Building_NetworkTerminal() => inbox = new TerminalInbox(this);

    public const int EjectInterval = 60;

    /// <summary>What the player wants brought out here, first order first.</summary>
    public List<EjectOrder> Orders => orders;

    public void Eject(ThingDef def, ThingDef? stuff, int count)
    {
        if (orders.Find(o => o.Item == null && o.Def == def && o.Stuff == stuff) is { } same) same.Count += count;
        else orders.Add(new EjectOrder { Def = def, Stuff = stuff, Count = count });
    }

    public void Eject(Thing item)
    {
        if (orders.All(o => o.Item != item)) orders.Add(new EjectOrder { Def = item.def, Stuff = item.Stuff, Item = item, Count = item.stackCount });
    }

    /// <summary>Brings out up to one stack. Prefers items that no pawn is on its way to fetch.</summary>
    private void EjectNext()
    {
        orders.RemoveAll(o => o.Count <= 0 || o.Def == null || (o.Item != null && StorageNetwork.RackOf(o.Item) == null));
        if (orders.Count == 0) return;
        var stored = StorageNetwork.Racks(this).SelectMany(r => r.Contents).ToList();
        foreach (var order in orders)
        {
            var item = stored.Where(order.Matches).OrderBy(t => Map.reservationManager.IsReservedByAnyoneOf(t, Faction.OfPlayer)).FirstOrDefault();
            if (item == null) continue;
            var taken = item.SplitOff(System.Math.Min(System.Math.Min(order.Count, item.stackCount), item.def.stackLimit));
            order.Count -= taken.stackCount;
            var grid = Map.GetComponent<DataGrid>();
            if (!GenPlace.TryPlaceThing(taken, Position, Map, ThingPlaceMode.Near, (placed, _) => grid.KeepOut(placed)))
            {
                order.Count += taken.stackCount;
                inbox.TryAdd(taken);
            }
            Map.resourceCounter.UpdateResourceCounts();
            return;
        }
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned) return;
        if (orders.Count > 0 && this.IsHashIntervalTick(EjectInterval)) EjectNext();
        if (Fault == NetworkFault.Runaway && this.IsHashIntervalTick(RunawayInterval)) ThrowOutSomething();
    }

    private const int RunawayInterval = 500;

    /// <summary>What a runaway terminal does. Haulers may put it straight back.</summary>
    private void ThrowOutSomething()
    {
        var stored = StorageNetwork.Racks(this).SelectMany(r => r.Contents)
            .Where(t => !Map.reservationManager.IsReservedByAnyoneOf(t, Faction.OfPlayer));
        if (!stored.TryRandomElement(out var item)) return;
        var taken = item.SplitOff(System.Math.Min(item.stackCount, item.def.stackLimit));
        if (!GenPlace.TryPlaceThing(taken, Position, Map, ThingPlaceMode.Near)) inbox.TryAdd(taken);
        Map.resourceCounter.UpdateResourceCounts();
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (var gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction == Faction.OfPlayer) yield return Dialog_Network.OpenCommand(this);
    }

    public bool HaulDestinationEnabled => this.IsPowered();

    public bool Accepts(Thing t)
    {
        if (!settings!.AllowedToAccept(t) || Map.GetComponent<DataGrid>().IsKeptOut(t)) return false;
        var racks = StorageNetwork.Racks(this).Where(r => r.HasRoomFor(t));
        // Something already in one of these racks may only move to a rack with a higher priority.
        // Otherwise pawns would keep carrying it from the racks to the same racks.
        if (StorageNetwork.RackOf(t) is { } current && current.Accepts(t) && StorageNetwork.Racks(this).Contains(current))
            racks = racks.Where(r => r.GetStoreSettings().Priority > current.GetStoreSettings().Priority);
        return racks.Any();
    }

    public int SpaceRemainingFor(ThingDef stuff) => StorageNetwork.Racks(this).Sum(r => r.SpaceRemainingFor(stuff));

    public bool StorageTabVisible => true;
    public StorageSettings GetStoreSettings() => settings!;
    public StorageSettings GetParentStoreSettings() => def.building.fixedStorageSettings;
    public void Notify_SettingsChanged() { }

    public ThingOwner GetDirectlyHeldThings() => inbox;
    public void GetChildHolders(List<IThingHolder> outChildren) { }

    public override void PostMake()
    {
        base.PostMake();
        settings = new StorageSettings(this);
        settings.CopyFrom(def.building.defaultStorageSettings);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref settings, "settings", this);
        Scribe_Collections.Look(ref orders, "ejectOrders", LookMode.Deep);
        orders ??= new List<EjectOrder>();
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        return this.IsPowered() && StorageNetwork.ActiveController(this) == null
            ? text + "NS_NoController".Translate()
            : text + "NS_ConnectedRacks".Translate(StorageNetwork.Racks(this).Count());
    }
}

/// <summary>
/// Always empty, so the game never counts items twice. Anything added is passed on to the racks.
/// </summary>
public class TerminalInbox : ThingOwner<Thing>
{
    private readonly Building_NetworkTerminal terminal;

    public TerminalInbox(Building_NetworkTerminal terminal) : base(terminal) => this.terminal = terminal;

    public override int GetCountCanAccept(Thing item, bool canMergeWithExistingStacks = true)
    {
        var room = StorageNetwork.Racks(terminal).Where(r => r.HasRoomFor(item))
            .Sum(r => r.Contents.GetCountCanAccept(item, canMergeWithExistingStacks));
        return room < item.stackCount ? room : item.stackCount;
    }

    public override int TryAdd(Thing item, int count, bool canMergeWithExistingStacks = true)
    {
        var left = count;
        foreach (var rack in StorageNetwork.Racks(terminal).Where(r => r.HasRoomFor(item))
                     .OrderByDescending(r => r.GetStoreSettings().Priority).ToList())
        {
            // An item that is added whole may be merged away, so read its size first.
            var fits = System.Math.Min(left, rack.Contents.GetCountCanAccept(item, canMergeWithExistingStacks));
            if (fits <= 0) continue;
            left -= rack.Contents.TryAdd(item.SplitOff(fits), canMergeWithExistingStacks) ? fits : 0;
            if (left <= 0) break;
        }
        return count - left;
    }

    public override bool TryAdd(Thing item, bool canMergeWithExistingStacks = true)
    {
        var count = item.stackCount;
        return TryAdd(item, count, canMergeWithExistingStacks) == count;
    }
}
