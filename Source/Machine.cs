using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace NetworkedStockpiles;

/// <summary>What a machine can do. It learns the recipes of the listed workbenches, including those added by other mods.</summary>
public class MachineProperties : DefModExtension
{
    public List<ThingDef> benches = new();
    /// <summary>Work done per tick. A colonist with normal speed does 1.</summary>
    public float speed = 1f;
}

[StaticConstructorOnStartup]
public static class MachineRecipes
{
    static MachineRecipes()
    {
        var cached = AccessTools.FieldRefAccess<ThingDef, List<RecipeDef>?>("allRecipesCached");
        foreach (var machine in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (machine.GetModExtension<MachineProperties>() is not { } properties) continue;
            machine.recipes = properties.benches.SelectMany(b => b.AllRecipes).Distinct().Where(CanAutomate).ToList();
            cached(machine) = null;
        }
    }

    /// <summary>Taking bodies apart needs a pawn, and so do recipes for mechanitors.</summary>
    private static bool CanAutomate(RecipeDef recipe) =>
        !recipe.IsSurgery && !recipe.mechanitorOnlyRecipe && recipe.specialProducts?.Contains(SpecialProductType.Butchery) != true;
}

/// <summary>Runs bills without a pawn. Takes ingredients from the network's racks, and puts the products back there.</summary>
public class Building_Machine : NetworkBuilding, IBillGiver, IThingHolder
{
    private const int WorkInterval = 10, SearchInterval = 250;
    /// <summary>How long a machine works, on average, before it wears out and needs a new component.</summary>
    private const float WearTicks = 15f * GenDate.TicksPerDay;
    private const float IdlePower = 0.1f;
    public const int BasicSkill = 6, AdvancedSkill = 14;

    private delegate bool FindIngredients(List<Thing> available, Bill bill, List<ThingCount> chosen, IntVec3 rootCell, bool alreadySorted, List<IngredientCount> missing);
    private static readonly FindIngredients Find_ = AccessTools.MethodDelegate<FindIngredients>(
        AccessTools.Method(typeof(WorkGiver_DoBill), "TryFindBestBillIngredientsInSet"));

    private BillStack bills;
    // Holds the one bill a crafting processor has given this machine.
    private BillStack planned;
    private Building_CraftingProcessor? plannedBy;
    private int plannedOrder;
    private bool plannedIsFinal;
    // Ingredients while there is a recipe, and otherwise things waiting for room in the racks.
    private ThingOwner<Thing> contents;
    private RecipeDef? recipe;
    private Bill? bill;
    private float workLeft, workTotal;
    private int nextSearch, lastWorked = -1;
    private bool hasModule, wantsModule;
    private bool drawsFullPower;
    private string? problem;

    public Building_Machine()
    {
        bills = new BillStack(this);
        planned = new BillStack(this);
        contents = new ThingOwner<Thing>(this, oneStackOnly: false);
    }

    public MachineProperties Props => def.GetModExtension<MachineProperties>();
    public BillStack BillStack => bills;
    public IEnumerable<IntVec3> IngredientStackCells => [];
    public bool CurrentlyUsableForBills() => this.IsPowered();
    public bool UsableForBillsAfterFueling() => CurrentlyUsableForBills();
    public void Notify_BillDeleted(Bill deleted) { }

    public ThingOwner GetDirectlyHeldThings() => contents;
    public void GetChildHolders(List<IThingHolder> outChildren) => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, contents);

    public bool IsMaking => recipe != null;
    public Building_CraftingProcessor? PlannedBy => plannedBy;
    public int PlannedOrder => plannedOrder;
    public bool PlannedIsFinal => plannedIsFinal;
    /// <summary>What it is making for a crafting processor.</summary>
    public RecipeDef? PlannedRecipe => plannedBy != null ? recipe : null;
    public bool CanMake(RecipeDef wanted) => wanted.skillRequirements?.Any(s => s.minLevel > Skill) != true;
    public bool HasModule => hasModule;
    public bool NeedsModuleInstalled => wantsModule && !hasModule;
    public int Skill => hasModule ? AdvancedSkill : BasicSkill;
    public QualityCategory BestQuality => hasModule ? QualityCategory.Good : QualityCategory.Normal;
    /// <summary>The part of its full power a machine uses now.</summary>
    public float PowerShare => drawsFullPower ? 1f : IdlePower;

    public bool WorkedLately => lastWorked >= 0 && Find.TickManager.TicksGame - lastWorked < 5 * GenDate.TicksPerDay;

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned || !this.IsHashIntervalTick(WorkInterval)) return;
        Work();
        if (drawsFullPower == (IsMaking && StorageNetwork.ActiveController(this) != null)) return;
        drawsFullPower = !drawsFullPower;
        (PowerComp as CompPowerTrader)?.SetUpPowerVars();
    }

    private void Work()
    {
        if (StorageNetwork.ActiveController(this) == null) return;
        if (recipe != null)
        {
            if (bill == null || bill.DeletedOrDereferenced)
            {
                recipe = null; // the ingredients go back
                bill = null;
                EndPlanned();
            }
            else
            {
                lastWorked = Find.TickManager.TicksGame;
                workLeft -= WorkInterval * Props.speed;
                if (workLeft > 0f) return;
                Finish();
            }
            nextSearch = 0;
        }
        var now = Find.TickManager.TicksGame;
        if (now < nextSearch) return;
        nextSearch = now + SearchInterval;
        if (StoreContents()) StartNext();
    }

    /// <summary>Empties the machine into the racks. False if something is left because they are full.</summary>
    private bool StoreContents()
    {
        foreach (var thing in contents.ToList())
        {
            if (bill is { DeletedOrDereferenced: false } && bill.GetStoreMode() != BillStoreModeDefOf.BestStockpile)
            {
                Drop(thing);
                continue;
            }
            // Something no rack is set to take would otherwise block the machine for good.
            if (!StorageNetwork.Racks(this).Any(r => r.GetStoreSettings().AllowedToAccept(thing)))
            {
                Drop(thing);
                continue;
            }
            foreach (var rack in StorageNetwork.Racks(this).OrderByDescending(r => r.GetStoreSettings().Priority))
            {
                if (!rack.HasRoomFor(thing)) continue;
                var fits = Math.Min(thing.stackCount, rack.Contents.GetCountCanAccept(thing));
                if (fits <= 0) continue;
                var all = fits == thing.stackCount;
                contents.TryTransferToContainer(thing, rack.Contents, fits);
                if (all) break;
            }
        }
        if (contents.Count == 0)
        {
            bill = null;
            return true;
        }
        problem = "NS_MachineFull".Translate(contents[0].LabelCap);
        return false;
    }

    private void Drop(Thing thing) => contents.TryDrop(thing, Position, Map, ThingPlaceMode.Near, out _);

    private void StartNext()
    {
        problem = null;
        foreach (var processor in StorageNetwork.Processors(this))
            if (processor.GiveWork(this)) return;
        foreach (var next in bills)
        {
            if (!next.ShouldDoNow() || !next.recipe.AvailableNow) continue;
            if (!CanMake(next.recipe))
            {
                problem ??= (hasModule ? "NS_MachineTooHard" : "NS_MachineNeedsModule").Translate(next.LabelCap);
                continue;
            }
            if (TryStart(next)) return;
            problem ??= "NS_MachineNoIngredients".Translate(next.LabelCap);
        }
    }

    private bool TryStart(Bill next)
    {
        var chosen = new List<ThingCount>();
        if (!TryChooseIngredients(next, chosen)) return false;
        foreach (var part in chosen)
            if (StorageNetwork.RackOf(part.Thing) is { } rack)
                rack.Contents.TryTransferToContainer(part.Thing, contents, part.Count, out _, canMergeWithExistingStacks: false);
        (bill, recipe) = (next, next.recipe);
        problem = null;
        workTotal = workLeft = Mathf.Max(1f, WorkFor(next));
        return true;
    }

    /// <summary>Starts one step of an order, if its ingredients are there.</summary>
    public bool StartPlanned(Building_CraftingProcessor by, CraftOrder order, CraftPlan.Step step)
    {
        var next = step.Recipe.MakeNewBill();
        if (next is Bill_Production production) production.repeatMode = BillRepeatModeDefOf.Forever; // no message for every single part
        // Only what was planned: the chosen material, and nothing that another step needs.
        foreach (var other in next.ingredientFilter.AllowedThingDefs.ToList())
            if (!step.Uses.Contains(other)) next.ingredientFilter.SetAllow(other, false);
        foreach (var used in step.Uses)
            if (step.Recipe.fixedIngredientFilter.Allows(used)) next.ingredientFilter.SetAllow(used, true);
        planned.Clear();
        planned.AddBill(next);
        if (!TryStart(next))
        {
            planned.Clear();
            return false;
        }
        (plannedBy, plannedOrder, plannedIsFinal) = (by, order.Id, step.Final);
        return true;
    }

    /// <summary>The order was cancelled. The ingredients go back at the next opportunity.</summary>
    public void CancelPlanned()
    {
        foreach (var old in planned.Bills.ToList()) planned.Delete(old);
    }

    private void EndPlanned()
    {
        planned.Clear();
        plannedBy = null;
        plannedIsFinal = false;
    }

    private float WorkFor(Bill next)
    {
        if (next.recipe.specialProducts?.Contains(SpecialProductType.Smelted) == true) return next.GetWorkAmount(contents.FirstOrDefault());
        return next.recipe.WorkAmountForStuff(DominantIngredient(next.recipe)?.def is { IsStuff: true } stuff ? stuff : null);
    }

    /// <summary>Uses what the bill allows, leaves reserves and items a colonist is on the way to, and takes food that spoils first.</summary>
    private bool TryChooseIngredients(Bill next, List<ThingCount> chosen)
    {
        var reservations = Map.reservationManager;
        var available = StorageNetwork.Racks(this).SelectMany(r => r.Contents)
            .Where(t => next.IsFixedOrAllowedIngredient(t) && next.recipe.ingredients.Any(i => i.filter.Allows(t)) && !reservations.IsReservedByAnyoneOf(t, Faction))
            .OrderBy(t => t.TryGetComp<CompRottable>() is { } rot ? rot.TicksUntilRotAtCurrentTemp : int.MaxValue).ToList();
        var spare = new Dictionary<ThingDef, int>();
        foreach (var t in available)
            if (!spare.ContainsKey(t.def)) spare[t.def] = NetworkStock.Spare(t);
        available.RemoveAll(t => spare[t.def] <= 0);
        while (available.Count > 0)
        {
            chosen.Clear();
            if (!Find_(available, next, chosen, Position, true, new List<IngredientCount>())) return false;
            var over = chosen.GroupBy(c => c.Thing.def).Where(g => g.Sum(c => c.Count) > spare[g.Key]).Select(g => g.Key).ToHashSet();
            if (over.Count == 0) return chosen.Count > 0;
            available.RemoveAll(t => over.Contains(t.def)); // too few of these, so try without them
        }
        return false;
    }

    /// <summary>The ingredient that decides the material and color, by the same rules as at a workbench.</summary>
    private Thing? DominantIngredient(RecipeDef made)
    {
        if (contents.Count == 0) return null;
        if (made.productHasIngredientStuff) return contents[0];
        return made.products.Any(p => p.thingDef.MadeFromStuff)
            ? contents.Where(t => t.def.IsStuff).OrderByDescending(t => t.stackCount).FirstOrDefault()
            : contents.RandomElementByWeight(t => t.stackCount);
    }

    private void Finish()
    {
        var done = bill!;
        var made = recipe!;
        var products = MakeProducts(made, done).ToList();
        var used = contents.ToList();
        done.Notify_IterationCompleted(null, used);
        foreach (var thing in used)
        {
            contents.Remove(thing);
            made.Worker.ConsumeIngredient(thing, made, Map);
        }
        recipe = null;
        if (plannedBy != null)
        {
            var (by, order, final) = (plannedBy, plannedOrder, plannedIsFinal);
            bill = null;
            EndPlanned();
            if (final) by.Notify_Made(order, products.Sum(p => p.stackCount));
        }
        foreach (var product in products) contents.TryAdd(product, canMergeWithExistingStacks: false);
        if (Rand.Chance(workTotal / Props.speed / WearTicks) && GetComp<CompBreakdownable>() is { BrokenDown: false } wear) wear.DoBreakdown();
    }

    private IEnumerable<Thing> MakeProducts(RecipeDef made, Bill done)
    {
        var dominant = DominantIngredient(made);
        foreach (var part in made.products)
        {
            var product = ThingMaker.MakeThing(part.thingDef, part.thingDef.MadeFromStuff ? dominant?.def : null);
            product.stackCount = part.count;
            if (dominant != null && made.useIngredientsForColor) product.SetColor(dominant.DrawColor, reportFailure: false);
            if (product.TryGetComp<CompIngredients>() is { } ingredients)
                foreach (var thing in contents) ingredients.RegisterIngredient(thing.def);
            if (done.style != null) product.StyleDef = done.style;
            yield return Finished(product);
        }
        foreach (var kind in made.specialProducts ?? [])
            foreach (var thing in contents)
                foreach (var product in kind == SpecialProductType.Smelted ? thing.SmeltProducts(1f)
                             : kind == SpecialProductType.StoneBlocks ? thing.StoneBlockProducts(null, 1f) : [])
                    yield return Finished(product);
    }

    private Thing Finished(Thing product)
    {
        if (product.TryGetComp<CompQuality>() is { } quality)
        {
            var rolled = QualityUtility.GenerateQualityCreatedByPawn(Skill, false);
            quality.SetQuality(rolled > BestQuality ? BestQuality : rolled, ArtGenerationContext.Colony);
        }
        return product.def.Minifiable ? product.MakeMinified() : product;
    }

    public void InstallModule()
    {
        hasModule = true;
        nextSearch = 0;
    }

    private void RemoveModule(Map map)
    {
        if (!hasModule) return;
        hasModule = false;
        GenPlace.TryPlaceThing(ThingMaker.MakeThing(NetworkedStockpilesDefOf.NS_QualityModule), Position, map, ThingPlaceMode.Near);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        var map = Map;
        // Something that is only being moved keeps its contents.
        if (mode is not (DestroyMode.Vanish or DestroyMode.WillReplace))
        {
            RemoveModule(map);
            contents.TryDropAll(Position, map, ThingPlaceMode.Near);
            recipe = null;
            EndPlanned();
        }
        base.DeSpawn(mode);
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        base.Destroy(mode);
        contents.ClearAndDestroyContents();
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (var gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        yield return Dialog_Network.OpenCommand(this);
        yield return new Command_Toggle
        {
            defaultLabel = "NS_UseModule".Translate(),
            defaultDesc = "NS_UseModuleDesc".Translate(BasicSkill, QualityCategory.Normal.GetLabel(), AdvancedSkill, QualityCategory.Good.GetLabel()),
            icon = NetworkedStockpilesDefOf.NS_QualityModule.uiIcon,
            isActive = () => wantsModule,
            toggleAction = () =>
            {
                wantsModule = !wantsModule;
                if (!wantsModule) RemoveModule(Map);
            },
        };
    }

    public override string GetInspectString()
    {
        var text = base.GetInspectString();
        if (!text.NullOrEmpty()) text += "\n";
        text += "NS_MachineLimits".Translate(Skill, BestQuality.GetLabel()) + "\n";
        if (!this.IsPowered()) return text + "NS_MachineOff".Translate();
        if (StorageNetwork.ActiveController(this) == null) return text + "NS_NoController".Translate();
        if (recipe != null) return text + "NS_MachineMaking".Translate(recipe.LabelCap, (1f - workLeft / workTotal).ToStringPercent());
        return text + (problem ?? "NS_MachineIdle".Translate());
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref bills, "bills", this);
        Scribe_Deep.Look(ref planned, "planned", this);
        Scribe_References.Look(ref plannedBy, "plannedBy");
        Scribe_Values.Look(ref plannedOrder, "plannedOrder");
        Scribe_Values.Look(ref plannedIsFinal, "plannedIsFinal");
        Scribe_Deep.Look(ref contents, "contents", this);
        Scribe_Defs.Look(ref recipe, "recipe");
        Scribe_References.Look(ref bill, "bill");
        Scribe_Values.Look(ref workLeft, "workLeft");
        Scribe_Values.Look(ref workTotal, "workTotal");
        Scribe_Values.Look(ref lastWorked, "lastWorked", -1);
        Scribe_Values.Look(ref hasModule, "hasModule");
        Scribe_Values.Look(ref wantsModule, "wantsModule");
        bills ??= new BillStack(this);
        planned ??= new BillStack(this);
        contents ??= new ThingOwner<Thing>(this, oneStackOnly: false);
    }
}

/// <summary>The game's own tab only works for its own workbenches.</summary>
public class ITab_MachineBills : ITab
{
    private Vector2 scroll;
    private float viewHeight = 1000f;

    public ITab_MachineBills()
    {
        size = new Vector2(420f, 480f);
        labelKey = "TabBills";
    }

    private Building_Machine Machine => (Building_Machine)SelThing;

    protected override void FillTab() =>
        Machine.BillStack.DoListing(new Rect(0f, 0f, size.x, size.y).ContractedBy(10f), Options, ref scroll, ref viewHeight);

    public List<FloatMenuOption> Options()
    {
        var machine = Machine;
        var options = machine.def.AllRecipes.Where(r => r.AvailableNow && r.AvailableOnNow(machine))
            .Select(r => new FloatMenuOption(r.LabelCap, () => machine.BillStack.AddBill(r.MakeNewBill()), r.UIIconThing)).ToList();
        if (options.Count == 0) options.Add(new FloatMenuOption("NoneBrackets".Translate(), null));
        return options;
    }
}

/// <summary>The bill window wants to know which work a bill belongs to. Pawns never do these.</summary>
public class WorkGiver_MachineBills : WorkGiver_DoBill
{
    public override bool ShouldSkip(Pawn pawn, bool forced = false) => true;
    public override Job? JobOnThing(Pawn pawn, Thing thing, bool forced = false) => null;
}

public class WorkGiver_InstallModule : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn) =>
        pawn.Map.listerBuildings.AllBuildingsColonistOfClass<Building_Machine>().Where(m => m.NeedsModuleInstalled);

    public override Job? JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (t is not Building_Machine { NeedsModuleInstalled: true } machine || machine.IsForbidden(pawn)
            || !pawn.CanReserveAndReach(machine, PathEndMode.Touch, Danger.Some, ignoreOtherReservations: forced)) return null;
        var stored = pawn.Map.listerBuildings.AllBuildingsColonistOfClass<Building_StorageRack>().Where(r => r.HaulSourceEnabled).SelectMany(r => r.Contents);
        var module = pawn.Map.listerThings.ThingsOfDef(NetworkedStockpilesDefOf.NS_QualityModule).Concat(stored.Where(x => x.def == NetworkedStockpilesDefOf.NS_QualityModule))
            .FirstOrDefault(x => !x.IsForbidden(pawn) && pawn.CanReserveAndReach(x, PathEndMode.ClosestTouch, Danger.Some, ignoreOtherReservations: forced));
        if (module == null)
        {
            JobFailReason.Is("NS_NoModule".Translate());
            return null;
        }
        var job = JobMaker.MakeJob(NetworkedStockpilesDefOf.NS_InstallModule, module, machine);
        job.count = 1;
        return job;
    }
}

public class JobDriver_InstallModule : JobDriver
{
    private Building_Machine Machine => (Building_Machine)job.targetB.Thing;

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(job.targetA, job, 1, 1, errorOnFailed: errorOnFailed) && pawn.Reserve(job.targetB, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.B);
        this.FailOn(() => !Machine.NeedsModuleInstalled);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch).FailOnForbidden(TargetIndex.A);
        yield return Toils_Haul.StartCarryThing(TargetIndex.A, canTakeFromInventory: true);
        yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
        yield return Toils_General.Wait(300, TargetIndex.B).WithProgressBarToilDelay(TargetIndex.B)
            .FailOnCannotTouch(TargetIndex.B, PathEndMode.Touch);
        yield return Toils_General.Do(() =>
        {
            pawn.carryTracker.DestroyCarriedThing();
            Machine.InstallModule();
        });
    }
}

/// <summary>Mechanoids notice colonies that let machines do their work. The more of them, the likelier.</summary>
public class IncidentWorker_MachineRaid : IncidentWorker_RaidEnemy
{
    public const int MinMachines = 3;

    private static int Machines(IIncidentTarget target) => target is Map map
        ? map.listerBuildings.AllBuildingsColonistOfClass<Building_Machine>().Count(m => m.WorkedLately) : 0;

    public override float ChanceFactorNow(IIncidentTarget target) => Mathf.Min(Machines(target), 10) / 5f;

    protected override bool CanFireNowSub(IncidentParms parms) =>
        NetworkedStockpilesMod.Settings.Mechanoids && Machines(parms.target) >= MinMachines
        && Faction.OfMechanoids is { } mechanoids && FactionCanBeGroupSource(mechanoids, parms); // not before day 45, for one

    protected override bool TryResolveRaidFaction(IncidentParms parms)
    {
        parms.faction = Faction.OfMechanoids;
        return parms.faction != null;
    }

    protected override string GetLetterText(IncidentParms parms, List<Pawn> pawns) =>
        base.GetLetterText(parms, pawns) + "\n\n" + "NS_MachineRaid".Translate();
}
