using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// All gardens (Renomaly approved the mock-ups, 2026-12-24): what grows at every home, with the garden that needs the player
/// first at the top.
/// </summary>
internal sealed partial class MainWindow
{
    // The page isn't about one home. Lavender Beds is the district of flowers.
    private const ResidentialDistrict GardensDistrict = ResidentialDistrict.LavenderBeds;

    // In the order of GardenOrder.
    private static readonly string[] GardenOrders = ["Most urgent first", "Ready first", "In your homes' order"];

    // In the order of GardenFilter.
    private static readonly string[] GardenFilters = ["Everything", "To water", "Ready"];

    private GardenFilter gardenFilter;
    private AllGardens? allGardens;

    /// <summary>Every home with a garden, as it was a moment ago.</summary>
    /// <param name="At">When it was worked out, in the system's ticks.</param>
    /// <param name="Homes">The homes, in the player's order.</param>
    /// <param name="Words">The header's words for them.</param>
    /// <param name="ToWater">How many crops are to be watered today.</param>
    /// <param name="Ready">How many are ready.</param>
    private sealed record AllGardens(long At, IReadOnlyList<HomeGarden> Homes, HeaderWords Words, int ToWater, int Ready);

    private AllGardens GardensNow()
    {
        var ticks = Environment.TickCount64;
        if (allGardens is { } known && ticks - known.At < GardenAgainMs)
        {
            return known;
        }

        var now = DateTimeOffset.UtcNow;
        List<HomeGarden> homes = [];
        foreach (var home in plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared))
        {
            if (GardenOf(home, now) is { } page)
            {
                homes.Add(new HomeGarden(home, page));
            }
        }

        var words = GardenPage.Heading([.. homes.Select(h => h.Page)], new GardenClock(now, TimeZoneInfo.Local));
        return allGardens = new AllGardens(ticks, homes, words, homes.Sum(h => h.Page.Counts.ToWater), homes.Sum(h => h.Page.Counts.Ready));
    }

    /// <summary>The page's row in the list beside a home, once there's a garden.</summary>
    private SideLink[] GardensLink()
    {
        var all = GardensNow();
        if (all.Homes.Count == 0)
        {
            return [];
        }

        var (words, ink) = all switch
        {
            { ToWater: > 0 } => ($"{all.ToWater} to water", Theme.Attention),
            { Ready: > 0 } => ($"{all.Ready} ready", Theme.Good),
            _ => (null as string, Theme.Muted),
        };
        return [new SideLink(Places.Name(MainTab.Gardens), words, false, () => OpenPage(MainTab.Gardens), ink)];
    }

    /// <summary>The most urgent thing about a home's garden, after a small sign. Returns where it ends.</summary>
    /// <param name="ink">Its colour while nothing needs the player.</param>
    /// <param name="brief">Whether to say it in as few words as there are for it.</param>
    private float DrawGardenNote(Lettering pen, float x, float y, float room, GardenPage page, Vector4 ink, bool brief = false)
    {
        const float Line = 18.9f, Sign = 11;
        var note = plugin.Fonts.Note;
        var (state, text) = page.Line;
        ink = text.Tone == Tone.Plain ? ink : Theme.Of(text.Tone);
        pen.Icon(state is BedState.WaterSoon or BedState.Wilting ? FontAwesomeIcon.Tint : FontAwesomeIcon.Seedling, x + (Sign / 2), y + (Line / 2) + 0.5f, Sign, ink);
        var from = x + Sign + 6;
        return pen.Write(note, from, y, Line, ink, pen.Fit(note, brief ? [text.Brief] : text.Ways, room - Sign - 6));
    }

    /// <summary>Opens a home's garden, and a bed in it when there is one to look at.</summary>
    private void OpenGarden(Estate home, IReadOnlyList<BedSpot>? beds = null)
    {
        homeView = HomeView.Garden;
        openBed = beds is [var only] ? PlaceOf(home, only) : null;
        bedAsked = openBed is not null;
        OpenHome(home.Id);
    }

    private void DrawAllGardens(DateTimeOffset now)
    {
        var all = GardensNow();
        if (all.Homes.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(22f);
            Widgets.CentredText(Theme.Muted, "No garden seen yet. Stand in the yard of a home with a garden patch, or go inside one with a flowerpot, and it shows up here.");
            DrawFootView();
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var shape = GardensShape.For(width, SmallWindow);
        DrawGardensBar(all, width);
        if (!shape.Small)
        {
            var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            foreach (var (name, x) in new[] { ("Crop", shape.Crop), ("Where", shape.Where), ("Water", shape.Water), ("Ready", shape.Ready) })
            {
                pen.Write(plugin.Fonts.Note, x, 0, 20, Theme.Muted, name);
            }

            ImGui.SetCursorScreenPos(pen.At(0, 26));
        }

        if (!GoesOn("gardens"))
        {
            return;
        }

        DrawScroll("##gardens", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () => DrawGardenGroups(shape));
        DrawTendQuestion(TendQuestionHere);
        DrawUndo();
    }

    /// <summary>What the page shows of it, and in which order.</summary>
    private void DrawGardensBar(AllGardens all, float width)
    {
        const float Between = 20;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var filter = (int)gardenFilter;
        string?[] counts = [null, Figure(all.ToWater), Figure(all.Ready)];
        if (Widgets.UnderlineTabs("gardens", GardenFilters, ref filter, counts, between: Between, filter: true))
        {
            gardenFilter = (GardenFilter)filter;
        }

        var below = ImGui.GetCursorScreenPos();
        var tabs = (Widgets.TabsWidth(GardenFilters, Between, counts, filter: true) / scale) + 24;
        var order = GardenOrders[(int)plugin.Configuration.GardenOrder];
        var x = width;
        if (plugin.Crops.Crosses.Crossed.Any())
        {
            using var low = new Widgets.Buttons(28);
            var words = SmallWindow ? "Crossbreed" : "Plan a crossbreed";
            x -= Widgets.IconTextButtonWidth(FontAwesomeIcon.Seedling, words) / scale;
            ImGui.SetCursorScreenPos(at + new Vector2(x * scale, 0));
            var plan = Widgets.IconTextButton(FontAwesomeIcon.Seedling, words);
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.crossbreed", ref plan);
#endif
            if (plan)
            {
                OpenPage(MainTab.Crossbreed);
            }

            x -= 18;
        }

        if (all.Homes.Count > 1 && !SmallWindow && x - (Widgets.PlainComboWidth(order) / scale) is var from && from >= tabs)
        {
            x = from - 18;
            ImGui.SetCursorScreenPos(at + new Vector2(from * scale, 0));
            using var orders = Widgets.PlainCombo("##gardens-order", order);
#if QA_BUILD
            Qa.QaProbe.MarkItem("gardens.order");
#endif
            if (orders)
            {
                using var font = plugin.Fonts.Body.Push();
                using var ink = ImRaii.PushColor(ImGuiCol.Text, Theme.Text);
                for (var i = 0; i < GardenOrders.Length; i++)
                {
                    if (ImGui.Selectable(GardenOrders[i], order == GardenOrders[i]))
                    {
                        plugin.Configuration.GardenOrder = (GardenOrder)i;
                        plugin.SaveConfigurationSoon();
                    }
                }
            }
        }

        // When the garden button shows is chosen here, or at the list's end where there's no room for it.
        gardenButtonBeside = !SmallWindow && x - GardenButtonChoiceWidth() >= tabs;
        if (gardenButtonBeside)
        {
            ImGui.SetCursorScreenPos(at + new Vector2((x - GardenButtonChoiceWidth()) * scale, 0));
            DrawGardenButtonChoice();
        }

        ImGui.SetCursorScreenPos(below + new Vector2(0, (SmallWindow ? 6 : 4) * scale));
    }

    private bool gardenButtonBeside;

    private const string GardenButtonLabel = "Garden button";

    private string GardenButtonWords => Array.Find(GardenButtonChoices, c => c.Choice == plugin.Configuration.GardenButton).Words ?? GardenButtonChoices[1].Words;

    private float GardenButtonChoiceWidth() => ((ImGui.CalcTextSize(GardenButtonLabel).X + Widgets.PlainComboWidth(GardenButtonWords)) / ImGuiHelpers.GlobalScale) + 9;

    /// <summary>When the garden button is on screen, in the same words as its own menu.</summary>
    private void DrawGardenButtonChoice()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, GardenButtonLabel);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("A small button you can drag anywhere on screen. Click it for the garden you stand at, or for all of them, without opening EstateKeeper.");
        }

        ImGui.SetCursorScreenPos(at + new Vector2(ImGui.CalcTextSize(GardenButtonLabel).X + (9 * scale), 0));
        using var list = Widgets.PlainCombo("##garden-button-shown", GardenButtonWords);
#if QA_BUILD
        Qa.QaProbe.MarkItem("gardens.button");
#endif
        if (!list)
        {
            return;
        }

        using var font = plugin.Fonts.Body.Push();
        using var ink = ImRaii.PushColor(ImGuiCol.Text, Theme.Text);
        foreach (var (choice, words) in GardenButtonChoices)
        {
            if (ImGui.Selectable(words, plugin.Configuration.GardenButton == choice))
            {
                ChooseGardenButton(choice);
            }
        }
    }

    private void DrawGardenGroups(GardensShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var any = false;
        var homes = GardenList.Sorted(GardensNow().Homes, SmallWindow ? GardenOrder.Urgent : plugin.Configuration.GardenOrder);

        // The gold button goes to the garden that needs the player first, wherever it's listed.
        var first = GardenList.Sorted(homes, GardenOrder.Urgent)[0];
        var urgent = first.Page.Counts is { ToWater: > 0 } or { Ready: > 0 } ? first.Home : null;
        foreach (var (home, page) in homes)
        {
            var rows = GardenList.Shown(page, gardenFilter);
            if (rows.Count == 0 && gardenFilter != GardenFilter.Everything)
            {
                continue;
            }

            if (any)
            {
                ImGui.Dummy(new Vector2(0, (shape.Small ? 11 : 12) * scale));
            }

            DrawGardenHead(home, page, shape, home == urgent);
            any = true;
            foreach (var row in rows)
            {
                DrawGardenRow(home, row, shape);
            }

            if (rows.Count == 0)
            {
                var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                Widgets.Rule(pen.At(0, 0), shape.Width * scale);
                pen.Write(plugin.Fonts.Body, shape.Crop, 0, shape.Height, Theme.Muted, page.Line.Text.Words);
                ImGui.Dummy(new Vector2(shape.Width, shape.Height) * scale);
            }
        }

        if (!any)
        {
            ImGui.Dummy(new Vector2(0, 26 * scale));
            Widgets.CentredText(Theme.Muted, gardenFilter == GardenFilter.ToWater ? "Nothing to water today." : "Nothing to harvest yet.");
        }

        if (!gardenButtonBeside)
        {
            var end = ImGui.GetCursorScreenPos() + new Vector2(0, 14 * scale);
            Widgets.Rule(end, shape.Width * scale);
            ImGui.SetCursorScreenPos(end + new Vector2(0, 8 * scale));
            DrawGardenButtonChoice();
        }

        ImGui.Dummy(new Vector2(0, 16 * scale));
    }

    /// <summary>A home over its rows: its picture, its name, where it is and what garden it has, and the way there.</summary>
    private void DrawGardenHead(Estate home, GardenPage page, GardensShape shape, bool main)
    {
        const float Tall = 30;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        using var low = new Widgets.Buttons(28);
        var trip = Trip.For(home);
        var way = trip is null ? null : TendWayOf(home, DateTimeOffset.UtcNow);
        var words = way?.Words ?? "Travel";
        var end = trip is null ? shape.Width : shape.Width - ((way is null ? Widgets.TravelButtonWidth(TravelIcon, words) : TendButtonWidth(way)) / scale) - 14;
        float x;
        if (Theme.Display == DisplayOption.Minimal)
        {
            Widgets.Disc(home.District, pen.At(0, (Tall - 26) / 2), 26 * scale);
            x = 38;
        }
        else
        {
            DrawHomePicture(home, pen.At(0, 0), new Vector2(45, 29));
            x = 57;
        }

        var name = pen.Fit(fonts.Stat, HomeText.Shorter(home, HomeText.Card(home, HouseSize(home)).Name), end - x);
        var after = x + pen.Width(fonts.Stat, name);

        // The words beside the name open the garden too, so the whole line does up to the button.
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        var clicked = ImGui.InvisibleButton($"##gardens-{home.Id}", new Vector2(end, Tall) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"gardens.{HomeText.Name(home)}", ref clicked);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.GetWindowDrawList().AddRectFilled(pen.At(x, Tall - 3.5f), pen.At(after, Tall - 2.5f), ImGui.GetColorU32(Theme.Pale));
        }

        Widgets.Outline(pen.At(0, 0), pen.At(end, Tall), 6 * scale);
        pen.Write(fonts.Stat, x, 0, Tall, Theme.Pale, name);
        if (!shape.Small)
        {
            var about = home.Nickname is { Length: > 0 } ? HomeText.Address(home) : HomeText.About(home, HouseSize(home), NameOf);
            pen.Write(fonts.Body, after + 13, 0, Tall + 1, Theme.Muted, pen.FitParts(fonts.Body, $"{about}, {page.HoldsBeside}", end - after - 13));
        }

        if (trip is not null)
        {
            ImGui.SetCursorScreenPos(pen.At(end + 14, (Tall - 28) / 2));
            if (way is { Trip: null })
            {
                DrawTendButton(home, way, $"##gardens-tend-{home.Id}", TendQuestionHere, main);
            }
            else
            {
                DrawTravel(trip.Place, $"##gardens-travel-{home.Id}", main ? TravelLook.Filled : TravelLook.Plain, words: words, instead: way is null ? null : () => PressTend(home, way, TendQuestionHere));
            }
        }

        if (clicked)
        {
            OpenGarden(home);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(shape.Width, Tall + (shape.Small ? 7 : 6)) * scale);
    }

    /// <summary>Beds that are doing the same: their crops, which they are, and when they need the player.</summary>
    private void DrawGardenRow(Estate home, GardenRow row, GardensShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var (min, max) = (pen.At(0, 0), pen.At(shape.Width, shape.Height));
        var clicked = ImGui.InvisibleButton($"##gardens-{home.Id}-{row.Where}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"gardens.{HomeText.Name(home)}, {row.Where}", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.LightRow(min, max);
        }

        Widgets.Outline(min, max, 6 * scale);
        Widgets.Rule(min, shape.Width * scale);
        Widgets.PiecePicture(IconOf(row.Beds[0]), pen.At(0, (shape.Height - shape.Picture) / 2), shape.Picture * scale);
        var sign = SignOf(row.Beds[0].Reading);
        var cut = false;
        if (shape.Small)
        {
            var next = row.Next;
            var end = pen.Right(next.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong, shape.Width, 0, shape.Height, Theme.Quiet(next.Tone), next.Words) - 12;
            if (shape.Height >= 40)
            {
                var top = (shape.Height - 37.5f) / 2;
                Cell(fonts.Strong, row.Crops, shape.Crop, end, top, 19.5f, Theme.Text);
                Cell(fonts.Note, row.Where, shape.Crop, end, top + 19.5f, 18, Theme.Muted);
            }
            else
            {
                // On one line the beds give way to the crops.
                var after = pen.Write(fonts.Strong, shape.Crop, 0, shape.Height, Theme.Text, pen.Fit(fonts.Strong, row.Crops, end - shape.Crop)) + 9;
                cut |= pen.Width(fonts.Strong, row.Crops) > end - shape.Crop;
                if (pen.Width(fonts.Note, row.Where) is var wide && wide <= end - after)
                {
                    pen.Write(fonts.Note, after, 0, shape.Height, Theme.Muted, row.Where);
                }
                else
                {
                    cut = true;
                }
            }
        }
        else
        {
            Cell(fonts.Strong, row.Crops, shape.Crop, shape.Where - 14, 0, shape.Height, Theme.Text);
            Cell(fonts.Body, row.Where, shape.Where, shape.Water - 14, 0, shape.Height, Theme.Muted);
            Status(row.Water, shape.Water, shape.Ready - 14, Theme.Muted);
            Status(row.Ready, shape.Ready, shape.Width, Theme.Text);
        }

        if (hovered && cut)
        {
            string[] lines = [row.Crops, row.Where, .. shape.Small ? (string[])[] : [row.Water.Words, row.Ready.Tone == Tone.Plain && row.Ready.Words.Length > 0 ? $"Ready: {row.Ready.Words}" : row.Ready.Words]];
            Widgets.Tooltip(string.Join('\n', lines.Where(l => l.Length > 0)));
        }

        if (clicked)
        {
            OpenGarden(home, row.Beds);
        }

        ImGui.SetCursorScreenPos(min);
        ImGui.Dummy(max - min);

        void Cell(Dalamud.Interface.ManagedFontAtlas.IFontHandle font, string words, float from, float to, float top, float tall, Vector4 ink)
        {
            var shown = pen.Fit(font, words, to - from);
            cut |= shown != words;
            pen.Write(font, from, top, tall, ink, shown);
        }

        // What needs the player has its sign and its colour; the rest is only a time.
        void Status(StatusText text, float from, float to, Vector4 quiet)
        {
            if (text.Tone == Tone.Plain)
            {
                Cell(fonts.Body, text.Words, from, to, 0, shape.Height, quiet);
                return;
            }

            if (sign is { } icon)
            {
                pen.Icon(icon, from + 6, (shape.Height / 2) + 0.5f, 12, Theme.Of(text.Tone));
            }

            Cell(fonts.Strong, text.Words, from + 22, to, 0, shape.Height, Theme.Of(text.Tone));
        }
    }

    /// <summary>Where a row's parts go, at 100% UI scale and counted from the row's left.</summary>
    /// <param name="Small">Whether the window is a small one, which has no columns.</param>
    /// <param name="Width">How wide the row is.</param>
    /// <param name="Height">How tall it is.</param>
    /// <param name="Picture">How large the crop's picture is.</param>
    /// <param name="Crop">Where its name starts.</param>
    /// <param name="Where">Where the beds start.</param>
    /// <param name="Water">Where the watering starts.</param>
    /// <param name="Ready">Where the harvest starts.</param>
    private readonly record struct GardensShape(bool Small, float Width, float Height, float Picture, float Crop, float Where, float Water, float Ready)
    {
        private const float Side = 40, Gap = 14;

        public static GardensShape For(float width, bool small)
        {
            var display = Theme.Display;
            if (small)
            {
                var (tall, side) = display switch { DisplayOption.Immersive => (48f, 34f), DisplayOption.Compact => (44f, 32f), _ => (32f, 24f) };
                return new(true, width, tall, side, side + 11, 0, 0, 0);
            }

            // The crops take the most, then when they need water.
            var (height, picture) = display switch { DisplayOption.Immersive => (40f, 32f), DisplayOption.Compact => (34f, 26f), _ => (30f, 24f) };
            var share = (width - Side - (4 * Gap)) / 4.35f;
            var ready = width - Math.Max(share, 134);
            var water = ready - Gap - Math.Max(share * 1.1f, 160);
            return new(false, width, height, picture, Side + Gap, water - Gap - Math.Max(share * 0.9f, 112), water, ready);
        }
    }
}
