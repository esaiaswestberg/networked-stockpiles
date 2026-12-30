using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace NetworkedStockpiles;

/// <summary>Something the player wants made, together with every part it needs.</summary>
public class CraftOrder : IExposable
{
    public int Id;
    public ThingDef Product = null!;
    public ThingDef? Stuff;
    public int Count, Made;

    /// <summary>What was missing when machines last asked for work.</summary>
    public Dictionary<ThingDef, int> Missing = new();

    public string Label => GenLabel.ThingLabel(Product, Stuff, 1).CapitalizeFirst();

    public void ExposeData()
    {
        Scribe_Values.Look(ref Id, "id");
        Scribe_Defs.Look(ref Product, "product");
        Scribe_Defs.Look(ref Stuff, "stuff");
        Scribe_Values.Look(ref Count, "count");
        Scribe_Values.Look(ref Made, "made");
    }

    public static string List(Dictionary<ThingDef, int> items) => items.Select(x => $"{x.Value}x {x.Key.label}").ToCommaList();
}

/// <summary>Takes orders, and gives the machines on its network the work that has to be done for them.</summary>
public class Building_CraftingProcessor : NetworkBuilding
{
    private List<CraftOrder> orders = new();
    private int lastId;

    public IReadOnlyList<CraftOrder> Orders => orders;

    public CraftOrder Order(ThingDef product, ThingDef? stuff, int count)
    {
        var order = new CraftOrder { Id = ++lastId, Product = product, Stuff = stuff, Count = count };
        orders.Add(order);
        return order;
    }

    public void Cancel(CraftOrder order)
    {
        orders.Remove(order);
        foreach (var machine in WorkingOn(order).ToList()) machine.CancelPlanned();
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        if (Spawned)
            foreach (var order in orders.ToList()) Cancel(order);
        base.Destroy(mode);
    }

    /// <summary>All machines busy with an order, even if they have no power now.</summary>
    public IEnumerable<Building_Machine> WorkingOn(CraftOrder order) =>
        Map.listerBuildings.AllBuildingsColonistOfClass<Building_Machine>().Where(m => m.PlannedBy == this && m.PlannedOrder == order.Id);

    /// <summary>Finds work for a machine. It tries each fitting step, because the ingredients of some still have to be made.</summary>
    public bool GiveWork(Building_Machine machine)
    {
        if (orders.Count == 0) return false;
        var planner = new CraftPlanner(this);
        foreach (var order in orders)
        {
            var coming = WorkingOn(order).Where(m => m.PlannedIsFinal).Sum(m => m.PlannedRecipe!.products.Where(p => p.thingDef == order.Product).Sum(p => p.count));
            var left = order.Count - order.Made - coming;
            order.Missing = new();
            if (left <= 0) continue;
            var plan = planner.For(order.Product, order.Stuff, left);
            order.Missing = plan.Missing;
            foreach (var step in plan.Steps)
                if (machine.CanMake(step.Recipe) && machine.def.AllRecipes.Contains(step.Recipe)
                    && machine.StartPlanned(this, order, step)) return true;
        }
        return false;
    }

    /// <summary>A machine finished some of the ordered items.</summary>
    public void Notify_Made(int orderId, int count)
    {
        if (orders.Find(o => o.Id == orderId) is not { } order) return;
        order.Made += count;
        if (order.Made < order.Count) return;
        orders.Remove(order);
        Messages.Message("NS_OrderDone".Translate($"{order.Made}x {order.Label}"), this, MessageTypeDefOf.TaskCompletion);
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (var gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        yield return new Command_Action
        {
            defaultLabel = "NS_OrderCrafting".Translate(),
            defaultDesc = "NS_OrderCraftingDesc".Translate(),
            icon = def.uiIcon,
            action = () => Find.WindowStack.Add(new Dialog_Orders(this)),
        };
        yield return Dialog_Network.OpenCommand(this);
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        if (!this.IsPowered()) return text + "NS_MachineOff".Translate();
        if (StorageNetwork.ActiveController(this) == null) return text + "NS_NoController".Translate();
        if (orders.Count == 0) return text + "NS_NoCraftOrders".Translate();
        text += "NS_CraftOrders".Translate(orders.Count, orders[0].Label, orders[0].Made, orders[0].Count);
        return orders[0].Missing.Count == 0 ? text : text + "\n" + "NS_Missing".Translate(CraftOrder.List(orders[0].Missing));
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref orders, "orders", LookMode.Deep);
        Scribe_Values.Look(ref lastId, "lastId");
        if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
        orders ??= new();
        orders.RemoveAll(o => o?.Product == null); // its mod is gone
    }
}

/// <summary>An order can't go on, because something is missing that no machine can make.</summary>
public class Alert_OrderStuck : Alert
{
    private readonly List<Thing> culprits = new();
    private readonly List<string> lines = new();

    public Alert_OrderStuck() => defaultLabel = "NS_AlertOrderStuck".Translate();

    public override TaggedString GetExplanation() => "NS_AlertOrderStuckDesc".Translate(lines.ToLineList("  - "));

    public override AlertReport GetReport()
    {
        culprits.Clear();
        lines.Clear();
        foreach (var map in Find.Maps)
            foreach (var processor in map.listerBuildings.AllBuildingsColonistOfClass<Building_CraftingProcessor>())
                foreach (var order in processor.Orders)
                {
                    if (order.Missing.Count == 0 || !processor.IsPowered() || processor.WorkingOn(order).Any()) continue;
                    lines.Add($"{order.Label}: {CraftOrder.List(order.Missing)}");
                    if (!culprits.Contains(processor)) culprits.Add(processor);
                }
        return AlertReport.CulpritsAre(culprits);
    }
}

/// <summary>Choose what to make, see what it takes, and follow the orders.</summary>
public class Dialog_Orders : Window
{
    private const float RowHeight = 30f, Gap = 12f;

    private readonly Building_CraftingProcessor processor;
    private readonly QuickSearchWidget search = new();
    private List<ThingDef> products = new(), materials = new();
    private ThingDef? product, stuff;
    private CraftPlan? plan;
    private int count = 1;
    private string? countText;
    private float nextRefresh;
    private Vector2 scroll, planScroll, orderScroll;

    public Dialog_Orders(Building_CraftingProcessor processor)
    {
        this.processor = processor;
        doCloseX = true;
        draggable = true;
        resizeable = true;
        preventCameraMotion = false;
        closeOnAccept = false;
        onlyOneOfTypeAllowed = true;
    }

    public override Vector2 InitialSize => new(Mathf.Min(860f, UI.screenWidth), Mathf.Min(640f, UI.screenHeight));

    public void Select(ThingDef def)
    {
        product = def;
        stuff = null;
        count = 1;
        countText = null;
        nextRefresh = 0f;
    }

    private void Refresh()
    {
        if (Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + 1f;
        var planner = new CraftPlanner(processor);
        var words = (search.filter.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        products = planner.Products.Where(d => words.All(w => d.label.Contains(w, StringComparison.CurrentCultureIgnoreCase))).OrderBy(d => d.label).ToList();
        search.noResultsMatched = products.Count == 0;
        plan = null;
        if (product == null) return;
        materials = planner.Materials(product).OrderBy(d => d.label).ToList();
        if (stuff != null && !materials.Contains(stuff)) stuff = null;
        plan = planner.For(product, stuff, count);
    }

    public override void DoWindowContents(Rect inRect)
    {
        if (!processor.Spawned) { Close(); return; }
        using (new TextBlock(GameFont.Medium)) Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width - 30f, 34f), "NS_OrderCrafting".Translate());
        var body = new Rect(inRect.x, inRect.y + 40f, inRect.width, inRect.height - 40f);
        if (StorageNetwork.ActiveController(processor) == null)
        {
            Widgets.Label(body, (processor.IsPowered() ? "NS_NoController" : "NS_NetworkLocked").Translate());
            return;
        }
        Refresh();
        var left = new Rect(body.x, body.y, body.width * 0.42f, body.height);
        DrawProducts(left);
        var right = new Rect(left.xMax + Gap, body.y, body.width - left.width - Gap, body.height);
        DrawPlan(new Rect(right.x, right.y, right.width, right.height * 0.62f));
        DrawOrders(new Rect(right.x, right.y + right.height * 0.62f + Gap, right.width, right.height * 0.38f - Gap));
    }

    private void DrawProducts(Rect rect)
    {
        search.OnGUI(new Rect(rect.x, rect.y, rect.width, 28f), () => nextRefresh = 0f);
        var outer = new Rect(rect.x, rect.y + 34f, rect.width, rect.height - 34f);
        if (products.Count == 0)
        {
            Widgets.Label(outer, "NS_NoMachines".Translate());
            return;
        }
        var view = new Rect(0f, 0f, outer.width - 16f, products.Count * RowHeight);
        Widgets.BeginScrollView(outer, ref scroll, view);
        var first = Mathf.Max(0, (int)(scroll.y / RowHeight));
        var last = Mathf.Min(products.Count, (int)((scroll.y + outer.height) / RowHeight) + 1);
        for (var i = first; i < last; i++)
        {
            var row = new Rect(0f, i * RowHeight, view.width, RowHeight);
            var def = products[i];
            if (def == product) Widgets.DrawHighlightSelected(row);
            else if (i % 2 == 1) Widgets.DrawLightHighlight(row);
            Widgets.DrawHighlightIfMouseover(row);
            Widgets.ThingIcon(new Rect(2f, row.y + 2f, RowHeight - 4f, RowHeight - 4f), def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
            using (new TextBlock(null, TextAnchor.MiddleLeft, false))
                Widgets.Label(new Rect(RowHeight + 6f, row.y, row.width - RowHeight - 6f, RowHeight), ((string)def.LabelCap).Truncate(row.width - RowHeight - 6f));
            if (Mouse.IsOver(row)) TooltipHandler.TipRegion(row, def.description);
            if (Widgets.ButtonInvisible(row)) Select(def);
        }
        Widgets.EndScrollView();
    }

    private void DrawPlan(Rect rect)
    {
        Widgets.DrawMenuSection(rect);
        rect = rect.ContractedBy(10f);
        if (product == null || plan == null)
        {
            Widgets.Label(rect, "NS_SelectProduct".Translate());
            return;
        }
        using (new TextBlock(null, TextAnchor.MiddleLeft, false)) Widgets.Label(new Rect(rect.x, rect.y, rect.width - 30f, 28f), GenLabel.ThingLabel(product, stuff).CapitalizeFirst());
        Widgets.InfoCardButton(rect.xMax - 24f, rect.y + 2f, product, stuff);

        var y = rect.y + 34f;
        Widgets.Label(new Rect(rect.x, y + 2f, 70f, 26f), "NS_Amount".Translate());
        var before = count;
        Widgets.TextFieldNumeric(new Rect(rect.x + 74f, y, 70f, 26f), ref count, ref countText, 1, 9999);
        if (count != before) nextRefresh = Mathf.Min(nextRefresh, Time.realtimeSinceStartup + 0.3f);
        if (materials.Count > 0 && Widgets.ButtonText(new Rect(rect.x + 154f, y, rect.width - 154f, 26f), stuff?.LabelCap ?? "NS_AnyMaterial".Translate()))
            Find.WindowStack.Add(new FloatMenu(materials.Select(m => new FloatMenuOption(m.LabelCap, () => { stuff = m; nextRefresh = 0f; }, m))
                .Prepend(new FloatMenuOption("NS_AnyMaterial".Translate(), () => { stuff = null; nextRefresh = 0f; })).ToList()));
        y += 34f;

        var text = plan.Steps.Select(s => $"{s.Runs}x {s.Recipe.LabelCap}").ToLineList();
        if (plan.Shortened) text += "\n" + "NS_PlanShortened".Translate();
        if (plan.Missing.Count > 0) text += "\n\n" + "NS_Missing".Translate(CraftOrder.List(plan.Missing)).Colorize(ColorLibrary.RedReadable);
        var loops = plan.Loops.Where(plan.Missing.ContainsKey).ToList();
        if (loops.Count > 0) text += "\n" + "NS_PlanLoop".Translate(loops.Select(d => d.label).ToCommaList());
        Widgets.LabelScrollable(new Rect(rect.x, y, rect.width, rect.yMax - y - 38f), text, ref planScroll);

        // It may be ordered before everything is there. The machines wait for the rest.
        if (Widgets.ButtonText(new Rect(rect.xMax - 160f, rect.yMax - 32f, 160f, 32f), "NS_Order".Translate()))
        {
            processor.Order(product, stuff, count);
            nextRefresh = 0f;
        }
    }

    private void DrawOrders(Rect rect)
    {
        Widgets.Label(new Rect(rect.x, rect.y, rect.width, 24f), "NS_Orders".Translate());
        var outer = new Rect(rect.x, rect.y + 26f, rect.width, rect.height - 26f);
        var orders = processor.Orders;
        if (orders.Count == 0)
        {
            using (new TextBlock(Color.gray)) Widgets.Label(outer, "NS_NoCraftOrders".Translate());
            return;
        }
        Widgets.BeginScrollView(outer, ref orderScroll, new Rect(0f, 0f, outer.width - 16f, orders.Count * RowHeight));
        CraftOrder? cancelled = null;
        for (var i = 0; i < orders.Count; i++)
        {
            var row = new Rect(0f, i * RowHeight, outer.width - 16f, RowHeight);
            if (i % 2 == 1) Widgets.DrawLightHighlight(row);
            var stuck = orders[i].Missing.Count > 0;
            if (stuck) TooltipHandler.TipRegion(row, "NS_Missing".Translate(CraftOrder.List(orders[i].Missing)));
            Widgets.ThingIcon(new Rect(2f, row.y + 2f, RowHeight - 4f, RowHeight - 4f), orders[i].Product, orders[i].Stuff);
            using (new TextBlock(null, TextAnchor.MiddleLeft, false))
            {
                if (stuck) GUI.color = ColorLibrary.RedReadable;
                Widgets.Label(new Rect(RowHeight + 6f, row.y, row.width - RowHeight - 130f, RowHeight), orders[i].Label.Truncate(row.width - RowHeight - 130f));
                Widgets.Label(new Rect(row.xMax - 116f, row.y, 84f, RowHeight), $"{orders[i].Made} / {orders[i].Count}");
                GUI.color = Color.white;
            }
            if (Widgets.ButtonImage(new Rect(row.xMax - 24f, row.y + 5f, 20f, 20f), TexButton.Delete)) cancelled = orders[i];
        }
        Widgets.EndScrollView();
        if (cancelled != null) processor.Cancel(cancelled);
    }
}
