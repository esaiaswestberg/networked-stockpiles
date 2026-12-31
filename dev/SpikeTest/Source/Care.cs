using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NetworkedStockpiles;
using RimWorld;
using Verse;
using Verse.AI;

namespace SpikeTest;

/// <summary>The game's own transfusion, which only does something while Biotech is active.</summary>
public class StandInTransfusion : Recipe_BloodTransfusion
{
    internal static string Used = "";

    public override void ApplyOnPawn(Pawn pawn, BodyPartRecord part, Pawn billDoer, List<Thing> ingredients, Bill bill)
    {
        Used += $"{ingredients.Sum(t => t.stackCount)} packs ";
        var active = AccessTools.Field(typeof(ModsConfig), "biotechActive");
        active.SetValue(null, true);
        try { base.ApplyOnPawn(pawn, part, billDoer, ingredients, bill); }
        finally { active.SetValue(null, false); }
    }
}

/// <summary>"care": a sky lantern festival (Ideology), started from its window, and blood transfusions (Biotech, with stand-ins).</summary>
public partial class SpikeTestComponent
{
    private List<Step> CareSteps()
    {
        var c = Map.Center;
        Pawn doctor = crew[0], patient = crew[1];
        ThingDef wood = ThingDefOf.WoodLog, pack = D("NSTest_BloodPack");
        var transfusion = DefDatabase<RecipeDef>.GetNamed("NSTest_BloodTransfusion");
        Building? campfire = null;
        Building_Bed? bed = null;
        Precept_Ritual? festival = null;
        LordJob_Ritual? running = null;
        string noWood = "", stored = "", tooLittle = "", onFloor = "", locked = "", launched = "";
        bool offered = false, notOffered = false;
        Thing? drink = null;

        // Opens the window a player sees and reads why the ritual can't start, if anything.
        Dialog_BeginRitual Window()
        {
            Find.WindowStack.TryRemove(typeof(Dialog_BeginRitual), false);
            festival!.ShowRitualBeginWindow(campfire!, null, null, null);
            return Find.WindowStack.WindowOfType<Dialog_BeginRitual>();
        }
        string Blocked(Dialog_BeginRitual window) =>
            string.Join("; ", (IEnumerable<string>)AccessTools.Method(typeof(Dialog_BeginRitual), "BlockingIssues").Invoke(window, []));
        float BloodLoss() => patient.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.BloodLoss)?.Severity ?? 0f;
        void Bleed(float severity)
        {
            foreach (var h in patient.health.hediffSet.hediffs.Where(h => h.def == HediffDefOf.BloodLoss).ToList()) patient.health.RemoveHediff(h);
            patient.health.AddHediff(HediffDefOf.BloodLoss).Severity = severity;
        }
        void Operate()
        {
            Clear();
            foreach (var p in crew) p.drafter.Drafted = p != doctor && p != patient;
            foreach (var w in DefDatabase<WorkTypeDef>.AllDefs) if (!doctor.WorkTypeIsDisabled(w)) doctor.workSettings.SetPriority(w, w == WorkTypeDefOf.Doctor ? 1 : 0);
            StandInTransfusion.Used = "";
            Bleed(0.55f); // 0.35 a pack, so two packs
            if (!patient.Downed) patient.health.AddHediff(HediffDefOf.Anesthetic); // so that the patient stays in bed
            patient.Position = RestUtility.GetBedSleepingSlotPosFor(patient, bed!);
            patient.Notify_Teleported();
            patient.jobs.Notify_TuckedIntoBed(bed);
            patient.BillStack.Clear();
            patient.BillStack.AddBill(new Bill_Medical(transfusion, null));
        }
        string Result() => $"used {(StandInTransfusion.Used == "" ? "nothing" : StandInTransfusion.Used.Trim())}, blood loss {BloodLoss():P0}, packs left {InRack(pack)} in racks and {OnMap(pack)} on the map, patient {patient.CurJobDef?.defName}, doctor {doctor.CurJobDef?.defName}";

        return
        [
            // The network has no power yet when the scenario starts.
            new("sky lanterns: network ready", 2500, () => Clear(), () => racks[0].HaulSourceEnabled, () => $"rack usable: {racks[0].HaulSourceEnabled}"),
            new("sky lanterns: window sees stored wood", 1, () =>
            {
                Clear();
                campfire = Build("Campfire", c + new IntVec3(-8, 0, -8));
                var ideo = Faction.OfPlayer.ideos.PrimaryIdeo;
                festival = (Precept_Ritual)PreceptMaker.MakePrecept(DefDatabase<PreceptDef>.GetNamed("Festival"));
                ideo.AddPrecept(festival, true, Faction.OfPlayer.def, DefDatabase<RitualPatternDef>.GetNamed("CelebrationSkyLanterns"));
                foreach (var p in crew) { p.drafter.Drafted = false; p.ideo.SetIdeo(ideo); }
                noWood = Blocked(Window());
                StoreIn(0, wood, 7); // enough for one lantern, not for two
                tooLittle = Blocked(Window());
                StoreIn(0, wood, 1);
                stored = Blocked(Window());
                Clear();
                Drop(wood, 40, c + new IntVec3(-3, 0, -5));
                onFloor = Blocked(Window());
                Find.WindowStack.TryRemove(typeof(Dialog_BeginRitual), false);
            }, () => noWood != "" && tooLittle != "" && stored == "" && onFloor == "",
                () => $"no wood: '{noWood}', 7 in a rack: '{tooLittle}', 8 in a rack: '{stored}', 40 on the floor: '{onFloor}'"),
            new("sky lanterns: locked racks don't count", 1000, () =>
            {
                Clear();
                StoreIn(0, wood, 40);
                foreach (var t in terminals) t.GetComp<CompFlickable>().SwitchIsOn = false;
            }, () => !racks[0].HaulSourceEnabled && (locked = Blocked(Window())) != "", () => $"rack usable: {racks[0].HaulSourceEnabled}, window: '{locked}'"),
            new("sky lanterns: terminals back on", 1000, () =>
            {
                Find.WindowStack.TryRemove(typeof(Dialog_BeginRitual), false);
                foreach (var t in terminals) t.GetComp<CompFlickable>().SwitchIsOn = true;
            }, () => terminals.All(t => t.IsPowered()), () => $"rack usable: {racks[0].HaulSourceEnabled}"),
            new("sky lanterns: whole festival with stored wood", 9000, () =>
            {
                Clear();
                StoreIn(0, wood, 40);
                AccessTools.Method(typeof(Dialog_BeginRitual), "Start").Invoke(Window(), []);
                running = Map.lordManager.lords.Select(l => l.LordJob).OfType<LordJob_Ritual>().FirstOrDefault();
            }, () =>
            {
                if (running == null) return true;
                launched = string.Join(", ", crew.Select(p => $"{p.LabelShort} {(running.PawnTagSet(p, "LaunchedSkyLantern") ? "yes" : "no")}"));
                return crew.All(p => running.PawnTagSet(p, "LaunchedSkyLantern"));
            }, () => $"started: {running != null}, lanterns released: {launched}, stored wood left {InRack(wood)}/40"),
            new("transfusion: offered with stored packs", 1, () =>
            {
                running?.Cancel();
                Clear();
                ThingDefOf.HemogenPack = pack;
                bed = (Building_Bed)Build("Bed", c + new IntVec3(-3, 0, -8));
                bed.Medical = true;
                Bleed(0.55f);
                notOffered = !transfusion.Worker.AvailableOnNow(patient);
                StoreIn(0, pack, 10);
                offered = transfusion.Worker.AvailableOnNow(patient);
            }, () => notOffered && offered, () => $"without packs: {!notOffered}, with 10 in a rack: {offered}"),
            new("transfusion: with a pack on the floor", 3000, () => { Operate(); foreach (var t in terminals) t.GetStoreSettings().filter.SetAllow(pack, false); Drop(pack, 5, c + new IntVec3(-2, 0, -4)); },
                () => StandInTransfusion.Used != "", Result),
            new("transfusion: two stored packs", 3000, () => { foreach (var t in terminals) t.GetStoreSettings().filter.SetAllow(pack, true); Operate(); StoreIn(0, pack, 10); },
                () => StandInTransfusion.Used == "2 packs " && BloodLoss() < 0.05f && InRack(pack) == 8, Result),
            new("transfusion: one stored, one on the floor", 3000, () =>
            {
                Operate();
                foreach (var t in terminals) t.GetStoreSettings().filter.SetAllow(pack, false);
                StoreIn(0, pack, 1);
                Drop(pack, 1, c + new IntVec3(-2, 0, -4));
            }, () => StandInTransfusion.Used == "2 packs " && BloodLoss() < 0.05f, Result),
            new("hemogen drinkers find stored packs", 1, () =>
            {
                Clear();
                patient.BillStack.Clear();
                StoreIn(0, pack, 10);
                drink = (Thing?)AccessTools.Method(typeof(JobGiver_GetHemogen), "GetHemogenPack").Invoke(new JobGiver_GetHemogen(), [doctor]);
                ThingDefOf.HemogenPack = null;
            }, () => StorageNetwork.RackOf(drink) != null, () => $"found {drink?.def.defName ?? "nothing"}, search only"),
        ];
    }
}
