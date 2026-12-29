using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

public enum NetworkFault : byte
{
    None,
    /// <summary>A rack that can't be read. Its items are safe but locked.</summary>
    Corrupted,
    /// <summary>A controller that someone else has locked. A spare one takes over.</summary>
    Hacked,
    /// <summary>A terminal that keeps bringing things out.</summary>
    Runaway,
}

/// <summary>Now and then something goes wrong in a network. A colonist fixes it, or it passes after two days.</summary>
public class IncidentWorker_NetworkFault : IncidentWorker
{
    public const int LastsTicks = 2 * GenDate.TicksPerDay;
    private const int FewestStacks = 20;

    protected override bool CanFireNowSub(IncidentParms parms) =>
        base.CanFireNowSub(parms) && NetworkedStockpilesMod.Settings.Incidents && parms.target is Map map && Options(map).Any();

    /// <summary>Everything that could go wrong here. Small or already troubled networks are left alone.</summary>
    public static IEnumerable<(NetworkBuilding device, NetworkFault fault)> Options(Map map)
    {
        foreach (var net in map.GetComponent<DataGrid>().Nets)
        {
            var now = net.Now;
            if (now.Controller == null || net.Parts.Any(p => p.Fault != NetworkFault.None) || now.Racks.Sum(r => r.Contents.Count) < FewestStacks) continue;
            yield return (now.Controller, NetworkFault.Hacked);
            foreach (var rack in now.Racks) if (rack.Contents.Count > 0) yield return (rack, NetworkFault.Corrupted);
            foreach (var terminal in now.Terminals) yield return (terminal, NetworkFault.Runaway);
        }
    }

    protected override bool TryExecuteWorker(IncidentParms parms)
    {
        // Every kind is equally likely, however many racks there are.
        if (parms.target is not Map map || !Options(map).GroupBy(x => x.fault).TryRandomElement(out var kind)) return false;
        var (device, fault) = kind.RandomElement();
        device.StartFault(fault);
        SendStandardLetter($"NS_Letter{fault}".Translate(), $"NS_Letter{fault}Desc".Translate(), LetterDefOf.NegativeEvent, parms, device);
        return true;
    }
}

public class Alert_NetworkFault : Alert
{
    private readonly List<Thing> culprits = new();

    public Alert_NetworkFault()
    {
        defaultLabel = "NS_AlertFault".Translate();
        defaultPriority = AlertPriority.High;
    }

    public override TaggedString GetExplanation() => "NS_AlertFaultDesc".Translate(
        culprits.Select(t => $"{t.LabelCap}: {$"NS_Fault{((NetworkBuilding)t).Fault}".Translate()}").ToLineList("- "));

    public override AlertReport GetReport()
    {
        culprits.Clear();
        foreach (var map in Find.Maps) culprits.AddRange(map.GetComponent<DataGrid>().Faulty.Where(d => d.Faction == Faction.OfPlayer));
        return AlertReport.CulpritsAre(culprits);
    }
}

public class WorkGiver_FixFault : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override bool ShouldSkip(Pawn pawn, bool forced = false) => pawn.Map.GetComponent<DataGrid>().Faulty.Count == 0;

    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn) => pawn.Map.GetComponent<DataGrid>().Faulty;

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false) =>
        t is NetworkBuilding { Fault: not NetworkFault.None } && t.Faction == pawn.Faction && !t.IsForbidden(pawn) && !t.IsBurning()
        && pawn.CanReserveAndReach(t, PathEndMode.Touch, Danger.Some, ignoreOtherReservations: forced);

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false) => JobMaker.MakeJob(NetworkedStockpilesDefOf.NS_FixFault, t);
}

public class JobDriver_FixFault : JobDriver
{
    private const int Ticks = 900;

    private NetworkBuilding Device => (NetworkBuilding)job.targetA.Thing;

    public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => Device.Fault == NetworkFault.None);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(Ticks, TargetIndex.A).WithProgressBarToilDelay(TargetIndex.A)
            .FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() => Device.EndFault());
    }
}
