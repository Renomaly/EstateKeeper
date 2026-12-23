using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>What is known about the plots for sale on a world, and the words, colours and icons it's shown with.</summary>
internal sealed partial class MainWindow
{
    private readonly Dictionary<string, (DateTimeOffset At, DateTimeOffset Fetched, int Revision, IReadOnlyList<Opportunity> List)> opportunityCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets a world's opportunities, rebuilt at most every 20 seconds or when its data changes.</summary>
    private IReadOnlyList<Opportunity> OpportunitiesOf(string world, DateTimeOffset now)
    {
        var data = plugin.Store.LiveWorld(world);
        if (data is null)
        {
            return [];
        }

        if (opportunityCache.TryGetValue(world, out var cached) && cached.Fetched == data.FetchedAt && cached.Revision == data.Revision && now - cached.At < TimeSpan.FromSeconds(20))
        {
            return cached.List;
        }

        var list = plugin.Store.Opportunities(world, now, plugin.Store.Profile(), live => OutlookOf(live, now));
        opportunityCache[world] = (now, data.FetchedAt, data.Revision, list);
        return list;
    }

    /// <summary>Gets the opportunity for one live plot, if its world has been loaded.</summary>
    private Opportunity? OpportunityOf(LivePlot live, DateTimeOffset now) =>
        OpportunitiesOf(live.World, now).FirstOrDefault(o => ReferenceEquals(o.Plot, live) || o.Plot.IsAt(live.World, live.District, live.Ward, live.Plot));

    private static Vector4 ToneColour(OpportunityTone tone) => tone switch
    {
        OpportunityTone.Good => Theme.Entry,
        OpportunityTone.Caution => Theme.Results,
        _ => Theme.Muted,
    };

    /// <summary>Text pushed to the right edge of the current column.</summary>
    private static void RightText(string text, Vector4 colour)
    {
        var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
        if (offset > 0)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
        }

        ImGui.TextColored(colour, text);
    }

    /// <summary>
    /// "last 3d ago" for a lottery plot that isn't in the current lottery (unconfirmed, expected or next cycle), from
    /// when PaissaDB last saw it; null otherwise. Every list uses it, so an unconfirmed plot never reads "No count yet" in one
    /// place and "Unconfirmed" in another.
    /// </summary>
    private string? LastSeenAge(LivePlot plot)
    {
        var now = DateTimeOffset.UtcNow;
        return plot.IsLottery && plugin.Store.Status(plot, now) is { InCurrentLottery: false, ObservedAt: { } seen } ? "last " + ShortAge(now - seen) : null;
    }

    /// <summary>"25m ago", "9h ago", "3d ago": always says "ago", so it can't be read as time left.</summary>
    private static string ShortAge(TimeSpan age) =>
        age.TotalHours < 1 ? $"{Math.Max(1, (int)age.TotalMinutes)}m ago"
        : age.TotalDays < 1 ? $"{(int)age.TotalHours}h ago"
        : $"{(int)age.TotalDays}d ago";

    /// <summary>The plot's one tag, in priority order (Renomaly 2026-12-11). Favourites on the watchlist count as dream plots.</summary>
    private PlotTag? TagOf(Opportunity o) =>
        PlotTags.Pick(
            o,
            plugin.Store.Watchlist.Find(o.Plot.World, ToPlacard(o.Plot))?.Want == Core.Watchlist.PlotWant.Favourite,
            MustHavesOf(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot).Missing.FirstOrDefault()?.Name);

    private static Vector4 TagColour(PlotTag tag) => tag.Kind switch
    {
        PlotTagKind.EntrySubmitted or PlotTagKind.LowCompetition => Theme.Good,
        PlotTagKind.DreamPlot or PlotTagKind.MatchesGoal => Theme.Accent,
        PlotTagKind.CantBuy or PlotTagKind.MissingMustHave => Theme.Bad,
        _ => Theme.Caution,
    };

    private static FontAwesomeIcon TagIcon(PlotTagKind kind) => kind switch
    {
        PlotTagKind.EntrySubmitted => FontAwesomeIcon.CheckCircle,
        PlotTagKind.DreamPlot => FontAwesomeIcon.Heart,
        PlotTagKind.MatchesGoal => FontAwesomeIcon.Bullseye,
        PlotTagKind.LowCompetition => FontAwesomeIcon.ArrowTrendDown,
        PlotTagKind.HighDemand => FontAwesomeIcon.ArrowTrendUp,
        PlotTagKind.CantBuy => FontAwesomeIcon.Ban,
        PlotTagKind.MissingMustHave => FontAwesomeIcon.TimesCircle,
        _ => FontAwesomeIcon.ExclamationTriangle,
    };

    private static string BudgetTip(BudgetFit fit) => fit.Fits is null
        ? "Log in with your characters (and set a housing goal) so EstateKeeper can compare prices with your gil."
        : $"Compared with the gil for {fit.Source}. Lottery deposits you've already placed aren't counted as spendable.";
}
