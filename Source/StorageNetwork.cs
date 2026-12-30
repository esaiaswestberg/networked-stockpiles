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
    public static IReadOnlyList<Building_StorageRack> Racks(NetworkBuilding from) => Working(from)?.Racks ?? [];

    public static IReadOnlyList<Building_NetworkTerminal> Terminals(NetworkBuilding from) => Working(from)?.Terminals ?? [];

    public static IReadOnlyList<Building_Machine> Machines(NetworkBuilding from) => Working(from)?.Machines ?? [];

    public static IReadOnlyList<Building_CraftingProcessor> Processors(NetworkBuilding from) => Working(from)?.Processors ?? [];

    /// <summary>Whether anyone can get at a rack: through a terminal, or at a linked workbench.</summary>
    public static bool IsOpen(Building_StorageRack rack) =>
        Working(rack) is { } now && (now.Terminals.Length > 0 || now.HasLink);

    /// <summary>The oldest working controller on this device's network, if the device itself works.</summary>
    public static Building_NetworkController? ActiveController(NetworkBuilding device) => Working(device)?.Controller;

    /// <summary>The working devices around this one, or null if it or its network's controller doesn't work.</summary>
    private static WorkingDevices? Working(NetworkBuilding device) =>
        device.IsPowered() && device.Net?.Now is { Controller: not null } now ? now : null;

    internal static bool IsWorking(Building b) => b.IsPowered() && b.Faction == Faction.OfPlayer;

    /// <summary>Whether a device works: it has power, isn't knocked out by an EMP, and has no fault that locks it.</summary>
    public static bool IsPowered(this Building b) => b is not NetworkBuilding { Disabled: true } && b.HasPower();

    public static bool HasPower(this Building b)
    {
        if (!b.Spawned || b is NetworkBuilding { Stunned: true } || b.PowerComp is not CompPowerTrader { PowerNet: not null } power) return false;
        return power.PowerOn || (!NetworkedStockpilesMod.Settings.SolarFlares && b is NetworkBuilding
            && b.Map.gameConditionManager.ElectricityDisabled(b.Map) && FlickUtility.WantsToBeOn(b));
    }

    /// <summary>The rack an item is stored in, or null if it is anywhere else.</summary>
    public static Building_StorageRack? RackOf(Thing? thing) => thing?.ParentHolder as Building_StorageRack;

    /// <summary>The closest terminal where this pawn can get at the rack's contents.</summary>
    public static Building_NetworkTerminal? TerminalFor(Pawn pawn, Building_StorageRack rack)
    {
        Building_NetworkTerminal? closest = null;
        var shortest = int.MaxValue;
        foreach (var t in Terminals(rack))
        {
            var distance = t.Position.DistanceToSquared(pawn.Position);
            if (distance >= shortest || t.IsForbidden(pawn) || !pawn.CanReach(t, PathEndMode.Touch, Danger.Deadly)) continue;
            (closest, shortest) = (t, distance);
        }
        return closest;
    }
}
