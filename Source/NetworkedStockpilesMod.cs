using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace NetworkedStockpiles;

public class NetworkedStockpilesMod : Mod
{
    public static NetworkSettings Settings { get; private set; } = new();

    public NetworkedStockpilesMod(ModContentPack content) : base(content)
    {
        Settings = GetSettings<NetworkSettings>();
        // The version without arguments can fail on .NET 10 because of inlining.
        new Harmony("EsaiasWestberg.NetworkedStockpiles").PatchAll(Assembly.GetExecutingAssembly());
    }

    public override string SettingsCategory() => "Networked Stockpiles";

    public override void DoSettingsWindowContents(Rect inRect) => Settings.Draw(inRect);

    public override void WriteSettings()
    {
        base.WriteSettings();
        NetworkSettings.Apply();
    }
}
