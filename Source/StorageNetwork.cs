using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>
/// Finds which racks and terminals belong together. For now, sharing a power grid stands in
/// for the data cable, and nothing is cached.
/// </summary>
public static class StorageNetwork
{
    public static IEnumerable<Building_StorageRack> Racks(Building_NetworkTerminal terminal) =>
        Connected<Building_StorageRack>(terminal);

    public static IEnumerable<Building_NetworkTerminal> Terminals(Building_StorageRack rack) =>
        Connected<Building_NetworkTerminal>(rack);

    private static IEnumerable<T> Connected<T>(Building from) where T : Building
    {
        if (!from.IsPowered()) return Enumerable.Empty<T>();
        var net = from.PowerComp.PowerNet;
        return from.Map.listerBuildings.AllBuildingsColonistOfClass<T>()
            .Where(b => b.IsPowered() && b.PowerComp.PowerNet == net);
    }

    public static bool IsPowered(this Building b) =>
        b.Spawned && b.PowerComp is CompPowerTrader { PowerOn: true, PowerNet: not null };

    /// <summary>The rack an item is stored in, or null if it is anywhere else.</summary>
    public static Building_StorageRack? RackOf(Thing? thing) => thing?.ParentHolder as Building_StorageRack;

    /// <summary>The closest terminal where this pawn can get at the rack's contents.</summary>
    public static Building_NetworkTerminal? TerminalFor(Pawn pawn, Building_StorageRack rack) =>
        Terminals(rack)
            .Where(t => !t.IsForbidden(pawn))
            .OrderBy(t => t.Position.DistanceToSquared(pawn.Position))
            .FirstOrDefault(t => pawn.CanReach(t, PathEndMode.Touch, Danger.Deadly));
}
