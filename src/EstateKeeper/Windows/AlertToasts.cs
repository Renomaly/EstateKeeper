using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Props;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Notifications;

namespace EstateKeeper.Windows;

/// <summary>What an alert is about, which sets its icon's colour.</summary>
internal enum AlertTone
{
    /// <summary>Good news about a plot.</summary>
    Opportunity,

    /// <summary>A lottery deadline or a change worth a look.</summary>
    Deadline,

    /// <summary>A risk to the player's home.</summary>
    Risk,

    /// <summary>Everything else.</summary>
    Info,

    /// <summary>Something the player waited for is done.</summary>
    Ready,
}

/// <summary>What the colours of alerts mean.</summary>
internal static class AlertTones
{
    /// <summary>Gets what an alert's colour says.</summary>
    public static Tone Meaning(this AlertTone tone) => tone switch
    {
        AlertTone.Opportunity or AlertTone.Ready => Tone.Good,
        AlertTone.Deadline => Tone.Attention,
        AlertTone.Risk => Tone.Lost,
        _ => Tone.Plain,
    };
}

/// <summary>The plot an alert is about: its address over what it is, and one figure at the right.</summary>
/// <param name="District">Its district.</param>
/// <param name="Ward">Its ward.</param>
/// <param name="Plot">Its number.</param>
/// <param name="Detail">The words under its address, such as its size.</param>
internal sealed record AlertPlot(ResidentialDistrict District, int Ward, int Plot, string Detail)
{
    /// <summary>Gets its price, said after <see cref="Detail"/> when there's room.</summary>
    public string? Price { get; init; }

    /// <summary>Gets who can buy it, shown after its price when there's room.</summary>
    public (bool Personal, bool Company) Buyers { get; init; }

    /// <summary>Gets its entries.</summary>
    public int? Entries { get; init; }

    /// <summary>Gets when its entries were observed, in fewer and fewer words, or nothing.</summary>
    public IReadOnlyList<string> Seen { get; init; } = [];

    /// <summary>Gets what there is to doubt about them because of that.</summary>
    public Tone SeenTone { get; init; }

    /// <summary>Gets the figure at the right (a chance, a time left), or null for none.</summary>
    public string? Value { get; init; }

    /// <summary>Gets the figure's colour, or null for white.</summary>
    public Vector4? ValueColour { get; init; }

    /// <summary>Gets a value indicating whether the figure is a rough estimate (a quiet ~ before it).</summary>
    public bool Rough { get; init; }

    /// <summary>Gets the small line under the figure, such as "likely 8–14%".</summary>
    public string? Note { get; init; }

    /// <summary>Gets a plot that's for sale, with its size, its price and who can buy it.</summary>
    public static AlertPlot ForSale(PlacardInfo plot) => new(plot.District, plot.Ward, plot.Plot, plot.Size.ToString())
    {
        Price = Gil.Short(plot.Price),
        Buyers = (plot.AllowsPersonal, plot.AllowsFreeCompany),
    };
}

/// <summary>
/// A piece an alert is about (price drop alerts, 2026-12-18): its picture when it has one, a line over a quieter one, and
/// a green figure over a note at the right.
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

    /// <summary>Gets the front door with the visitors in it, which takes the plain card's place, or null.</summary>
    public VisitorScene? Scene { get; init; }

    /// <summary>Gets the thing that moves beside the words, or null for the plain card.</summary>
    public AlertProp? Prop { get; init; }

    /// <summary>Gets the district it's about, for the card's colours, when it has no plot of its own.</summary>
    public ResidentialDistrict? District { get; init; }

    /// <summary>Gets the player's lottery number, or null when it isn't known or isn't about one.</summary>
    public int? Number { get; init; }

    /// <summary>Gets how the home that it's about is shown, or null for what's chosen in Settings.</summary>
    public DisplayOption? Display { get; init; }

    /// <summary>Gets a price for the thing to show, before it got cheaper, or null.</summary>
    public string? OldPrice { get; init; }

    /// <summary>Gets how many percent cheaper something got, or null when it isn't about one thing.</summary>
    public int? PercentOff { get; init; }

    /// <summary>Gets the card's width in unscaled pixels (wider for the login summary).</summary>
    public float Width { get; init; } = 380;

    /// <summary>Gets the chat line's text after the title, where it differs from the body (it has no plot strip).</summary>
    public string? ChatText { get; init; }

    /// <summary>Gets item strips shown under the body, such as price drops; empty for none.</summary>
    public IReadOnlyList<AlertItemRow> Items { get; init; } = [];

    /// <summary>Gets a grey line under the item strips, such as "and 1 more", or null.</summary>
    public string? ItemsMore { get; init; }

    /// <summary>Gets a line under the strips in the colour of what it means, such as when a crop dies, or null.</summary>
    public StatusText? Status { get; init; }

    /// <summary>
    /// Gets how the alert reads by now, or null when what it asked for is done: then it goes, and one that is snoozed doesn't
    /// come back. Null for an alert that stays as it is.
    /// </summary>
    public Func<AlertToast?>? Again { get; init; }

    /// <summary>Gets a value indicating whether it's a reminder that Caretaker can bring itself.</summary>
    public bool InPerson { get; init; }
}

/// <summary>The login summary inside an alert card: the lottery line, up to five rows, and "+N more".</summary>
/// <param name="Summary">The summary.</param>
/// <param name="Open">Opens what a row is about.</param>
internal sealed record SummaryCard(LoginSummary Summary, Action<SummaryRow> Open);

/// <summary>
/// EstateKeeper's own alert pop-ups (Renomaly's concept, 2026-12-11): cards stacked in a corner of the screen, three at
/// most with the rest waiting. Each has an icon in its kind's colour, the plot it's about, buttons, and a line that gets
/// shorter until it closes and waits while it's pointed at. Clicking the card opens EstateKeeper at what it is about.
/// Quick confirmations such as "Copied" stay as Dalamud notifications. Dalamud already hides plugin UI in cutscenes and
/// group pose, and these go with it. Every size here is at 100% UI scale.
/// </summary>
internal sealed partial class AlertToasts
{
    // The card's corners, and the room between what's on it and its edge.
    private const float Corner = 14;
    private static readonly Vector2 Pad = new(18, 14);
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

    /// <summary>Has the alerts say how things are by now, and closes those that are done.</summary>
    public void Refresh()
    {
        for (var i = shown.Count - 1; i >= 0; i--)
        {
            if (shown[i].Toast.Again is not { } again)
            {
                continue;
            }

            if (again() is { } still)
            {
                shown[i].Toast = still with { InPerson = shown[i].Toast.InPerson };
            }
            else
            {
                shown.RemoveAt(i);
            }
        }
    }

    /// <summary>Draws the stack. Called from the UI draw loop.</summary>
    public void Draw()
    {
        var now = DateTimeOffset.UtcNow;
        for (var i = snoozed.Count - 1; i >= 0; i--)
        {
            if (snoozed[i].At <= now)
            {
                var toast = snoozed[i].Toast;
                snoozed.RemoveAt(i);
                if ((toast.Again is null ? toast : toast.Again()) is { } still)
                {
                    Add(still with { InPerson = toast.InPerson });
                }
            }
        }

        BringInPerson((float)ImGui.GetIO().DeltaTime);
        var cards = shown.Where(l => l.AsCard).ToList();
        if (cards.Count == 0)
        {
            return;
        }

        using var look = Theme.Push();
        using var panel = Theme.OnPanel();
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

        // Only as many as fit on the screen (DalamudQA on PR 151): the top one of three had its title above the edge.
        // Those that wait keep all of their time.
        // They have the room that Caretaker leaves them.
        var screen = new AlertScreen(viewport.WorkPos.Y + margin, viewport.WorkPos.Y + viewport.WorkSize.Y - margin, bottom);
        (float, float)? TakenOf(Live live) => Taken(right ? x - (live.Toast.Width * scale) : x, live.Toast.Width * scale);
        var showing = AlertStack.Showing(cards.Select(l => (l.HeightAt(scale), TakenOf(l))), screen, gap);
        foreach (var live in cards.Take(showing))
        {
            var width = live.Toast.Width * scale;
            y = AlertStack.Place(y, live.HeightAt(scale) ?? 0, screen, TakenOf(live), gap);
            ImGui.SetNextWindowPos(new Vector2(x, y), ImGuiCond.Always, new Vector2(right ? 1 : 0, bottom ? 1 : 0));
            ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, viewport.WorkSize.Y));
            var height = live.Toast switch
            {
                { Scene: { } scene } => DrawScene(live, scene, delta),

                // Minimal has no pictures.
                { Prop: { } prop } when (live.Toast.Display ?? Theme.Settings.Display) != DisplayOption.Minimal => DrawRoom(live, prop, delta),
                _ => DrawOne(live, delta),
            };
            live.Measured = height > 0 ? (height, scale) : null;
            y += (bottom ? -1 : 1) * (height + gap);
        }
    }

    /// <summary>
    /// How tall the window that is being drawn is, asked after the last thing in it. ImGui keeps a window that sizes itself
    /// hidden for its first frame, and only knows its height after that.
    /// </summary>
    private static float HeightNow() => ImGui.IsWindowAppearing()
        ? ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + ImGui.GetStyle().WindowPadding.Y
        : ImGui.GetWindowHeight();

    private float DrawOne(Live live, float delta)
    {
        var toast = live.Toast;
        var scale = ImGuiHelpers.GlobalScale;
        var colour = Theme.Of(toast.Tone.Meaning());
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize;

        using var bg = ImRaii.PushColor(ImGuiCol.WindowBg, Theme.Surface);
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, Corner * scale)
            .Push(ImGuiStyleVar.WindowBorderSize, scale)
            .Push(ImGuiStyleVar.WindowPadding, Pad * scale)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8, 5) * scale)
            .Push(ImGuiStyleVar.FramePadding, new Vector2(13, 4.75f) * scale);

        var height = 0f;
        if (ImGui.Begin($"##estatekeeper-alert-{live.Id}", flags))
        {
            var hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
            if (toast.Duration is { } duration)
            {
                live.Elapsed += hovered ? 0 : delta;
                var left = Math.Clamp(1f - (live.Elapsed / (float)duration.TotalSeconds), 0f, 1f);
                DrawTimeLeft(left, colour);
                if (left <= 0)
                {
                    Close(live);
                }
            }

            DrawKind(live, colour);
            ImGuiHelpers.ScaledDummy(1f);
            using (plugin.Fonts.Stat.Push())
            {
                Widgets.WrappedText(Theme.Text, toast.Title);
            }

            if (toast.Body.Length > 0)
            {
                using var note = plugin.Fonts.Note.Push();
                Widgets.WrappedText(Theme.Muted, toast.Body);
            }

            DrawMore(live);
            ImGuiHelpers.ScaledDummy(2f);
            DrawButtons(live, ButtonsOf(live));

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

            height = HeightNow();
        }

        ImGui.End();
        return height;
    }

    /// <summary>The card about visitors: the home's front door, which stands out above its room, so the window itself is see-through.</summary>
    private float DrawScene(Live live, VisitorScene scene, float delta)
    {
        var scale = ImGuiHelpers.GlobalScale;
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground;

        // No padding: ImGui cuts off what's drawn within half of it from the edge.
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero).Push(ImGuiStyleVar.WindowBorderSize, 0);
        var size = new Vector2(VisitorCard.Wide, VisitorCard.Tall) * scale;
        ImGui.SetNextWindowSizeConstraints(size, size);
        ImGui.SetNextWindowSize(size);
        if (ImGui.Begin($"##estatekeeper-alert-{live.Id}", flags))
        {
            var origin = ImGui.GetWindowPos();
            var hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
            live.Elapsed += hovered ? 0 : delta;
            new VisitorCard(scene, ImGui.GetWindowDrawList(), origin).Draw(live.Elapsed);
            if (live.Elapsed >= FrontDoor.Seconds)
            {
                Close(live);
            }

            ImGui.SetCursorScreenPos(origin + (new Vector2(VisitorCard.Wide - 12, VisitorCard.RoomTop + 10) * scale) - new Vector2(ImGui.GetFrameHeight(), 0));
            if (Widgets.IconButton($"##alert-close-{live.Id}", FontAwesomeIcon.Times))
            {
                Close(live);
            }

            if (hovered && !ImGui.IsAnyItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    plugin.OpenAt(live.Toast.Target);
                }
            }
        }

        ImGui.End();
        return size.Y;
    }

    /// <summary>What the news is about, under its words: the summary, a picture, the plot and the pieces.</summary>
    private void DrawMore(Live live)
    {
        var toast = live.Toast;
        var scale = ImGuiHelpers.GlobalScale;
        if (toast.Summary is { } summary)
        {
            DrawSummary(summary, live.Id);
        }

        if (toast.Image is { } image && PlotPhotos.Texture(image) is { } texture && texture.Width > 0)
        {
            ImGuiHelpers.ScaledDummy(2f);
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var imageSize = new Vector2(wide, wide * texture.Height / texture.Width);
            ImGui.GetWindowDrawList().AddImageRounded(texture.Handle, at, at + imageSize, Vector2.Zero, Vector2.One, 0xFFFFFFFF, 10 * scale);
            ImGui.Dummy(imageSize);
        }

        if (toast.Plot is { } plot)
        {
            ImGuiHelpers.ScaledDummy(2f);
            DrawPlot(plot);
        }

        for (var i = 0; i < toast.Items.Count; i++)
        {
            ImGuiHelpers.ScaledDummy(i == 0 ? 2f : 1f);
            DrawItem(toast.Items[i]);
        }

        if (toast.ItemsMore is { } more)
        {
            Widgets.Note(more);
        }

        if (toast.Status is { } status)
        {
            DrawStatus(status);
        }
    }

    /// <summary>The line along the card's foot that gets shorter until the card closes by itself.</summary>
    private static void DrawTimeLeft(float left, Vector4 colour)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var draw = ImGui.GetWindowDrawList();
        var from = at + new Vector2(Corner * scale, size.Y - (3 * scale));
        draw.PushClipRect(at, at + size, false);
        draw.AddRectFilled(from, from + new Vector2((size.X - (2 * Corner * scale)) * left, 2 * scale), ImGui.GetColorU32(Theme.WithAlpha(colour, 0.7f)), scale);
        draw.PopClipRect();
    }

    /// <summary>The card's first line: its icon, whose card it is, what kind it is, and the cross that closes it.</summary>
    private void DrawKind(Live live, Vector4 colour)
    {
        const float tall = 26;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var at = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        ImGui.GetWindowDrawList().AddCircleFilled(pen.At(tall / 2, tall / 2), tall / 2 * scale, ImGui.GetColorU32(Theme.WithAlpha(colour, 0.16f)));
        pen.Icon(live.Toast.Icon, tall / 2, tall / 2, 12, colour);
        var foot = pen.Foot(fonts.NoteStrong, tall);
        pen.Stand(tall + 9, foot, new(fonts.NoteStrong, Theme.Pale, "EstateKeeper"), new(fonts.Note, Theme.Muted, $"  {live.Toast.Kind}"));

        // The cross ends where everything else on the card does.
        ImGui.SetCursorScreenPos(at + new Vector2(ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() + (6 * scale), 0));
        if (Widgets.IconButton($"##alert-close-{live.Id}", FontAwesomeIcon.Times))
        {
            Close(live);
        }

        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(ImGui.GetContentRegionAvail().X, tall * scale));
    }

    /// <summary>Gets the card's buttons, the main one first, with the reminder when it offers one.</summary>
    private List<AlertButton> ButtonsOf(Live live)
    {
        var toast = live.Toast;
        var buttons = toast.Buttons.ToList();
        if (toast.Snooze && SnoozeLength(toast.Due, DateTimeOffset.UtcNow) is { } length)
        {
            var label = length >= TimeSpan.FromHours(1) ? "Remind me in 1h" : $"Remind me in {(int)length.TotalMinutes}m";
            buttons.Add(new AlertButton(label, () => snoozed.Add((toast, DateTimeOffset.UtcNow + length))));
        }

        return buttons;
    }

    /// <summary>Draws the card's buttons, on as many rows as they need.</summary>
    private void DrawButtons(Live live, List<AlertButton> buttons)
    {
        var end = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        for (var i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i];
            if (i > 0)
            {
                ImGui.SameLine();
                if (ImGui.GetCursorScreenPos().X + Widgets.ButtonWidth(button.Label) > end)
                {
                    ImGui.NewLine();
                }
            }

            var label = $"{button.Label}##alert-{live.Id}-{i}";
            if (button.Primary ? Widgets.PrimaryButton(label) : Widgets.Button(label))
            {
                button.Run();
                if (button.Closes)
                {
                    Close(live);
                }
            }
        }
    }

    /// <summary>Draws the box that a plot or a piece stands in, and gets what writes on it and how wide it is.</summary>
    private static (Lettering Pen, float Width) Strip(float tall)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, tall * ImGuiHelpers.GlobalScale);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Theme.Background), 10 * ImGuiHelpers.GlobalScale);
        ImGui.Dummy(size);
        return (new Lettering(draw, at), size.X / ImGuiHelpers.GlobalScale);
    }

    // A strip's two lines: how tall it is, where its columns end, and where the letters of each line stand.
    private const float StripTall = 58;
    private const float StripPad = 12;

    private (float First, float Second) StripFeet(Lettering pen) => (8.5f + pen.Foot(plugin.Fonts.Strong, 21), 30 + pen.Foot(plugin.Fonts.Note, 18.9f));

    /// <summary>
    /// The plot: its district's painting, its address over what it is and its entries, and the figure over its note at the
    /// right.
    /// </summary>
    private void DrawPlot(AlertPlot plot)
    {
        const float words = 54;
        var (pen, width) = Strip(StripTall);
        var fonts = plugin.Fonts;
        var (first, second) = StripFeet(pen);
        var (above, under) = (width - StripPad, width - StripPad);
        if (plot.Value is { } value)
        {
            var start = above - pen.Width(fonts.Stat, value);
            pen.Stand(fonts.Stat, start, first, plot.ValueColour ?? Theme.Text, value);
            if (plot.Rough)
            {
                using var figure = fonts.Stat.Push();
                start -= Widgets.TildeWidth() / ImGuiHelpers.GlobalScale;
                Widgets.DrawTilde(pen.At(start, 7), Theme.Muted);
            }

            above = start - 14;
        }

        if (plot.Note is { } note)
        {
            var start = under - pen.Width(fonts.Note, note);
            pen.Stand(fonts.Note, start, second, Theme.Muted, note);
            under = start - 14;
        }

        Widgets.Disc(plot.District, pen.At(StripPad, (StripTall - 32) / 2), 32 * ImGuiHelpers.GlobalScale);
        var address = HousingInfo.Address(plot.District, plot.Ward, plot.Plot);
        address = pen.Width(fonts.Strong, address) <= above - words ? address : HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Plot);
        pen.Stand(fonts.Strong, words, first, Theme.Text, pen.Fit(fonts.Strong, address, above - words));
        DrawDetail(pen, plot, words, second, under - words);
    }

    /// <summary>
    /// Writes what a plot is, who can buy it and its entries. Who can buy it and its price are left out first when they don't
    /// fit, after the longer words for when its entries were observed.
    /// </summary>
    private void DrawDetail(Lettering pen, AlertPlot plot, float x, float foot, float room)
    {
        const float Beside = 9, Line = 18.9f;
        var fonts = plugin.Fonts;
        var font = fonts.Note;
        var count = plot.Entries is { } entries ? PlotCard.EntriesOf(entries) : null;
        foreach (var (price, buyers) in new[] { (true, true), (true, false), (false, false) })
        {
            var what = price && plot.Price is { } costs ? $"{plot.Detail}, {costs}" : plot.Detail;
            var icons = buyers ? Buyers.Width(plot.Buyers.Personal, plot.Buyers.Company) : 0;
            foreach (var seen in plot.Seen.Count > 0 ? plot.Seen : [string.Empty])
            {
                Lettering.Words[] rest = count is null ? []
                    : [new(font, Theme.Muted, icons > 0 ? string.Empty : ", "), new(fonts.NoteStrong, Theme.Text, count), new(font, Theme.Quiet(plot.SeenTone), seen.Length > 0 ? $", {seen}" : string.Empty)];
                if (pen.Width(font, what) + (icons > 0 ? icons + (Beside * (count is null ? 1 : 2)) : 0) + pen.Width(rest) > room)
                {
                    continue;
                }

                x = pen.Stand(font, x, foot, Theme.Muted, what);
                if (icons > 0)
                {
                    x = Buyers.Draw(pen, x + Beside, foot - pen.Foot(font, Line) + (Line / 2), plot.Buyers.Personal, plot.Buyers.Company, Theme.Muted) + Beside;
                }

                pen.Stand(x, foot, rest);
                return;
            }
        }

        pen.Stand(font, x, foot, Theme.Muted, pen.Fit(font, plot.Detail, room));
    }

    /// <summary>A line that says how things stand, after a sign when it's pressing.</summary>
    private void DrawStatus(StatusText status)
    {
        using var note = (status.Tone == Tone.Plain ? plugin.Fonts.Note : plugin.Fonts.NoteStrong).Push();
        if (status.Tone == Tone.Lost)
        {
            Widgets.Icon(FontAwesomeIcon.ExclamationTriangle, Theme.Lost);
            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
        }

        Widgets.WrappedText(Theme.Quiet(status.Tone), status.Words);
    }

    /// <summary>A piece: its picture, its title over its details, and the figure over its note at the right.</summary>
    private void DrawItem(AlertItemRow row)
    {
        var (pen, width) = Strip(StripTall);
        var fonts = plugin.Fonts;
        var (first, second) = StripFeet(pen);
        var (above, under) = (width - StripPad, width - StripPad);
        if (row.Value is { } value)
        {
            above -= pen.Width(fonts.Strong, value);
            pen.Stand(fonts.Strong, above, first, Theme.Good, value);
            above -= 14;
        }

        if (row.Note is { } note)
        {
            under -= pen.Width(fonts.Note, note);
            pen.Stand(fonts.Note, under, second, Theme.Muted, note);
            under -= 14;
        }

        var x = StripPad;
        if (row.Icon != 0)
        {
            Widgets.PiecePicture(row.Icon, pen.At(9, 9), 40 * ImGuiHelpers.GlobalScale);
            x = 60;
        }

        pen.Stand(fonts.Strong, x, first, Theme.Text, pen.Fit(fonts.Strong, row.Title, above - x));
        pen.Stand(fonts.Note, x, second, Theme.Muted, pen.Fit(fonts.Note, row.Detail, under - x));
    }

    /// <summary>
    /// The login summary's body (Renomaly approved estatekeeper/login-summary-concept.png, 2026-12-16): the lottery in a
    /// box of its own, then a row for each thing to do, which opens it when it's clicked, and what is left to the main window.
    /// </summary>
    private void DrawSummary(SummaryCard card, long id)
    {
        const float tall = 45;
        const float words = 36;
        var summary = card.Summary;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        ImGuiHelpers.ScaledDummy(2f);

        var phase = summary.Phase;
        var (line, room) = Strip(36);
        ImGui.GetWindowDrawList().AddCircleFilled(line.At(StripPad + 4, 18), 4 * scale, ImGui.GetColorU32(Theme.Of(LotteryPhases.ToneOf(phase.Phase))));
        var next = line.Write(fonts.Strong, StripPad + 17, 0, 36, Theme.Text, phase.Countdown) + 10;
        if (phase.Progress is { } progress)
        {
            line.Stand(fonts.Note, next, line.Foot(fonts.Strong, 36), Theme.Muted, line.Fit(fonts.Note, progress, room - StripPad - next));
        }

        // The rows stand right under each other, with a thin line between them.
        var draw = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            for (var i = 0; i < summary.Shown.Count; i++)
            {
                var row = summary.Shown[i];
                var colour = Theme.Of(row.Tone.Meaning());
                var at = ImGui.GetCursorScreenPos();
                var pen = new Lettering(draw, at);
                if (ImGui.InvisibleButton($"##summary-row-{id}-{i}", new Vector2(width, tall * scale)))
                {
                    card.Open(row);
                }

                if (ImGui.IsItemHovered())
                {
                    draw.AddRectFilled(at - new Vector2(8 * scale, 0), at + new Vector2(width + (8 * scale), tall * scale), ImGui.GetColorU32(Theme.Surface2), 9 * scale);
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    Widgets.Tooltip(row.Target is null ? "Open the shopping run window" : "Open it in EstateKeeper");
                }
                else if (i > 0)
                {
                    Widgets.Rule(at, width);
                }

                draw.AddCircleFilled(pen.At(13, tall / 2), 13 * scale, ImGui.GetColorU32(Theme.WithAlpha(colour, 0.16f)));
                pen.Icon(SummaryIcon(row.Kind), 13, tall / 2, 12, colour);
                var end = (width / scale) - 14;
                pen.Icon(FontAwesomeIcon.ChevronRight, end + 9, tall / 2, 10, Theme.Middle);
                if (row.Value is { } value)
                {
                    end = pen.Right(fonts.Strong, end, 0, tall, row.Tone is DigestTone.Watch or DigestTone.Chore ? Theme.Text : colour, value) - 12;
                }

                var detail = pen.Width(fonts.Note, row.CardDetail) <= end - words ? row.CardDetail : row.BriefDetail;
                pen.Write(fonts.Strong, words, detail.Length > 0 ? 3 : 0, detail.Length > 0 ? 21 : tall, Theme.Text, pen.Fit(fonts.Strong, row.Title, end - words));
                pen.Write(fonts.Note, words, 22.5f, 18.9f, Theme.Muted, pen.Fit(fonts.Note, detail, end - words));
            }
        }

        if (summary.MoreLine is { } more)
        {
            ImGuiHelpers.ScaledDummy(1f);
            using var note = fonts.Note.Push();
            Widgets.WrappedText(Theme.Muted, more);
        }
    }

    private static FontAwesomeIcon SummaryIcon(SummaryRowKind kind) => kind switch
    {
        SummaryRowKind.Claim => FontAwesomeIcon.ExclamationCircle,
        SummaryRowKind.Refund => FontAwesomeIcon.Coins,
        SummaryRowKind.CheckResult => FontAwesomeIcon.Search,
        SummaryRowKind.RecordResult => FontAwesomeIcon.PenSquare,
        SummaryRowKind.Home => FontAwesomeIcon.Home,
        SummaryRowKind.Chore => FontAwesomeIcon.Tasks,
        SummaryRowKind.Water => FontAwesomeIcon.Tint,
        SummaryRowKind.Harvest => FontAwesomeIcon.Check,
        SummaryRowKind.WatchOpened => FontAwesomeIcon.Ticket,
        SummaryRowKind.WatchBusier => FontAwesomeIcon.ArrowTrendUp,
        SummaryRowKind.WatchSold => FontAwesomeIcon.Tag,
        SummaryRowKind.ShoppingDoubt => FontAwesomeIcon.QuestionCircle,
        SummaryRowKind.SavedSearch => FontAwesomeIcon.Bell,
        SummaryRowKind.PriceDrop => FontAwesomeIcon.ArrowTrendDown,
        _ => FontAwesomeIcon.ShoppingCart,
    };

    private void Close(Live live) => shown.Remove(live);

    /// <summary>"2h ago" for a scan age.</summary>
    internal static string Ago(TimeSpan age) =>
        age.TotalHours < 1 ? $"{Math.Max(1, (int)age.TotalMinutes).ToString(CultureInfo.InvariantCulture)}m ago"
        : age.TotalDays < 1 ? $"{((int)age.TotalHours).ToString(CultureInfo.InvariantCulture)}h ago"
        : $"{((int)age.TotalDays).ToString(CultureInfo.InvariantCulture)}d ago";

    private sealed class Live(AlertToast toast, long id)
    {
        public AlertToast Toast { get; set; } = toast;

        public long Id { get; } = id;

        /// <summary>Gets or sets how much of its time has passed, in seconds. It waits while the card is pointed at.</summary>
        public float Elapsed { get; set; }

        /// <summary>Gets or sets how long it has shown, in seconds.</summary>
        public float Age { get; set; }

        /// <summary>Gets or sets a value indicating whether it shows as a card, and not with Caretaker.</summary>
        public bool AsCard { get; set; }

        /// <summary>Gets or sets how long it has waited for Caretaker, in seconds.</summary>
        public float Waited { get; set; }

        /// <summary>Gets or sets how tall it was when it was last drawn, and the scale it was drawn at.</summary>
        public (float Height, float Scale)? Measured { get; set; }

        /// <summary>Gets how tall it is, or null when it hasn't been drawn at this scale yet.</summary>
        public float? HeightAt(float scale) => Measured is { } drawn && drawn.Scale == scale ? drawn.Height : null;
    }
}
