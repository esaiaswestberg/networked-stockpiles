using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>
/// Connects the workbenches beside it to the network. Pawns still do the work, but the ingredients
/// are at the bench at once, and finished products go straight to the racks.
/// </summary>
public class Building_BenchLink : NetworkBuilding
{
    // Someone else's search for ingredients can run on another thread.
    [ThreadStatic] private static Thing? searchingFor;

    public IEnumerable<Building> Benches =>
        GenAdj.CellsAdjacentCardinal(this).Where(c => c.InBounds(Map)).SelectMany(c => c.GetThingList(Map))
            .OfType<Building>().Where(b => b is IBillGiver and not NetworkBuilding).Distinct();

    /// <summary>The working link that gives this bench access to the rack, if there is one.</summary>
    public static Building_BenchLink? Between(Thing? bench, Building_StorageRack rack) =>
        rack.IsPowered() ? On(bench).FirstOrDefault(l => l.Net == rack.Net) : null;

    /// <summary>All working links beside a bench.</summary>
    public static IEnumerable<Building_BenchLink> On(Thing? bench)
    {
        if (bench is not Building { Spawned: true } || bench is not IBillGiver) yield break;
        foreach (var cell in GenAdj.CellsAdjacentCardinal(bench))
            if (cell.InBounds(bench.Map) && cell.GetEdifice(bench.Map) is Building_BenchLink link && StorageNetwork.ActiveController(link) != null)
                yield return link;
    }

    /// <summary>The bench where this pawn can use a stored item without a terminal, because its bill needs it.</summary>
    public static Thing? BenchFor(Pawn? pawn, Thing item)
    {
        if (StorageNetwork.RackOf(item) is not { } rack) return null;
        var bench = searchingFor;
        if (bench == null && pawn?.CurJob is { bill: not null } job && job.def == JobDefOf.DoBill && job.AnyTargetIs(item))
            bench = job.targetA.Thing;
        return Between(bench, rack) != null ? bench : null;
    }

    public static void StartSearch(Thing bench) => searchingFor = bench;
    public static void EndSearch() => searchingFor = null;

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        if (this.IsPowered() && StorageNetwork.ActiveController(this) == null) return text + "NS_NoController".Translate();
        var benches = Benches.Select(b => b.LabelShort).ToCommaList();
        return text + (benches.NullOrEmpty() ? "NS_NoBenches".Translate() : "NS_LinkedBenches".Translate(benches));
    }

    public override void DrawExtraSelectionOverlays()
    {
        base.DrawExtraSelectionOverlays();
        foreach (var bench in Benches) GenDraw.DrawLineBetween(this.TrueCenter(), bench.TrueCenter());
    }
}

/// <summary>Puts the products of a linked bench into the racks, before the game looks for a place to carry them.</summary>
[HarmonyPatch]
public static class LinkedProductPatch
{
    public static System.Reflection.MethodBase TargetMethod() => StoreProductPatch.TargetMethod();

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var after = 1 + code.FindIndex(i => i.Calls(AccessTools.Method(typeof(QuestManager), nameof(QuestManager.Notify_ThingsProduced))));
        if (after < 3 || !code[after - 2].IsLdloc() || !code[after - 3].IsLdloc())
            throw new InvalidOperationException("Networked Stockpiles: the game's code for finished products has changed.");
        var labels = code[after].ExtractLabels();
        code.InsertRange(after, new[]
        {
            new CodeInstruction(code[after - 2].opcode, code[after - 2].operand).WithLabels(labels), // products
            new CodeInstruction(code[after - 3].opcode, code[after - 3].operand), // the pawn
            CodeInstruction.Call(typeof(LinkedProductPatch), nameof(StoreProducts)),
        });
        return code;
    }

    /// <summary>Stored products are taken off the list, so the game has nothing left to carry.</summary>
    public static void StoreProducts(List<Thing> products, Pawn actor)
    {
        if (products.Count == 0 || actor.CurJob?.bill?.GetStoreMode() != BillStoreModeDefOf.BestStockpile) return;
        var racks = Building_BenchLink.On(actor.CurJob.targetA.Thing).SelectMany(l => StorageNetwork.Racks(l)).Distinct()
            .OrderByDescending(r => r.GetStoreSettings().Priority).ToList();
        foreach (var product in products.ToList())
            foreach (var rack in racks)
            {
                if (!rack.HasRoomFor(product)) continue;
                // A stockpile the player prefers over this rack still gets it.
                if (StoreUtility.TryFindBestBetterStoreCellFor(product, actor, actor.Map, rack.GetStoreSettings().Priority, actor.Faction, out _)) break;
                var fits = Math.Min(product.stackCount, rack.Contents.GetCountCanAccept(product));
                if (fits <= 0) continue;
                if (fits < product.stackCount)
                {
                    rack.Contents.TryAdd(product.SplitOff(fits));
                    continue;
                }
                products.Remove(product);
                rack.Contents.TryAdd(product);
                break;
            }
    }
}
