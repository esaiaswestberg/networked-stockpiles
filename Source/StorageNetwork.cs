using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>
/// Answers what can be used from where. Buildings share a <see cref="DataNet"/> if data cable joins them.
/// Each device also needs power of its own, from any power grid.
/// </summary>
public static class StorageNetwork
{
    public static IEnumerable<Building_StorageRack> Racks(NetworkBuilding from) =>
        ActiveController(from) == null ? Enumerable.Empty<Building_StorageRack>() : from.Net!.Racks.Where(IsWorking);

    public static IEnumerable<Building_NetworkTerminal> Terminals(NetworkBuilding from) =>
        ActiveController(from) == null ? Enumerable.Empty<Building_NetworkTerminal>() : from.Net!.Terminals.Where(IsWorking);

    /// <summary>Whether anyone can get at a rack: through a terminal, or at a linked workbench.</summary>
    public static bool IsOpen(Building_StorageRack rack) =>
        ActiveController(rack) != null && (rack.Net!.Terminals.Any(IsWorking) || rack.Net.Links.Any(IsWorking));

    /// <summary>The oldest working controller on this device's network, if the device itself works.</summary>
    public static Building_NetworkController? ActiveController(NetworkBuilding device)
    {
        if (!device.IsPowered() || device.Net is not { } net) return null;
        Building_NetworkController? oldest = null;
        foreach (var controller in net.Controllers)
            if (IsWorking(controller) && (oldest == null || controller.thingIDNumber < oldest.thingIDNumber)) oldest = controller;
        return oldest;
    }

    private static bool IsWorking(Building b) => b.IsPowered() && b.Faction == Faction.OfPlayer;

    /// <summary>Whether a device works: it has power and isn't knocked out by an EMP.</summary>
    public static bool IsPowered(this Building b)
    {
        if (!b.Spawned || b is NetworkBuilding { Stunned: true } || b.PowerComp is not CompPowerTrader { PowerNet: not null } power) return false;
        return power.PowerOn || (!NetworkedStockpilesMod.Settings.SolarFlares && b is NetworkBuilding
            && b.Map.gameConditionManager.ElectricityDisabled(b.Map) && FlickUtility.WantsToBeOn(b));
    }

    /// <summary>The rack an item is stored in, or null if it is anywhere else.</summary>
    public static Building_StorageRack? RackOf(Thing? thing) => thing?.ParentHolder as Building_StorageRack;

    /// <summary>The closest terminal where this pawn can get at the rack's contents.</summary>
    public static Building_NetworkTerminal? TerminalFor(Pawn pawn, Building_StorageRack rack) =>
        Terminals(rack)
            .Where(t => !t.IsForbidden(pawn))
            .OrderBy(t => t.Position.DistanceToSquared(pawn.Position))
            .FirstOrDefault(t => pawn.CanReach(t, PathEndMode.Touch, Danger.Deadly));
}
