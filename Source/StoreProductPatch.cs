using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>
/// After a bill, the game looks only for a stockpile or shelf cell to carry the product to.
/// Otherwise it drops the product on the floor, where "do until you have X" doesn't count it.
/// This adds terminals as a destination, just before the product would be dropped.
/// </summary>
[HarmonyPatch]
public static class StoreProductPatch
{
    private static readonly MethodInfo FindCell =
        AccessTools.Method(typeof(StoreUtility), nameof(StoreUtility.TryFindBestBetterStoreCellFor));

    // The code is in a compiler-generated lambda, so find it by what it calls, not by its name.
    public static MethodBase TargetMethod() =>
        typeof(Toils_Recipe).GetNestedTypes(AccessTools.all)
            .SelectMany(AccessTools.GetDeclaredMethods)
            .Single(m => m.Name.Contains("<" + nameof(Toils_Recipe.FinishRecipeAndStartStoringProduct) + ">")
                         && PatchProcessor.ReadMethodBody(m).Any(i => Equals(i.Value, FindCell)));

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        var isValid = AccessTools.PropertyGetter(typeof(IntVec3), nameof(IntVec3.IsValid));
        var check = code.FindIndex(code.FindIndex(i => i.Calls(FindCell)), i => i.Calls(isValid));
        if (check < 0 || code[check + 1].operand is not Label noCell)
            throw new InvalidOperationException("Networked Stockpiles: the game's product storing code has changed.");

        // The branch taken when no cell was found starts with: products[0], actor.Position
        var drop = code.FindIndex(i => i.labels.Contains(noCell));
        var loadProducts = code[drop].Clone();
        var loadActor = code[drop + 3].Clone();
        var original = generator.DefineLabel();
        var moved = code[drop].ExtractLabels();
        code[drop].labels.Add(original);
        code.InsertRange(drop, new[]
        {
            loadProducts.WithLabels(moved),
            loadActor,
            CodeInstruction.Call(typeof(StoreProductPatch), nameof(TryCarryToTerminal)),
            new CodeInstruction(OpCodes.Brfalse, original),
            new CodeInstruction(OpCodes.Ret),
        });
        return code;
    }

    public static bool TryCarryToTerminal(List<Thing> products, Pawn actor)
    {
        var product = products[0];
        if (actor.CurJob.bill.GetStoreMode() != BillStoreModeDefOf.BestStockpile
            || product.stackCount > actor.carryTracker.MaxStackSpaceEver(product.def)
            || !StoreUtility.TryFindBestBetterNonSlotGroupStorageFor(product, actor, actor.Map,
                StoragePriority.Unstored, actor.Faction, out var destination)
            || destination is not Building_NetworkTerminal terminal
            || !actor.carryTracker.TryStartCarry(product))
            return false;

        actor.jobs.StartJob(HaulAIUtility.HaulToContainerJob(actor, product, terminal),
            JobCondition.Succeeded, keepCarryingThingOverride: true);
        return true;
    }
}
