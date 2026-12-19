using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PlanSelectionTests
{
    [Fact]
    public void TheSameListsInTheSameOrderGiveTheSameKey()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.Equal(PlanSelection.Key(a, [b, Guid.Empty]), PlanSelection.Key(a, [b, Guid.Empty]));
        Assert.NotEqual(PlanSelection.Key(a, [b]), PlanSelection.Key(a, []));
        Assert.NotEqual(PlanSelection.Key(a, [b]), PlanSelection.Key(b, [a]));

        // Shares go to the lists in picked order, so order is part of the selection.
        Assert.NotEqual(PlanSelection.Key(a, [b, Guid.Empty]), PlanSelection.Key(a, [Guid.Empty, b]));
    }

    [Fact]
    public void TheUnsortedWishlistIsTheEmptyId()
    {
        Assert.Equal(PlanSelection.Key(null, []), PlanSelection.Key(Guid.Empty, []));

        // The open list picked again as an extra, or picked twice, doesn't change the selection.
        var a = Guid.NewGuid();
        Assert.Equal(PlanSelection.Key(a, []), PlanSelection.Key(a, [a]));
        var b = Guid.NewGuid();
        Assert.Equal(PlanSelection.Key(a, [b]), PlanSelection.Key(a, [b, b]));
    }

    [Fact]
    public void SwitchingBetweenSelectionsKeepsEachOnesValue()
    {
        var slots = new SelectionSlots<object>(2);
        var first = slots.Get("a", () => new object());
        var second = slots.Get("b", () => new object());
        Assert.Same(first, slots.Get("a", () => new object()));
        Assert.Same(second, slots.Get("b", () => new object()));
        Assert.Equal(2, slots.Count);
    }

    [Fact]
    public void TheLeastRecentlyUsedSelectionGoesFirst()
    {
        var slots = new SelectionSlots<object>(2);
        var a = slots.Get("a", () => new object());
        slots.Get("b", () => new object());
        slots.Get("a", () => new object());
        slots.Get("c", () => new object());
        Assert.Same(a, slots.Get("a", () => new object()));
        Assert.Equal(2, slots.Count);
        Assert.Equal(2, slots.All.Count());
    }
}
