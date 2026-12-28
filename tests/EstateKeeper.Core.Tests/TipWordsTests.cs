using EstateKeeper.Core.Asking;

namespace EstateKeeper.Core.Tests;

/// <summary>What Caretaker says when it's dropped on something with a tooltip.</summary>
public class TipWordsTests
{
    [Theory]
    [InlineData("Likely 25 to 50%\n1 to 3 entries expected at close\nA rough estimate, little data so far", "This is your chance to win the plot. It's likely 25 to 50%. I expect 1 to 3 entries by the time it closes. The wave before it means that I can only guess so far, as few entries have been counted.")]
    [InlineData("Likely 25 to 50%\n1 to 3 entries expected at close", "This is your chance to win the plot. It's likely 25 to 50%. I expect 1 to 3 entries by the time it closes.")]
    [InlineData("A rough estimate, little data so far", "This is your chance to win the plot. The wave before it means that I can only guess so far, as few entries have been counted.")]
    [InlineData("Goal match\nFits your goal: A house for Ren", "Goal match means that this plot fits a goal you've set. Fits your goal: A house for Ren.")]
    [InlineData("Low competition\nFewer entries expected than for other plots of its size and buyers.", "Low competition means that fewer players are likely to enter here than for other plots like it.")]
    [InlineData("Personal only", "Only players can buy this plot, not Free Companies.")]
    [InlineData("Add to watchlist", "A click here does this: Add to watchlist.")]
    [InlineData("Mini window, for while you play", "This opens my mini window, a small one for while you play.")]
    [InlineData("Presets", "This is Presets.")]
    [InlineData("Click to copy the address.", "Click to copy the address.")]
    [InlineData("Sorted by lowest current competition\nCounts can be hours old.", "Sorted by lowest current competition\nCounts can be hours old.")]
    [InlineData("What *this* is", "This is What ·this· is.")]
    [InlineData("", "")]
    public void ATooltipBecomesASentence(string tip, string says) => Assert.Equal(says, Speech.Of(TipWords.Of(tip)).Text);

    [Fact]
    public void ATitleStandsOut()
    {
        var says = Speech.Of(TipWords.Of("Dearer worlds\nWhat a trip there has to save."));
        Assert.Equal("Dearer worlds", says.Text.Substring(says.Marks[0].Start, says.Marks[0].Length));
    }
}
