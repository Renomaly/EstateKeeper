namespace EstateKeeper.Run.Tests;

/// <summary>What first-time setup leaves off for want of a house or an entry comes on with the first one.</summary>
public sealed class LateAlertsTests
{
    [Fact]
    public void Demolition_warnings_come_on_with_the_first_house()
    {
        var config = new Configuration { DemolitionWarnings = false, WarnFromFirstHouse = true };
        Assert.Null(config.TurnOnWhatIsNeeded(house: false, entered: true));
        Assert.False(config.DemolitionWarnings);

        Assert.Contains("Demolition warnings are on", config.TurnOnWhatIsNeeded(house: true, entered: false), StringComparison.Ordinal);
        Assert.True(config.DemolitionWarnings);
        Assert.True(config.DemolitionWarn30);

        // Turned off by the player after that, they stay off.
        config.DemolitionWarnings = false;
        Assert.Null(config.TurnOnWhatIsNeeded(house: true, entered: false));
        Assert.False(config.DemolitionWarnings);
    }

    [Fact]
    public void Reminders_of_an_entry_come_on_with_the_first_one()
    {
        var config = new Configuration
        {
            AlertEntryCloseDay = false,
            AlertEntryCloseHour = false,
            AlertResultsOpen = false,
            AlertResultsCloseDay = false,
            AlertResultsCloseHour = false,
            AlertUnclaimedWin = false,
            AlertUncollectedRefund = false,
            RemindFromFirstEntry = true,
        };
        Assert.Null(config.TurnOnWhatIsNeeded(house: true, entered: false));
        Assert.NotNull(config.TurnOnWhatIsNeeded(house: false, entered: true));
        Assert.True(config is { AlertResultsOpen: true, AlertUnclaimedWin: true, AlertUncollectedRefund: true, AlertEntryCloseDay: false });
    }

    [Fact]
    public void Nothing_comes_on_that_setup_did_not_leave_off()
    {
        var config = new Configuration { DemolitionWarnings = false, AlertUnclaimedWin = false };
        Assert.Null(config.TurnOnWhatIsNeeded(house: true, entered: true));
        Assert.False(config.DemolitionWarnings);
        Assert.False(config.AlertUnclaimedWin);
    }
}
