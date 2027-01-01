using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace NetworkedStockpiles;

public class NetworkSettings : ModSettings
{
    // Multipliers: 1 is normal.
    public float Capacity = 1f, Power = 1f, Heat = 1f;
    /// <summary>How much of a destroyed rack's contents survives.</summary>
    public float Survival = 0.5f;
    public bool Overheating = true, Fire = true, Emp = true, SolarFlares = true, Theft = true, Incidents = true, Mechanoids = true;

    /// <summary>Whether jobs from other mods may take stored items.</summary>
    public bool OtherMods = true;

    public override void ExposeData()
    {
        Scribe_Values.Look(ref Capacity, "capacity", 1f);
        Scribe_Values.Look(ref Power, "power", 1f);
        Scribe_Values.Look(ref Heat, "heat", 1f);
        Scribe_Values.Look(ref Survival, "survival", 0.5f);
        Scribe_Values.Look(ref Overheating, "overheating", true);
        Scribe_Values.Look(ref Fire, "fire", true);
        Scribe_Values.Look(ref Emp, "emp", true);
        Scribe_Values.Look(ref SolarFlares, "solarFlares", true);
        Scribe_Values.Look(ref Theft, "theft", true);
        Scribe_Values.Look(ref Incidents, "incidents", true);
        Scribe_Values.Look(ref Mechanoids, "mechanoids", true);
        Scribe_Values.Look(ref OtherMods, "otherMods", true);
    }

    public void Reset()
    {
        var normal = new NetworkSettings();
        (Capacity, Power, Heat, Survival) = (normal.Capacity, normal.Power, normal.Heat, normal.Survival);
        (Overheating, Fire, Emp, SolarFlares) = (normal.Overheating, normal.Fire, normal.Emp, normal.SolarFlares);
        (Theft, Incidents, Mechanoids, OtherMods) = (normal.Theft, normal.Incidents, normal.Mechanoids, normal.OtherMods);
    }

    /// <summary>Makes everything already built follow the new values.</summary>
    public static void Apply()
    {
        if (Current.Game == null) return;
        foreach (var map in Find.Maps)
            foreach (var part in map.listerBuildings.AllBuildingsColonistOfClass<NetworkBuilding>().ToList())
                part.SettingsChanged();
    }

    public void Draw(Rect rect)
    {
        var list = new Listing_Standard { ColumnWidth = Mathf.Min(rect.width, 560f) };
        list.Begin(rect);
        Capacity = Percent(list, "NS_SettingCapacity", Capacity, 0.5f, 4f);
        Power = Percent(list, "NS_SettingPower", Power, 0f, 3f);
        Heat = Percent(list, "NS_SettingHeat", Heat, 0f, 3f);
        Survival = Percent(list, "NS_SettingSurvival", Survival, 0f, 1f);
        list.GapLine();
        Toggle(list, "NS_SettingOverheating", ref Overheating);
        Toggle(list, "NS_SettingFire", ref Fire);
        Toggle(list, "NS_SettingEmp", ref Emp);
        Toggle(list, "NS_SettingSolarFlares", ref SolarFlares);
        Toggle(list, "NS_SettingTheft", ref Theft);
        Toggle(list, "NS_SettingIncidents", ref Incidents);
        Toggle(list, "NS_SettingMechanoids", ref Mechanoids);
        list.GapLine();
        Toggle(list, "NS_SettingOtherMods", ref OtherMods);
        list.GapLine();
        if (list.ButtonText("NS_SettingReset".Translate(), null, 0.4f)) Reset();
        list.End();
    }

    private static float Percent(Listing_Standard list, string key, float value, float min, float max) =>
        Mathf.Round(list.SliderLabeled(key.Translate(value.ToStringPercent()), value, min, max, 0.5f, (key + "Desc").Translate()) * 20f) / 20f;

    private static void Toggle(Listing_Standard list, string key, ref bool value) =>
        list.CheckboxLabeled(key.Translate(), ref value, (key + "Desc").Translate());
}

/// <summary>Adds the power used by a rack's cells, and applies the power setting to every network device.</summary>
[HarmonyPatch(typeof(CompPowerTrader), nameof(CompPowerTrader.SetUpPowerVars))]
public static class NetworkPowerPatch
{
    public static void Postfix(CompPowerTrader __instance)
    {
        if (__instance.parent is not NetworkBuilding device) return;
        if (device is Building_StorageRack rack) __instance.PowerOutput -= rack.Cells.Sum(c => c.Props.watts);
        if (device is Building_Machine machine) __instance.PowerOutput *= machine.PowerShare;
        __instance.PowerOutput *= NetworkedStockpilesMod.Settings.Power;
    }
}
