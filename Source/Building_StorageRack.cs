using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>
/// Holds items as real things that are not spawned on the map. Implementing
/// <see cref="IHaulSource"/> lets the base game find them. Pawns deliver and collect
/// at a <see cref="Building_NetworkTerminal"/>, never at the rack.
/// The installed <see cref="StorageCell"/>s decide how much fits.
/// </summary>
public class Building_StorageRack : NetworkBuilding, IHaulSource, IHaulDestination, ISearchableContents
{
    public const int CellSlots = 4;

    private StackLimitedThingOwner contents;
    private readonly CellBay bay;
    private StorageSettings? settings;
    // Orders from the player, carried out by haulers.
    private List<StorageCell> toInstall = new(), toRemove = new();

    public Building_StorageRack()
    {
        contents = new StackLimitedThingOwner(this);
        bay = new CellBay(this);
    }

    public ThingOwner<Thing> Contents => contents;
    public ThingOwner SearchableContents => contents;
    public int Capacity => contents.Capacity;
    public IReadOnlyList<StorageCell> Cells => bay.cells.InnerListForReading;
    public List<StorageCell> ToInstall => toInstall;
    public List<StorageCell> ToRemove => toRemove;
    public bool HasFreeSlot => bay.cells.Count < CellSlots;

    // Without power, a controller, or any working terminal or bench link, the contents are locked: nothing goes in or out.
    public bool HaulSourceEnabled => StorageNetwork.IsOpen(this);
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

    private int nextToCheck;

    /// <summary>The next few items to look at, going around all of them in turn.</summary>
    public IEnumerable<Thing> NextToCheck(int count)
    {
        var items = contents.InnerListForReading;
        for (count = Mathf.Min(count, items.Count); count > 0 && items.Count > 0; count--)
        {
            nextToCheck = (nextToCheck + 1) % items.Count;
            yield return items[nextToCheck];
        }
    }

    // A cell with items inside can't be stored in another cell.
    public bool HasRoomFor(Thing t) => t is not Pawn and not StorageCell { StacksUsed: > 0 }
        && settings!.AllowedToAccept(t) && contents.CanAcceptAnyOf(t);

    public int SpaceRemainingFor(ThingDef stuff)
    {
        var space = Mathf.Max(0, Capacity - contents.Count) * stuff.stackLimit;
        foreach (var t in contents)
            if (t.def == stuff) space += Mathf.Max(0, stuff.stackLimit - t.stackCount);
        return space;
    }

    public ThingOwner GetDirectlyHeldThings() => contents;

    public void GetChildHolders(List<IThingHolder> outChildren)
    {
        outChildren.Add(bay);
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, contents);
    }

    /// <summary>Puts a cell in a free slot. Whatever it holds becomes available on the network.</summary>
    public bool Install(StorageCell cell)
    {
        if (!HasFreeSlot || !bay.cells.TryAddOrTransfer(cell, false)) return false;
        toInstall.Remove(cell);
        // The items stay with this cell, so claim them before the rack hands them to one with room.
        contents.Capacity = 999999; // the game's value for no limit
        foreach (var t in cell.Contents.ToList())
        {
            cell.Contents.Remove(t);
            cell.Claimed.Add(t);
            contents.TryAdd(t, false);
        }
        UpdateCapacity();
        return true;
    }

    /// <summary>Takes a cell out together with its items. The caller decides where it goes.</summary>
    public bool Uninstall(StorageCell cell, Pawn? worker = null)
    {
        if (!bay.cells.Contains(cell)) return false;
        toRemove.Remove(cell);
        var items = cell.Claimed.ToList();
        foreach (var t in items)
        {
            contents.Remove(t);
            cell.Contents.TryAdd(t, false);
        }
        bay.cells.Remove(cell);
        UpdateCapacity();
        Map?.resourceCounter.UpdateResourceCounts();
        StopJobsUsing(items, worker); // last, or the pawns would choose the same items again
        return true;
    }

    // Pawns on their way to fetch something would otherwise walk to a place it can't be taken from.
    private void StopJobsUsing(List<Thing> items, Pawn? except)
    {
        if (!Spawned || items.Count == 0) return;
        foreach (var pawn in Map.mapPawns.AllPawnsSpawned.ToList())
            if (pawn != except && pawn.CurJob is { } job && items.Any(t => job.AnyTargetIs(t))) pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
    }

    private void UpdateCapacity()
    {
        contents.Capacity = bay.cells.InnerListForReading.Sum(c => c.Capacity);
        if (Spawned) (PowerComp as CompPowerTrader)?.SetUpPowerVars();
    }

    // Food goes to stasis cells first, and everything else to them last.
    private void Claim(Thing item)
    {
        var cells = bay.cells.InnerListForReading;
        if (cells.Any(c => c.Claimed.Contains(item))) return;
        var rots = Rots(item);
        cells.Where(HasRoom).OrderByDescending(c => c.Props.stasis == rots).FirstOrDefault()?.Claimed.Add(item);
    }

    private static bool HasRoom(StorageCell cell) => cell.Claimed.Count < cell.Capacity;
    private static bool Rots(Thing item) => item.TryGetComp<CompRottable>() is { } rot && rot.Stage != RotStage.Dessicated;

    public bool IsInStasis(Thing item)
    {
        if (!this.IsPowered()) return false;
        foreach (var cell in bay.cells.InnerListForReading)
            if (cell.Props.stasis && cell.Claimed.Contains(item)) return true;
        return false;
    }

    /// <summary>Moves food into stasis cells when they have room, or by swapping with something that doesn't rot.</summary>
    private void SortCells()
    {
        var cells = bay.cells.InnerListForReading;
        if (!cells.Any(c => c.Props.stasis) || cells.All(c => c.Props.stasis)) return;
        foreach (var from in cells)
        {
            if (from.Props.stasis) continue;
            foreach (var food in from.Claimed.Where(Rots).ToList())
            {
                var to = cells.Find(c => c.Props.stasis && (HasRoom(c) || c.Claimed.Any(t => !Rots(t))));
                if (to == null) return;
                if (!HasRoom(to))
                {
                    var other = to.Claimed.First(t => !Rots(t));
                    to.Claimed.Remove(other);
                    from.Claimed.Add(other);
                }
                from.Claimed.Remove(food);
                to.Claimed.Add(food);
            }
        }
    }

    protected override void Tick()
    {
        base.Tick();
        if (this.IsHashIntervalTick(250)) SortCells();
        RackCheckPatch.Tick(this);
    }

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
        contents.Added = Claim;
        contents.Removed = t =>
        {
            foreach (var cell in Cells) cell.Claimed.Remove(t);
            // The game never takes items in containers off its list of things to haul, and errors
            // out if one on that list has since been used up.
            Map?.listerHaulables.Notify_DeSpawned(t);
        };
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        // Taking a rack down keeps everything safe in its cells. Destroying it doesn't.
        if (mode == DestroyMode.KillFinalize) LoseContents(NetworkedStockpilesMod.Settings.Survival);
        if (mode != DestroyMode.WillReplace)
        {
            foreach (var cell in Cells.ToList())
            {
                Uninstall(cell);
                GenPlace.TryPlaceThing(cell, Position, Map, ThingPlaceMode.Near);
            }
            contents.TryDropAll(Position, Map, ThingPlaceMode.Near);
            toInstall.Clear();
            toRemove.Clear();
        }
        base.DeSpawn(mode);
    }

    /// <summary>Part of every stack is lost. What is left is damaged and falls out of its cell.</summary>
    private void LoseContents(float survival)
    {
        if (survival >= 1f) return;
        var lost = 0;
        foreach (var cell in Cells.ToList())
        {
            Uninstall(cell);
            foreach (var item in cell.Contents.ToList())
            {
                var kept = GenMath.RoundRandom(item.stackCount * survival);
                lost += item.stackCount - kept;
                cell.Contents.Remove(item);
                if (kept == 0) { item.Destroy(); continue; }
                item.stackCount = kept;
                if (item.def.useHitPoints) item.HitPoints = Mathf.Max(1, Mathf.RoundToInt(item.HitPoints * Rand.Range(0.4f, 0.9f)));
                GenPlace.TryPlaceThing(item, Position, Map, ThingPlaceMode.Near);
            }
            if (Rand.Chance(survival)) GenPlace.TryPlaceThing(cell, Position, Map, ThingPlaceMode.Near);
            else cell.Destroy();
        }
        if (lost > 0) Messages.Message("NS_RackLost".Translate(lost), new TargetInfo(Position, Map), MessageTypeDefOf.NegativeEvent);
    }

    public override void SettingsChanged()
    {
        base.SettingsChanged();
        UpdateCapacity();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref contents, "contents", this);
        Scribe_Deep.Look(ref bay.cells, "cells", bay);
        Scribe_Deep.Look(ref settings, "settings", this);
        Scribe_Collections.Look(ref toInstall, "toInstall", LookMode.Reference);
        Scribe_Collections.Look(ref toRemove, "toRemove", LookMode.Reference);
        if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
        bay.cells ??= new ThingOwner<StorageCell>(bay);
        toInstall ??= new List<StorageCell>();
        toRemove ??= new List<StorageCell>();
        toInstall.RemoveAll(c => c == null);
        toRemove.RemoveAll(c => c == null);
        UpdateCapacity();
        foreach (var t in contents) Claim(t);
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (var gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        var install = new Command_Action
        {
            defaultLabel = "NS_InstallCell".Translate(),
            defaultDesc = "NS_InstallCellDesc".Translate(),
            icon = CellTextures.Install,
            action = () => Find.WindowStack.Add(new FloatMenu(InstallOptions().ToList())),
        };
        if (bay.cells.Count + toInstall.Count - toRemove.Count >= CellSlots) install.Disable("NS_NoFreeSlot".Translate());
        yield return install;
        if (bay.cells.Count == 0 && toInstall.Count == 0) yield break;
        yield return new Command_Action
        {
            defaultLabel = "NS_RemoveCell".Translate(),
            defaultDesc = "NS_RemoveCellDesc".Translate(),
            icon = CellTextures.Remove,
            action = () => Find.WindowStack.Add(new FloatMenu(RemoveOptions().ToList())),
        };
    }

    /// <summary>One option per kind of empty cell, and one for every cell with items in it.</summary>
    public IEnumerable<FloatMenuOption> InstallOptions()
    {
        var ordered = Map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>().SelectMany(r => r.toInstall).ToHashSet();
        var cells = Map.listerThings.AllThings.OfType<StorageCell>()
            .Concat(Map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>()
                .Where(r => r.HaulSourceEnabled).SelectMany(r => r.Contents.OfType<StorageCell>()))
            .Where(c => !ordered.Contains(c) && !c.IsForbidden(Faction.OfPlayer))
            .OrderBy(c => c.PositionHeld.DistanceToSquared(Position)).ToList();
        foreach (var group in cells.Where(c => c.StacksUsed == 0).GroupBy(c => c.def))
        {
            var cell = group.First();
            yield return new FloatMenuOption("NS_InstallEmpty".Translate(cell.LabelCap, cell.Capacity, group.Count()), () => toInstall.Add(cell), cell.def);
        }
        foreach (var cell in cells.Where(c => c.StacksUsed > 0))
            yield return new FloatMenuOption(cell.LabelCap, () => toInstall.Add(cell), cell.def);
        if (cells.Count == 0) yield return new FloatMenuOption("NS_NoCells".Translate(), null);
    }

    public IEnumerable<FloatMenuOption> RemoveOptions()
    {
        foreach (var cell in Cells)
            yield return toRemove.Contains(cell)
                ? new FloatMenuOption("NS_CancelRemoval".Translate(cell.LabelCap), () => toRemove.Remove(cell), cell.def)
                : new FloatMenuOption(cell.LabelCap, () => toRemove.Add(cell), cell.def);
        foreach (var cell in toInstall)
            yield return new FloatMenuOption("NS_CancelInstall".Translate(cell.LabelCap), () => toInstall.Remove(cell), cell.def);
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        text += "NS_StacksStored".Translate(contents.Count, Capacity) + "\n" + "NS_CellsInstalled".Translate(bay.cells.Count, CellSlots);
        if (toInstall.Count + toRemove.Count > 0) text += "\n" + "NS_CellOrders".Translate(toInstall.Count, toRemove.Count);
        if (this.IsPowered() && !HaulSourceEnabled)
            text += "\n" + (StorageNetwork.ActiveController(this) == null ? "NS_NoController" : "NS_NoTerminal").Translate();
        return text;
    }
}

/// <summary>
/// The game keeps checking whether items should move to better storage. In a stockpile it looks at
/// four cells per tick, but in containers at everything in four of them, which is slow for full racks.
/// With many containers it also never gets to the last ones. So racks do this themselves, bit by bit.
/// </summary>
[HarmonyPatch(typeof(ListerHaulables), "HaulSourcesCheckTick")]
public static class RackCheckPatch
{
    private const int Interval = 15, ItemsAtOnce = 4;
    private static readonly System.Action<ListerHaulables, Thing> Check =
        AccessTools.MethodDelegate<System.Action<ListerHaulables, Thing>>(AccessTools.Method(typeof(ListerHaulables), "Check"));

    public static void Prefix(ref List<IHaulSource> haulList) => haulList = haulList.FindAll(s => s is not Building_StorageRack);

    public static void Tick(Building_StorageRack rack)
    {
        if (!rack.Spawned || !rack.IsHashIntervalTick(Interval)) return;
        foreach (var item in rack.NextToCheck(ItemsAtOnce)) Check(rack.Map.listerHaulables, item);
    }
}

[StaticConstructorOnStartup]
public static class CellTextures
{
    public static readonly Texture2D Install = ContentFinder<Texture2D>.Get("UI/NetworkedStockpiles/InstallCell");
    public static readonly Texture2D Remove = ContentFinder<Texture2D>.Get("UI/NetworkedStockpiles/RemoveCell");
}
