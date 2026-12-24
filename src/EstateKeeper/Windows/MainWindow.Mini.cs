using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>What the mini window shows: the next things to do in House Hunt, Homes and Shopping, each under its name.</summary>
internal sealed partial class MainWindow
{
    private const float MiniPad = 14;
    private const float MiniHead = 36;
    private const float MiniRow = 44;
    private const float MiniPiece = 32;
    private const int MiniMost = 4;

    // Only for the drawings: the home the player stands in, and the places whose sections are folded.
    private string miniStandsIn = string.Empty;
    private string miniFolds = string.Empty;

    // Whether the yellow button is drawn: the first thing to do has it, as on the pages.
    private bool miniLed;

    internal void DrawMini(MiniWindow window)
    {
        var now = DateTimeOffset.UtcNow;
        var state = plugin.Store.Clock.StateAt(now);
        RefreshPlaceNotes(state, now);
        if (Environment.TickCount64 >= huntAt + HuntRefreshMs)
        {
            WorkOutHunt(state, now);
        }

        WindowHeader.DrawBar("mini", "EstateKeeper", HuntNight, [new("whole", FontAwesomeIcon.ExpandAlt, "Open the whole window", 13), new("minimise", FontAwesomeIcon.Minus, "Minimise", 14), WindowHeader.Close], tall: 44);
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetWindowPos());
        var y = 44f;
        miniLed = false;
        y = DrawMiniPlace(pen, y, MainPlace.HouseHunt, now, DrawMiniHunt);
        y = DrawMiniPlace(pen, y, MainPlace.Homes, now, DrawMiniHomes);
        y = DrawMiniPlace(pen, y, MainPlace.Shopping, now, DrawMiniShopping);
        window.Tall = y + 4;
        Console.WriteLine($"MINI {window.Tall}");
    }

    /// <summary>A place: its name with its note, which opens and folds it, and what is next there. Returns where it ends.</summary>
    private float DrawMiniPlace(Lettering pen, float y, MainPlace place, DateTimeOffset now, Func<Lettering, float, DateTimeOffset, float> body)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var open = !miniFolds.Contains(place.ToString(), StringComparison.Ordinal);
        if (place != MainPlace.HouseHunt)
        {
            Widgets.Rule(pen.At(0, y), MiniWindow.Wide * scale);
        }

        ImGui.SetCursorScreenPos(pen.At(0, y));
        ImGui.InvisibleButton($"##mini-{place}", new Vector2(MiniWindow.Wide, MiniHead) * scale);
        var fonts = plugin.Fonts;
        var foot = y + pen.Foot(fonts.Lead, MiniHead);
        new Lettering(draw, pen.At(MiniPad, 0)).Arrow(open, foot, Theme.Middle);
        pen.Stand(fonts.Lead, MiniPad + 19, foot, Theme.Pale, Places.Name(place));
        if (placeNotes[(int)place] is { } note)
        {
            DrawNote(pen, MiniWindow.Wide - MiniPad - NoteWidth(pen, note.Text, note.Tone), y + (MiniHead / 2), note.Text, note.Tone, Theme.Text);
        }

        y += MiniHead;
        return open ? body(pen, y, now) + 6 : y;
    }

    private float DrawMiniHunt(Lettering pen, float y, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var end = MiniWindow.Wide - MiniPad;
        foreach (var cell in huntCells.Concat(huntEarlier).Where(c => c.Row is not null).Take(MiniMost))
        {
            var row = cell.Row!;
            const float Disc = 28;
            var middle = y + (MiniRow / 2);
            if (row.Plot is { } spot)
            {
                Widgets.Disc(spot.District, pen.At(MiniPad, middle - (Disc / 2)), Disc * scale);
            }

            // What can be done, always at the same place.
            var left = end;
            var deed = HuntDeedsOf(cell, two: false, tight: true).FirstOrDefault();
            if (deed.Kind == HuntDeedKind.Travel && deed.Place is { } to)
            {
                using var shape = new Widgets.Buttons(28);
                left -= 28;
                ImGui.SetCursorScreenPos(pen.At(left, middle - 14));
                DrawMiniTravel(to, $"##mini-travel-{row.CharacterId}", deed.Tip ?? PlotTip);
            }
            else if (deed.Kind == HuntDeedKind.Done)
            {
                left -= 28;
                pen.Icon(FontAwesomeIcon.CheckCircle, left + 14, middle, 16, Theme.Good);
            }
            else if (deed.Kind == HuntDeedKind.Words)
            {
                // The name stands beside it, so it needn't say as whom.
                const string LogIn = "Log in";
                left = end - pen.Width(fonts.Note, LogIn);
                pen.Write(fonts.Note, left, middle - 9.5f, 18.9f, Theme.Muted, LogIn);
            }
            else if (deed.Text is { Length: > 0 })
            {
                using var shape = new Widgets.Buttons(28);
                var words = deed.Brief ?? deed.Text;
                left = end - (Widgets.ButtonWidth(words) / scale);
                ImGui.SetCursorScreenPos(pen.At(left, middle - 14));
                using var colour = Theme.OnButton();
                Widgets.Button($"{words}##mini-{row.CharacterId}");
            }

            // A button's words take the room of the chance.
            left -= 10;
            if (left > end - 50 && huntReads.GetValueOrDefault(row.CharacterId) is { Chance: not null } read)
            {
                left = DrawHuntChance(pen, fonts.Stat, left, y, MiniRow, read, HuntAlign.Right) - 10;
            }

            var x = MiniPad + Disc + 10;
            var top = middle - 20;
            var (status, tone) = HuntWords.Status(row);
            var next = pen.Write(fonts.Strong, x, top, 21, Theme.Text, row.First) + 7;
            pen.Write(fonts.Note, next, top + 1.5f, 18.9f, HuntInk(tone), pen.Fit(fonts.Note, [status, status.Split(',')[0]], left - next));
            var about = row.Plot is { } plot ? pen.FitAddress(fonts.Note, plot.District, plot.Ward, plot.Number, left - x, shortForm: true) : HuntWords.NoPlot(row, cell.Group.Goal is not null);
            pen.Write(fonts.Note, x, top + 21, 18.9f, Theme.Muted, pen.Fit(fonts.Note, about, left - x));
            y += MiniRow;
        }

        return y;
    }

    // On a dark button the pin is white, so only one of them is yellow.
    private void DrawMiniTravel(TravelPlace to, string id, string tip)
    {
        DrawTravel(to, id, TravelLook.FilledIcon, tip, on: miniLed ? (Theme.Surface2, Theme.Text) : null);
        miniLed = true;
    }

    private float DrawMiniHomes(Lettering pen, float y, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var end = MiniWindow.Wide - MiniPad;
        var data = plugin.Store.Data;
        var estates = plugin.Store.Estates;
        var here = HomeStandingIn() ?? (miniStandsIn.Length > 0 ? estates.All.Concat(estates.Shared).FirstOrDefault(e => e.Nickname == miniStandsIn) : null);
        if (here is not null)
        {
            foreach (var project in ProjectsOf(here))
            {
                var items = DecorProjects.ItemsOf(data.Wishlist, project.Id, data.DecorProjects).ToList();
                var ready = PlacingRows.Ready(PiecesOf(project, items).Rows, PlacedAnywhere);
                if (ready.Count == 0)
                {
                    continue;
                }

                // Where the player is, and what they can put down there.
                pen.Icon(FontAwesomeIcon.Home, MiniPad + 7, y + 11, 13, Theme.Good);
                var next = pen.Write(fonts.Strong, MiniPad + 22, y, 22, Theme.Text, HomeText.Name(here));
                pen.Write(fonts.Note, next + 7, y + 1.5f, 18.9f, Theme.Good, "you're here");
                var pieces = ready.Sum(r => r.Pieces);
                pen.Right(fonts.Note, end, y + 1.5f, 18.9f, Theme.Text, $"{Figure(pieces)} to place");
                y += 27;
                foreach (var row in ready.Take(MiniMost + 1))
                {
                    y = DrawMiniPiece(pen, y, IconOf(row.Row.Item.ItemId), row.Row.Item.Name, row.Note, $"×{Figure(row.Pieces)}");
                }

                if (ready.Count > MiniMost + 1)
                {
                    y = DrawMiniMore(pen, y, $"{ready.Count - MiniMost - 1} more kinds");
                }

                return y;
            }
        }

        foreach (var home in estates.All.Where(e => HomeText.Visit(estates.Status(e, now), now, TimeZoneInfo.Local).Soon).Take(MiniMost))
        {
            const float Disc = 28;
            var visit = HomeText.Visit(estates.Status(home, now), now, TimeZoneInfo.Local);
            var middle = y + (MiniRow / 2);
            Widgets.Disc(home.District, pen.At(MiniPad, middle - (Disc / 2)), Disc * scale);
            using (var shape = new Widgets.Buttons(28))
            {
                ImGui.SetCursorScreenPos(pen.At(end - 28, middle - 14));
                DrawMiniTravel(new TravelPlace(home.World, home.District, home.Ward, home.Plot), $"##mini-home-{home.Id}", DoorTip);
            }

            var x = MiniPad + Disc + 10;
            pen.Write(fonts.Strong, x, middle - 20, 21, Theme.Text, pen.Fit(fonts.Strong, HomeText.Shorter(home, HomeText.Name(home)), end - 38 - x));
            DrawVisitNote(pen, x, middle + 1, end - 38 - x, visit, Theme.Muted);
            y += MiniRow;
        }

        return y;
    }

    private float DrawMiniShopping(Lettering pen, float y, DateTimeOffset now)
    {
        if (plugin.Shopping.Running)
        {
            return DrawMiniRun(pen, y, plugin.Shopping);
        }

        if (MiniTrip() is not { } trip || trip.Stops.FirstOrDefault(s => s.Kind != StopKind.Retainers) is not { } stop)
        {
            return y;
        }

        var fonts = plugin.Fonts;
        var end = MiniWindow.Wide - MiniPad;
        var here = stop.Name.Equals(trip.View.Current, StringComparison.OrdinalIgnoreCase);
        pen.Icon(stop.Kind == StopKind.World ? FontAwesomeIcon.Globe : FontAwesomeIcon.Store, MiniPad + 7, y + 11, 13, here ? Theme.Good : Theme.Muted);
        var left = pen.Right(fonts.Note, end, y + 1.5f, 18.9f, Theme.Text, $"{Figure(stop.Pieces.Sum(p => p.Quantity))} to buy") - 8;
        var next = pen.Write(fonts.Strong, MiniPad + 22, y, 22, Theme.Text, pen.Fit(fonts.Strong, stop.Name, left - MiniPad - 22));
        var word = here ? "you're here" : "is next";
        if (next + 6 + pen.Width(fonts.Note, word) <= left)
        {
            pen.Write(fonts.Note, next + 6, y + 1.5f, 18.9f, here ? Theme.Good : Theme.Muted, word);
        }
        y += 27;
        foreach (var piece in stop.Pieces.Take(MiniMost))
        {
            y = DrawMiniPiece(pen, y, IconOf(piece.ItemId), piece.Name, $"×{Figure(piece.Quantity)}", Figure(piece.Each) + Lettering.Coin);
        }

        var more = stop.Pieces.Count - MiniMost;
        var stops = trip.Stops.Count(s => s.Kind != StopKind.Retainers) - 1;
        List<string> rest = [];
        if (more > 0)
        {
            rest.Add($"{more} more here");
        }

        if (stops > 0)
        {
            rest.Add($"{stops} more stop{(stops == 1 ? string.Empty : "s")}");
        }

        return rest.Count > 0 ? DrawMiniMore(pen, y, string.Join(", ", rest)) : y;
    }

    private PlannedTrip? MiniTrip()
    {
        var data = plugin.Store.Data;
        RestoreShoppingSource();
        var lists = ShoppingSources.Lists(data.DecorProjects, data.Wishlist);
        var fromDecorate = ShoppingSources.FromDecorate(data.DecorProjects, data.Wishlist, plugin.Plans.Left, TickedSources());
        if (ShoppingSources.Pick(shoppingOpen, fromDecorate, lists) is { } pick)
        {
            SelectShoppingSource(pick);
        }

        List<SourceItems> all = [.. fromDecorate, .. lists];
        shoppingOrder = [.. all.Select(s => s.Source)];
        var ticked = TickedSources().Select(t => all.FirstOrDefault(s => s.Source == t)).OfType<SourceItems>().ToList();
        if (ticked.Count == 0)
        {
            return null;
        }

        shoppingPreparedFrame = ImGui.GetFrameCount();
        var (view, name) = PrepareShoppingPreview(ticked[0].Project, ticked[0].Items, FurnishingInventory.Totals(data.Furnishings));
        plugin.Planner.Viewed(view, name);
        CountBuyRows(ticked, view);
        return TripOf(ticked, view);
    }

    private float DrawMiniRun(Lettering pen, float y, ShoppingRun run)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var end = MiniWindow.Wide - MiniPad;
        var (current, total) = run.Steps;
        var stops = run.StopNames;
        var where = stops.Count == 0 ? run.HomeWorld : stops[Math.Clamp(current - 1, 0, stops.Count - 1)];
        pen.Icon(FontAwesomeIcon.Globe, MiniPad + 7, y + 11, 13, Theme.Good);
        pen.Write(fonts.Strong, MiniPad + 22, y, 22, Theme.Text, where);
        pen.Right(fonts.Note, end, y + 1.5f, 18.9f, Theme.Text, $"stop {current} of {total}");
        y += 29;
        if (run.Now is { } piece)
        {
            const float Side = 40;
            Widgets.PiecePicture(IconOf(piece.ItemId), pen.At(MiniPad, y), Side * scale);
            var x = MiniPad + Side + 11;
            pen.Write(fonts.Strong, x, y - 4, 21, Theme.Text, pen.Fit(fonts.Strong, piece.Name, end - x));
            var words = run.Paused ? "Paused" : piece.Wanted > 1 ? $"Buying {Math.Min(piece.Bought + 1, piece.Wanted)} of {piece.Wanted}" : "Buying one";
            pen.Write(fonts.Note, x, y + 16, 18.9f, run.Paused ? Theme.Caution : Theme.Muted, words);
            var share = (piece.Bought + (run.AtCounter ? 0.4f : 0)) / Math.Max(1, piece.Wanted);
            draw.AddRectFilled(pen.At(x, y + 38), pen.At(end, y + 43), ImGui.GetColorU32(Theme.Border), 2.5f * scale);
            draw.AddRectFilled(pen.At(x, y + 38), pen.At(x + ((end - x) * share), y + 43), ImGui.GetColorU32(Theme.Accent), 2.5f * scale);
            y += Side + 12;
        }

        var bought = run.Results.Sum(r => r.Bought) + (run.Now?.Bought ?? 0);
        pen.Write(fonts.Note, MiniPad, y, 18.9f, Theme.Muted, $"{Figure(bought)} of {Figure(run.Planned.Pieces)} bought");
        pen.Right(fonts.Note, end, y, 18.9f, Theme.Muted, $"{Figure(run.SpentThisRun)}{Lettering.Coin} spent");
        y += 27;
        using var shape = new Widgets.Buttons(28);
        ImGui.SetCursorScreenPos(pen.At(MiniPad, y));
        var half = (end - MiniPad - 8) / 2;
        using (Theme.MainButton())
        {
            Widgets.IconTextButton(run.Paused ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, run.Paused ? "Resume" : "Pause", new Vector2(half * scale, 0));
        }

        ImGui.SetCursorScreenPos(pen.At(MiniPad + half + 8, y));
        Widgets.Button("Stop##mini-stop", new Vector2(half * scale, 0));
        return y + 28 + 4;
    }

    /// <summary>A piece: its picture, its name with a few quiet words after it, and a figure at the right. Returns where it ends.</summary>
    private float DrawMiniPiece(Lettering pen, float y, uint icon, string name, string about, string figure)
    {
        const float Side = 24;
        var fonts = plugin.Fonts;
        var end = MiniWindow.Wide - MiniPad;
        Widgets.PiecePicture(icon, pen.At(MiniPad, y + ((MiniPiece - Side) / 2)), Side * ImGuiHelpers.GlobalScale);
        var x = MiniPad + Side + 10;
        var left = pen.Right(fonts.Strong, end, y, MiniPiece, Theme.Text, figure) - 8;
        var after = about.Length > 0 ? pen.Width(fonts.Note, about) + 6 : 0;
        var fits = pen.Width(fonts.Body, name) + after <= left - x;
        var next = pen.Write(fonts.Body, x, y, MiniPiece, Theme.Text, pen.Fit(fonts.Body, name, left - x - (about.StartsWith('×') || fits ? after : 0)));
        if (about.StartsWith('×') || fits)
        {
            pen.Write(fonts.Note, next + 6, y, MiniPiece, Theme.Muted, about);
        }

        return y + MiniPiece;
    }

    private float DrawMiniMore(Lettering pen, float y, string words)
    {
        pen.Write(plugin.Fonts.NoteMedium, MiniPad, y + 3, 18.9f, Theme.Accent, words);
        return y + 26;
    }
}
