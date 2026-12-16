namespace EstateKeeper.Core.Dashboard;

/// <summary>What the player told the first-time setup wizard. Any combination can be true.</summary>
/// <param name="LookingForHouse">Looking for a house (entering lotteries or buying).</param>
/// <param name="OwnsHouse">Already owns a personal house.</param>
/// <param name="ManagesFcHouse">Manages, or helps look after, a Free Company house.</param>
/// <param name="Relocating">Owns a home and wants to move to a different plot.</param>
public sealed record SetupAnswers(bool LookingForHouse, bool OwnsHouse, bool ManagesFcHouse, bool Relocating)
{
    /// <summary>Gets a value indicating whether the player is after a new plot (looking or relocating).</summary>
    public bool WantsAPlot => LookingForHouse || Relocating;

    /// <summary>Gets a value indicating whether the player has a house that can be demolished.</summary>
    public bool HasAHouse => OwnsHouse || ManagesFcHouse || Relocating;

    /// <summary>Gets a value indicating whether anything was chosen.</summary>
    public bool Any => LookingForHouse || OwnsHouse || ManagesFcHouse || Relocating;
}

/// <summary>Which alerts the wizard turns on or off. Settings not listed here are left as they are.</summary>
/// <param name="LotteryReminders">Entry period closing, results and claim deadlines, uncollected refunds.</param>
/// <param name="EntryPeriodBegins">A heads-up when a new entry period opens.</param>
/// <param name="WatchedPlotOpens">When a watched plot goes up for sale.</param>
/// <param name="FavourableOpportunity">When a watched plot becomes a good opportunity.</param>
/// <param name="DemolitionWarnings">Auto-demolition warnings.</param>
public sealed record SetupAlerts(bool LotteryReminders, bool EntryPeriodBegins, bool WatchedPlotOpens, bool FavourableOpportunity, bool DemolitionWarnings);

/// <summary>What the wizard sets up from the answers: the Overview's sections and order, and the alerts.</summary>
/// <param name="Order">Every dashboard section in display order.</param>
/// <param name="Shown">Whether each section shows.</param>
/// <param name="Alerts">The alerts to turn on or off.</param>
/// <param name="Summary">What was set up, in plain words, for the last page.</param>
/// <param name="SuggestGoal">Whether to suggest creating a housing goal next.</param>
public sealed record SetupPlan(
    IReadOnlyList<DashboardSection> Order,
    IReadOnlyDictionary<DashboardSection, bool> Shown,
    SetupAlerts Alerts,
    IReadOnlyList<string> Summary,
    bool SuggestGoal)
{
    /// <summary>Works out the setup for a player's answers. With no answers, sets up for someone looking for a house.</summary>
    public static SetupPlan For(SetupAnswers answers, bool hasGoal = false)
    {
        ArgumentNullException.ThrowIfNull(answers);
        if (!answers.Any)
        {
            answers = answers with { LookingForHouse = true };
        }

        var wants = answers.WantsAPlot;
        var owns = answers.HasAHouse;

        // Settled owners see their houses first; anyone after a plot sees goals and the best opportunity first.
        List<DashboardSection> order = wants
            ? [DashboardSection.Attention, DashboardSection.Goals, DashboardSection.Opportunity, DashboardSection.Entries, DashboardSection.Estates, DashboardSection.Watchlist, DashboardSection.Plots, DashboardSection.Characters]
            : [DashboardSection.Attention, DashboardSection.Estates, DashboardSection.Goals, DashboardSection.Opportunity, DashboardSection.Entries, DashboardSection.Watchlist, DashboardSection.Plots, DashboardSection.Characters];

        var shown = new Dictionary<DashboardSection, bool>
        {
            [DashboardSection.Attention] = true,
            [DashboardSection.Estates] = owns,
            [DashboardSection.Goals] = wants || hasGoal,
            [DashboardSection.Opportunity] = wants,
            [DashboardSection.Entries] = wants,
            [DashboardSection.Watchlist] = answers.LookingForHouse,
            [DashboardSection.Plots] = false,
            [DashboardSection.Characters] = false,
        };

        var alerts = new SetupAlerts(
            LotteryReminders: wants,
            EntryPeriodBegins: wants,
            WatchedPlotOpens: wants,
            FavourableOpportunity: wants,
            DemolitionWarnings: owns);

        var summary = new List<string> { "Overview: what needs your attention comes first." };
        if (owns)
        {
            summary.Add(answers.ManagesFcHouse && !answers.OwnsHouse
                ? "Overview: your Free Company house and its demolition timer."
                : "Overview: your houses and their demolition timers.");
            summary.Add("Alerts: auto-demolition warnings at 30, 40 and 44 days without a visit, and the game's own notice when it appears.");
        }

        if (wants)
        {
            summary.Add("Overview: your housing goals, the best opportunity for you, and this period's lottery entries" + (answers.LookingForHouse ? ", plus your watchlist." : "."));
            summary.Add("Alerts: when entry periods open and close, results and claim deadlines, refunds to collect, and when a watched plot opens or becomes a good opportunity.");
        }
        else
        {
            summary.Add("Lottery alerts are off, since you're not after a plot. Turn them on any time in Settings › Notifications.");
        }

        if (answers.ManagesFcHouse)
        {
            summary.Add("Any of your characters in the company count as visits to its house. Log in on each one once so EstateKeeper knows who's a member.");
        }

        if (answers.Relocating)
        {
            summary.Add("For your move, the Planner can compare plots with your current home and the relocation refund.");
        }

        return new SetupPlan(order, shown, alerts, summary, SuggestGoal: wants && !hasGoal);
    }
}
