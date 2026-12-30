using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>What Caretaker says from the Guide.</summary>
public class GuideAnswerTests
{
    private static readonly CropNames Names = new(c => c.Id == 50 ? "Thavnairian Onion" : $"Crop {c.Id}", c => c.Id == 50 ? "Thavnairian Onions" : $"Crops {c.Id}", c => c.Id == 50 ? "Thavnairian Onion Seeds" : $"Seeds {c.Id}");

    [Theory]
    [InlineData("patches", "where can i buy a garden patch", "Housing Merchant")]
    [InlineData("patches", "how many beds does an oblong patch have", "6 beds")]
    [InlineData("patches", "how much is a deluxe garden patch", "48,000 gil")]
    [InlineData("patches", "How many patches can I have in a medium house?", "2 patches")]
    [InlineData("watering", "can a friend water my plants", "Anyone can water")]
    [InlineData("watering", "why is my crop purple", "wilting")]
    [InlineData("watering", "Why did my plants die?", "Remove it")]
    [InlineData("flowerpots", "what can i grow in a flowerpot", "flowers for your vases")]
    [InlineData("flowerpots", "Can I garden in an apartment?", "Apartment")]
    [InlineData("fertiliser", "What does fertiliser do?", "1% off")]
    [InlineData("fertiliser", "How often can I use fishmeal?", "one an hour")]
    [InlineData("fertiliser", "how much does fish meal cost", "21 gil")]
    [InlineData("soils", "what is the difference between thanalan and shroud topsoil", "Topsoil")]
    [InlineData("crossbreeding", "How does crossbreeding work?", "side by side")]
    [InlineData("first", "How do I start gardening?", "Gardening means")]
    public void AQuestionGetsTheLineThatAnswersIt(string topic, string question, string says)
    {
        var answer = GuideAnswer.Of(GuideTopics.All(Names, 60_000).First(t => t.Name == topic), question);
        Assert.Contains(says, Speech.Of(answer.Words).Text, StringComparison.Ordinal);
    }
}
