using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The shopping run's own window (Renomaly approved the Daylight mock-ups, 2026-12-23): the review before a run, where it
/// is and what it buys while it goes, the question when a purchase is in doubt, and the report when it ends. Closing it
/// doesn't stop the run; "/estate shop" opens it again.
/// </summary>
internal sealed partial class ShoppingWindow : FoldingWindow
{
    private readonly Plugin plugin;

    // Its body and foot. A low window keeps its header, the piece being bought and its buttons small.
    private WindowFrame frame;
    private bool low;

    // Counts the rows of a frame, so each has an id of its own.
    private int row;

    // Whether the last row still needs the line under it.
    private bool rowOpen;

    // Whether it asked about a purchase in the last frame.
    private bool asked;

    public ShoppingWindow(Plugin plugin)
        : base("EstateKeeper · Shopping run###estatekeeper-shopping", "Shopping run", WindowHeader.Flags)
    {
        this.plugin = plugin;
        Size = new Vector2(520, 560);
        SizeCondition = ImGuiCond.FirstUseEver;

        // Narrow enough to sit beside the game, wide enough that words, figures and buttons stay whole. Dalamud scales it
        // (DalamudQA on PR 101 and PR 103: the figures and the finished report needed 400).
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(400, 240),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
    }

    /// <summary>Gets or sets a value indicating whether the window shows the plan instead of the last report.</summary>
    public bool ShowPlan { get; set; }

    /// <summary>Gets or sets the past run whose report is on show ("View report" in Past runs); null shows the last run's.</summary>
    public ShoppingRunRecord? Viewing { get; set; }

    private static float Scale => ImGuiHelpers.GlobalScale;

    /// <summary>Gets the room for a row, at 100% UI scale.</summary>
    private static float Room => ImGui.GetContentRegionAvail().X / Scale;

    /// <summary>A run's time as the report and Past runs show it: "today 5:42 PM", "yesterday 9:15 PM", "Sunday 9:15 PM", "12 Dec 8:02 PM".</summary>
    internal static string When(DateTimeOffset at, bool capital, string between = " ")
    {
        var english = System.Globalization.CultureInfo.InvariantCulture;
        var local = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local);
        var day = (TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.Local).Date - local.Date).Days switch
        {
            0 => capital ? "Today" : "today",
            1 => capital ? "Yesterday" : "yesterday",
            > 1 and < 7 => local.ToString("dddd", english),
            _ => local.ToString("d MMM", english),
        };
        return $"{day}{between}{local.ToString("h:mm tt", english)}";
    }

    public override void OnClose()
    {
        // Closing the review lets it follow the open list again. A retry or continued run waits with its own list
        // until it starts or the player plans the whole list (PR 31 live check, 2026-12-18: closing lost it).
        plugin.Planner.Unpin();
        Viewing = null;
        confirmedStamp = string.Empty;
    }

    public override void PreDraw()
    {
        WindowOptions.Apply(this, plugin.Configuration, WindowHeader.Flags);
        var run = plugin.Shopping;

        // Nothing more is bought until the player answers, so a question opens the minimised window.
        var asks = run.Unresolved.Count > 0;
        if (asks && !asked && Folded && !run.Quiet)
        {
            OpenWhole();
        }

        asked = asks;
        var name = !run.Running && !ShowPlan && Viewing is { } viewing ? viewing.ProjectName
            : !run.Running && ShowPlan && plugin.ShoppingPreview is { } preview ? preview.ProjectName : run.ProjectName;
        // Automatic shopping is a beta (Renomaly, 2026-12-16): the window says so in its title.
        WindowName = (name.Length > 0 ? $"EstateKeeper · Shopping run (Beta) · {name}" : "EstateKeeper · Shopping run (Beta)") + "###estatekeeper-shopping";
#if QA_BUILD
        Qa.QaMode.Mark(this);
#elif DEV_BUILD
        Dev.DevMode.Mark(this);
#endif
        base.PreDraw();
    }

    protected override void DrawWindow()
    {
        using var contentStyle = Theme.PushContent();
        if (Folded)
        {
            DrawBar("shopping-run", EorzeaTime.IsNight(plugin.Configuration.HomeLight, DateTimeOffset.UtcNow));
            return;
        }

        frame = WindowFrame.Of("shopping-run");
        low = frame.Low;
        row = 0;
        rowOpen = false;
        var run = plugin.Shopping;
        if (run.Running)
        {
            Viewing = null;
            DrawRunning(run);
            return;
        }

        if (run.Unresolved.Count > 0)
        {
            DrawCutOff(run);
            return;
        }

        if (!ShowPlan && (Viewing ?? run.LastRecord ?? WithoutRecord(run)) is { } record)
        {
            DrawReport(record);
            return;
        }

        // The planner prepares the review while the main window draws it. When that window is closed or on
        // another page, ask for it here, so the review never comes up empty. A pinned review (opened from a list, or a
        // retry or continued run) is prepared for its own selection, whichever list the main window shows
        // (restructure, Renomaly 2026-12-18).
        if (ShowPlan && (plugin.ShoppingPreview is null || !plugin.MainWindowOpen || !plugin.ShoppingTabPrepared || plugin.Planner.Pinned is not null))
        {
            try
            {
                plugin.RefreshShoppingPreview();
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "[shopping] the review could not be prepared");
            }
        }

        if (plugin.ShoppingPreview is { } ready)
        {
            DrawReview(ready);
            return;
        }

        // The header has one short line and leaves it out when it's small, so what to do is in the window itself.
        DrawHeader("Nothing planned", "Pick a list in Shopping first", string.Empty);
        frame.Body(() => Quiet("Open a project or list in Shopping, then click Review in its plan."));
        frame.Foot(
            [new WindowFrame.Button("close", "Close", () => IsOpen = false)],
            [new WindowFrame.Button("shopping", "Open Shopping", () => plugin.OpenMain(NavTarget.Open(MainTab.Shopping)), Icon: FontAwesomeIcon.ShoppingCart, Main: true)]);
    }

    /// <summary>Draws the market above everything, with where the run is or how it went.</summary>
    /// <param name="title">Where it is, or how it went.</param>
    /// <param name="line">A few words under that.</param>
    /// <param name="few">Fewer words, for a low window.</param>
    /// <param name="about">What the run is for.</param>
    private void DrawHeader(string title, string line, string few, string about = "")
    {
        // The first is in place of a checkbox (Renomaly, 2026-12-14).
        var main = new WindowHeader.Button("main", FontAwesomeIcon.WindowRestore, plugin.MainWindowOpen ? "Hide the main EstateKeeper window" : "Show the main EstateKeeper window", 13);
        ReadOnlySpan<WindowHeader.Button> buttons = CanFold ? [main, MinimiseButton, WindowHeader.Close] : [main, WindowHeader.Close];
        var night = EorzeaTime.IsNight(plugin.Configuration.HomeLight, DateTimeOffset.UtcNow) ? 1 : 0;
        var clicked = WindowHeader.DrawMarket("shopping-run", ("Shopping run", "BETA", about), title, line, few, night, buttons);
        FoldOn(clicked, ImGui.GetCursorPosY() / Scale);
        switch (clicked?.Id)
        {
            case "main":
                plugin.ToggleMainWindow();
                break;
            case "close":
                IsOpen = false;
                break;
        }
    }

    // The parts the review, the run and its report are made of.

    private void Rows(Action draw) => frame.Body(draw, rows: true);

    private static void Gap(float tall) => ImGui.Dummy(new Vector2(0, tall * Scale));

    private static Lettering Pen() => new(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());

    /// <summary>Gets how tall the row of a piece is, and its picture.</summary>
    private static (float Row, float Picture) PieceShape => Theme.Display switch
    {
        DisplayOption.Immersive => (42, 32),
        DisplayOption.Compact => (36, 28),
        _ => (30, 22),
    };

    private static float FactTall => PieceShape.Row - 6;

    /// <summary>Writes a paragraph in smaller, quiet letters.</summary>
    private void Quiet(string text, Vector4? colour = null)
    {
        using var font = plugin.Fonts.Note.Push();
        Widgets.WrappedText(colour ?? Theme.Muted, text);
    }

    /// <summary>Says something the player should know, with a mark before it in the same colour.</summary>
    private static void Say(Vector4 colour, string text, FontAwesomeIcon icon = FontAwesomeIcon.ExclamationTriangle)
    {
        Gap(7);
        var at = ImGui.GetCursorScreenPos();
        Widgets.DrawIcon(icon, at + new Vector2(8 * Scale, ImGui.GetTextLineHeight() / 2), 13 * Scale, ImGui.GetColorU32(colour));
        ImGui.SetCursorScreenPos(at + new Vector2(25 * Scale, 0));
        Widgets.WrappedText(colour, text);
        Gap(7);
    }

    /// <summary>Draws the line under the last row, where there is one.</summary>
    private void EndRows()
    {
        if (rowOpen)
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), Room * Scale);
            rowOpen = false;
        }
    }

    /// <summary>Writes the name of a group of rows, with a few words at the right.</summary>
    private void Group(string name, string? note = null)
    {
        EndRows();
        Gap(GroupGap);
        var fonts = plugin.Fonts;
        var pen = Pen();
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, name);
        if (note is not null && pen.Width(fonts.Stat, name) + 14 + pen.Width(fonts.Note, note) <= Room)
        {
            pen.Right(fonts.Note, Room, 0, 22.5f, Theme.Muted, note);
        }

        Gap(GroupTall - GroupGap);
    }

    private const float GroupGap = 10;
    private const float GroupTall = 39;

    /// <summary>One thing about the run: its name, and what it is at the right, or under it in a narrow window.</summary>
    /// <param name="name">What it's about.</param>
    /// <param name="value">What it is. "¤" is a coin.</param>
    /// <param name="colour">Its colour when it means something.</param>
    /// <param name="note">A few words after the name, left out when there's no room for them.</param>
    /// <param name="tip">What it says when it's pointed at.</param>
    /// <param name="line">Whether there's a line above it.</param>
    private void Fact(string name, string value, Vector4? colour = null, string? note = null, string? tip = null, bool line = true)
    {
        var fonts = plugin.Fonts;
        var pen = Pen();
        var width = Room;
        var tall = FactTall;
        if (line)
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), width * Scale);
        }

        var ink = colour ?? Theme.Text;
        var end = pen.Write(fonts.Body, 0, 0, tall, Theme.Muted, name);
        var wide = pen.Width(fonts.Strong, value);
        if (end + 16 + wide <= width)
        {
            pen.Right(fonts.Strong, width, 0, tall, ink, value);
            if (note is not null && end + 8 + pen.Width(fonts.Note, note) + 16 + wide <= width)
            {
                pen.Stand(fonts.Note, end + 8, pen.Foot(fonts.Body, tall), Theme.Muted, note);
            }
        }
        else
        {
            var top = tall - 6;
            foreach (var words in pen.Wrap(fonts.Strong, value, width))
            {
                pen.Right(fonts.Strong, width, top, 21, ink, words);
                top += 21;
            }

            tall = top + 8;
        }

        ImGui.Dummy(new Vector2(width, tall) * Scale);
        rowOpen = true;
        if (tip is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }
    }

    /// <summary>A piece: its picture and name, how many and for how much at the right, and what else there is to say under it.</summary>
    /// <param name="itemId">The piece, or 0 when it isn't known.</param>
    /// <param name="name">Its name.</param>
    /// <param name="right">What stands at the right. "¤" is a coin.</param>
    /// <param name="colour">Its colour when it means something.</param>
    /// <param name="icon">A mark before that.</param>
    /// <param name="under">What stands under the name, each with its colour.</param>
    /// <param name="tip">What it says when it's pointed at.</param>
    /// <param name="market">Whether the market board sells it: a click then opens its prices.</param>
    private void Piece(uint itemId, string name, string right, Vector4? colour = null, FontAwesomeIcon? icon = null, IReadOnlyList<(string Text, Vector4 Colour)>? under = null, string? tip = null, bool market = false)
    {
        var fonts = plugin.Fonts;
        var at = ImGui.GetCursorScreenPos();
        var pen = Pen();
        var width = Room;
        var (tall, side) = PieceShape;
        Widgets.Rule(at, width * Scale);

        var ink = colour ?? Theme.Muted;
        var end = width - pen.Width(fonts.Body, right);
        var mark = icon is null ? end : end - 20;
        var left = side + 11;
        var names = pen.Wrap(fonts.Body, name, mark - 12 - left);
        var notes = (under ?? []).Where(u => u.Text.Length > 0).SelectMany(u => pen.Wrap(fonts.Note, u.Text, width - left).Select(t => (Text: t, u.Colour))).ToList();
        var block = (names.Count * 21f) + (notes.Count * 18.5f);
        tall = Math.Max(tall, block + 14);
        var top = (tall - block) / 2;

        Widgets.PiecePicture(IconOf(itemId), pen.At(0, notes.Count + names.Count > 2 ? 7 : (tall - side) / 2), side * Scale);
        pen.Write(fonts.Body, end, top, 21, ink, right);
        if (icon is { } picture)
        {
            pen.Icon(picture, mark + 7, top + 10.5f, 13, ink);
        }

        foreach (var words in names)
        {
            pen.Write(fonts.Body, left, top, 21, Theme.Text, words);
            top += 21;
        }

        foreach (var (words, tone) in notes)
        {
            pen.Write(fonts.Note, left, top, 18.5f, tone, words);
            top += 18.5f;
        }

        Prices(itemId, new Vector2(width, tall) * Scale, market, tip);
        rowOpen = true;
    }

    /// <summary>Takes the room of what was just drawn. A click on a piece the market board sells opens its prices on Universalis.</summary>
    private void Prices(uint itemId, Vector2 size, bool market, string? tip)
    {
        if (!market || itemId == 0 || !plugin.Furniture.IsMarketable(itemId))
        {
            ImGui.Dummy(size);
        }
        else
        {
            if (ImGui.InvisibleButton($"##piece-{row++}", size))
            {
                Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{itemId}");
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            tip = tip is null ? "Click to see its prices on Universalis." : $"{tip}\n\nClick to see its prices on Universalis.";
        }

        if (tip is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }
    }

    private uint IconOf(uint itemId) => itemId == 0 ? 0 : plugin.Furniture.Find(itemId)?.Icon ?? plugin.Market.Find(itemId)?.Icon ?? ItemSources.Icon(itemId);

    /// <summary>Draws a card behind what's drawn in it.</summary>
    /// <param name="padding">The room around what's in it.</param>
    /// <param name="draw">Draws what's in it, given the room it has at 100% UI scale.</param>
    private static void Card(Vector2 padding, Action<float> draw)
    {
        var list = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        list.ChannelsSplit(2);
        list.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(at + (padding * Scale));
        ImGui.BeginGroup();
        draw((width / Scale) - (2 * padding.X));
        ImGui.EndGroup();
        var foot = ImGui.GetItemRectMax().Y + (padding.Y * Scale);
        list.ChannelsSetCurrent(0);
        list.AddRectFilled(at, new Vector2(at.X + width, foot), ImGui.GetColorU32(Theme.Surface), 14 * Scale);
        list.ChannelsMerge();
        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(width, foot - at.Y));
    }

    /// <summary>Gets "3 pieces" or "1 piece".</summary>
    private static string Pieces(int count) => $"{count:N0} piece{(count == 1 ? string.Empty : "s")}";

    /// <summary>Names what is paid in gil and in other currencies. Gil is only left out when something else is paid instead.</summary>
    /// <param name="gil">The gil.</param>
    /// <param name="others">The other currencies and how much of each.</param>
    internal static string Paid(long gil, IEnumerable<(string Currency, long Amount)> others)
    {
        List<string> parts = [.. others.Where(o => o.Amount > 0).Select(o => Sum(o.Amount, o.Currency))];
        return string.Join(", ", gil > 0 || parts.Count == 0 ? parts.Prepend(Sum(gil)) : parts);
    }

    /// <summary>Says which currencies the player holds too little of for a trip, or null when there's enough or it isn't known.</summary>
    /// <param name="needs">What the trip pays in each currency.</param>
    /// <param name="held">Gets how much of a currency the player holds.</param>
    internal static string? TooFew(IEnumerable<ShoppingRun.CurrencyNeed> needs, Func<uint, long?> held)
    {
        List<string> few = [.. needs.Select(n => (Need: n, Held: held(n.Currency))).Where(n => n.Held < n.Need.Cost).Select(n => $"{n.Held:N0} of the {Sum(n.Need.Cost, n.Need.Name)}")];
        return few.Count == 0 ? null : $"You have {string.Join(" and ", few)} this trip needs. The run buys as many pieces as that pays for, and the rest stay on your list.";
    }

    /// <summary>Gets the pieces a run left that cost more than the player holds of their currency, one piece each.</summary>
    /// <param name="record">The run.</param>
    /// <param name="offer">Gets the exchange that sells an item and what the player holds of its currency, or null.</param>
    /// <returns>The items, with their currency and what's held of it.</returns>
    internal static Dictionary<uint, (string Currency, long Held)> OutOfReach(ShoppingRunRecord record, Func<uint, (string Currency, long Each, long? Held)?> offer)
    {
        Dictionary<uint, (string Currency, long Held)> items = [];
        foreach (var (item, _, _) in record.Unresolved())
        {
            // Only what the run meant to buy at an exchange: the rest is paid in gil.
            if (item != 0 && record.Lines.Where(l => l.ItemId == item).All(l => l.Currency is not null)
                && offer(item) is { Held: { } held } found && held < found.Each)
            {
                items[item] = (found.Currency, held);
            }
        }

        return items;
    }

    /// <summary>Says which currencies are too low for what a run left, or null when there's enough of each.</summary>
    /// <param name="items">What <see cref="OutOfReach"/> found.</param>
    /// <param name="all">Whether that is everything the run left.</param>
    /// <param name="again">The button that goes on with the rest: "Retry" or "Continue".</param>
    internal static string? WhyOutOfReach(IReadOnlyDictionary<uint, (string Currency, long Held)> items, bool all, string again)
    {
        if (items.Count == 0)
        {
            return null;
        }

        var held = string.Join(" and ", items.Values.Distinct().Select(c => Sum(c.Held, c.Currency)));
        return all
            ? $"You have {held}, too few for one more piece. {again} comes back once you have enough."
            : $"You have {held}, too few for some of these. {again} leaves those out.";
    }

    /// <summary>Gets an amount with its coin, or with the name of the currency an exchange takes.</summary>
    private static string Sum(long amount, string? currency = null) => currency is null ? $"{amount:N0}{Lettering.Coin}" : $"{amount:N0} {currency}";

    /// <summary>Gets a place as a run speaks of it: "on Siren" for a world, "from Material Supplier" for a merchant.</summary>
    private string At(string where) => plugin.Worlds.DataCenterOf(where) is { Length: > 0 } ? $"on {where}" : $"from {where}";
}
