using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Updates;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The one-time note on where the pages of Release 16 are now.</summary>
public class WhatMovedTests
{
    [Theory]
    [InlineData("Overview", MainTab.Overview)]
    [InlineData("Lottery", MainTab.Overview)]
    [InlineData("Plots", MainTab.Plots)]
    [InlineData("Estates", MainTab.Estates)]
    [InlineData("Planner", MainTab.Planner)]
    [InlineData("Decorate", MainTab.Decorate)]
    [InlineData("Shopping", MainTab.Shopping)]
    [InlineData("Address Book", MainTab.AddressBook)]
    [InlineData("Furnishings you own", MainTab.Owned)]
    public void EveryTabOfRelease16IsInTheNote(string was, MainTab opens)
    {
        var page = Assert.Single(WhatMoved.Pages, p => p.Was.Split(", ").Contains(was));

        Assert.Equal(opens, page.Opens);
        Assert.Contains(page, WhatMoved.In(Places.Of(opens)));
    }

    [Fact]
    public void ANameThatStaysIsThePagesOwn()
    {
        // The note says what a page is called now, so it has to be the name on the page.
        Assert.All(
            WhatMoved.Pages.Where(p => p.Opens is not (MainTab.Estates or MainTab.Decorate)),
            p => Assert.Equal(Places.Name(p.Opens), p.Now));
    }

    [Fact]
    public void EachPageIsListedOnceAndInOneOfThePlaces()
    {
        Assert.Equal(WhatMoved.Pages.Count, WhatMoved.Pages.Select(p => p.Opens).Distinct().Count());
        Assert.Equal(WhatMoved.Pages, Places.All.SelectMany(WhatMoved.In));

        // Gardening came later, so nothing moved into it.
        Assert.Equal([MainPlace.Gardening], Places.All.Where(place => !WhatMoved.In(place).Any()));
    }
}
