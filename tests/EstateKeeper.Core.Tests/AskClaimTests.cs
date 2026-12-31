using EstateKeeper.Core.Asking;

namespace EstateKeeper.Core.Tests;

/// <summary>Which questions EstateKeeper takes when another plugin shares Caretaker with it.</summary>
public class AskClaimTests
{
    private static readonly QuestionReader Reader = new(new AskNames([new AskCrop(1, "Thavnairian Onion", true)], []));

    [Theory]
    [InlineData("Which plot has the best odds?", CaretakerClaim.Sure)]
    [InlineData("When does the lottery end?", CaretakerClaim.Sure)]
    [InlineData("What's ready to harvest?", CaretakerClaim.Sure)]
    [InlineData("Hello!", CaretakerClaim.Himself)]
    [InlineData("How are you?", CaretakerClaim.Himself)]
    [InlineData("bigger", CaretakerClaim.Himself)]
    [InlineData("What should I do now?", CaretakerClaim.Everyone)]
    [InlineData("What can you do?", CaretakerClaim.Everyone)]
    [InlineData("How much is a Fenrir Horn?", CaretakerClaim.Maybe)]
    [InlineData("Open the settings", CaretakerClaim.Maybe)]
    [InlineData("What are my reminders?", CaretakerClaim.Maybe)]
    [InlineData("Cancel my reminder", CaretakerClaim.Maybe)]
    public void Says_whether_a_question_is_its_own(string words, CaretakerClaim claim) => Assert.Equal(claim, AskClaim.Of(Reader.Read(words)));

    [Theory]
    [InlineData("Where do I get the Fenrir mount?")]
    [InlineData("Which minions am I missing?")]
    [InlineData("Can I make my friends' names pink?")]
    public void Leaves_what_other_plugins_know_to_them(string words) =>
        Assert.True(AskClaim.Of(Reader.Read(words)) is CaretakerClaim.No or CaretakerClaim.Maybe, $"{Reader.Read(words).Topic}");

    [Fact]
    public void What_goes_on_from_the_last_question_is_its_own_only_then()
    {
        var before = Reader.Read("Show me medium plots");
        Assert.Equal(CaretakerClaim.Follows, AskClaim.Of(Reader.Read("Only small", before)));
    }
}
