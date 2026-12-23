using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The Travel button that to-dos, homes, plots and the Address Book share (the redesign's first step, 2026-12-23). A to-do
/// that needs another character names them instead, because going there on this one would be a wasted trip.
/// </summary>
internal sealed partial class MainWindow
{
    private const FontAwesomeIcon TravelIcon = FontAwesomeIcon.MapMarkerAlt;
    private const string DoorTip = "Travel to the door";
    private const string PlotTip = "Travel to the plot";

    private (int Frame, string? Why) travelBlocked = (-1, null);

    /// <summary>How a Travel button looks.</summary>
    private enum TravelLook
    {
        /// <summary>Filled, with its word: the row's main action.</summary>
        Filled,

        /// <summary>A plain button with its word, beside another action that matters as much.</summary>
        Plain,

        /// <summary>Filled, the icon alone: the main action where the word doesn't fit.</summary>
        FilledIcon,

        /// <summary>The icon alone with no button around it, for summary lists.</summary>
        QuietIcon,
    }

    private static ulong LoggedInCharacter => Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0;

    /// <summary>Gets <see cref="Plugin.TravelBlocked"/>, worked out once a frame however many buttons are drawn.</summary>
    private string? TravelBlocked()
    {
        var frame = ImGui.GetFrameCount();
        if (travelBlocked.Frame != frame)
        {
            travelBlocked = (frame, plugin.TravelBlocked);
        }

        return travelBlocked.Why;
    }

    private static float TravelWidth(TravelLook look) =>
        look is TravelLook.Filled or TravelLook.Plain ? Widgets.TravelButtonWidth(TravelIcon) : ImGui.GetFrameHeight();

    /// <summary>Draws Travel to a place. On the way there it's Stop, and the other Travel buttons wait.</summary>
    /// <param name="place">Where it goes.</param>
    /// <param name="id">The button's ImGui id, starting with ##.</param>
    /// <param name="look">How it looks.</param>
    /// <param name="tip">What it does, for its tooltip.</param>
    /// <param name="name">What to call the place in chat, or null for its address.</param>
    private void DrawTravel(TravelPlace place, string id, TravelLook look, string tip = DoorTip, string? name = null)
    {
        var onTheWay = LifestreamTravel.IsTravellingTo(place);
        var blocked = onTheWay ? null : TravelBlocked();
        var fill = onTheWay ? Theme.Danger : Theme.Accent;
        var filled = onTheWay || look is TravelLook.Filled or TravelLook.FilledIcon;
        using (ImRaii.Disabled(blocked is not null))
        using (look == TravelLook.QuietIcon
            ? ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.Text, fill)
            : ImRaii.PushColor(ImGuiCol.Button, fill, filled)
                .Push(ImGuiCol.ButtonHovered, onTheWay ? Theme.WithAlpha(Theme.Danger, 0.85f) : Theme.AccentHover, filled)
                .Push(ImGuiCol.Text, Theme.OnAccent, filled))
        {
            var clicked = look is TravelLook.Filled or TravelLook.Plain
                ? Widgets.TravelButton(onTheWay, TravelIcon, id)
                : Widgets.IconButton(id, onTheWay ? FontAwesomeIcon.Stop : TravelIcon);
            if (clicked && onTheWay)
            {
                LifestreamTravel.Stop();
            }
            else if (clicked)
            {
                LifestreamTravel.Start(place, name);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(onTheWay ? "Stop travelling"
                : blocked ?? (place.Plot is null ? "Travel to the ward. You walk to the apartment building yourself." : tip));
        }
    }

    /// <summary>Draws <see cref="DrawTravel"/> as a line of a plot's menu.</summary>
    private void TravelMenuItem(TravelPlace place)
    {
        if (LifestreamTravel.IsTravellingTo(place))
        {
            if (ImGui.MenuItem("Stop travelling"))
            {
                LifestreamTravel.Stop();
            }

            return;
        }

        var blocked = TravelBlocked();
        using (ImRaii.Disabled(blocked is not null))
        {
            if (ImGui.MenuItem("Travel to this plot"))
            {
                LifestreamTravel.Start(place);
            }
        }

        if (blocked is not null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(blocked);
        }
    }

    /// <summary>Gets the words a row shows when another character has to go, or their short form for a tight row.</summary>
    private string LogInNote(Trip trip, bool brief)
    {
        var who = trip.Who(plugin.Store.Characters.All);
        return brief || !LifestreamTravel.IsAvailable ? $"Log in as {who}" : $"Log in as {who} to travel there";
    }

    /// <summary>Gets the width <see cref="DrawTrip"/> takes.</summary>
    private float TripWidth(Trip trip, bool brief) =>
        trip.Suits(LoggedInCharacter) ? TravelWidth(TravelLook.Filled) : ImGui.CalcTextSize(LogInNote(trip, brief)).X;

    /// <summary>
    /// Draws a row's trip at the cursor, as high as a button: Travel, or who has to log in for it. Returns why it has to
    /// be them while the pointer is over that note, so a row with a tooltip of its own can show one instead of two.
    /// </summary>
    private string? DrawTrip(Trip trip, string id, bool brief, TravelLook look, string tip)
    {
        if (trip.Suits(LoggedInCharacter))
        {
            DrawTravel(trip.Place, id, look, tip);
            return null;
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, LogInNote(trip, brief));
        return ImGui.IsItemHovered() ? $"{LogInNote(trip, brief: false)}. {trip.Why}" : null;
    }

    /// <summary>
    /// Decides where a row's actions go: beside its words when both fit, otherwise under them. The short form of the
    /// log-in note is used when it's what makes them fit.
    /// </summary>
    /// <param name="trip">The row's trip, if it has one.</param>
    /// <param name="words">The width the words need.</param>
    /// <param name="others">The width of the row's other actions, with the space before them.</param>
    /// <param name="room">The width there is for everything.</param>
    private (bool Beside, bool Brief) PlaceActions(Trip? trip, float words, float others, float room)
    {
        float Width(bool brief) => others + (trip is null ? 0 : TripWidth(trip, brief));
        var left = room - words - ImGui.GetStyle().ItemSpacing.X;
        return Width(brief: false) <= left ? (true, false)
            : Width(brief: true) <= left ? (true, true)
            : (false, Width(brief: false) > room);
    }
}
