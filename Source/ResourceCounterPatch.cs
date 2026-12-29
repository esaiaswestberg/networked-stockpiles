using HarmonyLib;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>
/// The game only counts resources lying in stockpiles and on shelves. Bills with a
/// "do until you have X" target use the same count, so rack contents must be added.
/// </summary>
[HarmonyPatch(typeof(ResourceCounter), nameof(ResourceCounter.UpdateResourceCounts))]
public static class ResourceCounterPatch
{
    public static void Postfix(ResourceCounter __instance, Map ___map)
    {
        var counts = __instance.AllCountedAmounts;
        foreach (var rack in ___map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>())
        {
            if (!rack.HaulSourceEnabled) continue;
            foreach (var stored in rack.Contents)
            {
                var thing = stored.GetInnerIfMinified();
                if (thing.def.CountAsResource && !thing.IsNotFresh() && counts.ContainsKey(thing.def))
                    counts[thing.def] += thing.stackCount;
            }
        }
    }
}
