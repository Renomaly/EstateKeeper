using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Props;

namespace EstateKeeper.Windows;

/// <content>
/// The cards with a thing that moves (Renomaly approved notifications.png, 2026-12-26): it stands in the front door's room,
/// with the words beside it. What the plain card has under its words stands on the floor.
/// </content>
internal sealed partial class AlertToasts
{
    // Where the words start, and how far they stay from the right side.
    private const float WordsX = 150;
    private const float WordsEnd = 16;

    // The floor under a card with nothing on it, and what is left free of it above a plot, a piece or the buttons.
    private const float BareFloor = 36;
    private const float FreeFloor = 22;
    private const float FreeAboveButtons = 12;

    // How tall a thing is that hangs on the wall, how far it starts above its own zero, and the lowest wall that has room for it.
    private const float HangingTall = 94;
    private const float HangingAbove = 5;
    private const float HangingWall = 108;

    // The lamp's own colour, before it takes some of what the card means.
    private static readonly Vector4 Lamp = new(1, 0.86f, 0.58f, 1);

    private float DrawRoom(Live live, AlertProp prop, float delta)
    {
        var toast = live.Toast;
        var scale = ImGuiHelpers.GlobalScale;
        var district = toast.Plot?.District ?? toast.District ?? ResidentialDistrict.Mist;
        var palette = Theme.Settings.ColoursFollowHome ? Palette.For(district) : Palette.Mist;
        var light = IsPlain(toast) ? Lamp : Vector4.Lerp(Lamp, Theme.Of(toast.Tone.Meaning()), 0.55f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoBackground;

        var left = Math.Clamp(toast.Duration is { } duration ? 1f - (live.Elapsed / (float)duration.TotalSeconds) : 1, 0, 1);
        var shown = !Theme.Moving ? 1 : Math.Clamp(live.Age / 0.25f, 0.01f, 1) * (toast.Duration is { } total ? Math.Clamp(((float)total.TotalSeconds - live.Elapsed) / 0.3f, 0.01f, 1) : 1);
        var others = Theme.Palette;
        using var look = Theme.Push(palette);
        using var panel = Theme.OnPanel();

        // The quiet buttons stand on the dark floor, so they let some light through.
        using var quiet = ImRaii.PushColor(ImGuiCol.Button, new Vector4(1, 1, 1, 0.13f)).Push(ImGuiCol.ButtonHovered, new Vector4(1, 1, 1, 0.22f)).Push(ImGuiCol.ButtonActive, new Vector4(1, 1, 1, 0.28f));
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowBorderSize, 0)
            .Push(ImGuiStyleVar.WindowPadding, Pad * scale)
            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8, 5) * scale)
            .Push(ImGuiStyleVar.FramePadding, new Vector2(13, 4.75f) * scale)
            .Push(ImGuiStyleVar.Alpha, shown);

        var height = 0f;
        if (ImGui.Begin($"##estatekeeper-alert-{live.Id}", flags))
        {
            var hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
            live.Age += delta;
            live.Elapsed += hovered ? 0 : delta;

            var origin = ImGui.GetWindowPos();
            var draw = ImGui.GetWindowDrawList();
            var words = MeasureWords(toast);
            var wall = MathF.Max(PropScene.OnWall(prop) ? HangingWall : Room.LowFloor - Room.Top, words + 22);
            var floor = Room.Top + wall;
            DrawStage(live, prop, new PropAbout(district) { Number = toast.Number, Price = toast.OldPrice ?? toast.Plot?.Price, Off = toast.PercentOff }, palette, light, left, floor);

            // The words stand in the middle of the wall beside the thing.
            ImGui.SetCursorScreenPos(origin + (new Vector2(WordsX, Room.Top + MathF.Max(10, (wall - 7 - words) / 2)) * scale));
            DrawWords(toast);
            ImGui.SetCursorScreenPos(origin + (new Vector2(toast.Width - 10, Room.Top + 8) * scale) - new Vector2(ImGui.GetFrameHeight(), 0));
            if (Widgets.IconButton($"##alert-close-{live.Id}", FontAwesomeIcon.Times))
            {
                Close(live);
            }

            DrawOnFloor(live, origin, floor);
            if (toast.Duration is not null && left <= 0)
            {
                Close(live);
            }

            // Only a card's buttons open things (Renomaly, 2026-12-12). A card with no buttons still opens what it's about.
            if (toast.Buttons is not { Count: > 0 } && hovered && !ImGui.IsAnyItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    plugin.OpenAt(toast.Target);
                }
            }

            height = HeightNow();
        }

        ImGui.End();

        // The other cards keep their own colours.
        Theme.Use(others);
        return height;
    }

    // The room and the thing in it. It may reach out of the card, such as a ticket that jumps up.
    private static void DrawStage(Live live, AlertProp prop, PropAbout about, Palette palette, Vector4 light, float left, float floor)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize() / scale;
        draw.PushClipRectFullScreen();
        var room = new Room(draw, origin, size.X, floor, size.Y);
        var lamp = Theme.Moving ? left : 1;
        room.Draw(palette, (new Vector2(Room.Middle, floor - 48), 150, Theme.WithAlpha(light, 0.1f + (0.3f * lamp))));
        var hangs = PropScene.OnWall(prop);
        room.DrawLamplight(lamp, light, shadow: !hangs);
        var time = Theme.Moving ? live.Age : PropScene.Still(prop);

        // What hangs on the wall stays near the ceiling when long words make the wall taller. The rest stands on the floor.
        var top = hangs ? Room.Top + MathF.Min(12, (floor - Room.Top - 7 - HangingTall) / 2) + HangingAbove : floor - 118;
        new PropStage(draw, origin + (new Vector2(Room.Middle - 37, top) * scale)).Draw(PropScene.At(prop, time, Theme.Moving ? left : 0.6f, about));
        if (!Theme.Moving && live.Toast.Duration is not null)
        {
            DrawTimeLeft(left, light);
        }

        draw.PopClipRect();
    }

    // Entries that open and results that are in sound like a deadline, but nothing about them is pressing yet.
    private static bool IsPlain(AlertToast toast) => toast.Tone == AlertTone.Info || toast.Prop is AlertProp.RaffleDrum or AlertProp.Letter;

    private static float WordsRoom(AlertToast toast) => toast.Width - WordsX - WordsEnd;

    // How tall the words beside the thing are.
    private float MeasureWords(AlertToast toast)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var room = WordsRoom(toast) * scale;
        float Tall(IFontHandle font, string text)
        {
            using var pushed = font.Push();
            return text.Length == 0 ? 0 : (ImGui.CalcTextSize(Widgets.WholeNumbers(text, room), false, room).Y + ImGui.GetStyle().ItemSpacing.Y) / scale;
        }

        return Tall(plugin.Fonts.NoteStrong, toast.Kind) + Tall(plugin.Fonts.Stat, toast.Title) + Tall(plugin.Fonts.Note, toast.Body) - 5;
    }

    private void DrawWords(AlertToast toast)
    {
        var scale = ImGuiHelpers.GlobalScale;
        using var group = ImRaii.Group();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (WordsRoom(toast) * scale));
        void Line(IFontHandle font, Vector4 ink, string text)
        {
            if (text.Length > 0)
            {
                using var pushed = font.Push();
                ImGui.TextColored(ink, Widgets.WholeNumbers(text, WordsRoom(toast) * scale));
            }
        }

        Line(plugin.Fonts.NoteStrong, IsPlain(toast) ? Theme.Pale : Theme.Of(toast.Tone.Meaning()), toast.Kind);
        Line(plugin.Fonts.Stat, Theme.Text, toast.Title);
        Line(plugin.Fonts.Note, Theme.Muted, toast.Body);
        ImGui.PopTextWrapPos();
    }

    // What the news is about, and the buttons: beside the thing when they're short enough, and otherwise at the right.
    private void DrawOnFloor(Live live, Vector2 origin, float floor)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var toast = live.Toast;
        var start = origin + (new Vector2(Pad.X, floor) * scale);
        var more = toast.Plot is not null || toast.Items.Count > 0 || toast.Image is not null || toast.Summary is not null || toast.Status is not null;
        if (more)
        {
            ImGui.SetCursorScreenPos(start + new Vector2(0, FreeFloor * scale));
            DrawMore(live);
        }

        var buttons = ButtonsOf(live);
        if (buttons.Count == 0)
        {
            // The card's own foot is as far from the last of it as on the plain card.
            if (!more)
            {
                ImGui.SetCursorScreenPos(start);
                ImGui.Dummy(new Vector2(1, (BareFloor - Pad.Y) * scale));
            }

            return;
        }

        var wide = buttons.Sum(b => Widgets.ButtonWidth(b.Label)) + (ImGui.GetStyle().ItemSpacing.X * (buttons.Count - 1));
        var room = (toast.Width - (2 * Pad.X)) * scale;
        var beside = (WordsX - Pad.X) * scale;
        var x = more || wide > room ? 0 : wide <= room - beside ? beside : room - wide;
        ImGui.SetCursorScreenPos(new Vector2(start.X + x, more ? ImGui.GetCursorScreenPos().Y + (2 * scale) : start.Y + (FreeAboveButtons * scale)));
        DrawButtons(live, buttons);
    }
}
