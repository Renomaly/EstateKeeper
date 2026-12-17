using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Saved search alerts: the bell on saved Browse presets.</summary>
public class SavedSearchAlertsTests
{
    private static readonly DateTimeOffset Since = new(2026, 12, 17, 0, 0, 0, TimeSpan.Zero);

    private static LivePlot Plot(int ward, int plot, PlotSize size = PlotSize.Medium, ResidentialDistrict district = ResidentialDistrict.Mist, double hoursAfter = 1, LottoPhase phase = LottoPhase.Entry, string world = "Adamantoise") => new()
    {
        World = world,
        District = district,
        Ward = ward,
        Plot = plot,
        Size = size,
        Price = 16_000_000,
        IsLottery = true,
        AllowsPersonal = true,
        Phase = phase,
        FirstSeen = Since.AddHours(hoursAfter),
    };

    private static PlotPreset Search(string name, PlotFilter filter, bool alert = true)
    {
        var preset = new PlotPreset { Name = name, Filter = filter };
        PlotPresets.SetAlert(preset, alert, Since);
        return preset;
    }

    private static PlotFilter Mediums => new() { Sizes = [PlotSize.Medium], Districts = [ResidentialDistrict.Mist] };

    [Fact]
    public void NewMatchingPlotAlertsOnce()
    {
        var sent = new List<string>();
        var plots = new[] { Plot(12, 19), Plot(3, 4, PlotSize.Small) };
        var first = SavedSearchAlerts.Check([Search("Mist mediums", Mediums)], plots, sent);
        var alert = Assert.Single(first);
        Assert.Equal("Mist mediums", alert.Search);
        Assert.Equal(19, Assert.Single(alert.Plots).Plot);
        Assert.Empty(SavedSearchAlerts.Check([Search("Mist mediums", Mediums)], plots, sent));
    }

    [Fact]
    public void PlotsListedBeforeTheBellStayQuiet()
    {
        Assert.Empty(SavedSearchAlerts.Check([Search("Mist mediums", Mediums)], [Plot(12, 19, hoursAfter: -2)], []));
    }

    [Fact]
    public void BellOffNeverAlerts()
    {
        Assert.Empty(SavedSearchAlerts.Check([Search("Mist mediums", Mediums, alert: false)], [Plot(12, 19)], []));
    }

    [Fact]
    public void CycleSwitchIsIgnoredButDrawsAreSkipped()
    {
        var filter = Mediums;
        filter.Cycle = PlotCycle.This;
        var found = SavedSearchAlerts.Check([Search("s", filter)], [Plot(1, 1, phase: LottoPhase.Unavailable), Plot(1, 2, phase: LottoPhase.Results)], []);
        Assert.Equal(1, Assert.Single(Assert.Single(found).Plots).Plot);
    }

    [Fact]
    public void PlotMatchingTwoSearchesAlertsOnceUnderTheFirst()
    {
        var found = SavedSearchAlerts.Check([Search("A", Mediums), Search("B", new PlotFilter())], [Plot(12, 19)], []);
        Assert.Equal("A", Assert.Single(found).Search);
    }

    [Fact]
    public void SeveralPlotsAreGroupedAndChecksAreCapped()
    {
        var searches = Enumerable.Range(1, 4).Select(w => Search($"W{w}", new PlotFilter())).ToList();
        var sent = new List<string>();
        var plots = new[] { Plot(1, 1), Plot(1, 2) };
        var found = SavedSearchAlerts.Check(searches, plots, sent);
        Assert.Equal(2, Assert.Single(found).Plots.Count);

        var districts = new[] { ResidentialDistrict.Mist, ResidentialDistrict.LavenderBeds, ResidentialDistrict.Goblet, ResidentialDistrict.Shirogane };
        var many = districts.Select(d => Plot(5, 1, district: d)).ToList();
        var byDistrict = districts.Select(d => Search(d.ToString(), new PlotFilter { Districts = [d] })).ToList();
        var capSent = new List<string>();
        Assert.Equal(SavedSearchAlerts.MaxPerCheck, SavedSearchAlerts.Check(byDistrict, many, capSent).Count);
        Assert.Equal("Shirogane", Assert.Single(SavedSearchAlerts.Check(byDistrict, many, capSent)).Search);
        Assert.Empty(SavedSearchAlerts.Check(byDistrict, many, capSent));
    }

    [Fact]
    public void SoldPlotThatComesBackAlertsAgain()
    {
        var sent = new List<string>();
        var search = Search("Mist mediums", Mediums);
        Assert.Single(SavedSearchAlerts.Check([search], [Plot(12, 19)], sent));
        Assert.Empty(SavedSearchAlerts.Check([search], [Plot(1, 1, PlotSize.Small)], sent));
        Assert.Single(SavedSearchAlerts.Check([search], [Plot(12, 19, hoursAfter: 30)], sent));
    }

    [Fact]
    public void OtherWorldsKeepTheirSentPlotsWhileTheirDataIsMissing()
    {
        var sent = new List<string>();
        var search = Search("Any", new PlotFilter());
        Assert.Single(SavedSearchAlerts.Check([search], [Plot(1, 1, world: "Cactuar")], sent));
        SavedSearchAlerts.Check([search], [Plot(2, 2)], sent);
        Assert.Empty(SavedSearchAlerts.Check([search], [Plot(1, 1, world: "Cactuar"), Plot(2, 2)], sent));
    }

    [Fact]
    public void SavingChangesKeepsTheBell()
    {
        var saved = new List<PlotPreset> { Search("Mist mediums", Mediums) };
        PlotPresets.Save(saved, "Mist mediums", new PlotFilter { Sizes = [PlotSize.Large] });
        Assert.True(saved[0].Alert);
        Assert.Equal(Since, saved[0].AlertSince);
        PlotPresets.Save(saved, "New one", new PlotFilter(), alertFrom: Since.AddDays(1));
        Assert.True(saved[1].Alert);
    }

    [Fact]
    public void ListsReadNaturally()
    {
        Assert.Equal("Mist W1 P1", SavedSearchAlerts.List([Plot(1, 1)]));
        Assert.Equal("Mist W1 P1 and Mist W1 P2", SavedSearchAlerts.List([Plot(1, 1), Plot(1, 2)]));
        Assert.Equal("Mist W1 P1, Mist W1 P2, Mist W1 P3 and 1 more", SavedSearchAlerts.List([Plot(1, 1), Plot(1, 2), Plot(1, 3), Plot(1, 4)]));
    }
}
