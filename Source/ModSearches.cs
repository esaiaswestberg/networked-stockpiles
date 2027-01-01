using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>
/// Jobs from other mods usually look for materials with the game's own search, which only sees the map.
/// This finds those places when the game starts and adds the racks. The game's own jobs are listed one
/// by one in the other files instead, because some of them must not take things out of storage.
/// </summary>
[StaticConstructorOnStartup]
public static class ModSearches
{
    private static readonly MethodInfo Closest = AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable));

    static ModSearches()
    {
        var harmony = new Harmony("EsaiasWestberg.NetworkedStockpiles.OtherMods");
        var found = new List<string>();
        foreach (var mod in LoadedModManager.RunningModsListForReading)
            foreach (var assembly in mod.assemblies.loadedAssemblies)
            {
                if (assembly == typeof(ModSearches).Assembly) continue;
                try
                {
                    if (!Mentions(assembly)) continue;
                    foreach (var type in AccessTools.GetTypesFromAssembly(assembly))
                        foreach (var method in AccessTools.GetDeclaredMethods(type))
                            if (Redirect(harmony, mod, method)) found.Add($"{mod.Name} ({type.Name}.{method.Name})");
                }
                catch (Exception e) { Log.Warning($"Networked Stockpiles: could not read {mod.Name}, so its jobs may not see stored items. {e.Message}"); }
            }
        if (found.Count > 0) Log.Message($"Networked Stockpiles: these jobs from other mods can use stored items: {string.Join(", ", found)}");
    }

    /// <summary>A quick look at the list of everything the assembly calls, so that most mods are never read method by method.</summary>
    private static unsafe bool Mentions(Assembly assembly)
    {
        if (!assembly.TryGetRawMetadata(out var start, out var length)) return true;
        var reader = new MetadataReader(start, length);
        return reader.MemberReferences.Any(h => reader.StringComparer.Equals(reader.GetMemberReference(h).Name, Closest.Name));
    }

    private static bool Redirect(Harmony harmony, ModContentPack mod, MethodInfo method)
    {
        try
        {
            if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null
                || !PatchProcessor.ReadMethodBody(method).Any(i => Equals(i.Value, Closest))) return false;
            harmony.Patch(method, transpiler: new HarmonyMethod(typeof(ModSearches), nameof(Transpiler)));
            return true;
        }
        catch (Exception e)
        {
            // The other mod keeps working, but without stored items.
            Log.Warning($"Networked Stockpiles: {mod.Name}'s {method.DeclaringType?.Name}.{method.Name} can't use stored items. {e.Message}");
            return false;
        }
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions, Closest, AccessTools.Method(typeof(ModSearches), nameof(Search)));

    public static Thing? Search(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode, TraverseParms traverseParams,
        float maxDistance, Predicate<Thing> validator, IEnumerable<Thing> customGlobalSearchSet, int searchRegionsMin,
        int searchRegionsMax, bool forceAllowGlobalSearch, RegionType traversableRegionTypes, bool ignoreEntirelyForbiddenRegions,
        bool lookInHaulSources)
    {
        // Only for one specific kind of item. A search for anything that can be hauled would empty the racks.
        var allowed = NetworkedStockpilesMod.Settings.OtherMods && customGlobalSearchSet == null
            && thingReq.singleDef is { category: ThingCategory.Item };
        return allowed
            ? StoredItemSearch.Best(OnMap(), traverseParams.pawn, root, maxDistance, thingReq.Accepts,
                t => (IgnoresReserve(t) || NetworkStock.Spare(t) > 0) && (validator == null || validator(t)), null)
            : OnMap();

        Thing? OnMap() => GenClosest.ClosestThingReachable(root, map, thingReq, peMode, traverseParams, maxDistance, validator, customGlobalSearchSet,
            searchRegionsMin, searchRegionsMax, forceAllowGlobalSearch, traversableRegionTypes, ignoreEntirelyForbiddenRegions, lookInHaulSources);
    }

    /// <summary>The reserve never stops anyone from being treated.</summary>
    private static bool IgnoresReserve(Thing item) => item.def.IsMedicine;

    /// <summary>Whether this is another mod's work that must leave the reserve alone. Moving things between storage places is not work.</summary>
    public static bool KeepsReserve(Job job, Thing item) =>
        job.workGiverDef?.modContentPack is { IsOfficialMod: false } mod && !mod.assemblies.loadedAssemblies.Contains(typeof(ModSearches).Assembly)
        && job.haulMode is not (HaulMode.ToCellStorage or HaulMode.ToCellNonStorage) && !IgnoresReserve(item);
}
