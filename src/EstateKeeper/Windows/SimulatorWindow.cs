using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// The lottery entry simulator: sliders for other players' entries, your entries and extra entries before the close,
/// with the chance now and in that final scenario, and a comparison of stacking entries on one plot against spreading
/// them. Opened from the Plots tab, empty or filled in from a plot.
/// </summary>
internal sealed class SimulatorWindow : Window
{
    private const int MaxEntries = 300;

    private readonly Plugin plugin;
    private IDisposable? style;
    private string? plotLabel;
    private int others = 14;
    private int yours = 1;
    private int extra = 10;
    private int characters = 1;
    private IReadOnlyList<int> alternatives = [];

    public SimulatorWindow(Plugin plugin)
        : base("Lottery entry simulator##ek-simulator", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(440, 470);
        SizeCondition = ImGuiCond.FirstUseEver;
        BgAlpha = 0.98f;
    }

    /// <summary>
    /// Opens the simulator. With a plot, starts from its last reported count, the player's entries on it and the
    /// entries still expected before the close; <paramref name="similarOthers"/> are similar plots' expected final
    /// counts, for the spread comparison.
    /// </summary>
    public void Open(string? label = null, int? reported = null, int? yourEntries = null, int? expectedExtra = null, IReadOnlyList<int>? similarOthers = null)
    {
        plotLabel = label;
        others = Math.Clamp(reported ?? others, 0, MaxEntries);
        yours = Math.Clamp(yourEntries is > 0 ? yourEntries.Value : yours, 1, 40);
        extra = Math.Clamp(expectedExtra ?? extra, 0, MaxEntries);
        alternatives = similarOthers ?? [];
        characters = Math.Max(1, plugin.Store.Characters.All.Count);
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
        ImGui.TextColored(Theme.Muted, plotLabel ?? "Try out any lottery: move the sliders.");
        ImGuiHelpers.ScaledDummy(4f);

        Slider("Other players' entries", "##sim-others", ref others, 0, Math.Max(60, others * 2));
        Slider("Your entries", "##sim-yours", ref yours, 1, Math.Max(8, Math.Max(characters, yours)));
        Slider("Additional competing entries before closing", "##sim-extra", ref extra, 0, Math.Max(60, extra * 2));

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.Separator();
        ImGuiHelpers.ScaledDummy(4f);

        var now = EntrySimulator.Chance(others, yours);
        var final = EntrySimulator.Chance(others + extra, yours);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var half = (ImGui.GetContentRegionAvail().X - spacing) / 2;
        var x = ImGui.GetCursorPosX();
        Figure("Chance at last reported count", OddsFormat.Current(now, entriesOpen: true), now, Theme.Entry, half);
        ImGui.SameLine(x + half + spacing);
        Figure("Final scenario chance", OddsFormat.Percent(final), final, Theme.Accent, half);

        // Stacking against spreading: the same entries one each over several plots.
        if (yours >= 2)
        {
            ImGuiHelpers.ScaledDummy(6f);
            var finalOthers = others + extra;
            var spreadPlots = new List<int> { finalOthers };
            spreadPlots.AddRange(alternatives.Take(yours - 1));
            var usesSame = spreadPlots.Count < yours;
            while (spreadPlots.Count < yours)
            {
                spreadPlots.Add(finalOthers);
            }

            var spread = EntrySimulator.SpreadChance(spreadPlots);
            ImGui.TextColored(Theme.Text, "Stack or spread?");
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Theme.Muted, $"All {yours} entries on this plot: {OddsFormat.Percent(final)} that one wins.");
            ImGui.TextColored(Theme.Muted, $"One entry each on {yours} plots{(usesSame ? " this busy" : " (this one and similar plots)")}: {OddsFormat.Percent(spread)} that at least one wins.");
            ImGui.TextColored(spread > final + 0.001 ? Theme.Entry : Theme.Muted, spread > final + 0.001
                ? "Spreading gives the better chance of winning something."
                : "Stacking here is as good as spreading.");
            ImGui.PopTextWrapPos();
        }

        ImGuiHelpers.ScaledDummy(6f);
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Faint, "Illustrative scenario calculator, not a prediction. Each entry must come from a different eligible character.");
        ImGui.PopTextWrapPos();
    }

    private static void Slider(string label, string id, ref int value, int min, int max)
    {
        ImGui.TextColored(Theme.Muted, label);
        var text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Widgets.SameLineRight(ImGui.CalcTextSize(text).X);
        ImGui.TextColored(Theme.Text, text);
        ImGui.SetNextItemWidth(-1);
        ImGui.SliderInt(id, ref value, min, max, string.Empty);
        value = Math.Clamp(value, min, MaxEntries);
    }

    private void Figure(string label, string value, double fraction, Vector4 colour, float width)
    {
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Muted, label);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(colour, value);
        }

        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var height = 3 * ImGuiHelpers.GlobalScale;
        draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(Theme.Border), height);
        draw.AddRectFilled(start, start + new Vector2(width * (float)Math.Clamp(fraction, 0, 1), height), ImGui.GetColorU32(colour), height);
        ImGui.Dummy(new Vector2(width, height));
        ImGui.EndGroup();
    }
}
