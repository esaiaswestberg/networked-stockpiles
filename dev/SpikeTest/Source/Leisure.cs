using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>Drugs, treats, drinks and books. The game's own code picks the job, and the pawn then plays it out.</summary>
public partial class SpikeTestComponent
{
    private sealed record Case(string Name, ThingDef Item, Action<Pawn> Prepare, Func<Pawn, Job?> Decide, bool Keeps = false);

    private List<Case>? cases;
    private int caseIndex, itemsBefore;
    private Job? running;
    private DrugPolicy? policy;
    private bool binging;
    private string jobTrace = "";

    private static ThingDef Smokeleaf => D("SmokeleafJoint");
    private static ThingDef Flake => D("Flake");

    private static Job? Ask<T>(Pawn p) where T : ThinkNode_JobGiver, new() => (Job?)AccessTools.Method(typeof(T), "TryGiveJob").Invoke(new T(), [p]);
    private static JoyGiver Joy(string def) => DefDatabase<JoyGiverDef>.GetNamed(def).Worker;

    private void SetupLeisure()
    {
        // Random beliefs about drugs would make colonists refuse, from stockpiles too.
        var ideo = Faction.OfPlayer.ideos?.PrimaryIdeo;
        foreach (var x in ideo?.PreceptsListForReading.Where(x => x.def.issue?.defName is "DrugUse" or "Cannibalism" or "MeatEating").ToList() ?? [])
            ideo!.RemovePrecept(x);
        Store(D("Penoxycyline"), 10);
        Store(Smokeleaf, 20);
        Store(D("Chocolate"), 20);
        Store(D("Beer"), 20);
        Store(Flake, 20);
        racks[0].Contents.TryAdd(BookUtility.MakeBook(D("Novel"), ArtGenerationContext.Colony, null));
        Build("Campfire", Map.Center + new IntVec3(-3, 0, -6));
        policy = Current.Game.drugPolicyDatabase.MakeNewDrugPolicy();
        ClearPolicy();
        foreach (var p in crew)
        {
            for (var h = 0; h < 24; h++) p.timetable.SetAssignment(h, TimeAssignmentDefOf.Anything); // recreation stops during work hours
            var normal = p.foodRestriction.CurrentFoodPolicy;
            var foods = Current.Game.foodRestrictionDatabase.MakeNewFoodRestriction();
            foods.filter.SetAllowAll(null);
            Out($"INFO {p.LabelShort}: food policy '{normal?.label}' allows smokeleaf {normal?.Allows(Smokeleaf)}, beer {normal?.Allows(D("Beer"))}. "
                + $"Eats smokeleaf {FoodUtility.WillEat(p, Smokeleaf)}, suitable {FoodUtility.FoodIsSuitable(p, Smokeleaf)}");
            p.foodRestriction.CurrentFoodPolicy = foods;
            Out($"INFO {p.LabelShort}: with every food allowed, eats smokeleaf {FoodUtility.WillEat(p, Smokeleaf)}");
        }
        cases =
        [
            new("scheduled drug", D("Penoxycyline"), p => { Entry("Penoxycyline").allowScheduled = true; Entry("Penoxycyline").daysFrequency = 1; }, Ask<JobGiver_TakeDrugsForDrugPolicy>),
            new("drug to carry", D("Penoxycyline"), p => Entry("Penoxycyline").takeToInventory = 2, Ask<JobGiver_MoveDrugsToInventory>, true),
            new("addiction", Smokeleaf, p =>
            {
                Entry("SmokeleafJoint").allowedForAddiction = true;
                p.health.AddHediff(DefDatabase<HediffDef>.GetNamed("SmokeleafAddiction"));
                p.needs.AddOrRemoveNeedsAsAppropriate();
                foreach (var n in p.needs.AllNeeds.OfType<Need_Chemical>()) n.CurLevelPercentage = 0f;
            }, Ask<JobGiver_SatisfyChemicalNeed>),
            new("treat for fun", D("Chocolate"), _ => { }, p => Joy("EatChocolate").TryGiveJob(p)),
            new("drug for fun", Smokeleaf, _ => Entry("SmokeleafJoint").allowedForJoy = true, p => Joy("TakeDrug").TryGiveJob(p)),
            new("drink with friends", D("Beer"), _ => Entry("Beer").allowedForJoy = true, p => Joy("SocialRelax").TryGiveJob(p)),
            new("book", D("Novel"), _ => { }, p => Joy("Reading").TryGiveJob(p), true),
        ];
        Out("Racks stocked with drugs, treats, beer and a book");
    }

    private DrugPolicyEntry Entry(string drug) => policy![D(drug)];

    private void ClearPolicy()
    {
        for (var i = 0; i < policy!.Count; i++)
        {
            var e = policy[i];
            e.allowedForAddiction = e.allowedForJoy = e.allowScheduled = false;
            e.takeToInventory = 0;
        }
    }

    private void Prepare(Case c, Pawn p)
    {
        p.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
        p.carryTracker.DestroyCarriedThing();
        EmptyPockets(p);
        foreach (var h in p.health.hediffSet.hediffs.ToList()) p.health.RemoveHediff(h);
        foreach (var n in p.needs.AllNeeds) n.CurLevelPercentage = 0.9f;
        if (p.needs.joy != null) p.needs.joy.CurLevelPercentage = 0.2f;
        ClearPolicy();
        p.drugs.CurrentPolicy = policy;
        c.Prepare(p);
    }

    private int Everywhere(ThingDef d) => InRack(d) + OnMap(d) + crew.Sum(p => p.inventory.Count(d) + (p.carryTracker.CarriedThing is { } t && t.def == d ? t.stackCount : 0));

    private void RunLeisure()
    {
        if (caseIndex == 0 && running == null && Waited < 200) return; // the terminals need a moment to get power
        crew[1].drafter.Drafted = true; // keeps the second colonist from taking things meanwhile
        var pawn = crew[0];
        if (binging) { RunBinge(pawn); return; }
        if (caseIndex >= cases!.Count) { CheckParty(pawn); return; }
        var c = cases[caseIndex];
        if (running == null)
        {
            Prepare(c, pawn);
            itemsBefore = c.Keeps ? InRack(c.Item) : Everywhere(c.Item);
            running = c.Decide(pawn);
            var target = running == null ? null : new[] { running.targetA, running.targetB, running.targetC }.Select(x => x.Thing).FirstOrDefault(t => t?.def == c.Item);
            if (target == null || StorageNetwork.RackOf(target) == null)
            {
                // Ask again with the item on the ground, to see whether racks are the reason.
                var item = Stored.First(t => t.def == c.Item);
                racks[0].Contents.Remove(item);
                GenPlace.TryPlaceThing(item, pawn.Position + IntVec3.East, Map, ThingPlaceMode.Near);
                item.SetForbidden(false, false);
                var ground = c.Decide(pawn);
                Check(c.Name, false, $"the game chose {running?.ToString() ?? "no job"}, and from the ground {ground?.ToString() ?? "no job"}. "
                    + $"Will eat {FoodUtility.WillEat(pawn, item)}, can take for fun {AccessTools.Method(typeof(JoyGiver_Ingest), "CanIngestForJoy").Invoke(Joy("TakeDrug"), [pawn, item])}, policy {pawn.drugs.CurrentPolicy.label} allows fun {pawn.drugs.CurrentPolicy[c.Item].allowedForJoy}");
                item.DeSpawn();
                racks[0].Contents.TryAdd(item);
                NextCase();
                return;
            }
            pawn.jobs.StartJob(running, JobCondition.InterruptForced);
            Next(); stage = 300;
            return;
        }
        pawn.needs.rest.CurLevelPercentage = pawn.needs.food.CurLevelPercentage = 0.9f;
        var step = $"{pawn.CurJob?.def.defName}:{pawn.jobs.curDriver?.CurToilString}@{pawn.Position}/{InRack(c.Item)}";
        if (!jobTrace.EndsWith(step) && jobTrace.Length < 500) jobTrace += " " + step;
        var taken = itemsBefore - (c.Keeps ? InRack(c.Item) : Everywhere(c.Item));
        var holds = !c.Keeps || pawn.inventory.Count(c.Item) > 0 || pawn.carryTracker.CarriedThing?.def == c.Item;
        if (!(taken > 0 && holds) && Waited < 6000) return;
        Check(c.Name, taken > 0 && holds, $"{taken} {c.Item.label} {(c.Keeps ? "taken from the racks" : "used up")} after {Waited} ticks; {InRack(c.Item)} in racks, {OnMap(c.Item)} on the map, trace: {jobTrace}");
        jobTrace = "";
        if (taken <= 0) Explain();
        NextCase();
    }

    private void NextCase()
    {
        running = null;
        caseIndex++;
        Next(); stage = 300;
    }

    private void CheckParty(Pawn pawn)
    {
        Prepare(cases![3], pawn);
        var near = Joy("EatChocolate").TryGiveJobInGatheringArea(pawn, terminals[0].Position + new IntVec3(0, 0, -2), 10f);
        var far = Joy("EatChocolate").TryGiveJobInGatheringArea(pawn, terminals[0].Position + new IntVec3(-60, 0, 0), 5f);
        Check("treat at a party", near != null && far == null, $"party at the terminal: {near?.def.defName ?? "no job"}, party far away: {far?.def.defName ?? "no job"}");

        Prepare(cases[3], pawn);
        var chemical = D("Flake").GetCompProperties<CompProperties_Drug>().chemical;
        Check("binge can start", AddictionUtility.CanBingeOnNow(pawn, chemical, DrugCategory.Hard), "all drugs are in racks");
        itemsBefore = Everywhere(Flake);
        if (pawn.needs.joy != null) pawn.needs.joy.CurLevelPercentage = 0.9f; // or a long hobby starts first
        binging = pawn.mindState.mentalStateHandler.TryStartMentalState(DefDatabase<MentalStateDef>.GetNamed("Binging_DrugExtreme"), forced: true);
        if (binging)
        {
            ((MentalState_BingingDrug)pawn.MentalState).chemical = chemical;
            Out($"INFO binge starts while doing {pawn.CurJob?.def.defName ?? "nothing"}");
            pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
        }
        else { Check("binge", false, "the mental state did not start"); FinishLeisure(); return; }
        Next(); stage = 300;
    }

    private void RunBinge(Pawn pawn)
    {
        pawn.needs.rest.CurLevelPercentage = pawn.needs.food.CurLevelPercentage = 0.9f;
        if (pawn.needs.joy != null) pawn.needs.joy.CurLevelPercentage = 0.9f; // no long breaks for recreation
        var step = $"{Waited}:{pawn.CurJob?.def.defName} {pawn.CurJob?.targetA.Thing?.def.defName}";
        if (jobTrace.Length < 300) jobTrace += " " + step;
        var used = itemsBefore - Everywhere(Flake);
        if (used == 0 && Waited < 6000) return;
        Check("binge", used > 0, $"{used} flake used up after {Waited} ticks, trace: {jobTrace}");
        if (used == 0) Explain();
        pawn.MentalState?.RecoverFromState();
        FinishLeisure();
    }

    private void FinishLeisure()
    {
        foreach (var t in terminals) t.GetComp<CompFlickable>().DoFlick();
        Next(); stage = 301;
    }

    private void CheckLocked(Pawn pawn)
    {
        if (Waited < 200) return; // power switches off a moment later
        // Drugs a pawn dropped when a job ended would be found on the ground.
        pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
        foreach (var c in cases!) foreach (var t in Map.listerThings.ThingsOfDef(c.Item).Concat(Map.listerThings.ThingsOfDef(Flake)).ToList()) t.Destroy();
        var chosen = new List<string>();
        foreach (var c in cases!)
        {
            Prepare(c, pawn);
            var job = c.Decide(pawn);
            if (job != null && new[] { job.targetA, job.targetB, job.targetC }.Any(x => StorageNetwork.RackOf(x.Thing) != null)) chosen.Add(c.Name);
        }
        var binge = AddictionUtility.CanBingeOnNow(pawn, Flake.GetCompProperties<CompProperties_Drug>().chemical, DrugCategory.Hard);
        Check("nothing without a terminal", chosen.Count == 0 && !binge, chosen.Count == 0 ? $"no job used the racks, binge possible: {binge}" : string.Join(", ", chosen));
        Check("no errors in log", Errors == 0, $"{Errors} errors. {ErrorMessages.FirstOrDefault()?.text}");
        Finish();
    }
}
