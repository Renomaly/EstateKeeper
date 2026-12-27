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

        /// <summary>A plain button, the icon alone, in a list where the word doesn't fit.</summary>
        PlainIcon,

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
    /// <param name="words">The button's word, when it says why to go.</param>
    /// <param name="on">Its colours on a picture: the button's and its words'.</param>
    /// <param name="instead">What pressing it does in place of going there at once.</param>
    private void DrawTravel(TravelPlace place, string id, TravelLook look, string tip = DoorTip, string? name = null, string words = "Travel", (Vector4 Fill, Vector4 Words)? on = null, Action? instead = null, Vector2 size = default, FontAwesomeIcon? icon = null)
    {
        var onTheWay = LifestreamTravel.IsTravellingTo(place);
        var blocked = onTheWay ? null : TravelBlocked();
        var filled = onTheWay || look is TravelLook.Filled or TravelLook.FilledIcon;
        using (ImRaii.Disabled(blocked is not null))
        using (look == TravelLook.QuietIcon
            ? ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.Text, onTheWay ? Theme.Lost : Theme.Text)
            : onTheWay ? Theme.StopButton() : on is { } picture ? Theme.PictureButton(picture.Fill, picture.Words) : Theme.MainButton(filled))
        {
            var clicked = look is TravelLook.Filled or TravelLook.Plain
                ? Widgets.TravelButton(onTheWay, icon ?? TravelIcon, id, words, size)
                : Widgets.IconButton(id, onTheWay ? FontAwesomeIcon.Stop : TravelIcon, filled: look != TravelLook.QuietIcon);
            if (clicked && onTheWay)
            {
                LifestreamTravel.Stop();
                plugin.Gardener.ForgetTravel();
            }
            else if (clicked && instead is not null)
            {
                instead();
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

    /// <summary>Draws <see cref="DrawTravel"/> as a line of a menu.</summary>
    private void TravelMenuItem(TravelPlace place, string words = "Travel to this plot")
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
            if (ImGui.MenuItem(words))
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
}
