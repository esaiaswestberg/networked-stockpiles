using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>Home of a few drones. They collect loose items for the network, and bring building materials from it.</summary>
public class Building_DroneDock : NetworkBuilding, IThingHolder
{
    public const int MaxDrones = 2;
    private const int SearchInterval = 120, ReplaceTicks = GenDate.TicksPerHour * 6, MaxTries = 6;

    private ThingOwner<DeliveryDrone> docked;
    private List<DeliveryDrone> flying = new();
    private readonly TerminalInbox inbox;
    private int replacing;
    public bool Collects = true, Delivers = true;

    public Building_DroneDock()
    {
        docked = new ThingOwner<DeliveryDrone>(this);
        inbox = new TerminalInbox(this);
    }

    public IReadOnlyList<DeliveryDrone> Flying => flying;
    public ThingOwner<DeliveryDrone> Docked => docked;
    private int Count => docked.Count + flying.Count;

    public ThingOwner GetDirectlyHeldThings() => docked;
    public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, docked);

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        if (!respawningAfterLoad)
            while (Count < MaxDrones) AddDrone();
    }

    private void AddDrone()
    {
        var drone = (DeliveryDrone)ThingMaker.MakeThing(ThingDef.Named("NS_DeliveryDrone"));
        drone.Dock = this;
        docked.TryAdd(drone, false);
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned) return;
        flying.RemoveAll(d => d is not { Destroyed: false, Spawned: true });
        if (!this.IsPowered()) return;
        foreach (var drone in docked) drone.Recharge();
        if (Count < MaxDrones && this.IsHashIntervalTick(60)) ReplaceLost(60);
        if (docked.Count > 0 && this.IsHashIntervalTick(SearchInterval)) SendDrone();
    }

    /// <summary>A lost drone is built anew from the network's stock.</summary>
    private void ReplaceLost(int ticks)
    {
        if (replacing == 0)
        {
            if (!TakeStock(ThingDefOf.ComponentIndustrial, 2, true) || !TakeStock(ThingDefOf.Steel, 40, true)) return;
            TakeStock(ThingDefOf.ComponentIndustrial, 2, false);
            TakeStock(ThingDefOf.Steel, 40, false);
        }
        replacing += ticks;
        if (replacing < ReplaceTicks) return;
        replacing = 0;
        AddDrone();
    }

    private IEnumerable<Thing> Free(ThingDef def) => StorageNetwork.Racks(this).SelectMany(r => r.Contents)
        .Where(t => t.def == def && !Map.reservationManager.IsReservedByAnyoneOf(t, Faction.OfPlayer));

    private bool TakeStock(ThingDef def, int count, bool onlyLook)
    {
        var items = Free(def).ToList();
        if (items.Count == 0 || items.Sum(t => t.stackCount) < count || NetworkStock.Spare(items[0]) < count) return false;
        if (onlyLook) return true;
        foreach (var item in items)
        {
            var part = item.SplitOff(Math.Min(count, item.stackCount));
            count -= part.stackCount;
            part.Destroy();
            if (count <= 0) break;
        }
        return true;
    }

    private void SendDrone()
    {
        if (StorageNetwork.ActiveController(this) == null || StorageNetwork.Racks(this).Count == 0) return;
        var drone = docked.InnerListForReading.MaxBy(d => d.Charge)!;
        if (drone.Charge < DeliveryDrone.MinCharge) return;
        if ((Delivers && TryDeliver(drone)) || (Collects && TryCollect(drone))) return;
    }

    /// <summary>Items and buildings that a drone of any dock is already flying to.</summary>
    private IEnumerable<DeliveryDrone> AllFlying =>
        Map.listerBuildings.AllBuildingsColonistOfClass<Building_DroneDock>().SelectMany(d => d.flying);

    private bool TryDeliver(DeliveryDrone drone)
    {
        var sites = Map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame)
            .Concat(Map.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint).Where(b => b is Blueprint_Build && b.def.entityDefToBuild is ThingDef))
            .Where(t => t.Faction == Faction.OfPlayer && !t.IsForbidden(Faction.OfPlayer)).ToList();
        if (sites.Count == 0) return false;
        var stock = NetworkStock.Amounts(this);
        var tries = 0;
        foreach (var site in sites.OrderBy(t => t.Position.DistanceToSquared(Position)))
        {
            foreach (var cost in ((IConstructible)site).TotalMaterialCost())
            {
                if (!stock.ContainsKey(cost.thingDef)) continue;
                var needed = Needed(site, cost.thingDef);
                if (needed <= 0) continue;
                if (site is Blueprint && GenConstruct.FirstBlockingThing(site, null) != null) break;
                var item = Free(cost.thingDef).FirstOrDefault();
                if (item == null) continue;
                var count = Math.Min(Math.Min(needed, item.stackCount), Math.Min(DeliveryDrone.CanCarry(item), NetworkStock.Spare(item)));
                if (count <= 0) continue;
                if (++tries > MaxTries) return false;
                if (drone.PathTo(Position, Map, site) is not { } path) break;
                Launch(drone);
                drone.Cargo.TryAdd(item.SplitOff(count));
                drone.StartDelivery(site, path);
                Map.resourceCounter.UpdateResourceCounts();
                return true;
            }
        }
        return false;
    }

    /// <summary>What a building still lacks, apart from what colonists and drones are bringing.</summary>
    public int Needed(Thing site, ThingDef def, DeliveryDrone? except = null)
    {
        var needed = ((IConstructible)site).ThingCountNeeded(def);
        if (site is IHaulEnroute enroute) needed -= Map.enrouteManager.GetEnroute(enroute, def, null);
        foreach (var other in AllFlying)
            if (other != except && other.Target == site) needed -= other.Cargo.TotalStackCountOfDef(def);
        return needed;
    }

    private bool TryCollect(DeliveryDrone drone)
    {
        var taken = new HashSet<Thing>(AllFlying.Select(d => d.Target).OfType<Thing>());
        var tries = 0;
        foreach (var item in Map.listerHaulables.ThingsPotentiallyNeedingHauling().Where(t => t.Spawned)
                     .OrderBy(t => t.Position.DistanceToSquared(Position)).ToList())
        {
            if (taken.Contains(item) || !MayCollect(item)) continue;
            if (++tries > MaxTries) return false;
            if (drone.PathTo(Position, Map, item) is not { } path) continue;
            Launch(drone);
            drone.StartCollecting(item, path);
            return true;
        }
        return false;
    }

    public bool MayCollect(Thing item)
    {
        if (!item.Spawned || item is Pawn || DeliveryDrone.CanCarry(item) <= 0 || item.IsForbidden(Faction.OfPlayer) || item.IsBurning()
            || item.Position.Fogged(Map) || Map.reservationManager.IsReservedByAnyoneOf(item, Faction.OfPlayer)
            || Map.GetComponent<DataGrid>().IsKeptOut(item)) return false;
        var now = StoreUtility.CurrentStoragePriorityOf(item, false);
        var best = StoragePriority.Unstored;
        foreach (var rack in StorageNetwork.Racks(this))
            if (rack.GetStoreSettings().Priority > best && rack.HasRoomFor(item)) best = rack.GetStoreSettings().Priority;
        // Something that belongs in a more important stockpile is left for the colonists.
        return best > now && !(StoreUtility.TryFindBestBetterStoreCellFor(item, null, Map, best, Faction.OfPlayer, out _, false));
    }

    private void Launch(DeliveryDrone drone)
    {
        docked.Remove(drone);
        GenSpawn.Spawn(drone, Position, Map);
        flying.Add(drone);
    }

    /// <summary>A drone is back. Its cargo goes into the racks, or beside the dock if they are full or off.</summary>
    public void Land(DeliveryDrone drone)
    {
        foreach (var item in drone.Cargo.ToList())
        {
            drone.Cargo.Remove(item);
            if (StorageNetwork.ActiveController(this) == null || !inbox.TryAdd(item))
                if (!item.Destroyed && item.stackCount > 0 && item.ParentHolder == null) GenPlace.TryPlaceThing(item, Position, Map, ThingPlaceMode.Near);
        }
        Map.resourceCounter.UpdateResourceCounts();
        flying.Remove(drone);
        drone.DeSpawn();
        docked.TryAdd(drone, false);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        // Drones can't do anything without their dock.
        foreach (var drone in flying.ToList())
            if (!drone.Destroyed) drone.Destroy(DestroyMode.KillFinalize);
        flying.Clear();
        base.DeSpawn(mode);
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (var gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        yield return new Command_Toggle
        {
            defaultLabel = "NS_DroneCollect".Translate(), defaultDesc = "NS_DroneCollectDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/NetworkedStockpiles/InstallCell"),
            isActive = () => Collects, toggleAction = () => Collects = !Collects,
        };
        yield return new Command_Toggle
        {
            defaultLabel = "NS_DroneDeliver".Translate(), defaultDesc = "NS_DroneDeliverDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/NetworkedStockpiles/RemoveCell"),
            isActive = () => Delivers, toggleAction = () => Delivers = !Delivers,
        };
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        text += "NS_Drones".Translate(docked.Count, flying.Count);
        if (docked.Count > 0) text += "\n" + "NS_DroneCharge".Translate(docked.InnerListForReading.Select(d => d.Charge.ToStringPercent()).ToCommaList());
        if (Count < MaxDrones) text += "\n" + (replacing > 0
            ? "NS_DroneReplacing".Translate((ReplaceTicks - replacing).ToStringTicksToPeriod())
            : "NS_DroneReplaceNeeds".Translate());
        return this.IsPowered() && StorageNetwork.ActiveController(this) == null ? text + "\n" + "NS_NoController".Translate() : text;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref docked, "docked", this);
        Scribe_Collections.Look(ref flying, "flying", LookMode.Reference);
        Scribe_Values.Look(ref replacing, "replacing");
        Scribe_Values.Look(ref Collects, "collects", true);
        Scribe_Values.Look(ref Delivers, "delivers", true);
        if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
        docked ??= new ThingOwner<DeliveryDrone>(this);
        flying ??= new();
        flying.RemoveAll(d => d == null);
    }
}

/// <summary>Flies over furniture and water, but not through walls. It uses doors like a colonist.</summary>
public class DeliveryDrone : ThingWithComps, IThingHolder
{
    private enum Task { Return, Collect, Deliver }

    public const int TicksPerCell = 12;
    public const float MinCharge = 0.4f;
    private const float CarryMass = 25f, ChargePerCell = 1f / 300f, ChargePerTick = 1f / 2500f;
    private static readonly Action<Building_Door, int> OpenDoor =
        AccessTools.MethodDelegate<Action<Building_Door, int>>(AccessTools.Method(typeof(Building_Door), "DoorOpen"));

    public Building_DroneDock? Dock;
    public ThingOwner<Thing> Cargo;
    private Task task;
    private Thing? target;
    private List<IntVec3> path = new();
    private int step, progress, wait, stunnedUntil;
    private float charge = 1f;

    public DeliveryDrone() => Cargo = new ThingOwner<Thing>(this);

    public float Charge => charge;
    public Thing? Target => target;

    public ThingOwner GetDirectlyHeldThings() => Cargo;
    public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, Cargo);

    public static int CanCarry(Thing item) => (int)Mathf.Min(item.stackCount, CarryMass / Mathf.Max(0.001f, item.GetStatValue(StatDefOf.Mass)));

    public void Recharge()
    {
        charge = Mathf.Min(1f, charge + ChargePerTick);
        if (HitPoints < MaxHitPoints && Rand.Chance(0.004f)) HitPoints++;
    }

    /// <summary>The way to a target, or null if there is none, or it is too far to get back.</summary>
    public List<IntVec3>? PathTo(IntVec3 from, Map map, Thing goal, bool comeBack = true)
    {
        var how = TraverseParms.For(TraverseMode.PassDoors);
        if (!map.reachability.CanReach(from, goal, PathEndMode.Touch, how)) return null;
        using var found = map.pathFinder.FindPathNow(from, goal, how, null, PathEndMode.Touch, null);
        if (!found.Found || (comeBack && found.NodesLeftCount * 2.2f * ChargePerCell > charge)) return null;
        var cells = new List<IntVec3>(found.NodesReversed);
        cells.Reverse();
        return cells;
    }

    private void Follow(List<IntVec3> cells)
    {
        path = cells;
        step = path.Count > 0 && path[0] == Position ? 1 : 0;
        progress = 0;
    }

    public void StartCollecting(Thing item, List<IntVec3> way)
    {
        (task, target) = (Task.Collect, item);
        Follow(way);
    }

    public void StartDelivery(Thing site, List<IntVec3> way)
    {
        (task, target) = (Task.Deliver, site);
        Follow(way);
    }

    private void GoHome()
    {
        (task, target) = (Task.Return, null);
        if (Dock is { Spawned: true } && PathTo(Position, Map, Dock, false) is { } way) Follow(way);
        else
        {
            path = new();
            step = 0;
            wait = 250; // walled in: try again later
        }
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned || Find.TickManager.TicksGame < stunnedUntil) return;
        if (wait > 0)
        {
            if (--wait == 0) GoHome();
            return;
        }
        if (task != Task.Return && (target is not { Spawned: true } || (task == Task.Collect && Dock?.MayCollect(target) != true && this.IsHashIntervalTick(30))))
        {
            if (task != Task.Deliver || !FindReplacedSite())
            {
                GoHome();
                return;
            }
        }
        if (step >= path.Count)
        {
            Arrive();
            return;
        }
        var next = path[step];
        if (next.Impassable(Map) && next.GetEdifice(Map) is { } wall and not Building_Door && wall != Dock)
        {
            // Something was built in the way.
            if (task == Task.Return || PathTo(Position, Map, target!) is not { } around) GoHome();
            else Follow(around);
            return;
        }
        if (next.GetDoor(Map) is { Open: false } door)
        {
            if (progress++ % 30 == 0) OpenDoor(door, 110);
            return;
        }
        if (++progress < TicksPerCell) return;
        progress = 0;
        step++;
        charge = Mathf.Max(0f, charge - ChargePerCell);
        Position = next;
    }

    /// <summary>A colonist's first delivery turns a blueprint into a frame.</summary>
    private bool FindReplacedSite()
    {
        if (target is not Blueprint { Position: var at } old) return false;
        if (at.GetThingList(Map).FirstOrDefault(t => t is Frame && t.def.entityDefToBuild == old.def.entityDefToBuild) is not { } frame) return false;
        target = frame;
        return true;
    }

    private void Arrive()
    {
        switch (task)
        {
            case Task.Return when Dock is { Spawned: true } && Position.AdjacentTo8WayOrInside(Dock):
                Dock.Land(this);
                return;
            case Task.Collect when Dock!.MayCollect(target!):
                Cargo.TryAdd(target!.SplitOff(CanCarry(target)));
                break;
            case Task.Deliver:
                Unload();
                break;
        }
        GoHome();
    }

    private void Unload()
    {
        if (target is Blueprint_Build blueprint)
        {
            // The game wants a pawn here, but only to know its faction.
            if (GenConstruct.FirstBlockingThing(blueprint, null) != null || Map.mapPawns.FreeColonistsSpawned.FirstOrDefault() is not { } colonist
                || !blueprint.TryReplaceWithSolidThing(colonist, out target, out _)) return;
        }
        if (target is not Frame frame) return;
        foreach (var item in Cargo.ToList())
        {
            // What colonists bring at the same moment isn't needed any more once this is here.
            var count = Math.Min(item.stackCount, frame.ThingCountNeeded(item.def));
            if (count > 0) Cargo.TryTransferToContainer(item, frame.GetDirectlyHeldThings(), count);
        }
    }

    public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
    {
        base.PreApplyDamage(ref dinfo, out absorbed);
        if (!absorbed && Spawned && dinfo.Def == DamageDefOf.EMP && NetworkedStockpilesMod.Settings.Emp)
            stunnedUntil = Find.TickManager.TicksGame + (int)(dinfo.Amount * 30f);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        if (mode != DestroyMode.Vanish || Destroyed) DropCargo();
        base.DeSpawn(mode);
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        DropCargo();
        base.Destroy(mode);
    }

    private void DropCargo()
    {
        if (Spawned && Cargo.Count > 0) Cargo.TryDropAll(Position, Map, ThingPlaceMode.Near);
    }

    public override Vector3 DrawPos
    {
        get
        {
            if (!Spawned) return base.DrawPos;
            var at = Position.ToVector3Shifted();
            if (step < path.Count) at = Vector3.Lerp(at, path[step].ToVector3Shifted(), Mathf.Min(1f, progress / (float)TicksPerCell));
            at.y = def.altitudeLayer.AltitudeFor();
            if (Find.TickManager.TicksGame >= stunnedUntil) at.z += 0.25f + 0.05f * Mathf.Sin((Find.TickManager.TicksGame + thingIDNumber * 17) * 0.08f);
            return at;
        }
    }

    protected override void DrawAt(Vector3 drawLoc, bool flip = false)
    {
        if (Cargo.Count > 0)
            Cargo[0].Graphic.Draw(drawLoc - new Vector3(0f, 0.02f, 0.22f), Rot4.North, Cargo[0]);
        Graphic.Draw(drawLoc, Rot4.North, this);
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        text += "NS_DroneCharge".Translate(charge.ToStringPercent());
        return Cargo.Count == 0 ? text : text + "\n" + "NS_DroneCarries".Translate(Cargo[0].LabelCap);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref Dock, "dock");
        Scribe_Deep.Look(ref Cargo, "cargo", this);
        Scribe_Values.Look(ref task, "task");
        Scribe_References.Look(ref target, "target");
        Scribe_Collections.Look(ref path, "path", LookMode.Value);
        Scribe_Values.Look(ref step, "step");
        Scribe_Values.Look(ref progress, "progress");
        Scribe_Values.Look(ref wait, "wait");
        Scribe_Values.Look(ref stunnedUntil, "stunnedUntil");
        Scribe_Values.Look(ref charge, "charge", 1f);
        if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
        Cargo ??= new ThingOwner<Thing>(this);
        path ??= new();
    }
}
