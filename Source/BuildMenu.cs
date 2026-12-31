using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>
/// The build menu, and the one for quest monuments, only offer a material (steel, wood, stone)
/// if some of it lies on the map. Offer what is in racks too.
/// </summary>
[HarmonyPatch]
public static class BuildMenuPatch
{
    public static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(Designator_Build), nameof(Designator_Build.ProcessInput)),
        AccessTools.Method(typeof(MonumentMarker), "ListFloatMenuOptions"),
    ];

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        StoredItemSearch.ReplaceCall(instructions, AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsOfDef)),
            AccessTools.Method(typeof(BuildMenuPatch), nameof(ThingsOfDef)));

    public static List<Thing> ThingsOfDef(ListerThings things, ThingDef def)
    {
        var onMap = things.ThingsOfDef(def);
        if (onMap.Count > 0 || Find.Maps.Find(m => m.listerThings == things) is not { } map) return onMap;
        return map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>()
            .Where(r => r.HaulSourceEnabled).SelectMany(r => r.Contents).Where(t => t.def == def).ToList();
    }
}
