namespace EstateKeeper.Core.Asking;

/// <summary>Says whether a question to Caretaker is one for EstateKeeper, when another plugin with him runs too.</summary>
public static class AskClaim
{
    /// <summary>Gets what EstateKeeper says about a question.</summary>
    /// <param name="asked">The question, as EstateKeeper reads it.</param>
    /// <returns>Whether it's EstateKeeper's.</returns>
    public static CaretakerClaim Of(Asked asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        return asked.Topic switch
        {
            AskTopic.Hello or AskTopic.Thanks or AskTopic.Goodbye or AskTopic.WhoAreYou or AskTopic.Chat or AskTopic.Appearance or AskTopic.Resize or AskTopic.SwitchJob => CaretakerClaim.Himself,
            _ when asked.GoesOn => CaretakerClaim.Follows,
            AskTopic.WhatNow or AskTopic.Away or AskTopic.WhatCanYouDo or AskTopic.Tour => CaretakerClaim.Everyone,

            // A question that players often have, in nearly those words.
            _ when Faq.Literally(asked.Text, [.. Faq.EstateKeeper, .. Faq.Lottery]) is not null => CaretakerClaim.Sure,
            AskTopic.Foreign => CaretakerClaim.No,

            // These could be about anything: a mount has a price as well, and every plugin has settings.
            AskTopic.Unknown or AskTopic.Why or AskTopic.Setting or AskTopic.Open or AskTopic.Bug or AskTopic.HowTo or AskTopic.Colours or AskTopic.Symbols
                or AskTopic.Price or AskTopic.Owned or AskTopic.FromMerchant or AskTopic.WithRetainers or AskTopic.AddToList or AskTopic.DataCentres
                or AskTopic.Reminders or AskTopic.ForgetReminder => CaretakerClaim.Maybe,
            AskTopic.HowToGet or AskTopic.AboutCrop or AskTopic.Remind when asked.Crops.Count == 0 => CaretakerClaim.Maybe,
            AskTopic.Travel when asked is { Homes.Count: 0, Districts.Count: 0, PlotNumber: null } => CaretakerClaim.Maybe,
            _ => CaretakerClaim.Sure,
        };
    }
}
