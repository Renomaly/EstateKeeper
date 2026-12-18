using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// Simulate lottery entries: try how many entries to make on a plot and see the cost and the odds. Shown inside the
/// plot details window in place of the card, from the card's Simulate entries button. Everything here is hypothetical: it
/// never changes recorded entries. Planned entries are only kept when the player saves them to the plot.
/// </summary>
internal sealed class EntrySimulatorView
{
    private const int MaxEntries = 300;
    private const int UnknownCharacterCap = 8;

    private readonly Plugin plugin;

    // The plot being simulated, or null for a free "any lottery" calculation.
    private LivePlot? plot;
    private int submitted;
    private int planned = 1;
    private int othersNow = 14;
    private int othersLow = 20;
    private int othersHigh = 30;
    private int eligible = UnknownCharacterCap;
    private bool charactersKnown;
    private long? available;
    private IReadOnlyList<int> alternatives = [];
    private string? saved;
    private string? strategyNote;

    public EntrySimulatorView(Plugin plugin)
    {
        this.plugin = plugin;
    }

    /// <summary>Gets whether the simulator is loaded with this plot.</summary>
    public bool Shows(LivePlot live) => plot is { } p && live.IsAt(p.World, p.District, p.Ward, p.Plot);

    /// <summary>
    /// Loads the simulator with a plot: other players' entries now and their expected range at the close, the
    /// player's submitted and planned entries, and the gil they have for it. <paramref name="similarOthers"/> are
    /// similar plots' expected final counts, for the stack-or-spread comparison.
    /// </summary>
    public void Load(LivePlot live, PlotOutlook outlook, long? availableGil, IReadOnlyList<int>? similarOthers = null)
    {
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(outlook);
        plot = live;
        othersNow = Math.Clamp(outlook.OthersNow ?? 0, 0, MaxEntries);
        var atClose = outlook.OthersAtClose;
        othersLow = Math.Clamp(atClose?.Low ?? othersNow, othersNow, MaxEntries);
        othersHigh = Math.Clamp(atClose?.High ?? othersNow, othersLow, MaxEntries);
        submitted = Math.Max(0, outlook.Yours.Submitted);
        planned = outlook.Yours.Total == 0 ? 1 : Math.Max(0, outlook.Yours.Planned);
        available = availableGil;
        alternatives = similarOthers ?? [];
        saved = null;
        strategyNote = null;
        CountCharacters(live.World);
    }

    /// <summary>Draws the simulator. The caller provides the window and its content style.</summary>
    public void Draw()
    {
        if (plot is { } p)
        {
            using (plugin.Fonts.Title.Push())
            {
                ImGui.TextColored(Theme.Text, "Simulate lottery entries");
            }

            ImGui.TextColored(Theme.Muted, $"{HousingInfo.Name(p.District).Replace("The ", string.Empty, StringComparison.Ordinal)} · Ward {p.Ward} · Plot {p.Plot} · {p.World}");
        }
        else
        {
            using (plugin.Fonts.Title.Push())
            {
                ImGui.TextColored(Theme.Text, "Simulate lottery entries");
            }

            ImGui.TextColored(Theme.Muted, "Any lottery: set other players' entries below, or open a plot's Simulate entries to start from its numbers.");
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(4f);

        // One entry per character per plot: the steppers never go past the characters that could enter.
        Stepper("Submitted entries", "Entries you've already placed", "sub", ref submitted, 0, eligible);
        Stepper("Additional planned entries", "Entries you're considering", "plan", ref planned, 0, Math.Max(0, eligible - submitted));
        if (!charactersKnown)
        {
            ImGui.TextColored(Theme.Faint, $"No characters on this world are known yet, so up to {UnknownCharacterCap} entries are allowed here.");
        }
        else if (submitted + planned >= eligible)
        {
            // Say why + stops: one entry per character per plot.
            ImGui.TextColored(Theme.Faint, $"You have {eligible} {(eligible == 1 ? "character" : "characters")} on this world, so {eligible} {(eligible == 1 ? "entry" : "entries")} at most.");
        }

        if (plot is null)
        {
            ImGuiHelpers.ScaledDummy(2f);
            Slider("Other players' entries now", "##sim-others", ref othersNow, 0, Math.Max(60, othersNow * 2));
            var extra = othersHigh - othersNow;
            Slider("More competing entries before the close", "##sim-extra", ref extra, 0, Math.Max(60, extra * 2));
            othersLow = othersHigh = othersNow + Math.Max(0, extra);
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(4f);

        var total = submitted + planned;
        var now = EntrySimulator.Chance(othersNow, total);
        var (low, high) = EntrySimulator.FinalRange(othersLow, othersHigh, total);
        var cost = plot is { } priced ? EntrySimulator.DepositFor(planned, priced.Price) : (long?)null;

        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var half = (ImGui.GetContentRegionAvail().X - spacing) / 2;
        var x = ImGui.GetCursorPosX();
        Figure("Total entries", total.ToString(CultureInfo.InvariantCulture), null, Theme.Text, half);
        ImGui.SameLine(x + half + spacing);
        Figure("Additional gil required", cost is { } c ? Gil.Full(c) : "—", null, Theme.Text, half);
        ImGuiHelpers.ScaledDummy(4f);
        Figure("Chance if entries closed now", total == 0 ? "—" : OddsFormat.Current(now, entriesOpen: true), total == 0 ? null : now, Theme.Text, half);
        ImGui.SameLine(x + half + spacing);
        Figure(
            "Estimated final chance",
            total == 0 ? "—" : othersLow == othersHigh ? OddsFormat.Percent(low) : OddsFormat.PercentRange(low, high),
            total == 0 ? null : (low + high) / 2,
            Theme.Accent,
            half);

        // Budget: each planned entry is a deposit of the plot's price.
        if (cost is { } needed)
        {
            ImGuiHelpers.ScaledDummy(6f);
            ImGui.TextColored(Theme.Muted, available is { } gil ? $"Available budget: {Gil.Full(gil)}" : "Available budget: not known yet");
            bool? fits = available is { } have ? have >= needed : null;
            var (icon, colour, text) = fits switch
            {
                true => (FontAwesomeIcon.CheckCircle, Theme.Entry, "Within your available budget"),
                false => (FontAwesomeIcon.ExclamationTriangle, Theme.Bad, "Over your available budget"),
                _ => (FontAwesomeIcon.InfoCircle, Theme.Faint, "Log in with your characters so EstateKeeper can check your gil"),
            };
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(colour, icon.ToIconString());
            }

            ImGui.SameLine();
            ImGui.TextColored(colour, text);
        }

        // Stacking against spreading: the same entries one each over several plots.
        if (total >= 2)
        {
            ImGuiHelpers.ScaledDummy(6f);
            var finalOthers = (othersLow + othersHigh) / 2;
            var spreadPlots = new List<int> { finalOthers };
            spreadPlots.AddRange(alternatives.Take(total - 1));
            var usesSame = spreadPlots.Count < total;
            while (spreadPlots.Count < total)
            {
                spreadPlots.Add(finalOthers);
            }

            var stack = EntrySimulator.Chance(finalOthers, total);
            var spread = EntrySimulator.SpreadChance(spreadPlots);
            ImGui.TextColored(Theme.Text, "Stack or spread?");
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Theme.Muted, $"All {total} entries on this plot: {OddsFormat.Percent(stack)} that one wins.");
            ImGui.TextColored(Theme.Muted, $"One entry each on {total} plots{(usesSame ? " this busy" : " (this one and similar plots)")}: {OddsFormat.Percent(spread)} that at least one wins.");
            ImGui.TextColored(spread > stack + 0.001 ? Theme.Entry : Theme.Muted, spread > stack + 0.001
                ? "Spreading gives the better chance of winning something."
                : "Stacking here is as good as spreading.");
            ImGui.PopTextWrapPos();
        }

        // Hand over to the Planner's strategy planner with this plot and these entries (any number, even one).
        if (plot is { } strategyPlot && total >= 1)
        {
            ImGuiHelpers.ScaledDummy(2f);
            if (Widgets.LinkText("Plan all your entries in the strategy planner ›"))
            {
                strategyNote = plugin.OpenStrategyFor(strategyPlot, total) ? null : "Set a house goal in the Planner first: the strategy planner works from a goal.";
            }

            if (strategyNote is not null)
            {
                ImGui.TextColored(Theme.Muted, strategyNote);
            }
        }

        // Only an explicit save keeps anything: planned entries for this plot, never recorded ones.
        if (plot is { } target)
        {
            ImGuiHelpers.ScaledDummy(6f);
            if (Widgets.PrimaryButton($"Save {planned} planned {(planned == 1 ? "entry" : "entries")} to this plot##sim-save", new Vector2(-1, ImGui.GetFrameHeight() * 1.2f)))
            {
                var store = plugin.Store;
                store.EditAssumption(target.World, target.District, target.Ward, target.Plot, DateTimeOffset.UtcNow).Planned = planned;
                store.Data.OddsAssumptions.RemoveAll(a => a.IsDefault);
                store.Save();
                saved = planned == 0 ? "Planned entries cleared for this plot." : $"Saved: the plot's odds now include {planned} planned {(planned == 1 ? "entry" : "entries")}.";
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Keeps the planned entries on this plot's card so its odds include them. Your submitted entries are never changed here.");
            }

            if (saved is not null)
            {
                ImGui.TextColored(Theme.Entry, saved);
            }
        }

        ImGuiHelpers.ScaledDummy(6f);
        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(2f);
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Faint, "A what-if, not a prediction, and nothing here changes your recorded entries. Each entry needs a different eligible character (one entry per character per plot) and a deposit of the plot's price, refunded if it doesn't win. "
            + (plot is null ? "Other players' entries are whatever you set above." : "Other players' entries come from the latest entry count and the plot's expected range at the close."));
        ImGui.PopTextWrapPos();
    }

    /// <summary>Counts the characters that could enter on <paramref name="world"/> (their home world).</summary>
    private void CountCharacters(string? world)
    {
        var characters = plugin.Store.Characters.All;
        var count = world is null
            ? characters.Count
            : characters.Count(c => string.Equals(c.HomeWorldName, world, StringComparison.OrdinalIgnoreCase));
        charactersKnown = count > 0;
        eligible = charactersKnown ? count : UnknownCharacterCap;
        submitted = Math.Min(submitted, eligible);
        planned = Math.Min(planned, Math.Max(0, eligible - submitted));
    }

    /// <summary>A labelled − value + stepper.</summary>
    private static void Stepper(string label, string detail, string id, ref int value, int min, int max)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var button = ImGui.GetFrameHeight();
        var valueWidth = 28 * scale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var controls = (button * 2) + valueWidth + (spacing * 2);

        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, label);
        ImGui.TextColored(Theme.Faint, detail);
        ImGui.EndGroup();
        var groupHeight = ImGui.GetItemRectSize().Y;

        var end = ImGui.GetCursorPos();
        ImGui.SameLine();

        // −, the number and + share one line, centred on the label's two lines: each is placed at the same y,
        // since SameLine would put later items back at the top of the row.
        var y = ImGui.GetCursorPosY() + ((groupHeight - button) / 2);
        var x = ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - controls);
        ImGui.SetCursorPos(new Vector2(x, y));
        using (ImRaii.Disabled(value <= min))
        {
            if (Widgets.IconButton($"##{id}-down", FontAwesomeIcon.Minus))
            {
                value--;
            }
        }

        var text = value.ToString(CultureInfo.InvariantCulture);
        var textSize = ImGui.CalcTextSize(text);
        ImGui.SetCursorPos(new Vector2(x + button + spacing + ((valueWidth - textSize.X) / 2), y + ((button - textSize.Y) / 2)));
        ImGui.TextColored(Theme.Text, text);

        ImGui.SetCursorPos(new Vector2(x + button + spacing + valueWidth + spacing, y));
        using (ImRaii.Disabled(value >= max))
        {
            if (Widgets.IconButton($"##{id}-up", FontAwesomeIcon.Plus))
            {
                value++;
            }
        }

        ImGui.SetCursorPos(end);
        value = Math.Clamp(value, min, Math.Max(min, max));
        ImGuiHelpers.ScaledDummy(2f);
    }

    private static void Slider(string label, string id, ref int value, int min, int max)
    {
        ImGui.TextColored(Theme.Muted, label);
        var text = value.ToString(CultureInfo.InvariantCulture);
        Widgets.SameLineRight(ImGui.CalcTextSize(text).X);
        ImGui.TextColored(Theme.Text, text);
        ImGui.SetNextItemWidth(-1);
        ImGui.SliderInt(id, ref value, min, max, string.Empty);
        value = Math.Clamp(value, min, MaxEntries);
    }

    private void Figure(string label, string value, double? fraction, Vector4 colour, float width)
    {
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Muted, label);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(colour, value);
        }

        if (fraction is { } f)
        {
            var start = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            var height = 3 * ImGuiHelpers.GlobalScale;
            draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(Theme.Border), height);
            draw.AddRectFilled(start, start + new Vector2(width * (float)Math.Clamp(f, 0, 1), height), ImGui.GetColorU32(colour), height);
            ImGui.Dummy(new Vector2(width, height));
        }

        ImGui.EndGroup();
    }
}
