using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PaissaFeedTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    // Shapes from the PaissaDB website client (zhudotexe/zhu.codes, src/views/paissa/types.ts).
    private const string World = """
        {"id": 73, "name": "Adamantoise", "num_open_plots": 1, "oldest_plot_time": 0, "districts": [
          {"id": 340, "name": "The Lavender Beds", "num_open_plots": 1, "oldest_plot_time": 0, "open_plots": [
            {"world_id": 73, "district_id": 340, "ward_number": 8, "plot_number": 32, "size": 2, "price": 47500000,
             "last_updated_time": 1765000000, "first_seen_time": 1764000000, "est_time_open_min": 0, "est_time_open_max": 0,
             "purchase_system": 7, "lotto_entries": 12, "lotto_phase": 1, "lotto_phase_until": 1765400000}]}]}
        """;

    private static string Event(string type, int plot, int? entries, int world = 73, int district = 340) =>
        "{\"type\": \"" + type + "\", \"data\": {\"world_id\": " + world + ", \"district_id\": " + district
        + ", \"ward_number\": 8, \"plot_number\": " + plot + ", \"size\": 2, \"price\": 47500000, \"last_updated_time\": 1765100000,"
        + " \"first_seen_time\": 1764000000, \"purchase_system\": 7, \"lotto_entries\": " + (entries?.ToString() ?? "null")
        + ", \"lotto_phase\": 1, \"previous_lotto_phase\": null, \"lotto_phase_until\": 1765400000}}";

    private static List<LiveWorld> Loaded() => [PaissaMapping.ToLive(PaissaJson.ParseWorld(World), Now)];

    private static string? Watched(int id) => id == 73 ? "Adamantoise" : null;

    // Worlds are loaded again after each reconnect, so an older download mustn't undo what's known to be newer.
    [Fact]
    public void LoadingAgainKeepsNewerCountsAndDropsGonePlots()
    {
        var before = Loaded()[0];
        before.Plots[0].Entries = 30;
        before.Plots[0].LastUpdated = before.Plots[0].LastUpdated.AddHours(1);
        before.Plots.Add(new LivePlot { World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 1, Plot = 1, LastUpdated = Now });

        var again = Loaded()[0];
        PaissaFeed.KeepNewer(again, before);
        Assert.Equal(30, Assert.Single(again.Plots).Entries);

        // Older than the download: the download wins.
        before.Plots[0].LastUpdated = before.Plots[0].LastUpdated.AddHours(-2);
        again = Loaded()[0];
        PaissaFeed.KeepNewer(again, before);
        Assert.Equal(12, Assert.Single(again.Plots).Entries);

        // Up for sale again since: a count from the sale before doesn't carry over.
        before.Plots[0].LastUpdated = before.Plots[0].LastUpdated.AddHours(3);
        before.Plots[0].FirstSeen = before.Plots[0].FirstSeen.AddDays(-9);
        PaissaFeed.KeepNewer(again, before);
        Assert.Equal(12, Assert.Single(again.Plots).Entries);

        PaissaFeed.KeepNewer(again, null);
    }

    [Fact]
    public void UpdatesChangeTheLoadedWorldInPlace()
    {
        var worlds = Loaded();
        var change = PaissaFeed.Apply(worlds, Event("plot_update", 32, 19), Watched, Now.AddMinutes(5))!;

        var plot = Assert.Single(worlds[0].Plots);
        Assert.Same(change.Plot, plot);
        Assert.Equal(19, plot.Entries);
        Assert.Equal(ResidentialDistrict.LavenderBeds, plot.District);
        Assert.Equal((9, 33), (plot.Ward, plot.Plot));
        Assert.Equal(Now.AddMinutes(5), worlds[0].FetchedAt);
    }

    [Fact]
    public void OpenAddsAndSoldRemoves()
    {
        var worlds = Loaded();
        Assert.False(PaissaFeed.Apply(worlds, Event("plot_open", 10, null), Watched, Now)!.Sold);
        Assert.Equal(2, worlds[0].Plots.Count);
        Assert.Null(worlds[0].Plots[1].Entries); // unknown stays unknown, never 0

        var sold = PaissaFeed.Apply(worlds, """{"type": "plot_sold", "data": {"world_id": 73, "district_id": 340, "ward_number": 8, "plot_number": 32, "size": 2, "last_updated_time": 1765100000, "est_time_sold_min": 0, "est_time_sold_max": 0}}""", Watched, Now)!;
        Assert.True(sold.Sold);
        Assert.Equal(11, Assert.Single(worlds[0].Plots).Plot);
    }

    [Fact]
    public void IgnoresOtherWorldsPingsAndJunk()
    {
        var worlds = Loaded();
        Assert.Null(PaissaFeed.Apply(worlds, Event("plot_update", 32, 50, world: 99), Watched, Now));
        Assert.Null(PaissaFeed.Apply(worlds, """{"type": "ping"}""", Watched, Now));
        Assert.Null(PaissaFeed.Apply(worlds, "not json", Watched, Now));
        Assert.Null(PaissaFeed.Apply(worlds, Event("plot_update", 32, 50, district: 1), Watched, Now));
        Assert.Equal(12, Assert.Single(worlds[0].Plots).Entries);

        // A watched world that hasn't been loaded yet is never built from events alone.
        Assert.Null(PaissaFeed.Apply([], Event("plot_update", 32, 50), Watched, Now));
    }

    [Fact]
    public void ReadsAnyWorldWithoutChangingLoadedState()
    {
        var read = PaissaFeed.Read(Event("plot_update", 5, 31, world: 99), id => id == 99 ? "Cactuar" : null);
        Assert.NotNull(read);
        Assert.False(read!.Value.Sold);
        Assert.Equal(("Cactuar", 31, 6), (read.Value.Plot.World, read.Value.Plot.Entries, read.Value.Plot.Plot));
        Assert.Null(PaissaFeed.Read(Event("plot_update", 5, 31, world: 98), id => id == 99 ? "Cactuar" : null));
        Assert.Null(PaissaFeed.Read("""{"type": "ping"}""", _ => "Cactuar"));
    }

    [Fact]
    public void APlacardViewUpdatesTheLoadedCountAtOnce()
    {
        var worlds = Loaded();
        var placard = new PlacardInfo(ResidentialDistrict.LavenderBeds, 9, 33, PlotSize.Large, 47500000, true, true) { Participants = 15 };

        var plot = PaissaFeed.ApplyPlacard(worlds, "adamantoise", placard, Now.AddMinutes(3))!;

        Assert.Same(worlds[0].Plots[0], plot);
        Assert.Equal(15, plot.Entries);
        Assert.Equal(Now.AddMinutes(3), plot.LastUpdated);
    }

    [Fact]
    public void APlacardCountMarksAStaleUnavailablePlotAsTakingEntries()
    {
        // PaissaDB still has the phase from the last scan ("unavailable" until the previous cycle ended).
        var worlds = Loaded();
        var stale = worlds[0].Plots[0];
        stale.Phase = LottoPhase.Unavailable;
        stale.Entries = null;
        stale.PhaseUntil = Now.AddDays(-2);
        var closes = Now.AddDays(3);
        var placard = new PlacardInfo(ResidentialDistrict.LavenderBeds, 9, 33, PlotSize.Large, 47500000, true, true) { Participants = 7 };

        var plot = PaissaFeed.ApplyPlacard(worlds, "Adamantoise", placard, Now, closes)!;

        Assert.Equal(7, plot.Entries);
        Assert.Equal(LottoPhase.Entry, plot.Phase);
        Assert.Equal(closes, plot.PhaseUntil);
    }

    [Fact]
    public void APlacardCountKeepsAnEntryPlotsOwnPhaseEnd()
    {
        var worlds = Loaded();
        var until = Now.AddDays(2);
        worlds[0].Plots[0].PhaseUntil = until;
        var placard = new PlacardInfo(ResidentialDistrict.LavenderBeds, 9, 33, PlotSize.Large, 47500000, true, true) { Participants = 15 };

        var plot = PaissaFeed.ApplyPlacard(worlds, "Adamantoise", placard, Now, Now.AddDays(9))!;

        Assert.Equal(LottoPhase.Entry, plot.Phase);
        Assert.Equal(until, plot.PhaseUntil);
    }

    [Fact]
    public void APlacardCountReplacesAnEntryPhaseFromAnEarlierLottery()
    {
        var worlds = Loaded();
        worlds[0].Plots[0].PhaseUntil = Now.AddDays(-7);
        var closes = Now.AddDays(3);
        var placard = new PlacardInfo(ResidentialDistrict.LavenderBeds, 9, 33, PlotSize.Large, 47500000, true, true) { Participants = 3 };

        var plot = PaissaFeed.ApplyPlacard(worlds, "Adamantoise", placard, Now, closes)!;

        Assert.Equal(3, plot.Entries);
        Assert.Equal(closes, plot.PhaseUntil);
    }

    [Fact]
    public void APlacardWithoutACountOrElsewhereChangesNothing()
    {
        var worlds = Loaded();
        var noCount = new PlacardInfo(ResidentialDistrict.LavenderBeds, 9, 33, PlotSize.Large, 47500000, true, true);
        var otherPlot = noCount with { Plot = 34, Participants = 4 };

        Assert.Null(PaissaFeed.ApplyPlacard(worlds, "Adamantoise", noCount, Now));
        Assert.Null(PaissaFeed.ApplyPlacard(worlds, "Adamantoise", otherPlot, Now));
        Assert.Null(PaissaFeed.ApplyPlacard(worlds, "Cactuar", noCount with { Participants = 4 }, Now));
        Assert.Equal(12, worlds[0].Plots[0].Entries);
    }

    // Audit F-05: valid JSON that isn't a message object threw InvalidOperationException, which nothing caught.
    [Theory]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("\"plot_update\"")]
    [InlineData("{\"type\": 5, \"data\": []}")]
    [InlineData("not json")]
    public void Messages_that_are_not_plot_changes_are_ignored_without_throwing(string json)
    {
        var worlds = Loaded();

        Assert.Null(PaissaFeed.Apply(worlds, json, Watched, Now));
        Assert.Null(PaissaFeed.Read(json, Watched));
        Assert.Equal(12, worlds[0].Plots[0].Entries);
    }

    [Theory]
    [InlineData("\"last_updated_time\": 1765100000", "\"last_updated_time\": 1e300")]
    [InlineData("\"first_seen_time\": 1764000000", "\"first_seen_time\": -1e300")]
    [InlineData("\"lotto_phase_until\": 1765400000", "\"lotto_phase_until\": 9223372036854775807")]
    public void A_time_out_of_range_skips_the_plot_without_throwing(string field, string bad)
    {
        var worlds = Loaded();
        var json = Event("plot_update", 32, 30).Replace(field, bad, StringComparison.Ordinal);
        Assert.NotEqual(Event("plot_update", 32, 30), json);

        Assert.Null(PaissaFeed.Apply(worlds, json, Watched, Now));
        Assert.Null(PaissaFeed.Read(json, Watched));
        Assert.Equal(12, worlds[0].Plots[0].Entries);

        // The next good message still applies.
        Assert.NotNull(PaissaFeed.Apply(worlds, Event("plot_update", 32, 31), Watched, Now));
        Assert.Equal(31, worlds[0].Plots[0].Entries);
    }

    [Fact]
    public void A_world_with_one_bad_plot_keeps_the_others()
    {
        var bad = World.Replace("\"open_plots\": [", "\"open_plots\": [{\"world_id\": 73, \"district_id\": 340, \"ward_number\": 1, \"plot_number\": 1, \"size\": 0, \"price\": 1, \"last_updated_time\": 1e300, \"first_seen_time\": 0, \"purchase_system\": 7},", StringComparison.Ordinal);
        Assert.NotEqual(World, bad);

        var world = PaissaMapping.ToLive(PaissaJson.ParseWorld(bad), Now);

        Assert.Equal((9, 33), (Assert.Single(world.Plots).Ward, world.Plots[0].Plot));
    }
}
