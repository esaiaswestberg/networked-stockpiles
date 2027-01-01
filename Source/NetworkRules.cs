using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>What the player has set for a network, and how its stock has changed. Kept by the controller.</summary>
public class NetworkRecords : IExposable
{
    public const int SampleInterval = GenDate.TicksPerDay / 4;
    public const int MaxSamples = 120; // 30 days

    /// <summary>Crafting, building and refuelling leave this many in the network.</summary>
    public Dictionary<ThingDef, int> Reserves = new();
    /// <summary>The player is alerted when there are fewer than this.</summary>
    public Dictionary<ThingDef, int> Warnings = new();
    /// <summary>Stored amounts, oldest first. All lists end at the same, latest sample.</summary>
    public Dictionary<ThingDef, List<int>> History = new();
    public int NextSample;

    public static void Set(Dictionary<ThingDef, int> rules, ThingDef def, int amount)
    {
        if (amount > 0) rules[def] = amount;
        else rules.Remove(def);
    }

    public void Sample(Dictionary<ThingDef, int> stock)
    {
        foreach (var def in stock.Keys)
            if (!History.ContainsKey(def)) History[def] = new List<int>();
        foreach (var (def, amounts) in History.ToList())
        {
            amounts.Add(stock.GetValueOrDefault(def));
            if (amounts.Count > MaxSamples) amounts.RemoveAt(0);
            if (amounts.All(n => n == 0)) History.Remove(def);
        }
    }

    public void CopyFrom(NetworkRecords other)
    {
        Reserves = new(other.Reserves);
        Warnings = new(other.Warnings);
        History = other.History.ToDictionary(x => x.Key, x => x.Value.ToList());
        NextSample = other.NextSample;
    }

    public void ExposeData()
    {
        Scribe_Collections.Look(ref Reserves, "reserves", LookMode.Def, LookMode.Value);
        Scribe_Collections.Look(ref Warnings, "warnings", LookMode.Def, LookMode.Value);
        Scribe_Values.Look(ref NextSample, "nextSample");
        // One short text per item keeps the save file small.
        var lines = Scribe.mode == LoadSaveMode.Saving ? History.ToDictionary(x => x.Key, x => string.Join(",", x.Value)) : null;
        Scribe_Collections.Look(ref lines, "history", LookMode.Def, LookMode.Value);
        if (Scribe.mode != LoadSaveMode.LoadingVars && Scribe.mode != LoadSaveMode.PostLoadInit) return;
        Reserves ??= new();
        Warnings ??= new();
        if (lines != null)
            History = lines.Where(x => x.Key != null && !x.Value.NullOrEmpty())
                .ToDictionary(x => x.Key, x => x.Value.Split(',').Select(n => int.TryParse(n, out var i) ? i : 0).ToList());
        History ??= new();
    }
}

/// <summary>An order to bring items out of the network at one terminal.</summary>
public class EjectOrder : IExposable
{
    public ThingDef Def = null!;
    public ThingDef? Stuff;
    /// <summary>Set when the player chose one particular item.</summary>
    public Thing? Item;
    public int Count;

    public bool Matches(Thing t) => Item != null ? t == Item : t.def == Def && t.Stuff == Stuff;

    public string Label => Item != null ? Item.LabelCap : $"{GenLabel.ThingLabel(Def, Stuff).CapitalizeFirst()} x{Count}";

    public void ExposeData()
    {
        Scribe_Defs.Look(ref Def, "def");
        Scribe_Defs.Look(ref Stuff, "stuff");
        Scribe_References.Look(ref Item, "item");
        Scribe_Values.Look(ref Count, "count");
    }
}

/// <summary>Amounts in a network, and how much of them work may use.</summary>
public static class NetworkStock
{
    public static NetworkRecords? Records(NetworkBuilding device) => StorageNetwork.ActiveController(device)?.Records;

    public static Dictionary<ThingDef, int> Amounts(NetworkBuilding device)
    {
        var result = new Dictionary<ThingDef, int>();
        foreach (var rack in StorageNetwork.Racks(device))
            foreach (var t in rack.Contents) result[t.def] = result.GetValueOrDefault(t.def) + t.stackCount;
        return result;
    }

    public static int Amount(NetworkBuilding device, ThingDef def) =>
        StorageNetwork.Racks(device).Sum(r => r.Contents.Where(t => t.def == def).Sum(t => t.stackCount));

    /// <summary>How many of this kind work may take from the item's network. No limit without a reserve.</summary>
    public static int Spare(Thing item)
    {
        if (StorageNetwork.RackOf(item) is not { } rack || Records(rack) is not { } records
            || !records.Reserves.TryGetValue(item.def, out var reserve)) return int.MaxValue;
        return Math.Max(0, Amount(rack, item.def) - reserve);
    }
}

/// <summary>Bills leave the reserve alone.</summary>
[HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestBillIngredients")]
public static class BillReservePatch
{
    // Items that turned out to be too few, so the bill should look for something else.
    [ThreadStatic] private static HashSet<ThingDef>? tooFew;

    public static bool MayUse(Thing t) => NetworkStock.Spare(t) > 0 && (tooFew == null || !tooFew.Contains(t.def) || StorageNetwork.RackOf(t) == null);

    public static void Postfix(ref bool __result, Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen,
        List<IngredientCount> missingIngredients, System.Reflection.MethodBase __originalMethod)
    {
        if (!__result) return;
        var over = chosen.Where(c => StorageNetwork.RackOf(c.Thing) != null).GroupBy(c => c.Thing.def)
            .Where(g => g.Sum(c => c.Count) > NetworkStock.Spare(g.First().Thing)).Select(g => g.Key).ToList();
        if (over.Count == 0) return;
        var first = tooFew == null;
        tooFew ??= new HashSet<ThingDef>();
        try
        {
            tooFew.AddRange(over);
            chosen.Clear();
            __result = (bool)__originalMethod.Invoke(null, new object?[] { bill, pawn, billGiver, chosen, missingIngredients })!;
        }
        finally { if (first) tooFew = null; }
    }
}

/// <summary>Builders, refuellers and jobs from other mods take no more than the reserve allows.</summary>
[HarmonyPatch(typeof(Pawn_CarryTracker), nameof(Pawn_CarryTracker.TryStartCarry), typeof(Thing), typeof(int), typeof(bool))]
public static class CarryReservePatch
{
    public static bool AppliesTo(Job? job, Thing item) =>
        job != null && !job.playerForced && (job.def == JobDefOf.Refuel || (job.def == JobDefOf.HaulToContainer && job.targetB.Thing is IConstructible)
            || ModSearches.KeepsReserve(job, item));

    public static bool Prefix(Pawn ___pawn, Thing item, ref int count, ref int __result)
    {
        if (StorageNetwork.RackOf(item) == null || !AppliesTo(___pawn.CurJob, item)) return true;
        count = Math.Min(count, NetworkStock.Spare(item));
        if (count > 0) return true;
        __result = 0;
        return false;
    }
}

/// <summary>Warns when a network holds less of something than the player asked for.</summary>
public class Alert_LowNetworkStock : Alert
{
    private readonly List<Thing> culprits = new();
    private readonly List<string> lines = new();

    public Alert_LowNetworkStock()
    {
        defaultLabel = "NS_AlertLowStock".Translate();
        defaultPriority = AlertPriority.High;
    }

    public override TaggedString GetExplanation() => "NS_AlertLowStockDesc".Translate(lines.ToLineList("  - "));

    public override AlertReport GetReport()
    {
        culprits.Clear();
        lines.Clear();
        foreach (var map in Find.Maps)
            foreach (var controller in map.listerBuildings.AllBuildingsColonistOfClass<Building_NetworkController>())
            {
                if (!controller.Active || controller.Records.Warnings.Count == 0) continue;
                var stock = NetworkStock.Amounts(controller);
                foreach (var (def, wanted) in controller.Records.Warnings)
                    if (stock.GetValueOrDefault(def) < wanted)
                    {
                        lines.Add($"{def.LabelCap}: {stock.GetValueOrDefault(def)} / {wanted}");
                        if (!culprits.Contains(controller)) culprits.Add(controller);
                    }
            }
        return AlertReport.CulpritsAre(culprits);
    }
}

/// <summary>Every slot in a network is taken.</summary>
public class Alert_NetworkFull : Alert
{
    private readonly List<Thing> culprits = new();

    public Alert_NetworkFull()
    {
        defaultLabel = "NS_AlertFull".Translate();
        defaultExplanation = "NS_AlertFullDesc".Translate();
    }

    public override AlertReport GetReport()
    {
        culprits.Clear();
        foreach (var map in Find.Maps)
            foreach (var controller in map.listerBuildings.AllBuildingsColonistOfClass<Building_NetworkController>())
            {
                if (!controller.Active) continue;
                int used = 0, capacity = 0;
                foreach (var rack in StorageNetwork.Racks(controller)) { used += rack.Contents.Count; capacity += rack.Capacity; }
                if (capacity > 0 && used >= capacity) culprits.Add(controller);
            }
        return AlertReport.CulpritsAre(culprits);
    }
}
