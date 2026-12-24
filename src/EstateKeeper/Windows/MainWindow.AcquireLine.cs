using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;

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
        var rows = buyRows.Where(r => r.Place != BuyPlace.Done).ToList();
        var buy = RemainingPieces(rows);
        var all = rows.Sum(r => r.Lines.Sum(l => plugin.Plans.Line(l.Item).Availability.Missing));
        if (all <= buy)
        {
            return 0;
        }

        var craft = rows.SelectMany(r => r.Lines).Sum(l => plugin.Plans.Line(l.Item).Lines.Where(f => f.Kind == SourceKind.Craft).Sum(f => f.Quantity));
        var other = all - buy - craft;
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
            var names = sources is [var one] ? one.Name : "These projects";
            Widgets.Tooltip($"{names} {(sources.Count == 1 ? "needs" : "need")} {Figure(all)} more pieces, as To acquire in Homes says.\n{Figure(buy)} to buy on trips{(craft > 0 ? $"\n{Figure(craft)} you craft" : string.Empty)}{(other > 0 ? $"\n{Figure(other)} you get another way: nothing sells them for gil" : string.Empty)}");
        }

        return under ? 18.9f : 0;
    }
}
