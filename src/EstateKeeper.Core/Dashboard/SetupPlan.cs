namespace EstateKeeper.Core.Dashboard;

/// <summary>What the player told the first-time setup wizard. Any combination can be true.</summary>
/// <param name="LookingForHouse">Looking for a house (entering lotteries or buying).</param>
/// <param name="OwnsHouse">Already owns a personal house.</param>
/// <param name="ManagesFcHouse">Manages, or helps look after, a Free Company house.</param>
/// <param name="Relocating">Owns a home and wants to move to a different plot.</param>
/// <param name="Decorating">Is decorating a home, or planning a design for one they may not have yet.</param>
/// <param name="Opens">Where the window opens from now on.</param>
/// <param name="KnownHouse">EstateKeeper has already found a house of theirs, whatever they answered.</param>
/// <param name="KnownApartment">EstateKeeper has already found an apartment of theirs.</param>
public sealed record SetupAnswers(bool LookingForHouse, bool OwnsHouse, bool ManagesFcHouse, bool Relocating, bool Decorating = false, OpensAt Opens = OpensAt.WhereILeftOff, bool KnownHouse = false, bool KnownApartment = false)
{
    /// <summary>Gets a value indicating whether the player is after a new plot (looking or relocating).</summary>
    public bool WantsAPlot => LookingForHouse || Relocating;

    /// <summary>Gets a value indicating whether the player has a house that can be demolished.</summary>
    public bool HasAHouse => OwnsHouse || ManagesFcHouse || Relocating;

    /// <summary>Gets a value indicating whether visitor notifications are offered: only to someone with a house or an apartment.</summary>
    public bool OffersVisitors => HasAHouse || KnownHouse || KnownApartment;

    /// <summary>Gets a value indicating whether anything was chosen.</summary>
    public bool Any => LookingForHouse || OwnsHouse || ManagesFcHouse || Relocating || Decorating;
}

/// <summary>Which alerts the wizard turns on or off. Settings not listed here are left as they are.</summary>
/// <param name="LotteryReminders">Entry period closing, results and claim deadlines, uncollected refunds.</param>
/// <param name="EntryPeriodBegins">A heads-up when a new entry period opens.</param>
/// <param name="WatchedPlotOpens">When a watched plot goes up for sale.</param>
/// <param name="FavourableOpportunity">When a watched plot becomes a good opportunity.</param>
/// <param name="DemolitionWarnings">Auto-demolition warnings.</param>
/// <param name="PriceDrops">When a furnishing still to buy gets cheaper. Only ever turned on: it's left as it is for those who aren't decorating.</param>
public sealed record SetupAlerts(bool LotteryReminders, bool EntryPeriodBegins, bool WatchedPlotOpens, bool FavourableOpportunity, bool DemolitionWarnings, bool PriceDrops = false);

/// <summary>What the wizard sets up from the answers.</summary>
/// <param name="Start">The page to start on: where the window opens from now on, or the one that suits the answers best.</param>
/// <param name="Alerts">The alerts to turn on or off.</param>
/// <param name="Summary">What it sets up, in plain words, for the player to look over.</param>
public sealed record SetupPlan(
    MainTab Start,
    SetupAlerts Alerts,
    IReadOnlyList<string> Summary)
{
    /// <summary>Works out the setup for a player's answers. With no answers, sets up for someone looking for a house.</summary>
    public static SetupPlan For(SetupAnswers answers)
    {
        ArgumentNullException.ThrowIfNull(answers);
        if (!answers.Any)
        {
            answers = answers with { LookingForHouse = true };
        }

        var wants = answers.WantsAPlot;
        var owns = answers.HasAHouse;

        var alerts = new SetupAlerts(
            LotteryReminders: wants,
            EntryPeriodBegins: wants,
            WatchedPlotOpens: wants,
            FavourableOpportunity: wants,
            DemolitionWarnings: owns,
            PriceDrops: answers.Decorating);

        var summary = new List<string>();
        if (wants)
        {
            summary.Add("House Hunt: your goals, the best plot for each of your characters, and your lottery entries" + (answers.LookingForHouse ? ", with the plots you watch." : "."));
        }

        if (owns)
        {
            summary.Add(answers.ManagesFcHouse && !answers.OwnsHouse
                ? "Homes: your Free Company house and its demolition timer."
                : "Homes: your houses and their demolition timers.");
            summary.Add("Alerts: auto-demolition warnings at 30, 40 and 44 days without a visit, and the game's own notice when it appears.");
        }

        if (answers.Decorating)
        {
            summary.Add($"{(owns ? "Also in Homes" : "Homes")}: your decorating projects, layouts from Re:MakePlace and every furnishing to browse.");
            summary.Add("Alerts: when a furnishing you still need gets cheaper.");
        }

        if (wants)
        {
            summary.Add("Alerts: when entry periods open and close, results and claim deadlines, refunds to collect, and when a watched plot opens or becomes a good opportunity.");
        }

        // What it turns off is said too, and that a search the player saved still speaks up (DalamudQA on PR 127, 2026-12-24).
        if (!wants || !owns)
        {
            // A home EstateKeeper knows of isn't denied, even when the player didn't tick it (DalamudQA on PR 148, 2026-12-26).
            var why = answers.KnownHouse ? "you didn't say that you own a house"
                : answers.KnownApartment ? "apartments are never demolished"
                : wants ? "you don't have a house yet"
                : "don't have a house yet";
            var off = wants ? $"Demolition warnings are off, since {why}."
                : owns ? "Lottery alerts are off, since you're not after a plot."
                : $"Lottery alerts and demolition warnings are off, since you're not after a plot and {why}.";
            var when = wants ? answers.KnownHouse ? "Settings › Notifications can turn them on." : answers.KnownApartment ? "They come on when you get a house." : "They come on when you get one."
                : owns ? "Reminders of a result, a claim and a refund come on when you enter for one."
                : answers.KnownHouse ? "Reminders of a result, a claim and a refund come on when you enter for a plot, and Settings › Notifications can turn on the warnings."
                : "What you need comes on when you enter for a plot or get a house.";
            summary.Add($"{off} {when}{(wants ? string.Empty : " A plot search you save can still alert you.")}");
        }

        if (answers.ManagesFcHouse)
        {
            summary.Add("Any of your characters in the company count as visits to its house. Log in on each one once so EstateKeeper knows who's a member.");
        }

        if (answers.Relocating)
        {
            summary.Add("For your move, House Hunt compares plots with your current home and counts the relocation refund.");
        }

        summary.Add(answers.Opens == OpensAt.WhereILeftOff
            ? "The window opens on the page you had open last."
            : $"The window opens at {Places.Name(Places.Of(Places.OpensOn(answers.Opens, [])))}.");
        var start = answers.Opens == OpensAt.WhereILeftOff ? wants ? MainTab.Overview : MainTab.Estates : Places.OpensOn(answers.Opens, []);
        return new SetupPlan(start, alerts, summary);
    }
}
