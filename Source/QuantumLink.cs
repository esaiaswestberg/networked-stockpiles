using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace NetworkedStockpiles;

/// <summary>
/// One of a pair on different maps. The game keeps jobs and reservations per map, so the networks stay apart,
/// and the link moves what the player wants from one to the other.
/// </summary>
public class Building_QuantumLink : NetworkBuilding
{
    public const int Interval = 60;

    private Building_QuantumLink? partner;
    private Dictionary<ThingDef, int> keep = new(), requests = new();
    private readonly TerminalInbox inbox;

    public Building_QuantumLink() => inbox = new TerminalInbox(this);

    /// <summary>How many of each kind to have on this side.</summary>
    public Dictionary<ThingDef, int> Keep => keep;
    /// <summary>What still has to be brought here once.</summary>
    public Dictionary<ThingDef, int> Requests => requests;
    public Building_QuantumLink? Partner => partner is { Destroyed: false, Spawned: true } ? partner : null;

    /// <summary>The other side, if items can come from there now.</summary>
    public Building_QuantumLink? Source => StorageNetwork.ActiveController(this) != null && Partner is { } other
        && StorageNetwork.ActiveController(other) != null ? other : null;

    public void ConnectTo(Building_QuantumLink? other)
    {
        if (partner != null) partner.partner = null;
        partner = null;
        if (other == null || other == this) return;
        if (other.partner != null) other.partner.partner = null;
        partner = other;
        other.partner = this;
    }

    public static IEnumerable<Building_QuantumLink> All =>
        Find.Maps.SelectMany(m => m.listerBuildings.AllBuildingsColonistOfClass<Building_QuantumLink>());

    protected override void Tick()
    {
        base.Tick();
        if (Spawned && this.IsHashIntervalTick(Interval) && (keep.Count > 0 || requests.Count > 0)) MoveOneStack();
    }

    private void MoveOneStack()
    {
        if (Source is not { } from) return;
        var here = NetworkStock.Amounts(this);
        foreach (var (def, count) in requests.ToList())
        {
            var moved = Bring(from, def, count);
            if (moved == 0) continue;
            NetworkRecords.Set(requests, def, count - moved);
            return;
        }
        foreach (var (def, count) in keep)
            if (count > here.GetValueOrDefault(def) && Bring(from, def, count - here.GetValueOrDefault(def)) > 0) return;
    }

    /// <summary>How many of a kind the other side can do without.</summary>
    public int Available(ThingDef def)
    {
        var amount = NetworkStock.Amount(this, def);
        return Math.Max(0, amount - Math.Max(keep.GetValueOrDefault(def), NetworkStock.Records(this)?.Reserves.GetValueOrDefault(def) ?? 0));
    }

    private int Bring(Building_QuantumLink from, ThingDef def, int count)
    {
        count = Math.Min(count, from.Available(def));
        if (count <= 0) return 0;
        foreach (var item in StorageNetwork.Racks(from).SelectMany(r => r.Contents).Where(t => t.def == def).ToList())
        {
            if (from.Map.reservationManager.IsReservedByAnyoneOf(item, Faction.OfPlayer)) continue;
            var part = Math.Min(Math.Min(count, item.stackCount), Math.Min(def.stackLimit, inbox.GetCountCanAccept(item)));
            if (part <= 0) continue;
            var moving = item.SplitOff(part);
            if (!inbox.TryAdd(moving) && !moving.Destroyed && moving.ParentHolder == null)
                GenPlace.TryPlaceThing(moving, Position, Map, ThingPlaceMode.Near);
            Map.resourceCounter.UpdateResourceCounts();
            from.Map.resourceCounter.UpdateResourceCounts();
            return part;
        }
        return 0;
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        ConnectTo(null);
        base.DeSpawn(mode);
    }

    private static string Place(Building_QuantumLink link) => link.Map.Parent.LabelCap;

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (var gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        yield return new Command_Action
        {
            defaultLabel = "NS_QuantumConnect".Translate(), defaultDesc = "NS_QuantumConnectDesc".Translate(), icon = RelayTextures.Channel,
            action = () =>
            {
                var options = All.Where(l => l.Map != Map).Select(l => new FloatMenuOption(
                    Place(l) + (l == partner ? " ✓" : l.partner != null ? " " + "NS_QuantumTaken".Translate() : ""), () => ConnectTo(l))).ToList();
                if (options.Count == 0) options.Add(new FloatMenuOption("NS_QuantumNoOther".Translate(), null));
                if (Partner != null) options.Add(new FloatMenuOption("NS_QuantumDisconnect".Translate(), () => ConnectTo(null)));
                Find.WindowStack.Add(new FloatMenu(options));
            },
        };
        yield return new Command_Action
        {
            defaultLabel = "NS_QuantumItems".Translate(), defaultDesc = "NS_QuantumItemsDesc".Translate(), icon = def.uiIcon,
            action = () => Find.WindowStack.Add(new Dialog_QuantumLink(this)),
        };
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        if (Partner is not { } other) return text + "NS_QuantumAlone".Translate();
        text += "NS_QuantumWith".Translate(Place(other));
        if (Source == null) text += "\n" + "NS_QuantumOff".Translate();
        return text;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref partner, "partner");
        Scribe_Collections.Look(ref keep, "keep", LookMode.Def, LookMode.Value);
        Scribe_Collections.Look(ref requests, "requests", LookMode.Def, LookMode.Value);
        if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
        keep ??= new();
        requests ??= new();
        keep.RemoveAll(x => x.Key == null);
        requests.RemoveAll(x => x.Key == null);
    }
}

/// <summary>What is on both sides, and what should come here.</summary>
public class Dialog_QuantumLink : Window
{
    private const float RowHeight = 30f;

    private readonly Building_QuantumLink link;
    private readonly QuickSearchWidget search = new();
    private readonly Dictionary<ThingDef, string?> keepText = new(), bringText = new();
    private List<(ThingDef def, int here, int there)> rows = new();
    private float nextRefresh;
    private Vector2 scroll;

    public Dialog_QuantumLink(Building_QuantumLink link)
    {
        this.link = link;
        doCloseX = true;
        draggable = true;
        resizeable = true;
        preventCameraMotion = false;
        closeOnAccept = false;
        onlyOneOfTypeAllowed = true;
    }

    public override Vector2 InitialSize => new(Mathf.Min(720f, UI.screenWidth), Mathf.Min(600f, UI.screenHeight));

    private void Refresh()
    {
        if (Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + 1f;
        var here = NetworkStock.Amounts(link);
        var there = link.Partner is { } other ? NetworkStock.Amounts(other) : new();
        rows = here.Keys.Concat(there.Keys).Concat(link.Keep.Keys).Concat(link.Requests.Keys).Distinct()
            .Where(d => search.filter.Matches(d.label)).OrderBy(d => d.label)
            .Select(d => (d, here.GetValueOrDefault(d), there.GetValueOrDefault(d))).ToList();
        search.noResultsMatched = rows.Count == 0;
    }

    public override void DoWindowContents(Rect inRect)
    {
        if (!link.Spawned) { Close(); return; }
        using (new TextBlock(GameFont.Medium)) Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width - 30f, 34f), "NS_QuantumItems".Translate());
        search.OnGUI(new Rect(inRect.x, inRect.y + 40f, 260f, 28f), () => nextRefresh = 0f);
        if (link.Source == null)
            using (new TextBlock(ColorLibrary.RedReadable))
                Widgets.Label(new Rect(inRect.x + 276f, inRect.y + 43f, inRect.width - 276f, 26f), (link.Partner == null ? "NS_QuantumAlone" : "NS_QuantumOff").Translate());
        Refresh();

        var width = inRect.width - 16f;
        float[] columns = [width - 380f, width - 310f, width - 240f, width - 120f];
        var y = inRect.y + 76f;
        using (new TextBlock(GameFont.Tiny, TextAnchor.MiddleLeft, false))
        {
            Widgets.Label(new Rect(inRect.x + columns[0], y, 66f, 24f), "NS_QuantumHere".Translate());
            Widgets.Label(new Rect(inRect.x + columns[1], y, 66f, 24f), "NS_QuantumThere".Translate());
            Widgets.Label(new Rect(inRect.x + columns[2], y, 110f, 24f), "NS_QuantumKeep".Translate());
            Widgets.Label(new Rect(inRect.x + columns[3], y, 110f, 24f), "NS_QuantumBring".Translate());
        }
        TooltipHandler.TipRegion(new Rect(inRect.x + columns[2], y, 110f, 24f), "NS_QuantumKeepDesc".Translate());
        TooltipHandler.TipRegion(new Rect(inRect.x + columns[3], y, 110f, 24f), "NS_QuantumBringDesc".Translate());

        var outer = new Rect(inRect.x, y + 26f, inRect.width, inRect.yMax - y - 26f);
        Widgets.BeginScrollView(outer, ref scroll, new Rect(0f, 0f, width, rows.Count * RowHeight));
        var first = Mathf.Max(0, (int)(scroll.y / RowHeight));
        var last = Mathf.Min(rows.Count, (int)((scroll.y + outer.height) / RowHeight) + 1);
        for (var i = first; i < last; i++)
        {
            var (def, here, there) = rows[i];
            var row = new Rect(0f, i * RowHeight, width, RowHeight);
            if (i % 2 == 1) Widgets.DrawLightHighlight(row);
            Widgets.ThingIcon(new Rect(2f, row.y + 2f, RowHeight - 4f, RowHeight - 4f), def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
            using (new TextBlock(null, TextAnchor.MiddleLeft, false))
            {
                Widgets.Label(new Rect(RowHeight + 6f, row.y, columns[0] - RowHeight - 12f, RowHeight), ((string)def.LabelCap).Truncate(columns[0] - RowHeight - 12f));
                Widgets.Label(new Rect(columns[0], row.y, 66f, RowHeight), here.ToString());
                Widgets.Label(new Rect(columns[1], row.y, 66f, RowHeight), there.ToString());
            }
            Number(new Rect(columns[2], row.y + 2f, 100f, RowHeight - 4f), link.Keep, keepText, def);
            Number(new Rect(columns[3], row.y + 2f, 100f, RowHeight - 4f), link.Requests, bringText, def);
        }
        Widgets.EndScrollView();
    }

    private static void Number(Rect rect, Dictionary<ThingDef, int> values, Dictionary<ThingDef, string?> texts, ThingDef def)
    {
        var value = values.GetValueOrDefault(def);
        var old = value;
        // The link counts requests down, so show the text only while it still means the same.
        var text = texts.GetValueOrDefault(def);
        if (text != null && int.TryParse(text, out var typed) && typed != value) text = null;
        Widgets.TextFieldNumeric(rect, ref value, ref text, 0, 99999);
        texts[def] = text;
        if (value != old) NetworkRecords.Set(values, def, value);
    }
}
