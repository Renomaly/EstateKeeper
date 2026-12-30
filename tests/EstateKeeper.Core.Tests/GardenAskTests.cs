using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>Which questions are about gardens. A build that goes without Gardening says that it doesn't know about those.</summary>
public class GardenAskTests
{
    private static readonly CropNames Names = new(c => c.Id == 50 ? "Thavnairian Onion" : $"Crop {c.Id}", c => c.Id == 50 ? "Thavnairian Onions" : $"Crops {c.Id}", c => c.Id == 50 ? "Thavnairian Onion Seeds" : $"Seeds {c.Id}");

    [Theory]
    [InlineData("What's ready to harvest?")]
    [InlineData("which beds need watering")]
    [InlineData("What did I plant?")]
    [InlineData("I want 10 Thavnairian Onions")]
    [InlineData("what can i cross with figs")]
    [InlineData("How does crossbreeding work?")]
    [InlineData("What do the grades mean?")]
    [InlineData("What do I need to do in my garden today")]
    [InlineData("Remind me when my onions are ready")]
    [InlineData("remind me to water my garden")]
    [InlineData("Why do my onions take so long?")]
    [InlineData("What if I fertilise more?")]
    [InlineData("what if i dont water my plants")]
    [InlineData("What if I buy the onions instead?")]
    [InlineData("open the guide")]
    [InlineData("show me the research page")]
    [InlineData("disable the garden button")]
    [InlineData("What can I grow with the seeds I already have?")]
    [InlineData("Can I grow this in an apartment?")]
    [InlineData("What's the cheapest way to grow this?")]
    [InlineData("How do I start a growing plan?")]
    public void AQuestionAboutGardensIsOne(string question) => Assert.True(Is(question));

    [Theory]
    [InlineData("What should I do now?")]
    [InlineData("What changed while I was away?")]
    [InlineData("Which plot has the best odds?")]
    [InlineData("small houses in lavender beds under 4 million")]
    [InlineData("when do i need to visit my house")]
    [InlineData("What if I go on holiday?")]
    [InlineData("What if I'm away for two weeks?")]
    [InlineData("Remind me when entries close")]
    [InlineData("Remind me in two hours to water my garden")]
    [InlineData("Why are my chances so low?")]
    [InlineData("Put 10 Grade 3 Thanalan Topsoil on my list")]
    [InlineData("turn off the sounds")]
    [InlineData("open the settings")]
    [InlineData("hello")]
    [InlineData("what's the weather like")]
    [InlineData("How much gil is tied up in the lottery?")]
    [InlineData("What chores do I have left?")]
    [InlineData("How do I import a housing layout?")]
    [InlineData("Why is this plot orange?")]
    [InlineData("whm")]
    [InlineData("bigger")]
    public void AnotherQuestionIsNot(string question) => Assert.False(Is(question));

    [Fact]
    public void WhatPlayersOftenAskAboutGardeningIsAboutGardensAndTheRestIsNot()
    {
        Assert.Equal(["What if I go on holiday?"], Faq.Gardening(Names).Select(l => l.Question).Where(q => !Is(q)));
        Assert.DoesNotContain(Faq.Lottery.Concat(Faq.EstateKeeper), l => Is(l.Question));
    }

    private static bool Is(string question) => GardenAsk.Is(QuestionReaderTests.Reader.Read(question), Names);
}
