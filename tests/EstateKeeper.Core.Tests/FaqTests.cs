using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>The answers Caretaker has ready for what players often ask.</summary>
public class FaqTests
{
    private static readonly CropNames Names = new(c => c.Id == 50 ? "Thavnairian Onion" : $"Crop {c.Id}", c => c.Id == 50 ? "Thavnairian Onions" : $"Crops {c.Id}", c => c.Id == 50 ? "Thavnairian Onion Seeds" : $"Seeds {c.Id}");

    private static readonly IReadOnlyList<FaqLine> Gardening = Faq.Gardening(Names);

    [Theory]
    [InlineData("How do I plant something?", "Plant Seeds")]
    [InlineData("How do I start gardening?", "once a day")]
    [InlineData("how does gardening work", "once a day")]
    [InlineData("Which soil should I use?", "depends on what you want")]
    [InlineData("what's the best soil", "depends on what you want")]
    [InlineData("does soil matter", "depends on what you want")]
    [InlineData("what is the difference between thanalan and shroud topsoil", "up to twice as many")]
    [InlineData("What does fertiliser do?", "1% off")]
    [InlineData("whats the point of fertilizer", "1% off")]
    [InlineData("is fish meal worth it", "five days or more")]
    [InlineData("How often can I use fishmeal?", "Once an hour")]
    [InlineData("does fertilizer stack", "Once an hour")]
    [InlineData("How many patches can I have in a medium house?", "medium house has room")]
    [InlineData("how many pots can i have in a large house", "large house has room")]
    [InlineData("where can i buy a garden patch", "Housing Merchant")]
    [InlineData("how much is a deluxe garden patch", "48,000 gil")]
    [InlineData("how many beds does an oblong patch have", "six beds")]
    [InlineData("Can I garden in an apartment?", "Yes, in flowerpots")]
    [InlineData("what can i grow in a flowerpot", "flowers for your vases")]
    [InlineData("Why did my plants die?", "too long without water")]
    [InlineData("how often do i need to water", "Once a day is always enough")]
    [InlineData("can a friend water my plants", "Yes, anyone")]
    [InlineData("Can friends water my garden?", "Yes, anyone")]
    [InlineData("Can a friend water my garden?", "Yes, anyone")]
    [InlineData("Can friends water my crops?", "Yes, anyone")]
    [InlineData("can my friends water my plants for me", "Yes, anyone")]
    [InlineData("Can someone else water my garden?", "Yes, anyone")]
    [InlineData("can anyone water my crops", "Yes, anyone")]
    [InlineData("can others water my garden", "Yes, anyone")]
    [InlineData("can strangers water my plants", "Yes, anyone")]
    [InlineData("can my fc water my garden", "Yes, anyone")]
    [InlineData("can i water someone else's garden", "Yes, anyone")]
    [InlineData("can i water my friend's crops", "Yes, anyone")]
    [InlineData("how do i water my garden", "Tend Crop")]
    [InlineData("How do I water?", "Tend Crop")]
    [InlineData("can i water my crops", "Tend Crop")]
    [InlineData("can other people steal my crops", "only water")]
    [InlineData("why is my crop purple", "It's wilting")]
    [InlineData("is gardening worth it", "It can be!")]
    [InlineData("how do flowerpots work", "stands indoors")]
    [InlineData("how do i move my garden patch", "outdoor storeroom")]
    [InlineData("why isnt my crop growing", "once an hour")]
    [InlineData("How does crossbreeding work?", "side by side")]
    [InlineData("why did i not get a new seed", "takes some luck")]
    [InlineData("does watering make plants grow faster", "No. Water only")]
    [InlineData("where do i get grade 3 thanalan topsoil", "Miners gather")]
    [InlineData("how do i remove a dead plant", "Remove Crop")]
    [InlineData("does fertiliser help crossbreeding", "only makes a crop ready sooner")]
    public void AQuestionAboutGardeningGetsItsAnswer(string question, string says) => Says(question, says, Gardening);

    [Theory]
    [InlineData("How does the housing lottery work?", "at its placard")]
    [InlineData("Can I enter twice?", "one plot")]
    [InlineData("can my alt enter too", "one plot")]
    [InlineData("Do I get my gil back if I lose?", "90 days")]
    [InlineData("what if i lose", "90 days")]
    [InlineData("How do I enter the lottery?", "click its placard")]
    [InlineData("How long do I have to claim my plot?", "half of your deposit")]
    [InlineData("what do i do if i win", "half of your deposit")]
    [InlineData("What level do I need to be to buy a house?", "level 50")]
    [InlineData("can my free company enter the lottery", "rank 6")]
    [InlineData("can i cancel my bid", "can't be taken back")]
    [InlineData("what happens if nobody wins", "for sale again")]
    [InlineData("how does demolition work", "45 days")]
    public void AQuestionAboutTheLotteryGetsItsAnswer(string question, string says) => Says(question, says, Faq.Lottery);

    [Theory]
    [InlineData("Who made you?", "Renomaly")]
    [InlineData("are you an ai", "assistant")]
    [InlineData("do you share my data?", "stays on this computer")]
    [InlineData("where do the plots come from", "PaissaDB")]
    [InlineData("why is there no count for this plot", "Nobody with PaissaHouse")]
    public void AQuestionAboutEstateKeeperGetsItsAnswer(string question, string says) => Says(question, says, Faq.EstateKeeper);

    [Theory]
    [InlineData("what's the weather like")]
    [InlineData("how do i beat the last boss")]
    [InlineData("tell me a joke")]
    [InlineData("when is the next patch of the game")]
    public void AnotherQuestionGetsNone(string question) => Assert.Null(Faq.Of(question, [.. Gardening, .. Faq.Lottery, .. Faq.EstateKeeper]));

    [Fact]
    public void EveryWayToAskFindsItsOwnAnswer()
    {
        foreach (var lines in new[] { Gardening, Faq.Lottery, Faq.EstateKeeper })
        {
            Assert.All(lines.SelectMany(l => l.Asks.Select(a => (l, a))), l => Assert.Same(l.l, Faq.Of(l.a, lines)));
        }
    }

    [Fact]
    public void WhatItSuggestsNextIsUnderstood()
    {
        var reader = new QuestionReader(new AskNames([new(50, "Thavnairian Onion", true)], []));
        FaqLine[] all = [.. Gardening, .. Faq.Lottery, .. Faq.EstateKeeper];
        foreach (var next in all.SelectMany(l => l.Then).Distinct().Where(n => Faq.Literally(n, all) is null))
        {
            var topic = reader.Read(next).Topic;
            Assert.True(topic is not (AskTopic.Unknown or AskTopic.Foreign), $"\"{next}\" isn't understood.");
            Assert.True(topic is not (AskTopic.GardenHow or AskTopic.LotteryHow) || Faq.Of(next, all) is not null, $"\"{next}\" has no answer.");
        }
    }

    [Fact]
    public void EveryPartOfTheLotteryHasAnAnswer() => Assert.Equal(Enum.GetValues<LotteryPart>().Order(), Faq.Lottery.Select(l => l.Part).OfType<LotteryPart>().Order());

    [Fact]
    public void TheWordsKeepToTheStyle()
    {
        foreach (var line in new[] { Gardening, Faq.Lottery, Faq.EstateKeeper }.SelectMany(l => l))
        {
            var said = Speech.Of(line.Says);
            Assert.DoesNotContain('—', said.Text);
            Assert.DoesNotContain('*', said.Text);
            Assert.EndsWith(".", said.Text, StringComparison.Ordinal);
            Assert.InRange(said.Text.Length, 20, 260);
        }
    }

    private static void Says(string question, string says, IReadOnlyList<FaqLine> lines)
    {
        var line = Faq.Of(question, lines);
        Assert.True(line is not null, $"\"{question}\" has no answer.");
        Assert.Contains(says, Speech.Of(line.Says).Text, StringComparison.Ordinal);
    }
}
