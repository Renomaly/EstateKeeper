using System.Text.Json;
using Xunit;

namespace EstateKeeper.Run.Tests;

/// <summary>Table and Split are one list, and whoever had either of them lands on it.</summary>
public class PlotsLayoutTests
{
    [Theory]
    [InlineData(null, false, PlotsView.Table)]
    [InlineData(null, true, PlotsView.Comfortable)]
    [InlineData(PlotsView.Table, false, PlotsView.Table)]
    [InlineData(PlotsView.Split, false, PlotsView.Table)]
    [InlineData(PlotsView.Split, true, PlotsView.Table)]
    [InlineData(PlotsView.Comfortable, false, PlotsView.Comfortable)]
    public void ASavedLayoutShowsAsTheListOrAsCards(PlotsView? saved, bool cardsInOlderSettings, PlotsView shown)
    {
        var settings = new Configuration { PlotsView = saved, PlotsAsCards = cardsInOlderSettings };
        Assert.Equal(shown, settings.PlotsShownAs);

        // What was saved stays, for an older version.
        Assert.Equal(saved, settings.PlotsView);
        Assert.DoesNotContain(nameof(Configuration.PlotsShownAs), JsonSerializer.Serialize(settings), StringComparison.Ordinal);
    }

    [Fact]
    public void TheLayoutsKeepTheirSavedNumbers() =>
        Assert.Equal([(PlotsView.Table, 0), (PlotsView.Comfortable, 1), (PlotsView.Split, 2)], Enum.GetValues<PlotsView>().Select(v => (v, (int)v)));
}
