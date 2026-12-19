using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>What an alert is about, which sets its colour bar.</summary>
internal enum AlertTone
{
    /// <summary>Good news about a plot (green).</summary>
    Opportunity,

    /// <summary>A lottery deadline or a change worth a look (amber).</summary>
    Deadline,

    /// <summary>A risk to the player's home (red).</summary>
    Risk,

    /// <summary>Everything else (accent).</summary>
    Info,
}

/// <summary>The plot strip inside an alert: district icon, Ward · Plot, a line under it, and one value on the right.</summary>
internal sealed record AlertPlot(ResidentialDistrict District, int Ward, int Plot, string Detail)
{
    /// <summary>Gets the big value on the right (a chance, a time left), or null for none.</summary>
    public string? Value { get; init; }

    public Vector4 ValueColour { get; init; } = Theme.Prediction;

    /// <summary>Gets a value indicating whether the value is a rough estimate (a faint ~ before it).</summary>
    public bool Rough { get; init; }

    /// <summary>Gets the small line under the value, such as "4 entries" or "left to enter".</summary>
    public string? Note { get; init; }

    /// <summary>Gets the plot's entry count, shown in its own column (number bright) with the scan age under it.</summary>
    public int? Entries { get; init; }

    /// <summary>Gets the scan age under the entry count ("2h ago"), shown with the History icon, or null.</summary>
    public string? Age { get; init; }

    public Vector4 AgeColour { get; init; } = Theme.Muted;

    /// <summary>Gets who can buy the plot (personal, free company), shown as icons after the detail line, or null.</summary>
    public (bool Personal, bool FreeCompany)? Buyers { get; init; }
}

/// <summary>
/// An item strip inside an alert (price drop alerts, 2026-12-18): optional item icon, a bright line over a grey one,
/// and a green value over a grey note on the right.
/// </summary>
internal sealed record AlertItemRow(uint Icon, string Title, string Detail)
{
    /// <summary>Gets the value on the right, such as "−4,050", or null.</summary>
    public string? Value { get; init; }

    /// <summary>Gets the small line under the value, or null.</summary>
    public string? Note { get; init; }
}

/// <summary>A button on an alert. Pressing it runs the action; it closes the alert when <c>Closes</c> (not for Open, Map, Travel).</summary>
internal sealed record AlertButton(string Label, Action Run, bool Primary = false, bool Closes = true);

/// <summary>One EstateKeeper alert pop-up.</summary>
internal sealed record AlertToast(AlertTone Tone, FontAwesomeIcon Icon, string Kind, string Title, string Body, NavTarget Target)
{
    public AlertPlot? Plot { get; init; }

    public IReadOnlyList<AlertButton> Buttons { get; init; } = [];

    /// <summary>Gets how long the alert shows, or null to keep it until the player acts.</summary>
    public TimeSpan? Duration { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>Gets a key: a new alert with the same key replaces the old one, and <see cref="AlertToasts.Dismiss"/> closes it.</summary>
    public string? Key { get; init; }

    /// <summary>Gets an image file shown above the plot strip, such as a just-taken screenshot, or null.</summary>
    public string? Image { get; init; }

    /// <summary>Gets a value indicating whether the alert offers "Remind me in …".</summary>
    public bool Snooze { get; init; }

    /// <summary>Gets the deadline the alert is about, if any: "Remind me" never lands after it.</summary>
    public DateTimeOffset? Due { get; init; }

    /// <summary>Gets the login summary's phase line and rows, drawn under the title; null for other alerts.</summary>
    public SummaryCard? Summary { get; init; }

    /// <summary>Gets the card's width in unscaled pixels (wider for the login summary).</summary>
    public float Width { get; init; } = 380;

    /// <summary>Gets the chat line's text after the title, where it differs from the body (it has no plot strip).</summary>
    public string? ChatText { get; init; }

    /// <summary>Gets item strips shown under the body, such as price drops; empty for none.</summary>
    public IReadOnlyList<AlertItemRow> Items { get; init; } = [];

    /// <summary>Gets a grey line under the item strips, such as "and 1 more", or null.</summary>
    public string? ItemsMore { get; init; }
}

/// <summary>The login summary inside an alert card: the lottery line, up to five rows, and "+N more".</summary>
/// <param name="Summary">The summary.</param>
/// <param name="Open">Opens what a row is about.</param>
internal sealed record SummaryCard(LoginSummary Summary, Action<SummaryRow> Open);

/// <summary>
/// EstateKeeper's own alert pop-ups (Renomaly's concept, 2026-12-11): solid cards in the plot-card style, stacked in a
/// corner of the screen, three at most with the rest waiting. Each has a colour bar for its kind, a plot strip when it is
/// about a plot, buttons, and a countdown line that pauses while hovered. Clicking the card opens EstateKeeper at what
/// it is about. Quick confirmations such as "Copied" stay as Dalamud notifications. Dalamud already hides plugin UI in
/// cutscenes and group pose, and these go with it.
/// </summary>
internal sealed class AlertToasts
{
    private const int MaxShown = 3;
    private static readonly TimeSpan[] SnoozeLengths = [TimeSpan.FromHours(1), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(15)];

    /// <summary>
    /// The longest reminder (1h, 30m, 15m) that still comes at least 10 minutes before the deadline, or null when none
    /// fits (Renomaly, 2026-12-12: "Remind me in 1h" at 1 hour left would land after entries close).
    /// </summary>
    private static TimeSpan? SnoozeLength(DateTimeOffset? due, DateTimeOffset now)
    {
        if (due is not { } deadline)
        {
            return SnoozeLengths[0];
        }

        foreach (var length in SnoozeLengths)
        {
            if (now + length <= deadline - TimeSpan.FromMinutes(10))
            {
                return length;
            }
        }

        return null;
    }

    private readonly Plugin plugin;
    private readonly List<Live> shown = [];
    private readonly List<(AlertToast Toast, DateTimeOffset At)> snoozed = [];
    private long nextId;

    public AlertToasts(Plugin plugin) => this.plugin = plugin;

    public void Add(AlertToast toast)
    {
        if (toast.Key is { } key)
        {
            Dismiss(key);
        }

        shown.Add(new Live(toast, nextId++));
    }

    /// <summary>Closes the alert with this key, if it's showing or waiting.</summary>
    public void Dismiss(string key)
    {
        shown.RemoveAll(l => l.Toast.Key == key);
        snoozed.RemoveAll(s => s.Toast.Key == key);
    }

    /// <summary>Draws the stack. Called from the UI draw loop.</summary>
    public void Draw()
    {
        var now = DateTimeOffset.UtcNow;
        for (var i = snoozed.Count - 1; i >= 0; i--)
        {
            if (snoozed[i].At <= now)
            {
                Add(snoozed[i].Toast);
                snoozed.RemoveAt(i);
            }
        }

        if (shown.Count == 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGui.GetMainViewport();
        var margin = 18 * scale;
        var gap = 10 * scale;
        var corner = plugin.Configuration.AlertCorner;
        var right = corner is AlertCorner.BottomRight or AlertCorner.TopRight;
        var bottom = corner is AlertCorner.BottomRight or AlertCorner.BottomLeft;
        var x = right ? viewport.WorkPos.X + viewport.WorkSize.X - margin : viewport.WorkPos.X + margin;
        var y = bottom ? viewport.WorkPos.Y + viewport.WorkSize.Y - margin : viewport.WorkPos.Y + margin;
        var delta = (float)ImGui.GetIO().DeltaTime;

        foreach (var live in shown.Take(MaxShown).ToList())
        {
            ImGui.SetNextWindowPos(new Vector2(x, y), ImGuiCond.Always, new Vector2(right ? 1 : 0, bottom ? 1 : 0));
            var width = live.Toast.Width * scale;
            ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, viewport.WorkSize.Y));
            var height = DrawOne(live, width, delta);
            y += (bottom ? -1 : 1) * (height + gap);
        }
    }

    private float DrawOne(Live live, float width, float delta)
    {
        var toast = live.Toast;
        var scale = ImGuiHelpers.GlobalScale;
        var colour = ToneColour(toast.Tone);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize;

        using var bg = ImRaii.PushColor(ImGuiCol.WindowBg, Theme.WithAlpha(Theme.Surface, 0.97f))
            .Push(ImGuiCol.Border, Theme.Border);
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 10 * scale)
            .Push(ImGuiStyleVar.WindowBorderSize, 1f)
            .Push(ImGuiStyleVar.WindowPadding, new Vector2(18, 12) * scale)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(6, 4) * scale);

        var height = 0f;
        if (ImGui.Begin($"##estatekeeper-alert-{live.Id}", flags))
        {
            var pos = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            height = size.Y;
            var hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
            var draw = ImGui.GetWindowDrawList();

            // Colour bar on the left and the countdown line along the bottom.
            draw.AddRectFilled(pos, new Vector2(pos.X + (4 * scale), pos.Y + size.Y), ImGui.GetColorU32(colour), 10 * scale, ImDrawFlags.RoundCornersLeft);
            if (toast.Duration is { } duration)
            {
                if (!hovered)
                {
                    live.Elapsed += delta;
                }

                var left = Math.Clamp(1f - (live.Elapsed / (float)duration.TotalSeconds), 0f, 1f);
                var line = new Vector2(pos.X + (4 * scale), pos.Y + size.Y - (2 * scale));
                draw.AddRectFilled(line, new Vector2(line.X + ((size.X - (4 * scale)) * left), pos.Y + size.Y - (1 * scale)), ImGui.GetColorU32(Theme.WithAlpha(colour, 0.6f)));
                if (left <= 0)
                {
                    Close(live);
                }
            }

            // Top line: kind icon, "ESTATEKEEPER · KIND", close.
            Badge(toast.Icon, colour);
            ImGui.SameLine();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (3 * scale));
            ImGui.TextColored(Theme.Faint, $"ESTATEKEEPER · {toast.Kind.ToUpperInvariant()}");
            ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - ImGui.GetFrameHeight());
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() - (3 * scale));
            using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.Text, Theme.Faint))
            {
                if (Widgets.IconButton($"##alert-close-{live.Id}", FontAwesomeIcon.Times))
                {
                    Close(live);
                }
            }

            ImGuiHelpers.ScaledDummy(1f);
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(Theme.Text, toast.Title);
                ImGui.PopTextWrapPos();
            }

            if (toast.Body.Length > 0)
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(Theme.Muted, toast.Body);
                ImGui.PopTextWrapPos();
            }

            if (toast.Summary is { } summary)
            {
                DrawSummary(summary, live.Id);
            }

            if (toast.Image is { } image && PlotPhotos.Texture(image) is { } texture && texture.Width > 0)
            {
                ImGuiHelpers.ScaledDummy(2f);
                var imageWidth = 320 * scale;
                var at = ImGui.GetCursorScreenPos();
                var imageSize = new Vector2(imageWidth, imageWidth * texture.Height / texture.Width);
                ImGui.GetWindowDrawList().AddImageRounded(texture.Handle, at, at + imageSize, Vector2.Zero, Vector2.One, 0xFFFFFFFF, 6 * scale);
                ImGui.Dummy(imageSize);
            }

            if (toast.Plot is { } plot)
            {
                ImGuiHelpers.ScaledDummy(2f);
                DrawPlot(plot, live.Id);
            }

            for (var i = 0; i < toast.Items.Count; i++)
            {
                ImGuiHelpers.ScaledDummy(i == 0 ? 2f : 1f);
                DrawItem(toast.Items[i], live.Id, i);
            }

            if (toast.ItemsMore is { } more)
            {
                ImGui.TextColored(Theme.Muted, more);
            }

            // Buttons: the first is primary (accent).
            ImGuiHelpers.ScaledDummy(2f);
            var buttons = toast.Buttons.ToList();
            if (toast.Snooze && SnoozeLength(toast.Due, DateTimeOffset.UtcNow) is { } length)
            {
                var label = length >= TimeSpan.FromHours(1) ? "Remind me in 1h" : $"Remind me in {(int)length.TotalMinutes}m";
                buttons.Add(new AlertButton(label, () => snoozed.Add((toast, DateTimeOffset.UtcNow + length))));
            }

            for (var i = 0; i < buttons.Count; i++)
            {
                if (i > 0)
                {
                    ImGui.SameLine();
                }

                var button = buttons[i];
                using var accent = button.Primary
                    ? ImRaii.PushColor(ImGuiCol.Button, Theme.Accent).Push(ImGuiCol.ButtonHovered, Theme.AccentHover).Push(ImGuiCol.Text, Theme.OnAccent)
                    : ImRaii.PushColor(ImGuiCol.Button, Theme.Surface3);
                if (ImGui.Button($"{button.Label}##alert-{live.Id}-{i}"))
                {
                    button.Run();
                    if (button.Closes)
                    {
                        Close(live);
                    }
                }
            }

            ImGuiHelpers.ScaledDummy(3f);

            // Only a card's buttons open things (Renomaly, 2026-12-12). A card with no buttons still opens what it's about.
            if (toast.Buttons is not { Count: > 0 } && hovered && !ImGui.IsAnyItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    // Opens what it's about and leaves the card up; only ✕ or a finishing button closes it.
                    plugin.OpenAt(toast.Target);
                }
            }
        }

        ImGui.End();
        return height;
    }

    /// <summary>
    /// The plot strip: district icon, Ward · Plot over its detail line (no district name: the icon says it), then the
    /// entry count with its scan age in its own column, then the value with its note on the right. Each column has its
    /// own space, so nothing runs together.
    /// </summary>
    private void DrawPlot(AlertPlot plot, long id)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        var pad = new Vector2(10, 8) * scale;
        var rowGap = 3 * scale;
        var height = (line * 2) + rowGap + (pad.Y * 2) + (2 * scale);
        using var child = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Surface2);
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 8 * scale)
            .Push(ImGuiStyleVar.WindowPadding, pad)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(6, 0) * scale);
        using var strip = ImRaii.Child($"##alert-plot-{id}", new Vector2(-1, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoInputs);
        if (!strip)
        {
            return;
        }

        var origin = ImGui.GetCursorScreenPos();
        var y1 = origin.Y;
        var y2 = origin.Y + line + rowGap;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        var gap = 14 * scale;

        // Right column: the value over its note.
        float valueWidth = 0;
        if (plot.Value is { } value)
        {
            using (plugin.Fonts.Stat.Push())
            {
                valueWidth = ImGui.CalcTextSize(value).X;
            }

            valueWidth += plot.Rough ? Widgets.TildeWidth() : 0;
        }

        var noteWidth = plot.Note is { } n ? ImGui.CalcTextSize(n).X : 0;
        var rightWidth = Math.Max(valueWidth, noteWidth);
        if (plot.Value is { } shown)
        {
            float statHeight;
            using (plugin.Fonts.Stat.Push())
            {
                statHeight = ImGui.GetTextLineHeight();
            }

            ImGui.SetCursorScreenPos(new Vector2(right - valueWidth, y1 - Math.Max(0, statHeight - line) + (1 * scale)));
            if (plot.Rough)
            {
                Widgets.Tilde(Theme.Faint);
                ImGui.SameLine(0, 0);
            }

            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(plot.ValueColour, shown);
            }
        }

        if (plot.Note is { } note)
        {
            ImGui.SetCursorScreenPos(new Vector2(right - noteWidth, y2));
            ImGui.TextColored(Theme.Muted, note);
        }

        // Middle column: the entry count (number bright) over the scan age.
        var limit = right - rightWidth - (rightWidth > 0 ? gap : 0);
        if (plot.Entries is { } entries)
        {
            var number = entries.ToString(CultureInfo.InvariantCulture);
            var word = entries == 1 ? " entry" : " entries";
            var entriesWidth = ImGui.CalcTextSize(number + word).X;
            float iconWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                iconWidth = ImGui.CalcTextSize(FontAwesomeIcon.History.ToIconString()).X + (4 * scale);
            }

            var ageWidth = plot.Age is { } a ? iconWidth + ImGui.CalcTextSize(a).X : 0;
            var midWidth = Math.Max(entriesWidth, ageWidth);
            var x = limit - midWidth;
            ImGui.SetCursorScreenPos(new Vector2(x, y1));
            ImGui.TextColored(Theme.Text, number);
            ImGui.SameLine(0, 0);
            ImGui.TextColored(Theme.Muted, word);
            if (plot.Age is { } age)
            {
                ImGui.SetCursorScreenPos(new Vector2(x, y2));
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(plot.AgeColour, FontAwesomeIcon.History.ToIconString());
                }

                ImGui.SameLine(0, 4 * scale);
                ImGui.TextColored(plot.AgeColour, age);
            }

            limit = x - gap;
        }

        // Left: icon, then Ward · Plot over the detail line, clipped before the next column.
        ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + ((line + rowGap) / 2)));
        Widgets.DistrictIcon(plot.District);
        var textX = ImGui.GetItemRectMax().X + (8 * scale);
        ImGui.PushClipRect(new Vector2(textX, origin.Y - pad.Y), new Vector2(limit, origin.Y + height), true);
        ImGui.SetCursorScreenPos(new Vector2(textX, y1));
        ImGui.TextColored(Theme.Text, $"Ward {plot.Ward} · Plot {plot.Plot}");
        ImGui.SetCursorScreenPos(new Vector2(textX, y2));
        ImGui.TextColored(Theme.Muted, plot.Detail);
        if (plot.Buyers is { } buyers)
        {
            Widgets.DrawBuyerIcons(new Vector2(ImGui.GetItemRectMax().X + (6 * scale), y2), buyers.Personal, buyers.FreeCompany, Theme.Muted);
        }

        ImGui.PopClipRect();
    }

    /// <summary>An item strip: icon, title over detail on the left, value over note on the right.</summary>
    private void DrawItem(AlertItemRow row, long id, int index)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        var pad = new Vector2(10, 7) * scale;
        var rowGap = 2 * scale;
        var height = (line * 2) + rowGap + (pad.Y * 2) + (2 * scale);
        using var child = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Surface2);
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 8 * scale)
            .Push(ImGuiStyleVar.WindowPadding, pad)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(6, 0) * scale);
        using var strip = ImRaii.Child($"##alert-item-{id}-{index}", new Vector2(-1, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoInputs);
        if (!strip)
        {
            return;
        }

        var origin = ImGui.GetCursorScreenPos();
        var y1 = origin.Y;
        var y2 = origin.Y + line + rowGap;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        var valueWidth = row.Value is { } v ? ImGui.CalcTextSize(v).X : 0;
        var noteWidth = row.Note is { } n ? ImGui.CalcTextSize(n).X : 0;
        var rightWidth = Math.Max(valueWidth, noteWidth);
        if (row.Value is { } value)
        {
            ImGui.SetCursorScreenPos(new Vector2(right - valueWidth, y1));
            ImGui.TextColored(Theme.Good, value);
        }

        if (row.Note is { } note)
        {
            ImGui.SetCursorScreenPos(new Vector2(right - noteWidth, y2));
            ImGui.TextColored(Theme.Muted, note);
        }

        var textX = origin.X;
        if (row.Icon != 0)
        {
            var size = (line * 2) + rowGap;
            var wrap = Plugin.TextureProvider.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(row.Icon)).GetWrapOrEmpty();
            ImGui.GetWindowDrawList().AddImageRounded(wrap.Handle, origin, origin + new Vector2(size, size), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 4 * scale);
            textX += size + (8 * scale);
        }

        var limit = right - rightWidth - (rightWidth > 0 ? 14 * scale : 0);
        ImGui.PushClipRect(new Vector2(textX, origin.Y - pad.Y), new Vector2(limit, origin.Y + height), true);
        ImGui.SetCursorScreenPos(new Vector2(textX, y1));
        ImGui.TextColored(Theme.Text, row.Title);
        ImGui.SetCursorScreenPos(new Vector2(textX, y2));
        ImGui.TextColored(Theme.Muted, row.Detail);
        ImGui.PopClipRect();
    }

    /// <summary>
    /// The login summary's body (Renomaly approved estatekeeper/login-summary-concept.png, 2026-12-16): the lottery
    /// line in a strip, then one clickable line per row (tone tile, district icon, title and grey detail, value on the
    /// right), then "+N more on the Overview".
    /// </summary>
    private void DrawSummary(SummaryCard card, long id)
    {
        var summary = card.Summary;
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        ImGuiHelpers.ScaledDummy(2f);

        // The lottery line.
        var phase = summary.Phase;
        var pad = new Vector2(10, 6) * scale;
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Surface2))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 7 * scale).Push(ImGuiStyleVar.WindowPadding, pad))
        {
            using var strip = ImRaii.Child($"##summary-phase-{id}", new Vector2(-1, line + (6 * scale) + (pad.Y * 2)), false,
                ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoInputs);
            if (strip)
            {
                Widgets.Pill(phase.Pill, Theme.PhaseColor(phase.Phase));
                ImGui.SameLine(0, 8 * scale);
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (3 * scale));
                ImGui.TextColored(Theme.Text, phase.Countdown);
                if (phase.Progress is { } progress)
                {
                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(Theme.Muted, $" · {progress}");
                }
            }
        }

        // The rows.
        var rows = summary.Shown;
        var rowHeight = Math.Max(line, 22 * scale) + (8 * scale);
        var draw = ImGui.GetWindowDrawList();
        var left = ImGui.GetCursorScreenPos().X;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var top = ImGui.GetCursorScreenPos().Y;
            var colour = SummaryColour(row.Tone);
            ImGui.InvisibleButton($"##summary-row-{id}-{i}", new Vector2(right - left, rowHeight));
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                draw.AddRectFilled(new Vector2(left - (4 * scale), top), new Vector2(right + (4 * scale), top + rowHeight), ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface3, 0.6f)), 5 * scale);
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.SetTooltip(row.Target is null ? "Open the shopping run window" : "Open it in EstateKeeper");
            }

            if (ImGui.IsItemClicked())
            {
                card.Open(row);
            }

            var after = ImGui.GetCursorScreenPos();
            var mid = top + (rowHeight / 2);

            // Tone tile.
            var tile = 20 * scale;
            var tileAt = new Vector2(left, mid - (tile / 2));
            draw.AddRectFilled(tileAt, tileAt + new Vector2(tile, tile), ImGui.GetColorU32(Theme.WithAlpha(colour, 0.15f)), 5 * scale);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var glyph = SummaryIcon(row.Kind).ToIconString();
                var glyphSize = ImGui.CalcTextSize(glyph) * 0.8f;
                draw.AddText(UiBuilder.IconFont, ImGui.GetFontSize() * 0.8f, tileAt + ((new Vector2(tile, tile) - glyphSize) / 2), ImGui.GetColorU32(colour), glyph);
            }

            var x = left + tile + (8 * scale);
            if (row.Place is { } place)
            {
                ImGui.SetCursorScreenPos(new Vector2(x, mid - (line / 2)));
                Widgets.DistrictIcon(place.District);
                x = ImGui.GetItemRectMax().X + (8 * scale);
            }

            // Value and chevron on the right.
            var chevron = FontAwesomeIcon.ChevronRight.ToIconString();
            float chevronWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                chevronWidth = ImGui.CalcTextSize(chevron).X * 0.7f;
                draw.AddText(UiBuilder.IconFont, ImGui.GetFontSize() * 0.7f, new Vector2(right - chevronWidth, mid - (line * 0.35f)), ImGui.GetColorU32(Theme.Faint), chevron);
            }

            var limit = right - chevronWidth - (8 * scale);
            if (row.Value is { } value)
            {
                var valueWidth = ImGui.CalcTextSize(value).X;
                draw.AddText(new Vector2(limit - valueWidth, mid - (line / 2)), ImGui.GetColorU32(row.Tone == DigestTone.Watch || row.Tone == DigestTone.Chore ? Theme.Text : colour), value);
                limit -= valueWidth + (12 * scale);
            }

            // Title, then the grey detail, clipped before the value.
            draw.PushClipRect(new Vector2(x, top), new Vector2(limit, top + rowHeight), true);
            draw.AddText(new Vector2(x, mid - (line / 2)), ImGui.GetColorU32(Theme.Text), row.Title);
            var detail = row.CardDetail;
            if (detail.Length > 0)
            {
                draw.AddText(new Vector2(x + ImGui.CalcTextSize(row.Title).X, mid - (line / 2)), ImGui.GetColorU32(Theme.Muted), $" · {detail}");
            }

            draw.PopClipRect();
            if (i < rows.Count - 1)
            {
                draw.AddLine(new Vector2(left, top + rowHeight), new Vector2(right, top + rowHeight), ImGui.GetColorU32(Theme.WithAlpha(Theme.Border, 0.8f)));
            }

            ImGui.SetCursorScreenPos(after);
        }

        if (summary.MoreLine is { } more)
        {
            ImGui.TextColored(Theme.Faint, more);
        }
    }

    private static Vector4 SummaryColour(DigestTone tone) => tone switch
    {
        DigestTone.Urgent => Theme.Danger,
        DigestTone.Soon => Theme.Results,
        DigestTone.Shopping => Theme.Shop,
        DigestTone.Chore => Theme.Results,
        _ => Theme.Accent,
    };

    private static FontAwesomeIcon SummaryIcon(SummaryRowKind kind) => kind switch
    {
        SummaryRowKind.Claim => FontAwesomeIcon.ExclamationCircle,
        SummaryRowKind.Refund => FontAwesomeIcon.Coins,
        SummaryRowKind.CheckResult => FontAwesomeIcon.Search,
        SummaryRowKind.RecordResult => FontAwesomeIcon.PenSquare,
        SummaryRowKind.Home => FontAwesomeIcon.Home,
        SummaryRowKind.Chore => FontAwesomeIcon.Tasks,
        SummaryRowKind.WatchOpened => FontAwesomeIcon.Ticket,
        SummaryRowKind.WatchBusier => FontAwesomeIcon.ArrowTrendUp,
        SummaryRowKind.WatchSold => FontAwesomeIcon.Tag,
        SummaryRowKind.ShoppingDoubt => FontAwesomeIcon.QuestionCircle,
        SummaryRowKind.SavedSearch => FontAwesomeIcon.Bell,
        SummaryRowKind.PriceDrop => FontAwesomeIcon.ArrowTrendDown,
        _ => FontAwesomeIcon.ShoppingCart,
    };

    private static void Badge(FontAwesomeIcon icon, Vector4 colour)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var size = 22 * scale;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(size, size), ImGui.GetColorU32(Theme.WithAlpha(colour, 0.14f)), 6 * scale);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var text = icon.ToIconString();
            ImGui.SetCursorScreenPos(pos + ((new Vector2(size, size) - ImGui.CalcTextSize(text)) / 2));
            ImGui.TextColored(colour, text);
        }

        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(new Vector2(size, size));
    }

    private void Close(Live live) => shown.Remove(live);

    private static Vector4 ToneColour(AlertTone tone) => tone switch
    {
        AlertTone.Opportunity => Theme.Good,
        AlertTone.Deadline => Theme.Caution,
        AlertTone.Risk => Theme.Bad,
        _ => Theme.Accent,
    };

    /// <summary>"2h ago" for a scan age.</summary>
    internal static string Ago(TimeSpan age) =>
        age.TotalHours < 1 ? $"{Math.Max(1, (int)age.TotalMinutes).ToString(CultureInfo.InvariantCulture)}m ago"
        : age.TotalDays < 1 ? $"{((int)age.TotalHours).ToString(CultureInfo.InvariantCulture)}h ago"
        : $"{((int)age.TotalDays).ToString(CultureInfo.InvariantCulture)}d ago";

    private sealed class Live(AlertToast toast, long id)
    {
        public AlertToast Toast { get; } = toast;

        public long Id { get; } = id;

        public float Elapsed { get; set; }
    }
}
