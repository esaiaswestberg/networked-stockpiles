using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace NetworkedStockpiles;

public enum CatalogOrder { Name, Amount, Stacks, Value }

/// <summary>One line in the item browser: everything of one kind and material.</summary>
public class CatalogRow
{
    public ThingDef Def = null!;
    public ThingDef? Stuff;
    public string Label = "";
    public readonly List<Thing> Items = new();
    public int Amount;
    public float Value;

    public ThingCategoryDef? Category
    {
        get
        {
            var category = Def.FirstThingCategory;
            while (category?.parent != null && category.parent != ThingCategoryDefOf.Root) category = category.parent;
            return category;
        }
    }

    public static List<CatalogRow> For(NetworkBuilding device)
    {
        var rows = new Dictionary<(ThingDef, ThingDef?), CatalogRow>();
        foreach (var rack in StorageNetwork.Racks(device))
            foreach (var t in rack.Contents)
            {
                if (!rows.TryGetValue((t.def, t.Stuff), out var row))
                    rows[(t.def, t.Stuff)] = row = new CatalogRow { Def = t.def, Stuff = t.Stuff, Label = GenLabel.ThingLabel(t.def, t.Stuff).CapitalizeFirst() };
                row.Items.Add(t);
                row.Amount += t.stackCount;
                row.Value += t.MarketValue * t.stackCount;
            }
        return rows.Values.ToList();
    }

    public static List<CatalogRow> Arrange(IEnumerable<CatalogRow> rows, string search, ThingCategoryDef? category, CatalogOrder order, bool descending)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = rows.Where(r => (category == null || r.Category == category)
            && words.All(w => r.Label.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
        IOrderedEnumerable<CatalogRow> By<T>(Func<CatalogRow, T> key) => descending ? shown.OrderByDescending(key) : shown.OrderBy(key);
        return (order switch
        {
            CatalogOrder.Amount => By(r => r.Amount),
            CatalogOrder.Stacks => By(r => r.Items.Count),
            CatalogOrder.Value => By(r => r.Value),
            _ => By(r => r.Label),
        }).ThenBy(r => r.Label).ToList();
    }
}

/// <summary>Shows what a network holds. The player can bring items out and set limits here.</summary>
public class Dialog_Network : Window
{
    private const float RowHeight = 30f, DetailsWidth = 330f, Gap = 12f;

    private static CatalogOrder order = CatalogOrder.Name;
    private static bool descending;

    private readonly NetworkBuilding device;
    private readonly QuickSearchWidget search = new();
    private Building_NetworkTerminal? terminal;
    private ThingCategoryDef? category;
    private List<CatalogRow> all = new(), shown = new();
    private (ThingDef def, ThingDef? stuff)? selected;
    private int eject = 1, reserve, warning;
    private string? ejectText, reserveText, warningText;
    private Vector2 scroll, orderScroll;
    private float nextRefresh;

    public Dialog_Network(NetworkBuilding device)
    {
        this.device = device;
        terminal = device as Building_NetworkTerminal;
        doCloseX = true;
        draggable = true;
        resizeable = true;
        forcePause = false;
        preventCameraMotion = false;
        closeOnAccept = false;
        onlyOneOfTypeAllowed = true;
    }

    public override Vector2 InitialSize => new(Mathf.Min(960f, UI.screenWidth), Mathf.Min(680f, UI.screenHeight));

    public static Command OpenCommand(NetworkBuilding device) => new Command_Action
    {
        defaultLabel = "NS_Open".Translate(),
        defaultDesc = "NS_OpenDesc".Translate(),
        icon = TexButton.Search,
        action = () => Find.WindowStack.Add(new Dialog_Network(device)),
    };

    private CatalogRow? Selected => selected is { } s ? all.Find(r => r.Def == s.def && r.Stuff == s.stuff) : null;

    private void Refresh(bool now = false)
    {
        if (!now && Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + 0.5f;
        all = CatalogRow.For(device);
        shown = CatalogRow.Arrange(all, search.filter.Text ?? "", category, order, descending);
        search.noResultsMatched = shown.Count == 0;
        if (terminal is not { Spawned: true } || terminal.Net != device.Net) terminal = StorageNetwork.Terminals(device).FirstOrDefault();
    }

    public void Select(ThingDef def, ThingDef? stuff)
    {
        selected = (def, stuff);
        eject = 1;
        ejectText = reserveText = warningText = null;
        reserve = NetworkStock.Records(device)?.Reserves.GetValueOrDefault(def) ?? 0;
        warning = NetworkStock.Records(device)?.Warnings.GetValueOrDefault(def) ?? 0;
    }

    public override void DoWindowContents(Rect inRect)
    {
        if (!device.Spawned) { Close(); return; }
        using (new TextBlock(GameFont.Medium)) Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width - 30f, 34f), "NS_Title".Translate());
        var body = new Rect(inRect.x, inRect.y + 40f, inRect.width, inRect.height - 40f);
        if (StorageNetwork.ActiveController(device) == null)
        {
            Widgets.Label(body, (device.IsPowered() ? "NS_NoController" : "NS_NetworkLocked").Translate());
            return;
        }
        Refresh();
        DrawStatus(new Rect(body.x, body.yMax - 28f, body.width, 28f));
        body.height -= 36f;
        DrawList(new Rect(body.x, body.y, body.width - DetailsWidth - Gap, body.height));
        DrawDetails(new Rect(body.xMax - DetailsWidth, body.y, DetailsWidth, body.height));
    }

    private void DrawStatus(Rect rect)
    {
        var racks = StorageNetwork.Racks(device).ToList();
        int used = racks.Sum(r => r.Contents.Count), capacity = racks.Sum(r => r.Capacity);
        var bar = new Rect(rect.x, rect.y + 2f, 260f, rect.height - 4f);
        Widgets.FillableBar(bar, capacity == 0 ? 0f : Mathf.Clamp01((float)used / capacity));
        using (new TextBlock(TextAnchor.MiddleCenter)) Widgets.Label(bar, "NS_StacksStored".Translate(used, capacity));
        var watts = device.Net!.Parts.Where(p => p.IsPowered()).Sum(DeviceHeat.Watts);
        var hottest = device.Net.Parts.Where(p => p.PowerComp != null).Max(p => p.AmbientTemperature);
        if (hottest >= DeviceHeat.WarnAt) GUI.color = ColorLibrary.RedReadable;
        using (new TextBlock(TextAnchor.MiddleLeft))
            Widgets.Label(new Rect(bar.xMax + Gap, rect.y, rect.width - bar.width - Gap, rect.height),
                "NS_Status".Translate(watts.ToString("F0"), racks.Count, StorageNetwork.Terminals(device).Count(), device.Net.Links.Count(l => l.IsPowered()), hottest.ToStringTemperature("F0")));
        GUI.color = Color.white;
    }

    private void DrawList(Rect rect)
    {
        search.OnGUI(new Rect(rect.x, rect.y, rect.width - 190f, 28f), () => Refresh(true));
        if (Widgets.ButtonText(new Rect(rect.xMax - 180f, rect.y, 180f, 28f), category?.LabelCap ?? "NS_AllCategories".Translate()))
            Find.WindowStack.Add(new FloatMenu(CategoryOptions().ToList()));

        var header = new Rect(rect.x, rect.y + 34f, rect.width - 16f, 24f);
        var columns = Columns(header);
        Header(columns.name, CatalogOrder.Name, "NS_ColumnItem", TextAnchor.MiddleLeft);
        Header(columns.amount, CatalogOrder.Amount, "NS_ColumnAmount", TextAnchor.MiddleRight);
        Header(columns.stacks, CatalogOrder.Stacks, "NS_ColumnStacks", TextAnchor.MiddleRight);
        Header(columns.value, CatalogOrder.Value, "NS_ColumnValue", TextAnchor.MiddleRight);

        var outer = new Rect(rect.x, header.yMax + 2f, rect.width, rect.yMax - header.yMax - 2f);
        if (shown.Count == 0)
        {
            using (new TextBlock(TextAnchor.MiddleCenter)) Widgets.Label(outer, (all.Count == 0 ? "NS_Empty" : "NS_NothingFound").Translate());
            return;
        }
        var view = new Rect(0f, 0f, outer.width - 16f, shown.Count * RowHeight);
        Widgets.BeginScrollView(outer, ref scroll, view);
        // Only draw what can be seen.
        var first = Mathf.Max(0, (int)(scroll.y / RowHeight));
        var last = Mathf.Min(shown.Count, (int)((scroll.y + outer.height) / RowHeight) + 1);
        for (var i = first; i < last; i++) DrawRow(new Rect(0f, i * RowHeight, view.width, RowHeight), shown[i], i);
        Widgets.EndScrollView();
    }

    private static (Rect name, Rect amount, Rect stacks, Rect value) Columns(Rect r) =>
        (new Rect(r.x, r.y, r.width - 240f, r.height), new Rect(r.xMax - 240f, r.y, 80f, r.height),
            new Rect(r.xMax - 160f, r.y, 70f, r.height), new Rect(r.xMax - 90f, r.y, 86f, r.height));

    private void Header(Rect rect, CatalogOrder column, string key, TextAnchor anchor)
    {
        var label = key.Translate() + (order == column ? descending ? " ▼" : " ▲" : "");
        Widgets.DrawHighlightIfMouseover(rect);
        using (new TextBlock(anchor)) Widgets.Label(rect, label);
        if (!Widgets.ButtonInvisible(rect)) return;
        descending = order == column ? !descending : column != CatalogOrder.Name;
        order = column;
        SoundDefOf.Click.PlayOneShotOnCamera();
        Refresh(true);
    }

    private void DrawRow(Rect rect, CatalogRow row, int index)
    {
        if (selected == (row.Def, row.Stuff)) Widgets.DrawHighlightSelected(rect);
        else if (index % 2 == 1) Widgets.DrawLightHighlight(rect);
        Widgets.DrawHighlightIfMouseover(rect);
        var columns = Columns(rect);
        Widgets.ThingIcon(new Rect(rect.x + 2f, rect.y + 2f, RowHeight - 4f, RowHeight - 4f), row.Def, row.Stuff);
        using (new TextBlock(null, TextAnchor.MiddleLeft, false))
            Widgets.Label(new Rect(columns.name.x + RowHeight + 6f, rect.y, columns.name.width - RowHeight - 6f, rect.height), row.Label.Truncate(columns.name.width - RowHeight - 6f));
        using (new TextBlock(TextAnchor.MiddleRight))
        {
            Widgets.Label(columns.amount, row.Amount.ToString("N0"));
            Widgets.Label(columns.stacks, row.Items.Count.ToString());
            Widgets.Label(columns.value, row.Value.ToString("N0"));
        }
        if (Mouse.IsOver(rect)) TooltipHandler.TipRegion(rect, row.Def.description);
        if (Widgets.ButtonInvisible(rect)) { Select(row.Def, row.Stuff); SoundDefOf.Click.PlayOneShotOnCamera(); }
    }

    private IEnumerable<FloatMenuOption> CategoryOptions()
    {
        yield return new FloatMenuOption("NS_AllCategories".Translate(), () => { category = null; Refresh(true); });
        foreach (var c in all.Select(r => r.Category).Where(c => c != null).Distinct().OrderBy(c => c!.label))
            yield return new FloatMenuOption(c!.LabelCap, () => { category = c; Refresh(true); });
    }

    private void DrawDetails(Rect rect)
    {
        Widgets.DrawMenuSection(rect);
        rect = rect.ContractedBy(10f);
        var orders = new Rect(rect.x, rect.yMax - 140f, rect.width, 140f);
        if (terminal != null) DrawOrders(orders, terminal);
        if (selected is not { } s)
        {
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 60f), "NS_SelectItem".Translate());
            return;
        }
        var row = Selected;
        var y = rect.y;
        Widgets.ThingIcon(new Rect(rect.x, y, 40f, 40f), s.def, s.stuff);
        using (new TextBlock(TextAnchor.MiddleLeft))
            Widgets.Label(new Rect(rect.x + 48f, y, rect.width - 48f - 28f, 40f), GenLabel.ThingLabel(s.def, s.stuff).CapitalizeFirst());
        Widgets.InfoCardButton(rect.xMax - 24f, y + 8f, s.def, s.stuff);
        y += 48f;

        // Bringing items out
        Widgets.Label(new Rect(rect.x, y, 100f, 28f), "NS_Amount".Translate());
        var available = Mathf.Max(1, row?.Amount ?? 1);
        eject = Mathf.Clamp(eject, 1, available);
        if (ejectText != null && int.TryParse(ejectText, out var typed) && typed > available) ejectText = null;
        Widgets.TextFieldNumeric(new Rect(rect.x + 100f, y, 70f, 26f), ref eject, ref ejectText, 1, available);
        if (Widgets.ButtonText(new Rect(rect.x + 176f, y, 62f, 26f), "NS_Stack".Translate())) { eject = Mathf.Min(available, s.def.stackLimit); ejectText = null; }
        if (Widgets.ButtonText(new Rect(rect.x + 244f, y, rect.width - 244f, 26f), "NS_All".Translate())) { eject = available; ejectText = null; }
        y += 32f;
        var half = (rect.width - 6f) / 2f;
        if (Widgets.ButtonText(new Rect(rect.x, y, half, 30f), "NS_Eject".Translate(), active: row != null && terminal != null)
            && row != null && terminal != null) terminal.Eject(row.Def, row.Stuff, eject);
        TooltipHandler.TipRegion(new Rect(rect.x, y, half, 30f), "NS_EjectDesc".Translate());
        if (Widgets.ButtonText(new Rect(rect.x + half + 6f, y, half, 30f), "NS_ChooseItem".Translate(), active: row != null && terminal != null)
            && row != null && terminal != null) Find.WindowStack.Add(new FloatMenu(ItemOptions(row, terminal).ToList()));
        y += 40f;

        // Limits
        var records = NetworkStock.Records(device)!;
        Limit(ref y, rect, "NS_Reserve", ref reserve, ref reserveText, records.Reserves, s.def);
        Limit(ref y, rect, "NS_Warning", ref warning, ref warningText, records.Warnings, s.def);

        Widgets.Label(new Rect(rect.x, y, rect.width, 24f), "NS_History".Translate());
        y += 24f;
        DrawHistory(new Rect(rect.x, y, rect.width, orders.y - y - 8f), records, s.def);
    }

    private static void Limit(ref float y, Rect rect, string key, ref int value, ref string? text, Dictionary<ThingDef, int> rules, ThingDef def)
    {
        var line = new Rect(rect.x, y, rect.width, 26f);
        Widgets.Label(new Rect(line.x, y + 2f, line.width - 80f, 26f), key.Translate());
        TooltipHandler.TipRegion(line, (key + "Desc").Translate());
        var before = value;
        Widgets.TextFieldNumeric(new Rect(line.xMax - 76f, y, 76f, 26f), ref value, ref text, 0, 999999);
        if (value != before) NetworkRecords.Set(rules, def, value);
        y += 32f;
    }

    private IEnumerable<FloatMenuOption> ItemOptions(CatalogRow row, Building_NetworkTerminal at) =>
        row.Items.OrderByDescending(t => t.MarketValue).Take(60).Select(t => new FloatMenuOption(t.LabelCap, () => at.Eject(t), t, Color.white));

    private static void DrawHistory(Rect rect, NetworkRecords records, ThingDef def)
    {
        if (rect.height < 60f) return;
        if (!records.History.TryGetValue(def, out var amounts) || amounts.Count < 2)
        {
            using (new TextBlock(Color.gray)) Widgets.Label(rect, "NS_NoHistory".Translate());
            return;
        }
        var top = Mathf.Max(1, amounts.Max());
        using (new TextBlock(GameFont.Tiny))
        {
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 18f), "NS_HistoryRange".Translate(top.ToString("N0"), ((amounts.Count - 1) / 4f).ToString("0.#")));
        }
        var chart = new Rect(rect.x, rect.y + 20f, rect.width, rect.height - 20f);
        Widgets.DrawBoxSolid(chart, new Color(0f, 0f, 0f, 0.25f));
        Vector2 At(int i) => new(chart.x + chart.width * i / (amounts.Count - 1), chart.yMax - 2f - (chart.height - 4f) * amounts[i] / top);
        for (var i = 1; i < amounts.Count; i++) Widgets.DrawLine(At(i - 1), At(i), new Color(0.35f, 0.8f, 0.9f), 1.5f);
    }

    private void DrawOrders(Rect rect, Building_NetworkTerminal at)
    {
        var terminals = StorageNetwork.Terminals(device).ToList();
        var title = "NS_EjectingAt".Translate(terminals.IndexOf(at) + 1, terminals.Count);
        if (terminals.Count > 1)
        {
            if (Widgets.ButtonText(new Rect(rect.x, rect.y, rect.width, 26f), title)) terminal = terminals[(terminals.IndexOf(at) + 1) % terminals.Count];
            if (Mouse.IsOver(new Rect(rect.x, rect.y, rect.width, 26f))) GenDraw.DrawArrowPointingAt(at.DrawPos);
            TooltipHandler.TipRegion(new Rect(rect.x, rect.y, rect.width, 26f), "NS_NextTerminal".Translate());
        }
        else Widgets.Label(new Rect(rect.x, rect.y, rect.width, 26f), title);
        var outer = new Rect(rect.x, rect.y + 30f, rect.width, rect.height - 30f);
        if (at.Orders.Count == 0)
        {
            using (new TextBlock(Color.gray)) Widgets.Label(outer, "NS_NoOrders".Translate());
            return;
        }
        Widgets.BeginScrollView(outer, ref orderScroll, new Rect(0f, 0f, outer.width - 16f, at.Orders.Count * 26f));
        for (var i = at.Orders.Count - 1; i >= 0; i--)
        {
            var line = new Rect(0f, i * 26f, outer.width - 16f, 26f);
            using (new TextBlock(null, TextAnchor.MiddleLeft, false)) Widgets.Label(new Rect(0f, line.y, line.width - 30f, 26f), at.Orders[i].Label.Truncate(line.width - 30f));
            if (Widgets.ButtonImage(new Rect(line.xMax - 22f, line.y + 3f, 20f, 20f), TexButton.Delete)) at.Orders.RemoveAt(i);
        }
        Widgets.EndScrollView();
    }
}
