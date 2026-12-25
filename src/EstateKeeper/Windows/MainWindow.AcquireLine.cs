using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>
/// The line that ties Shopping's figures to Homes': "276 to acquire: 266 to buy, 4 to craft, 6 other" (Renomaly, 2026-12-24:
/// one page said 276 and the other 266 for the same project).
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>Draws it beside the page's name, or under it in a small window. Returns the height it adds there, at 100% UI scale.</summary>
    private float DrawAcquireLine(List<SourceItems> sources, Vector2 at, float width, bool under, float tall)
    {
        // Only where not everything is bought.
        var (buy, craft, other) = buyMissing;
        var all = buyMissing.All;
        if (all <= buy)
        {
            return 0;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var x = under ? 0 : (ImGui.GetItemRectMax().X - at.X) / scale + 12;
        var parts = string.Join(", ", new[] { (buy, "to buy"), (craft, "to craft"), (other, "other") }.Where(p => p.Item1 > 0).Select(p => $"{Figure(p.Item1)} {p.Item2}"));
        string[] ways = [$"{Figure(all)} to acquire: {parts}", $"{Figure(all)} to acquire, {Figure(buy)} to buy"];
        var room = (width / scale) - x;
        if (!under && pen.Width(fonts.Note, ways[^1]) > room)
        {
            return 0;
        }

        var words = pen.Fit(fonts.Note, ways, room);
        var y = under ? 25.25f : 1.5f;
        var line = under ? 18.9f : tall;
        var end = pen.Write(fonts.Note, x, y, line, Theme.Muted, words);
        if (OnRow(pen.At(x, y), pen.At(end, y + line)))
        {
            // Homes has the same number where one project is open. Several share what the player has.
            var who = sources is [var one] ? $"{one.Name} needs" : "These lists need";
            List<string> lines = [$"{who} {Figure(all)} more piece{(all == 1 ? string.Empty : "s")}{(sources is [{ Source.FromDecorate: true }] ? ", as To acquire in Homes says" : string.Empty)}."];
            lines.AddRange(new[] { (buy, "to buy on trips"), (craft, "you craft"), (other, "you get another way: nothing sells them for gil") }.Where(p => p.Item1 > 0).Select(p => $"{Figure(p.Item1)} {p.Item2}"));
            Widgets.Tooltip(string.Join('\n', lines));
        }

        return under ? 18.9f : 0;
    }
}
