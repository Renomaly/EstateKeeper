using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Asking;

/// <summary>Tells which questions are about gardens. A build that goes without Gardening has no answer to those.</summary>
public static class GardenAsk
{
    /// <summary>Whether a question is about gardens, their plans or crops, and about nothing else.</summary>
    /// <param name="asked">The question.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static bool Is(Asked asked, CropNames names) => asked.Topic switch
    {
        AskTopic.Why => OfGardens(asked.About),
        AskTopic.WhatNow => asked.About == AskTopic.Growing,

        // "Remind me in two hours to water" needs only a clock.
        AskTopic.Remind => asked.When is null && (OfGardens(asked.About) || asked.Crops.Count > 0),
        AskTopic.WhatIf => asked.If is { Kind: SupposedKind.Fertilise or SupposedKind.NoWater or SupposedKind.BuyInstead },
        AskTopic.HowTo => asked.Guide == HelpGuide.Plan,
        AskTopic.Open => asked.Rest is "gardens" or "plans" or "research" or "guide",
        AskTopic.Setting => asked.Text.Contains("garden", StringComparison.OrdinalIgnoreCase),
        var topic => OfGardens(topic) || Faq.Literally(asked.Text, Faq.Gardening(names)) is not null,
    };

    private static bool OfGardens(AskTopic topic) => topic is AskTopic.Ready or AskTopic.Water or AskTopic.Growing or AskTopic.FreeBeds or AskTopic.Harvested or AskTopic.Plans
        or AskTopic.Supplies or AskTopic.CrossWith or AskTopic.HowToGet or AskTopic.AboutCrop or AskTopic.WorthGrowing or AskTopic.GardenHow or AskTopic.Grow
        or AskTopic.SeedsHeld or AskTopic.InApartment or AskTopic.CheapestGrow;
}
