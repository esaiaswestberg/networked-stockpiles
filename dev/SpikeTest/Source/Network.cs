using System;
using System.Collections.Generic;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"network": data cable, separate networks, power use, and stasis cells.</summary>
public partial class SpikeTestComponent
{
    private List<Step> NetworkSteps()
    {
        var c = Map.Center;
        Building Cut(IntVec3 at) => at.GetThingList(Map).OfType<Building_DataCable>().Single();
        Building_StorageRack? alone = null, cold = null;
        Building_NetworkTerminal? near = null;
        Thing? kept = null, rotting = null;
        float keptRot = 0, rottingRot = 0;
        float Rot(Thing? t) => t!.TryGetComp<CompRottable>().RotProgress;
        var cable = c + new IntVec3(1, 0, 7);

        return
        [
            new("cable joins everything", 1500, () => { Clear(); StoreIn(0, Steel, 75); },
                () => racks.All(r => r.HaulSourceEnabled) && racks[0].Net == terminals[1].Net && racks[0].Net == controller!.Net && Counted(Steel) == 75,
                () => $"{racks[0].Net!.Parts.Count} parts, {racks[0].Net!.Racks.Count} racks, {racks[0].Net!.Terminals.Count} terminals"),
            new("a cut cable locks the racks", 1, () => Cut(cable).Destroy(DestroyMode.KillFinalize),
                () => racks.All(r => !r.HaulSourceEnabled) && !StorageNetwork.Racks(terminals[0]).Any() && Counted(Steel) == 0, () => $"terminal sees {StorageNetwork.Racks(terminals[0]).Count()} racks, though all share one power grid: {racks[0].PowerComp.PowerNet == terminals[0].PowerComp.PowerNet}"),
            new("a pawn repairs the cable", 6000, () =>
            {
                Find.ResearchManager.FinishProject(DefDatabase<ResearchProjectDef>.GetNamed("NS_NetworkedStorage"), false, null, false);
                Drop(Steel, 10, c + new IntVec3(3, 0, -7));
                var place = GenConstruct.CanPlaceBlueprintAt(D("NS_DataCable"), cable, Rot4.North, Map);
                if (!place.Accepted) Out($"INFO can't place cable: {place.Reason}");
                GenConstruct.PlaceBlueprintForBuild(D("NS_DataCable"), cable, Map, Rot4.North, Faction.OfPlayer, null);
            }, () => racks.All(r => r.HaulSourceEnabled), () => $"racks open {racks.Count(r => r.HaulSourceEnabled)}/2"),
            new("one cable per cell, also under walls", 1, () => { }, () => !GenConstruct.CanPlaceBlueprintAt(D("NS_DataCable"), cable, Rot4.North, Map).Accepted
                && GenConstruct.CanPlaceBlueprintAt(D("NS_DataCable"), c + new IntVec3(0, 0, 8), Rot4.North, Map).Accepted && GenConstruct.CanPlaceBlueprintAt(D("NS_DataCable"), c + new IntVec3(0, 0, 4), Rot4.North, Map).Accepted,
                () => $"on a cable {GenConstruct.CanPlaceBlueprintAt(D("NS_DataCable"), cable, Rot4.North, Map).Accepted}, under a wall {GenConstruct.CanPlaceBlueprintAt(D("NS_DataCable"), c + new IntVec3(0, 0, 8), Rot4.North, Map).Accepted}"),
            new("side by side needs no cable", 1500, () =>
            {
                near = (Building_NetworkTerminal)Build("NS_NetworkTerminal", c + new IntVec3(-5, 0, -5));
                alone = BuildRack(c + new IntVec3(-6, 0, -5), "NS_CellBasic");
                Build("NS_NetworkController", c + new IntVec3(-8, 0, -5));
                // Too far from the power cells without this.
                for (var z = -5; z <= 4; z++) Build("PowerConduit", c + new IntVec3(-4, 0, z));
                for (var x = -3; x < 0; x++) Build("PowerConduit", c + new IntVec3(x, 0, 4));
            }, () => alone!.HaulSourceEnabled && StorageNetwork.Racks(near!).Single() == alone, () => $"open {alone!.HaulSourceEnabled}, powered {alone.IsPowered()} {near!.IsPowered()}"),
            new("networks don't mix", 1, () => { }, () => alone!.Net != racks[0].Net && alone.PowerComp.PowerNet == racks[0].PowerComp.PowerNet && !StorageNetwork.Racks(terminals[0]).Contains(alone)
                && controller!.Active && StorageNetwork.ActiveController(alone) != controller, () => $"same power grid {alone!.PowerComp.PowerNet == racks[0].PowerComp.PowerNet}, separate networks {alone.Net != racks[0].Net}"),
            new("goods move between networks by hand", 5000, () =>
            {
                Clear();
                var t = ThingMaker.MakeThing(Steel); t.stackCount = 50; alone!.Contents.TryAdd(t);
                foreach (var x in terminals) x.GetStoreSettings().Priority = StoragePriority.Critical;
            }, () => InRack(Steel) == 50 && alone!.Contents.Count == 0, () => $"first network has {InRack(Steel)}/50 steel, second {alone!.Contents.Count} stacks"),
            new("cells use power", 1, () => { }, () => ((CompPowerTrader)racks[0].PowerComp).PowerOutput == -100f, () => $"rack with a basic cell uses {-((CompPowerTrader)racks[0].PowerComp).PowerOutput} W"),
            new("a stasis rack gets power", 1500, () =>
            {
                Clear();
                foreach (var x in terminals) x.GetStoreSettings().Priority = StoragePriority.Important;
                cold = BuildRack(c + new IntVec3(-3, 0, 4), "NS_CellStasis");
            }, () => cold!.IsPowered(), () => $"powered {cold!.IsPowered()}"),
            new("stasis stops rot", 3000, () =>
            {
                kept = ThingMaker.MakeThing(Rice); cold.Contents.TryAdd(kept);
                rotting = ThingMaker.MakeThing(Rice); racks[0].Contents.TryAdd(rotting);
                keptRot = Rot(kept); rottingRot = Rot(rotting);
            }, () => Rot(kept) == keptRot && Rot(rotting) > 1000 && ((CompPowerTrader)cold!.PowerComp).PowerOutput == -300f,
                () => $"rot {keptRot:F0} -> {Rot(kept):F0} in stasis and {rottingRot:F0} -> {Rot(rotting):F0} without, rack uses {-((CompPowerTrader)cold!.PowerComp).PowerOutput} W, at {rotting!.AmbientTemperature:F0} degrees", true),
            new("no power, no stasis", 2500, () =>
            {
                cold!.GetComp<CompFlickable>().DoFlick();
                keptRot = Rot(kept);
                // Rice on the floor beside it shows how fast things rot in this weather.
                rotting = GenSpawn.Spawn(ThingMaker.MakeThing(Rice), cold.Position + IntVec3.North, Map);
                rotting.SetForbidden(true);
                rottingRot = Rot(rotting);
            }, () => Rot(rotting) > rottingRot && Math.Abs(Rot(kept) - keptRot - (Rot(rotting) - rottingRot)) <= Math.Max(250f, 0.2f * (Rot(rotting) - rottingRot)),
                () => $"rot {keptRot:F0} -> {Rot(kept):F0} with the rack switched off, {rottingRot:F0} -> {Rot(rotting):F0} beside it, at {kept!.AmbientTemperature:F0} and {rotting!.AmbientTemperature:F0} degrees", true),
            new("food takes the stasis cell over", 600, () =>
            {
                Clear();
                cold!.GetComp<CompFlickable>().DoFlick();
                for (var i = 0; i < 10; i++) cold.Contents.TryAdd(ThingMaker.MakeThing(Steel), false);
                cold.Install(MakeCell("NS_CellBasic"));
                kept = ThingMaker.MakeThing(Rice); cold.Contents.TryAdd(kept);
            }, () => cold!.IsInStasis(kept!) && cold.Cells.Sum(x => x.Claimed.Count) == 11 && cold.Cells.All(x => x.Claimed.Count <= x.Capacity),
                () => $"rice in stasis {cold!.IsInStasis(kept!)}, stacks per cell {string.Join("+", cold.Cells.Select(x => x.Claimed.Count))}"),
        ];
    }
}
