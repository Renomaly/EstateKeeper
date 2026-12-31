using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Performance;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>What is known about the plots for sale on a world, and the icons its tags are shown with.</summary>
internal sealed partial class MainWindow
{
    private readonly Dictionary<string, (DateTimeOffset Until, DateTimeOffset Fetched, int Revision, IReadOnlyList<Opportunity> List)> opportunityCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets a world's opportunities, rebuilt every 20 seconds, when its data changes, or soon again while some plots still wait for their turn.</summary>
    private IReadOnlyList<Opportunity> OpportunitiesOf(string world, DateTimeOffset now)
    {
        var data = plugin.Store.LiveWorld(world);
        if (data is null)
        {
            return [];
        }

        if (opportunityCache.TryGetValue(world, out var cached) && cached.Fetched == data.FetchedAt && cached.Revision == data.Revision && now < cached.Until)
        {
            return cached.List;
        }

        var waiting = outlookBudget.HeldBack;
        var list = plugin.Store.Opportunities(world, now, plugin.Store.Profile(), live => OutlookOf(live, now));
        opportunityCache[world] = (now + (outlookBudget.HeldBack == waiting ? TimeSpan.FromSeconds(20) : RefreshBudget.Retry), data.FetchedAt, data.Revision, list);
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

    /// <summary>Gets the plot's tags, all of them. Who has entered isn't among them where that is said by name.</summary>
    private IEnumerable<PlotTag> TagsOf(Opportunity o)
    {
        var plot = o.Plot;
        var named = plotTies.TryGetValue(PlotSpot.Of(plot).HuntKey, out var ties) && ties.Any(t => t.Tie == PlotTie.Entered);
        return PlotTags.Of(o, MustHavesOf(plot.World, plot.District, plot.Ward, plot.Plot).Missing.FirstOrDefault()?.Name)
            .Where(t => t.Kind != PlotTagKind.Entered || !named);
    }

    private static FontAwesomeIcon TagIcon(PlotTagKind kind) => kind switch
    {
        PlotTagKind.Entered => FontAwesomeIcon.CheckCircle,
        PlotTagKind.LowCompetition => FontAwesomeIcon.ArrowTrendDown,
        PlotTagKind.HighDemand => FontAwesomeIcon.ArrowTrendUp,
        PlotTagKind.CantEnter => FontAwesomeIcon.Ban,
        _ => FontAwesomeIcon.TimesCircle,
    };
}
