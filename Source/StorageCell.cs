using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

public class StorageCellProperties : DefModExtension
{
    public int stacks = 10;
    /// <summary>Extra power the rack uses while this cell is installed.</summary>
    public float watts;
    /// <summary>Items in this cell don't rot while the rack has power.</summary>
    public bool stasis;
}

/// <summary>
/// Goes in a storage rack and decides how much it can hold. While the cell is installed, its items are
/// in the rack's one container, because the game expects that, and the cell only remembers which are its own.
/// When it is taken out, those items move into the cell and stay locked there.
/// </summary>
public class StorageCell : ThingWithComps, IThingHolder
{
    private ThingOwner<Thing> contents;
    private List<Thing> claimed = new();

    public StorageCell() => contents = new ThingOwner<Thing>(this);

    private StorageCellProperties? props;
    public StorageCellProperties Props => props ??= def.GetModExtension<StorageCellProperties>();
    public int Capacity => Props.stacks;

    /// <summary>What the cell carries with it. Empty while it is installed.</summary>
    public ThingOwner<Thing> Contents => contents;

    /// <summary>The stacks in the rack that belong to this cell while it is installed.</summary>
    public List<Thing> Claimed => claimed;

    public int StacksUsed => contents.Count + claimed.Count;

    public ThingOwner GetDirectlyHeldThings() => contents;

    public void GetChildHolders(List<IThingHolder> outChildren) =>
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, contents);

    public override string LabelNoCount => StacksUsed == 0
        ? base.LabelNoCount
        : "NS_CellLabel".Translate(base.LabelNoCount, StacksUsed, Capacity);

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        base.Destroy(mode);
        contents.ClearAndDestroyContents();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref contents, "contents", this);
        Scribe_Collections.Look(ref claimed, "claimed", LookMode.Reference);
        if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
        claimed ??= new List<Thing>();
        claimed.RemoveAll(t => t == null);
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        text += "NS_StacksStored".Translate(StacksUsed, Capacity);
        if (contents.Count > 0)
            text += "\n" + contents.Take(5).Select(t => t.LabelCap.ToString()).ToCommaList() + (contents.Count > 5 ? "..." : "");
        return text;
    }
}

/// <summary>The slots of a rack. Separate from the rack, so an installed cell doesn't look like a stored item.</summary>
public class CellBay : IThingHolder
{
    private readonly Building_StorageRack rack;
    public ThingOwner<StorageCell> cells;

    public CellBay(Building_StorageRack rack)
    {
        this.rack = rack;
        cells = new ThingOwner<StorageCell>(this);
    }

    public IThingHolder ParentHolder => rack;
    public ThingOwner GetDirectlyHeldThings() => cells;
    public void GetChildHolders(List<IThingHolder> outChildren) { }
}

/// <summary>A cell weighs as much as everything inside it, so it can't be used to carry goods for free.</summary>
public class StatPart_CellContentsMass : StatPart
{
    public override void TransformValue(StatRequest req, ref float val)
    {
        if (req.Thing is StorageCell cell) val += MassInside(cell);
    }

    public override string? ExplanationPart(StatRequest req) =>
        req.Thing is StorageCell { Contents.Count: > 0 } cell
            ? "NS_ContentsMass".Translate() + ": " + MassInside(cell).ToStringMassOffset()
            : null;

    private static float MassInside(StorageCell cell) =>
        cell.Contents.Sum(t => t.GetStatValue(StatDefOf.Mass) * t.stackCount);
}

/// <summary>
/// A rack uses more power for each installed cell. This is a patch and not a new kind of power component,
/// because the game only connects the exact class CompPowerTrader to the grid.
/// </summary>
[HarmonyPatch(typeof(CompPowerTrader), nameof(CompPowerTrader.SetUpPowerVars))]
public static class RackPowerPatch
{
    public static void Postfix(CompPowerTrader __instance)
    {
        if (__instance.parent is Building_StorageRack rack) __instance.PowerOutput -= rack.Cells.Sum(c => c.Props.watts);
    }
}

/// <summary>Stops rot in stasis cells.</summary>
[HarmonyPatch(typeof(CompRottable), nameof(CompRottable.Active), MethodType.Getter)]
public static class StasisPatch
{
    public static void Postfix(CompRottable __instance, ref bool __result)
    {
        if (__result && StorageNetwork.RackOf(__instance.parent) is { } rack && rack.IsInStasis(__instance.parent)) __result = false;
    }
}
