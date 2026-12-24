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

    /// <summary>The plot's one tag, in priority order (Renomaly 2026-12-11). That it's right for a goal, or a favourite, are badges.</summary>
    private PlotTag? TagOf(Opportunity o) =>
        PlotTags.Pick(o, MustHavesOf(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot).Missing.FirstOrDefault()?.Name);

    private static Vector4 TagColour(PlotTag tag) => tag.Kind switch
    {
        PlotTagKind.Entered or PlotTagKind.LowCompetition => Theme.Good,
        PlotTagKind.CantEnter or PlotTagKind.MissingMustHave => Theme.Bad,
        _ => Theme.Caution,
    };

    private static FontAwesomeIcon TagIcon(PlotTagKind kind) => kind switch
    {
        PlotTagKind.Entered => FontAwesomeIcon.CheckCircle,
        PlotTagKind.LowCompetition => FontAwesomeIcon.ArrowTrendDown,
        PlotTagKind.HighDemand => FontAwesomeIcon.ArrowTrendUp,
        PlotTagKind.CantEnter => FontAwesomeIcon.Ban,
        PlotTagKind.MissingMustHave => FontAwesomeIcon.TimesCircle,
        _ => FontAwesomeIcon.ExclamationTriangle,
    };

    private static string BudgetTip(BudgetFit fit) => fit.Fits is null
        ? "Log in with your characters (and set a housing goal) so EstateKeeper can compare prices with your gil."
        : $"Compared with the gil for {fit.Source}. Lottery deposits you've already placed aren't counted as spendable.";
}
