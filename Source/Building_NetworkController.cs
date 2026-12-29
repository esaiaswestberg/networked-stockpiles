using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>Every network needs one working controller. With more than one, only the oldest is in use.</summary>
public class Building_NetworkController : NetworkBuilding
{
    public bool Active => StorageNetwork.ActiveController(this) == this;

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        if (!this.IsPowered()) return text + "NS_NetworkLocked".Translate();
        if (!Active) return text + "NS_ControllerSpare".Translate();
        var racks = StorageNetwork.Racks(this).ToList();
        return text + "NS_ControllerActive".Translate(
            racks.Count, StorageNetwork.Terminals(this).Count(),
            racks.Sum(r => r.Contents.Count), racks.Sum(r => r.Capacity));
    }
}

/// <summary>Stored items can't be reached because the network has no working controller.</summary>
public class Alert_NoController : Alert
{
    private readonly List<Thing> culprits = new();

    public Alert_NoController()
    {
        defaultLabel = "NS_AlertNoController".Translate();
        defaultExplanation = "NS_AlertNoControllerDesc".Translate();
        defaultPriority = AlertPriority.High;
    }

    public override AlertReport GetReport()
    {
        culprits.Clear();
        foreach (var map in Find.Maps)
            foreach (var rack in map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>())
                if (rack.IsPowered() && StorageNetwork.ActiveController(rack) == null) culprits.Add(rack);
        return AlertReport.CulpritsAre(culprits);
    }
}

/// <summary>Two controllers on one network: the newer one does nothing.</summary>
public class Alert_ControllerConflict : Alert
{
    private readonly List<Thing> culprits = new();

    public Alert_ControllerConflict()
    {
        defaultLabel = "NS_AlertConflict".Translate();
        defaultExplanation = "NS_AlertConflictDesc".Translate();
    }

    public override AlertReport GetReport()
    {
        culprits.Clear();
        foreach (var map in Find.Maps)
            foreach (var controller in map.listerBuildings.AllBuildingsColonistOfClass<Building_NetworkController>())
                if (controller.IsPowered() && !controller.Active) culprits.Add(controller);
        return AlertReport.CulpritsAre(culprits);
    }
}
