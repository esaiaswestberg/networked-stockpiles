using System;
using Verse;

namespace NetworkedStockpiles;

/// <summary>A container that holds a limited number of stacks and reports what arrives and leaves.</summary>
public class StackLimitedThingOwner : ThingOwner<Thing>
{
    /// <summary>A delivery is complete.</summary>
    public Action? Received;
    /// <summary>A new stack is in the container. Not called when an item merges with a stack.</summary>
    public Action<Thing>? Added;
    public Action<Thing>? Removed;

    public StackLimitedThingOwner() { }

    public StackLimitedThingOwner(IThingHolder owner) : base(owner) => maxStacks = 0;

    public int Capacity { get => maxStacks; set => maxStacks = value; }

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

    protected override void NotifyAdded(Thing item)
    {
        base.NotifyAdded(item);
        Added?.Invoke(item);
    }

    protected override void NotifyRemoved(Thing item)
    {
        base.NotifyRemoved(item);
        Removed?.Invoke(item);
    }
}
