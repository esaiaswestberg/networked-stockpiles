using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace NetworkedStockpiles;

/// <summary>Working devices warm the room. A room that gets far too hot damages them, and can set them on fire.</summary>
public static class DeviceHeat
{
    public const int Interval = 250;
    public const float WarnAt = 45f, DamageAt = 60f, FireAt = 80f;
    /// <summary>A stove uses 350 W and pushes 3 heat per second. Computers turn all their power into heat.</summary>
    private const float HeatPerWattSecond = 0.01f;

    public static float Watts(NetworkBuilding device) =>
        device.IsPowered() && device.PowerComp is CompPowerTrader power ? Mathf.Max(0f, -power.PowerOutput) : 0f;

    public static void Update(NetworkBuilding device)
    {
        var settings = NetworkedStockpilesMod.Settings;
        // The power setting makes devices cheaper to run. Heat has a setting of its own.
        var watts = settings.Power > 0f ? Watts(device) / settings.Power : 0f;
        if (watts > 0f && settings.Heat > 0f)
            GenTemperature.PushHeat(device, watts * HeatPerWattSecond * settings.Heat * Interval / GenTicks.TicksPerRealSecond);

        if (!settings.Overheating || device.PowerComp == null) return;
        var temperature = device.AmbientTemperature;
        if (temperature < DamageAt) return;
        if (settings.Fire && temperature >= FireAt && Rand.Chance(0.04f))
            FireUtility.TryStartFireIn(device.Position, device.Map, 0.3f, null);
        // About a day at 60 degrees for a rack, and faster the hotter it is.
        if (Rand.Chance(0.6f * (1f + (temperature - DamageAt) / 20f)))
            device.TakeDamage(new DamageInfo(DamageDefOf.Deterioration, 1f));
    }
}

public class Alert_Overheating : Alert
{
    private readonly List<Thing> culprits = new();

    public Alert_Overheating()
    {
        defaultLabel = "NS_AlertHot".Translate();
        defaultPriority = AlertPriority.High;
    }

    public override TaggedString GetExplanation() => "NS_AlertHotDesc".Translate(
        culprits.Max(t => t.AmbientTemperature).ToStringTemperature("F0"), DeviceHeat.DamageAt.ToStringTemperature("F0"), DeviceHeat.FireAt.ToStringTemperature("F0"));

    public override AlertReport GetReport()
    {
        culprits.Clear();
        if (!NetworkedStockpilesMod.Settings.Overheating) return false;
        foreach (var map in Find.Maps)
            foreach (var device in map.listerBuildings.AllBuildingsColonistOfClass<NetworkBuilding>())
                if (device.PowerComp != null && device.AmbientTemperature >= DeviceHeat.WarnAt) culprits.Add(device);
        return AlertReport.CulpritsAre(culprits);
    }
}
