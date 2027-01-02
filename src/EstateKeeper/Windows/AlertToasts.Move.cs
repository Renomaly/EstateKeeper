using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Notifications;

namespace EstateKeeper.Windows;

/// <content>
/// Moving the cards (Renomaly, 2027-01-02): dragging one by any part of it that isn't a button takes the whole stack along,
/// and the cards show up there from then on.
/// </content>
internal sealed partial class AlertToasts
{
    private const string MoveKey = "move-alerts";

    // What the mouse went down on, and where the first card's corner was drawn last.
    private Hold? held;
    private Vector2 firstAt;

    private AlertPlace PlaceNow
    {
        get
        {
            var corner = plugin.Configuration.AlertCorner;
            return new(corner is AlertCorner.BottomRight or AlertCorner.TopRight, corner is AlertCorner.BottomRight or AlertCorner.BottomLeft, plugin.Configuration.AlertSpot);
        }
    }

    // A press that hasn't moved yet may still be a click.
    private Hold? Dragging => held is { Moved: true } ? held : null;

    /// <summary>Shows a card to drag, for when there's no alert to do it with.</summary>
    public void AddToMove() => Add(new AlertToast(
        AlertTone.Info, FontAwesomeIcon.ArrowsAlt, "Pop-ups", "Drag me where you like", "EstateKeeper's pop-ups show up there from then on.", NavTarget.Open(MainTab.Overview))
    {
        Key = MoveKey,
        Duration = null,
        Buttons = [new AlertButton("Done", () => { }, Primary: true)],
    });

    // Called in a card's window, after everything on it. Only a card's buttons open things (Renomaly, 2026-12-12), and a card
    // without any opens what it's about when it's clicked. It stays up then: only the cross closes it.
    private void TakeHold(Live live, bool hovered)
    {
        // A card that comes up is in front. ImGui keeps the order of windows over a reload of the plugin, and cards have the
        // same names again after one, so the first could come up behind Settings (DalamudQA on PR 233).
        if (ImGui.IsWindowAppearing())
        {
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
        }

        if (Dragging is not null)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            return;
        }

        if (!hovered || ImGui.IsAnyItemHovered())
        {
            return;
        }

        ImGui.SetMouseCursor(Opens(live) ? ImGuiMouseCursor.Hand : ImGuiMouseCursor.ResizeAll);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            held = new Hold(live, ImGui.GetMousePos(), firstAt);
        }
    }

    private static bool Opens(Live live) => live.Toast.Scene is not null || live.Toast.Buttons is not { Count: > 0 };

    // Sees whether the card that the mouse went down on is dragged, was clicked, or was let go of somewhere.
    private void LetGo(List<Live> cards)
    {
        if (held is not { } hold)
        {
            return;
        }

        if (ImGui.IsMouseDown(ImGuiMouseButton.Left) && cards.Count > 0)
        {
            hold.Moved |= Vector2.Distance(ImGui.GetMousePos(), hold.Mouse) >= 4 * ImGuiHelpers.GlobalScale;
            return;
        }

        held = null;
        if (!hold.Moved)
        {
            if (Opens(hold.Live) && cards.Contains(hold.Live))
            {
                plugin.OpenAt(hold.Live.Toast.Target);
            }

            return;
        }

        // The last of them may have closed while it was held: then the corner alone says where they were.
        var was = PlaceNow;
        var size = cards.Count > 0 ? new Vector2(cards[0].Toast.Width * ImGuiHelpers.GlobalScale, cards[0].HeightAt(ImGuiHelpers.GlobalScale) ?? 0) : Vector2.Zero;
        var from = firstAt - new Vector2(was.Right ? size.X : 0, was.Bottom ? size.Y : 0);
        var viewport = ImGui.GetMainViewport();
        var now = AlertPlace.Of(from, from + size, viewport.WorkPos, viewport.WorkSize);
        plugin.Configuration.AlertCorner = (now.Right, now.Bottom) switch
        {
            (true, true) => AlertCorner.BottomRight,
            (true, false) => AlertCorner.TopRight,
            (false, true) => AlertCorner.BottomLeft,
            _ => AlertCorner.TopLeft,
        };
        plugin.Configuration.AlertSpot = now.Spot;
        plugin.SaveConfiguration();
    }

    private sealed class Hold(Live live, Vector2 mouse, Vector2 corner)
    {
        public Live Live { get; } = live;

        /// <summary>Gets where the mouse went down.</summary>
        public Vector2 Mouse { get; } = mouse;

        /// <summary>Gets where the first card's corner was then.</summary>
        public Vector2 Corner { get; } = corner;

        /// <summary>Gets or sets a value indicating whether it has been dragged since.</summary>
        public bool Moved { get; set; }
    }
}
