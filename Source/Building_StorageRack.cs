using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace NetworkedStockpiles;

/// <summary>
/// Holds items as real things that are not spawned on the map. Implementing
/// <see cref="IHaulSource"/> lets the base game find them. Pawns deliver and collect
/// at a <see cref="Building_NetworkTerminal"/>, never at the rack.
/// </summary>
public class Building_StorageRack : Building, IHaulSource, IHaulDestination, ISearchableContents
{
    public const int MaxStacks = 10;

    private StackLimitedThingOwner contents;
    private StorageSettings? settings;

    public Building_StorageRack()
    {
        contents = new StackLimitedThingOwner(this, MaxStacks);
    }

    public ThingOwner<Thing> Contents => contents;
    public ThingOwner SearchableContents => contents;

    // Without power or a working terminal the contents are locked: nothing goes in or out.
    public bool HaulSourceEnabled => StorageNetwork.Terminals(this).Any();
    public bool HaulDestinationEnabled => HaulSourceEnabled;

    public bool StorageTabVisible => true;
    public StorageSettings GetStoreSettings() => settings!;
    public StorageSettings GetParentStoreSettings() => def.building.fixedStorageSettings;

    public void Notify_SettingsChanged()
    {
        if (Spawned) Map.listerHaulables.Notify_HaulSourceChanged(this);
    }

    // Pawns never deliver here directly. Items already inside still count as well stored.
    public bool Accepts(Thing t) => contents.Contains(t) && settings!.AllowedToAccept(t);

    public bool HasRoomFor(Thing t) => t is not Pawn && settings!.AllowedToAccept(t) && contents.CanAcceptAnyOf(t);

    public int SpaceRemainingFor(ThingDef stuff)
    {
        var space = (MaxStacks - contents.Count) * stuff.stackLimit;
        foreach (var t in contents)
            if (t.def == stuff) space += Mathf.Max(0, stuff.stackLimit - t.stackCount);
        return space;
    }

    public ThingOwner GetDirectlyHeldThings() => contents;

    public void GetChildHolders(List<IThingHolder> outChildren) =>
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, contents);

    public override void PostMake()
    {
        base.PostMake();
        settings = new StorageSettings(this);
        if (def.building.defaultStorageSettings != null)
            settings.CopyFrom(def.building.defaultStorageSettings);
    }

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        // The game refreshes its count just before a delivery is complete, so bills
        // would act on an old number and make one item too many.
        contents.Received = () => Map?.resourceCounter.UpdateResourceCounts();
        // The game never takes items in containers off its list of things to haul, and errors
        // out if one on that list has since been used up.
        contents.Removed = t => Map?.listerHaulables.Notify_DeSpawned(t);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        // The partial loss from the design plan comes later. For now everything drops.
        if (mode != DestroyMode.WillReplace) contents.TryDropAll(Position, Map, ThingPlaceMode.Near);
        base.DeSpawn(mode);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref contents, "contents", this, MaxStacks);
        Scribe_Deep.Look(ref settings, "settings", this);
    }

    public override string GetInspectString() =>
        (base.GetInspectString() + $"\nStacks stored: {contents.Count} / {MaxStacks}").Trim();
}
