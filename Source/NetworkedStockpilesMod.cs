using System.Reflection;
using HarmonyLib;
using Verse;

namespace NetworkedStockpiles;

public class NetworkedStockpilesMod : Mod
{
    public NetworkedStockpilesMod(ModContentPack content) : base(content)
    {
        // The version without arguments can fail on .NET 10 because of inlining.
        new Harmony("EsaiasWestberg.NetworkedStockpiles").PatchAll(Assembly.GetExecutingAssembly());
    }
}
