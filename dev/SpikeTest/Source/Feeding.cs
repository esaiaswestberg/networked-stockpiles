using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>Feeding a prisoner in every way the game has. Babies need the Biotech DLC, so only the search for their food is asked.</summary>
public partial class SpikeTestComponent
{
    private Pawn? prisoner;
    private Building_Bed? cellBed;
    private string feedJobs = "";
    private int feedMeals;

    private float Fullness { get => prisoner!.needs.food.CurLevelPercentage; set => prisoner!.needs.food.CurLevelPercentage = value; }

    private void SetupFeeding()
    {
        var c = Map.Center;
        for (var x = -1; x >= -9; x--) Build("PowerConduit", c + new IntVec3(x, 0, 4));
        for (var z = 3; z >= -3; z--) Build("PowerConduit", c + new IntVec3(-9, 0, z));
        var walls = CellRect.CenteredOn(c + new IntVec3(-9, 0, -8), 3);
        foreach (var cell in walls.EdgeCells) Build(cell == c + new IntVec3(-6, 0, -8) ? "Door" : "Wall", cell);
        cellBed = (Building_Bed)Build("Bed", c + new IntVec3(-10, 0, -9));
        cellBed.ForPrisoners = true;
        cellBed.GetRoom().Notify_RoomShapeChanged(); // the bed's button does this for a player
        Store(Meal, 30);
        Store(ThingDefOf.MedicineIndustrial, 10);
        prisoner = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfAncients);
        GenSpawn.Spawn(prisoner, c + new IntVec3(-9, 0, -7), Map);
        prisoner.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
        prisoner.equipment?.DestroyAllEquipment();
        EmptyPockets(prisoner);
        foreach (var h in prisoner.health.hediffSet.hediffs.ToList()) prisoner.health.RemoveHediff(h);
        var nothing = Current.Game.foodRestrictionDatabase.MakeNewFoodRestriction();
        nothing.filter.SetDisallowAll();
        foreach (var p in crew)
        {
            p.workSettings.SetPriority(DefDatabase<WorkTypeDef>.GetNamed("Warden"), 1);
            p.foodRestriction.CurrentFoodPolicy = nothing; // or they keep packing meals for themselves
        }
        Out("Racks stocked with 30 meals, one prisoner in a cell without a terminal");
    }

    private void Draft(bool drafted) { foreach (var p in crew) p.drafter.Drafted = drafted; }

    /// <summary>Count the meals first: a colonist who already stands at a terminal takes one at once.</summary>
    private void ReleaseColonists()
    {
        Draft(false);
        Out($"INFO colonists released, {feedMeals} meals in racks before and {InRack(Meal)} right after, distance to a terminal: {string.Join(", ", crew.Select(p => terminals.Min(t => p.Position.DistanceTo(t.Position)).ToString("0.0")))}");
    }

    private void StartFeeding(float fullness)
    {
        Fullness = fullness;
        feedMeals = InRack(Meal);
        feedJobs = "";
        Next();
    }

    private void WatchFeeding()
    {
        prisoner!.needs.rest.CurLevelPercentage = 1f;
        foreach (var p in crew)
        {
            p.needs.rest.CurLevelPercentage = p.needs.food.CurLevelPercentage = 0.95f;
            // A meal in a warden's pocket would be used first.
            if (p.CurJobDef != JobDefOf.DeliverFood && p.CurJobDef != JobDefOf.FeedPatient) EmptyPockets(p);
        }
        foreach (var p in crew.Append(prisoner))
        {
            var step = $" {(p == prisoner ? "prisoner" : "colonist")}:{p.CurJobDef?.defName}";
            if (!feedJobs.Contains(step)) feedJobs += step;
        }
    }

    private bool WardenWouldDeliver() => new WorkGiver_Warden_DeliverFood().JobOnThing(A, prisoner) is { } job && StorageNetwork.RackOf(job.targetA.Thing) != null;

    private string FeedingState => $"prisoner's food level {Fullness:P0} after {Waited} ticks, {feedMeals - InRack(Meal)} meals taken from racks, jobs:{feedJobs}";

    private void RunFeeding()
    {
        WatchFeeding();
        switch (stage)
        {
            case 400:
                if (Waited < 200) return;
                Out($"INFO in a prison cell: {prisoner!.Position.IsInPrisonCell(Map)}, secure: {prisoner.guest.PrisonerIsSecure}, terminals with power: {terminals.Count(t => t.IsPowered())}");
                Draft(true);
                StartFeeding(0.1f); break;

            case 401: // Nobody helps, and the only terminals are outside the locked cell.
                if (Waited < 1500) return;
                Check("prisoner can't reach terminals outside", InRack(Meal) == feedMeals, FeedingState);
                StartFeeding(0.2f);
                ReleaseColonists(); break;

            case 402:
                if (Fullness < 0.6f && Waited < 5000) return;
                Check("warden brings a stored meal", Fullness >= 0.6f && feedMeals > InRack(Meal) && feedJobs.Contains("DeliverFood"), FeedingState);
                if (Fullness < 0.6f) Explain();
                foreach (var t in Map.listerThings.ThingsOfDef(Meal).ToList()) t.Destroy();
                Draft(true);
                prisoner!.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
                prisoner.carryTracker.DestroyCarriedThing();
                EmptyPockets(prisoner);
                Fullness = 0.1f;
                before = WardenWouldDeliver();
                terminals.Add((Building_NetworkTerminal)Build("NS_NetworkTerminal", Map.Center + new IntVec3(-8, 0, -6)));
                for (var z = -1; z >= -6; z--) Cable((-1, z));
                for (var x = -2; x >= -8; x--) Cable((x, -6));
                Next(); break;

            case 403: // The new terminal needs a moment to get power. The prisoner may already be eating.
                if (Waited < 100 || (!terminals.Last().IsPowered() && Waited < 1500)) return;
                Fullness = 0.1f;
                var after = WardenWouldDeliver();
                Check("no delivery if the cell has a terminal", before && !after, $"warden would bring a meal without the terminal: {before}, with it: {after}, it has power: {terminals.Last().IsPowered()}");
                StartFeeding(0.1f); break;

            case 404:
                if (Fullness < 0.6f && Waited < 4000) return;
                Check("prisoner uses a terminal in the cell", Fullness >= 0.6f && !feedJobs.Contains("Deliver"), FeedingState);
                terminals.Last().GetComp<CompFlickable>().DoFlick();
                HealthUtility.DamageLegsUntilIncapableOfMoving(prisoner!, false);
                prisoner!.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
                prisoner.Position = RestUtility.GetBedSleepingSlotPosFor(prisoner, cellBed);
                prisoner.Notify_Teleported();
                prisoner.jobs.Notify_TuckedIntoBed(cellBed);
                prisoner.playerSettings.medCare = MedicalCareCategory.Best; // prisoners get herbal medicine at most by default
                foreach (var p in crew) p.skills.GetSkill(SkillDefOf.Medicine).Level = 10;
                StartFeeding(0.9f);
                ReleaseColonists();
                wounds = Untended; break;

            case 405: // Doctors go first, and nobody can feed a prisoner who is being tended.
                Fullness = 0.9f;
                if (Untended > 0 && Waited < 14000) return;
                Check("prisoner tended with stored medicine", Untended == 0 && InRack(ThingDefOf.MedicineIndustrial) < 10, $"{wounds} wounds, {Untended} left after {Waited} ticks, medicine left in racks {InRack(ThingDefOf.MedicineIndustrial)}/10, downed: {prisoner!.Downed}");
                if (!prisoner.Downed) HealthUtility.DamageLegsUntilIncapableOfMoving(prisoner, false);
                foreach (var h in prisoner.health.hediffSet.hediffs.Where(h => h.TendableNow()).ToList()) h.Tended(1f, 1f);
                StartFeeding(0.1f); break;

            case 406:
                if (Fullness < 0.6f && Waited < 8000) return;
                Check("warden feeds a prisoner in bed", Fullness >= 0.6f && feedMeals > InRack(Meal) && feedJobs.Contains("colonist:FeedPatient"), FeedingState);
                if (Fullness < 0.6f) Explain();
                Fullness = 0.1f;
                foreach (var p in crew) EmptyPockets(p);
                var found = ChildcareUtility.FindBabyFoodForBaby(A, prisoner);
                Check("search for a baby's food (no real baby)", StorageNetwork.RackOf(found) != null, $"found {found?.ToString() ?? "nothing"}, Biotech active: {ModsConfig.BiotechActive}");
                Check("no errors in log", Errors == 0, $"{Errors} errors. {ErrorMessages.FirstOrDefault()?.text}");
                Finish(); break;
        }
    }

    private int Untended => prisoner!.health.hediffSet.hediffs.Count(h => h.TendableNow());

    private bool before;
    private int wounds;
}
