using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace NetworkedStockpiles;

/// <summary>Joins networks without cable. Relays connect if they have power, are close enough and use the same channel.</summary>
public class Building_WirelessRelay : NetworkBuilding
{
    public const int Channels = 6;

    private int channel = 1;
    private bool wasOn;

    public float Range => def.specialDisplayRadius;

    public int Channel
    {
        get => channel;
        set { channel = value; Reconnect(); }
    }

    public bool Reaches(Building_WirelessRelay other) =>
        other != this && other.channel == channel && other.Faction == Faction && this.IsPowered() && other.IsPowered()
        && Position.InHorDistOf(other.Position, Mathf.Min(Range, other.Range));

    private void Reconnect()
    {
        wasOn = this.IsPowered();
        if (Spawned) Map.GetComponent<DataGrid>().Changed(this);
    }

    protected override void ReceiveCompSignal(string signal)
    {
        base.ReceiveCompSignal(signal);
        if (wasOn != this.IsPowered()) Reconnect();
    }

    protected override void Tick()
    {
        base.Tick();
        // An EMP or a loaded game gives no signal.
        if (Spawned && this.IsHashIntervalTick(30) && wasOn != this.IsPowered()) Reconnect();
    }

    private IEnumerable<Building_WirelessRelay> Reached =>
        Map.listerBuildings.AllBuildingsColonistOfClass<Building_WirelessRelay>().Where(Reaches);

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (var gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        yield return new Command_Action
        {
            defaultLabel = "NS_Channel".Translate(channel),
            defaultDesc = "NS_ChannelDesc".Translate(),
            icon = RelayTextures.Channel,
            action = () => Find.WindowStack.Add(new FloatMenu(Enumerable.Range(1, Channels)
                .Select(n => new FloatMenuOption("NS_Channel".Translate(n), () =>
                {
                    // Applies to every selected relay.
                    foreach (var relay in Find.Selector.SelectedObjects.OfType<Building_WirelessRelay>().ToList()) relay.Channel = n;
                })).ToList())),
        };
    }

    public override void DrawExtraSelectionOverlays()
    {
        base.DrawExtraSelectionOverlays();
        foreach (var other in Reached) GenDraw.DrawLineBetween(DrawPos, other.DrawPos, SimpleColor.Cyan);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref channel, "channel", 1);
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        return text + "NS_RelaysReached".Translate(channel, Spawned ? Reached.Count() : 0);
    }
}

[StaticConstructorOnStartup]
public static class RelayTextures
{
    public static readonly Texture2D Channel = ContentFinder<Texture2D>.Get("UI/NetworkedStockpiles/Channel");
}
