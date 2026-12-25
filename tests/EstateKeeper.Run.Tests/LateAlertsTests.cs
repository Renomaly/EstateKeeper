namespace EstateKeeper.Run.Tests;

/// <summary>What first-time setup leaves off for want of a house or an entry comes on with the first one.</summary>
public sealed class LateAlertsTests
{
    [Fact]
    public void Demolition_warnings_come_on_with_the_first_house()
    {
        var config = new Configuration { DemolitionWarnings = false, WarnFromFirstHouse = true };
        Assert.Equal((false, false), config.TurnOnWhatIsNeeded(house: false, entered: true));
        Assert.False(config.DemolitionWarnings);

        Assert.Equal((true, false), config.TurnOnWhatIsNeeded(house: true, entered: false));
        Assert.True(config.DemolitionWarnings);
        Assert.True(config.DemolitionWarn30);

        // Turned off by the player after that, they stay off.
        config.DemolitionWarnings = false;
        config.WaitForWhatIsOff(house: false, entered: false);
        Assert.Equal((false, false), config.TurnOnWhatIsNeeded(house: true, entered: false));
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
        Assert.Equal((false, false), config.TurnOnWhatIsNeeded(house: true, entered: false));
        Assert.Equal((false, true), config.TurnOnWhatIsNeeded(house: false, entered: true));
        Assert.True(config is { AlertResultsOpen: true, AlertUnclaimedWin: true, AlertUncollectedRefund: true, AlertEntryCloseDay: false });
    }

    [Fact]
    public void Nothing_comes_on_that_setup_did_not_leave_off()
    {
        var config = new Configuration { DemolitionWarnings = false, AlertUnclaimedWin = false };
        Assert.Equal((false, false), config.TurnOnWhatIsNeeded(house: true, entered: true));
        Assert.False(config.DemolitionWarnings);
        Assert.False(config.AlertUnclaimedWin);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void Who_went_through_setup_before_waits_for_a_first_house_too(bool setup, bool house, bool waits)
    {
        // Who has a house and no warnings may have turned them off themselves.
        var config = new Configuration { SetupDone = setup, DemolitionWarnings = false };
        config.WaitForWhatIsOff(house, entered: true);
        Assert.Equal(setup ? waits : null, config.WarnFromFirstHouse);
        Assert.Equal((waits, false), config.TurnOnWhatIsNeeded(house: true, entered: true));
        Assert.Equal(waits, config.DemolitionWarnings);
    }
}
