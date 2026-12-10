using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// Simulate lottery entries: try how many entries to make on a plot and see the cost and the odds. Opened for a plot
/// from its Simulate entries button, or empty from the Plots tab for any lottery. Everything here is hypothetical: it
/// never changes recorded entries. Planned entries are only kept when the player saves them to the plot.
/// </summary>
internal sealed class SimulatorWindow : Window
{
    private const int MaxEntries = 300;
    private const int UnknownCharacterCap = 8;

    private readonly Plugin plugin;
    private IDisposable? style;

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

    public SimulatorWindow(Plugin plugin)
        : base("Simulate lottery entries##ek-simulator", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(460, 540);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 360) };
        BgAlpha = 0.98f;
    }

    /// <summary>Opens the simulator for any lottery, with sliders for other players' entries.</summary>
    public void Open()
    {
        plot = null;
        alternatives = [];
        available = null;
        saved = null;
        submitted = 0;
        planned = Math.Max(1, planned);
        CountCharacters(null);
        IsOpen = true;
        BringToFront();
    }

    /// <summary>
    /// Opens the simulator for a plot: other players' entries now and their expected range at the close, the
    /// player's submitted and planned entries, and the gil they have for it. <paramref name="similarOthers"/> are
    /// similar plots' expected final counts, for the stack-or-spread comparison.
    /// </summary>
    public void Open(LivePlot live, PlotOutlook outlook, long? availableGil, IReadOnlyList<int>? similarOthers = null)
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
        CountCharacters(live.World);
        IsOpen = true;
        BringToFront();
    }

    public override void PreDraw() => style = Theme.Push();

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void Draw()
    {
        using var content = Theme.PushContent();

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
        Figure("Chance at reported count", total == 0 ? "—" : OddsFormat.Current(now, entriesOpen: true), total == 0 ? null : now, Theme.Entry, half);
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
                false => (FontAwesomeIcon.ExclamationTriangle, Theme.Results, "Over your available budget"),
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
                ImGui.SetTooltip("Keeps the planned entries on this plot's card so its odds include them. Your submitted entries are never changed here.");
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
            + (plot is null ? "Other players' entries are whatever you set above." : "Other players' entries come from the last reported count and the plot's expected range at the close."));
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

        ImGui.SameLine();
        var y = ImGui.GetCursorPosY() + ((groupHeight - button) / 2);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - controls));
        ImGui.SetCursorPosY(y);
        using (ImRaii.Disabled(value <= min))
        {
            if (ImGui.Button($"-##{id}-down", new Vector2(button, button)))
            {
                value--;
            }
        }

        ImGui.SameLine();
        var text = value.ToString(CultureInfo.InvariantCulture);
        var textX = ImGui.GetCursorPosX() + ((valueWidth - ImGui.CalcTextSize(text).X) / 2);
        ImGui.SetCursorPosX(textX);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, text);
        ImGui.SameLine();
        ImGui.SetCursorPosX(textX - ((valueWidth - ImGui.CalcTextSize(text).X) / 2) + valueWidth + spacing);
        using (ImRaii.Disabled(value >= max))
        {
            if (ImGui.Button($"+##{id}-up", new Vector2(button, button)))
            {
                value++;
            }
        }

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
