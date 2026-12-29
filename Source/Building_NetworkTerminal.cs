using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>
/// Where pawns deliver and collect items. It holds nothing itself: deliveries go
/// straight to a rack on the same network.
/// </summary>
public class Building_NetworkTerminal : Building, IHaulDestination, IHaulEnroute, IThingHolder
{
    private readonly TerminalInbox inbox;
    private StorageSettings? settings;

    public Building_NetworkTerminal() => inbox = new TerminalInbox(this);

    public bool HaulDestinationEnabled => this.IsPowered();
    public bool Accepts(Thing t) =>
        settings!.AllowedToAccept(t) && StorageNetwork.Racks(this).Any(r => r.HasRoomFor(t));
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

    public override string GetInspectString() =>
        (base.GetInspectString() + $"\nConnected racks: {StorageNetwork.Racks(this).Count()}").Trim();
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
        foreach (var rack in StorageNetwork.Racks(terminal).Where(r => r.HasRoomFor(item)).ToList())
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
