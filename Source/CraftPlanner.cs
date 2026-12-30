using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace NetworkedStockpiles;

/// <summary>How to make something from what a network holds.</summary>
public class CraftPlan
{
    public class Step
    {
        public RecipeDef Recipe = null!;
        public int Runs;
        /// <summary>Makes the ordered item itself, not a part for it.</summary>
        public bool Final;
        public readonly HashSet<ThingDef> Uses = new();
    }

    /// <summary>Parts come before what they are needed for.</summary>
    public readonly List<Step> Steps = new();
    /// <summary>What the network lacks and no machine can make.</summary>
    public readonly Dictionary<ThingDef, int> Missing = new();
    /// <summary>Items that could only be made from themselves.</summary>
    public readonly HashSet<ThingDef> Loops = new();
    /// <summary>The order is so big that only its first part was planned.</summary>
    public bool Shortened;
}

/// <summary>Plans orders against the current stock. Several orders planned by the same planner don't count on the same items.</summary>
public class CraftPlanner
{
    private const int MaxRuns = 500, MaxDepth = 8, MaxChoices = 4;

    private readonly Dictionary<ThingDef, List<RecipeDef>> recipes = new();
    private readonly Dictionary<(RecipeDef, IngredientCount), List<ThingDef>> allowed = new();
    private Dictionary<ThingDef, int> stock = new();

    public CraftPlanner(NetworkBuilding device)
    {
        foreach (var machine in StorageNetwork.Machines(device))
        {
            foreach (var recipe in machine.def.AllRecipes)
            {
                if (!recipe.AvailableNow || !machine.CanMake(recipe)) continue;
                foreach (var product in recipe.products)
                {
                    if (!recipes.TryGetValue(product.thingDef, out var list)) recipes[product.thingDef] = list = new List<RecipeDef>();
                    if (!list.Contains(recipe)) list.Add(recipe);
                }
            }
            // Parts that are being made count as if they were there. The ordered items themselves are counted by the order.
            if (machine is { PlannedRecipe: { } making, PlannedIsFinal: false })
                foreach (var product in making.products) Add(product.thingDef, product.count);
        }
        var records = NetworkStock.Records(device);
        foreach (var (def, amount) in NetworkStock.Amounts(device))
            Add(def, Math.Max(0, amount - (records?.Reserves.GetValueOrDefault(def) ?? 0)));
        foreach (var list in recipes.Values) // plain recipes before those that make many at once
            list.Sort((a, b) => a.products.Sum(p => p.count).CompareTo(b.products.Sum(p => p.count)));
    }

    public IEnumerable<ThingDef> Products => recipes.Keys;

    /// <summary>The materials an item can be made of, or nothing if that isn't a choice.</summary>
    public IEnumerable<ThingDef> Materials(ThingDef product) => !product.MadeFromStuff || !recipes.TryGetValue(product, out var ways) ? []
        : ways.SelectMany(r => r.ingredients.Where(i => !i.IsFixedIngredient).SelectMany(i => Allowed(r, i))).Where(d => d.IsStuff).Distinct();

    public CraftPlan For(ThingDef product, ThingDef? stuff, int count)
    {
        var plan = new CraftPlan();
        Make(plan, product, stuff, count, new List<ThingDef>());
        return plan;
    }

    private void Add(ThingDef def, int n) => stock[def] = stock.GetValueOrDefault(def) + n;

    /// <summary>Afterwards the stock holds at least this many more, even if some are missing.</summary>
    private void Make(CraftPlan plan, ThingDef product, ThingDef? stuff, int count, List<ThingDef> path)
    {
        var loop = path.Contains(product);
        if (loop) plan.Loops.Add(product);
        if (loop || path.Count >= MaxDepth || !recipes.TryGetValue(product, out var ways))
        {
            plan.Missing[product] = plan.Missing.GetValueOrDefault(product) + count;
            Add(product, count);
            return;
        }
        path.Add(product);
        var before = stock;
        (CraftPlan plan, Dictionary<ThingDef, int> stock, int missing)? best = null;
        foreach (var recipe in ways.Take(MaxChoices))
        {
            var attempt = Copy(plan);
            stock = new Dictionary<ThingDef, int>(before);
            MakeWith(attempt, recipe, product, stuff, count, path);
            var missing = attempt.Missing.Values.Sum();
            if (best is { } b && missing >= b.missing) continue;
            best = (attempt, stock, missing);
            if (missing == plan.Missing.Values.Sum()) break; // nothing more is missing, so there is no better way
        }
        path.RemoveAt(path.Count - 1);
        stock = best!.Value.stock;
        Replace(plan, best.Value.plan);
    }

    private void MakeWith(CraftPlan plan, RecipeDef recipe, ThingDef product, ThingDef? stuff, int count, List<ThingDef> path)
    {
        var yield = Math.Max(1, recipe.products.Where(p => p.thingDef == product).Sum(p => p.count));
        var runs = (count + yield - 1) / yield;
        if (runs > MaxRuns)
        {
            runs = MaxRuns;
            plan.Shortened = true;
        }
        var final = path.Count == 1;
        var uses = new HashSet<ThingDef>();
        for (var i = 0; i < runs; i++)
            foreach (var ingredient in recipe.ingredients)
                Consume(plan, recipe, ingredient, final ? stuff : null, uses, path);
        foreach (var made in recipe.products) Add(made.thingDef, made.count * runs);

        var step = plan.Steps.Find(s => s.Recipe == recipe && s.Final == final);
        if (step == null) plan.Steps.Add(step = new CraftPlan.Step { Recipe = recipe, Final = final });
        step.Runs += runs;
        step.Uses.UnionWith(uses);
    }

    private void Consume(CraftPlan plan, RecipeDef recipe, IngredientCount ingredient, ThingDef? stuff, HashSet<ThingDef> uses, List<ThingDef> path)
    {
        var options = Allowed(recipe, ingredient);
        if (stuff != null && !ingredient.IsFixedIngredient && options.Contains(stuff)) options = [stuff];
        if (options.Count == 0) return;
        int Need(ThingDef d) => Math.Max(1, ingredient.CountRequiredOfFor(d, recipe));

        // One kind that is enough: the one this step already uses, or else the one there is most of.
        ThingDef? chosen = null;
        foreach (var d in options)
        {
            if (stock.GetValueOrDefault(d) < Need(d)) continue;
            if (uses.Contains(d)) { chosen = d; break; }
            if (chosen == null || stock[d] > stock[chosen]) chosen = d;
        }
        if (chosen == null && recipe.allowMixingIngredients)
        {
            // Several kinds together
            var left = 1f;
            foreach (var d in options.Where(d => stock.GetValueOrDefault(d) > 0).OrderByDescending(d => stock[d]).ToList())
            {
                var take = Math.Min(stock[d], (int)Math.Ceiling(left * Need(d) - 0.001f));
                stock[d] -= take;
                left -= (float)take / Need(d);
                uses.Add(d);
                if (left <= 0.001f) return;
            }
            var rest = Fallback(options, path);
            var more = Math.Max(1, (int)Math.Ceiling(left * Need(rest) - 0.001f));
            Make(plan, rest, null, more, path);
            stock[rest] -= more;
            uses.Add(rest);
            return;
        }
        chosen ??= Fallback(options, path);
        var lacking = Need(chosen) - stock.GetValueOrDefault(chosen);
        if (lacking > 0) Make(plan, chosen, null, lacking, path);
        stock[chosen] -= Need(chosen);
        uses.Add(chosen);
    }

    /// <summary>When there isn't enough of anything: something a machine can make, or else what there is most of.</summary>
    private ThingDef Fallback(List<ThingDef> options, List<ThingDef> path) =>
        options.FirstOrDefault(d => recipes.ContainsKey(d) && !path.Contains(d)) ?? options.MaxBy(d => stock.GetValueOrDefault(d))!;

    private List<ThingDef> Allowed(RecipeDef recipe, IngredientCount ingredient)
    {
        if (allowed.TryGetValue((recipe, ingredient), out var known)) return known;
        return allowed[(recipe, ingredient)] = ingredient.IsFixedIngredient ? [ingredient.FixedIngredient]
            : ingredient.filter.AllowedThingDefs.Where(d => recipe.fixedIngredientFilter.Allows(d) && recipe.defaultIngredientFilter?.Allows(d) != false).ToList();
    }

    private static CraftPlan Copy(CraftPlan from)
    {
        var copy = new CraftPlan();
        Replace(copy, from);
        return copy;
    }

    private static void Replace(CraftPlan plan, CraftPlan with)
    {
        plan.Steps.Clear();
        foreach (var s in with.Steps)
        {
            var step = new CraftPlan.Step { Recipe = s.Recipe, Runs = s.Runs, Final = s.Final };
            step.Uses.UnionWith(s.Uses);
            plan.Steps.Add(step);
        }
        plan.Missing.Clear();
        foreach (var (def, n) in with.Missing) plan.Missing[def] = n;
        plan.Loops.UnionWith(with.Loops);
        plan.Shortened |= with.Shortened;
    }
}
