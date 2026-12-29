using System;
using Verse;

namespace NetworkedStockpiles;

/// <summary>A container that holds a limited number of stacks and reports when items have arrived.</summary>
public class StackLimitedThingOwner : ThingOwner<Thing>
{
    public Action? Received;
    public Action<Thing>? Removed;

    public StackLimitedThingOwner() { }

    public StackLimitedThingOwner(IThingHolder owner, int stacks) : base(owner) => maxStacks = stacks;

    public override int TryAdd(Thing item, int count, bool canMergeWithExistingStacks = true)
    {
        var added = base.TryAdd(item, count, canMergeWithExistingStacks);
        if (added > 0) Received?.Invoke();
        return added;
    }

    public override bool TryAdd(Thing item, bool canMergeWithExistingStacks = true)
    {
        var added = base.TryAdd(item, canMergeWithExistingStacks);
        if (added) Received?.Invoke();
        return added;
    }

    protected override void NotifyRemoved(Thing item)
    {
        base.NotifyRemoved(item);
        Removed?.Invoke(item);
    }
}
