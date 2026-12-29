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

    public Building_NetworkTerminal() => inbox = new TerminalInbox(this);

    public bool HaulDestinationEnabled => this.IsPowered();

    public bool Accepts(Thing t)
    {
        if (!settings!.AllowedToAccept(t)) return false;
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
