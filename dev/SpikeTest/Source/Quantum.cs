using System;
using System.Collections.Generic;
using System.Linq;
using NetworkedStockpiles;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>"quantum": two maps with a network each.</summary>
public partial class SpikeTestComponent
{
    private List<Step> QuantumSteps()
    {
        var c = Map.Center;
        Map away = null!;
        Building_QuantumLink here = null!, there = null!;
        Building_StorageRack farRack = null!;
        ThingDef gold = ThingDefOf.Gold;
        var home = Map;
        Settings.Reset();

        T Far<T>(string def, int x, int z) where T : Thing
        {
            var b = ThingMaker.MakeThing(D(def));
            b.SetFactionDirect(Faction.OfPlayer);
            return (T)GenSpawn.Spawn(b, away.Center + new IntVec3(x, 0, z), away, Rot4.North);
        }
        int There(ThingDef d) => farRack.Contents.TotalStackCountOfDef(d);
        void FarStock(ThingDef d, int n)
        {
            for (; n > 0; n -= d.stackLimit) { var t = ThingMaker.MakeThing(d); t.stackCount = Math.Min(n, d.stackLimit); if (!farRack.Contents.TryAdd(t)) throw new Exception("far rack is full"); }
        }
        void Fresh() { Clear(); farRack.Contents.ClearAndDestroyContents(); here.Keep.Clear(); here.Requests.Clear(); there.Keep.Clear(); there.Requests.Clear(); }
        string Tell() => $"steel {InRack(Steel)} here and {There(Steel)} there. {here.GetInspectString().Replace("\n", " | ")}";

        return
        [
            new("a second colony with a network", 1500, () =>
            {
                Cable((6, 6), (7, 6), (8, 6), (9, 6));
                for (var x = 8; x < 14; x++) Build("VanometricPowerCell", c + new IntVec3(x, 0, 4));
                here = (Building_QuantumLink)Build("NS_QuantumLink", c + new IntVec3(9, 0, 7));
                if (!TileFinder.TryFindNewSiteTile(out var tile)) throw new Exception("no free tile");
                SettleUtility.AddNewHome(tile, Faction.OfPlayer);
                away = GetOrGenerateMapUtility.GetOrGenerateMap(tile, new IntVec3(75, 1, 75), null);
                foreach (var x in CellRect.CenteredOn(away.Center, 10))
                {
                    foreach (var t in x.GetThingList(away).ToList()) if (t.def.destroyable) t.Destroy();
                    away.terrainGrid.SetTerrain(x, TerrainDefOf.Concrete);
                    away.roofGrid.SetRoof(x, null); // or a cave roof can fall on the rack
                }
                for (var x = 0; x < 6; x++) Far<Building>("VanometricPowerCell", x - 3, -2);
                Far<Building>("NS_NetworkController", -3, 0);
                farRack = Far<Building_StorageRack>("NS_StorageRack", -1, 0);
                farRack.Install(MakeCell("NS_CellAdvanced"));
                there = Far<Building_QuantumLink>("NS_QuantumLink", 0, 0);
                Current.Game.CurrentMap = home;
                Clear();
            }, () => Map == home && StorageNetwork.ActiveController(here) != null && StorageNetwork.ActiveController(there) != null && StorageNetwork.Racks(there).Count == 1,
                () => $"{Find.Maps.Count} maps, here {StorageNetwork.ActiveController(here) != null}, there {StorageNetwork.ActiveController(there) != null}"),
            new("nothing moves without a partner", 600, () => { FarStock(Steel, 300); here.Keep[Steel] = 100; }, () => InRack(Steel) == 0 && here.Source == null, () => Tell(), true),
            new("keep an amount here", 1500, () => here.ConnectTo(there), () => InRack(Steel) == 100 && There(Steel) == 200 && there.Partner == here, () => Tell()),
            new("no more than that", 600, () => { }, () => InRack(Steel) == 100 && There(Steel) == 200, () => Tell(), true),
            new("the game counts them where they are", 300, () => { }, () => home.resourceCounter.GetCount(Steel) == InRack(Steel), () => $"counted {home.resourceCounter.GetCount(Steel)}. {Tell()}"),
            new("what is used up is brought again", 1500, () => { foreach (var t in Stored.Where(t => t.def == Steel).ToList()) t.Destroy(); }, () => InRack(Steel) == 100 && There(Steel) == 100, () => Tell()),
            new("not what the other side keeps", 1000, () => { here.Keep[Steel] = 200; there.Keep[Steel] = 70; }, () => InRack(Steel) == 130 && There(Steel) == 70, () => Tell(), true),
            new("nor its reserve", 1000, () => { Fresh(); FarStock(Steel, 100); NetworkStock.Records(there)!.Reserves[Steel] = 60; here.Requests[Steel] = 100; }, () => InRack(Steel) == 40 && There(Steel) == 60 && here.Requests[Steel] == 60,
                () => $"{here.Requests.GetValueOrDefault(Steel)} still wanted. {Tell()}", true),
            new("a request ends when it is done", 1000, () => { NetworkStock.Records(there)!.Reserves.Clear(); FarStock(Steel, 75); }, () => InRack(Steel) == 100 && There(Steel) == 75 && here.Requests.Count == 0, () => Tell(), true),
            new("no room here", 1000, () => { Fresh(); FarStock(Steel, 75); foreach (var r in racks) r.GetStoreSettings().filter.SetAllow(Steel, false); here.Requests[Steel] = 75; }, () => InRack(Steel) == 0 && There(Steel) == 75, () => Tell(), true),
            new("no power there", 1000, () => { foreach (var r in racks) r.GetStoreSettings().filter.SetAllow(Steel, true); there.GetComp<CompFlickable>().DoFlick(); }, () => InRack(Steel) == 0 && here.Source == null && here.GetInspectString().Contains("NS_QuantumOff".Translate()), () => Tell(), true),
            new("power is back", 1000, () => there.GetComp<CompFlickable>().DoFlick(), () => InRack(Steel) == 75, () => Tell()),
            new("quality and wear stay the same", 1000, () =>
            {
                Fresh();
                var gun = ThingMaker.MakeThing(D("Gun_Revolver")); gun.TryGetComp<CompQuality>().SetQuality(QualityCategory.Masterwork, ArtGenerationContext.Colony); gun.HitPoints = 33;
                farRack.Contents.TryAdd(gun); here.Requests[gun.def] = 1;
            }, () => Stored.SingleOrDefault(t => t.def == D("Gun_Revolver")) is { HitPoints: 33 } gun && gun.TryGetComp<CompQuality>().Quality == QualityCategory.Masterwork, () => Stored.FirstOrDefault()?.LabelCap ?? "nothing came"),
            new("colonists can use what came", 5000, () => { Fresh(); FarStock(gold, 40); here.Requests[gold] = 40; foreach (var r in racks) r.GetStoreSettings().filter.SetAllow(gold, true); },
                () => Stored.FirstOrDefault(t => t.def == gold) is { } g && crew.All(p => p.CanReserve(g)) && home.resourceCounter.GetCount(gold) == 40, () => $"{InRack(gold)} gold"),
            new("a new partner frees the old one", 1, () => { var third = Far<Building_QuantumLink>("NS_QuantumLink", 3, 0); here.ConnectTo(third); },
                () => there.Partner == null && here.Partner != there && here.Partner!.Partner == here, () => here.GetInspectString().Replace("\n", " | ")),
            new("losing the other map", 600, () => { here.ConnectTo(there); here.Keep[Steel] = 50; Find.WorldObjects.MapParentAt(away.Tile)!.Destroy(); }, () => Find.Maps.Count == 1 && here.Partner == null && here.Source == null, () => $"{Find.Maps.Count} maps. {here.GetInspectString().Replace("\n", " | ")}", true),
        ];
    }
}
