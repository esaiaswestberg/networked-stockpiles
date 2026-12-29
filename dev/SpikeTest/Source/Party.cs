using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace SpikeTest;

/// <summary>Meals at a party: first which meal the game picks, then a real party.</summary>
public partial class SpikeTestComponent
{
    private Lord? party;
    private string partyJobs = "";
    private int partyMeals, partyMisses, boosted;
    private Pawn? partyEater;

    private static Thing? PartyMeal(Pawn p, IntVec3 spot) =>
        (Thing?)AccessTools.Method(typeof(JobGiver_EatInGatheringArea), "FindFood").Invoke(new JobGiver_EatInGatheringArea(), [p, spot]);

    private void StartParty()
    {
        foreach (var p in crew) { p.jobs.EndCurrentJob(JobCondition.InterruptForced, false); EmptyPockets(p); }
        IntVec3 first = terminals[0].Position, second = terminals[1].Position;
        bool At(IntVec3 spot, IntVec3 cell) => GatheringsUtility.InGatheringArea(cell, spot, Map);
        string Pick(IntVec3 pawnAt, IntVec3 spot)
        {
            A.Position = pawnAt;
            A.Notify_Teleported();
            var meal = PartyMeal(A, spot);
            return meal == null ? "nothing" : StorageNetwork.RackOf(meal) != null ? "stored meal" : "meal on the ground";
        }
        IntVec3 Beside(IntVec3 cell) => GenAdj.CellsAdjacent8Way(new TargetInfo(cell, Map)).First(x => x.Standable(Map));

        var near = Pick(Beside(first), first);
        var far = Pick(Beside(first), first + new IntVec3(-60, 0, 0));
        Check("party meal choice", near == "stored meal" && far == "nothing", $"party at the terminal: {near}, party far away: {far}");

        // A party that only reaches the second terminal.
        var spot = GenRadial.RadialCellsAround(second, 25f, true).FirstOrDefault(x => x.InBounds(Map) && x.Standable(Map) && At(x, second) && !At(x, first));
        if (spot == default) Check("party with two terminals", false, "no spot reaches only one of the terminals");
        else
        {
            var atSecond = Pick(Beside(second), spot);
            var atFirst = Pick(Beside(first), spot);
            Check("party with two terminals", atSecond == "stored meal" && atFirst == "nothing",
                $"guest beside the party's terminal: {atSecond}, guest beside the other one: {atFirst}");
        }

        // Guests only eat now and then. Make them always try, so that the test doesn't depend on luck.
        // The game uses copies of the duty's steps, so change those and not the DutyDef.
        foreach (var node in A.thinker.MainThinkNodeRoot.ThisAndChildrenRecursive.OfType<ThinkNode_ConditionalRandom>())
            if (node.subNodes.Any(n => n is JobGiver_EatInGatheringArea)) { node.chance = 1f; boosted++; }
        Schedule(TimeAssignmentDefOf.Anything); // a party is called off if its host should be working
        partyMeals = InRack(Meal);
        party = LordMaker.MakeNewLord(Faction.OfPlayer, new LordJob_Joinable_Party(Beside(first), A, GatheringDefOf.Party), Map, crew);
    }

    private void Schedule(TimeAssignmentDef assignment)
    {
        foreach (var p in crew) for (var h = 0; h < 24; h++) p.timetable.SetAssignment(h, assignment);
    }

    private bool PartyDone()
    {
        Rested();
        // Hungry enough for a party meal, but not enough to look for food otherwise.
        if (partyEater == null) foreach (var p in crew) p.needs.food.CurLevelPercentage = 0.6f;
        foreach (var p in crew)
        {
            var step = $" {p.LabelShort}:{p.CurJob?.def.defName}/{p.CurJob?.jobGiver?.GetType().Name}";
            if (partyJobs.Length < 400 && !partyJobs.Contains(step)) partyJobs += step;
            if (partyEater == null && p.mindState.duty is { } duty && PartyMeal(p, duty.focus.Cell) == null) partyMisses++;
            if (p.CurJob?.jobGiver is JobGiver_EatInGatheringArea) partyEater ??= p;
        }
        var level = partyEater?.needs.food.CurLevelPercentage ?? 0f;
        var eaten = partyEater != null && level > 0.8f && InRack(Meal) < partyMeals;
        if (!eaten && Waited < 4000) return false;
        Check("eat at a real party", eaten, $"guest's food level went from 60 % to {level:P0} after {Waited} ticks, {partyMeals - InRack(Meal)} meals taken from racks, jobs:{partyJobs}");
        Out($"INFO {boosted} meal steps set to always try, guests saw no meal {partyMisses} times");
        if (!eaten) Explain();
        if (party != null && Map.lordManager.lords.Contains(party)) Map.lordManager.RemoveLord(party);
        Schedule(TimeAssignmentDefOf.Work);
        foreach (var p in crew) { p.jobs.EndCurrentJob(JobCondition.InterruptForced); EmptyPockets(p); }
        return true;
    }
}
