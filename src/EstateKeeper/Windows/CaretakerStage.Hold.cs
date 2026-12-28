using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Windows;

/// <summary>
/// Caretaker in the player's hand: it's carried to where they want it, or to something they'd like explained, and a click on
/// it hides or shows the field for questions (Renomaly, 2026-12-27: "Can the text field be toggled on and off?").
/// </summary>
internal sealed partial class CaretakerStage
{
    // How long it has to be over a thing before it would explain it, so that it can be carried past, and how long it takes to
    // hop back from there, in seconds.
    private const float Settles = 0.2f;
    private const float FlightSeconds = 0.5f;

    // Where it's held while it's carried: by its hat, so that what's under the pointer stays in sight.
    private static readonly Vector2 Hat = new(0, -192);

    private float hovered;

    // How tooltips and menus look, which the figure's own window has no room for.
    private (Vector2 Padding, float Border) usual;

    private bool Quiet => plugin.Configuration.CaretakerQuiet;

    /// <summary>Hides the field for questions, or shows it again.</summary>
    internal void ToggleField()
    {
        if (visiting)
        {
            // It came with a reminder, which stays there while the field rolls out.
            plugin.Configuration.CaretakerQuiet = false;
            plugin.SaveConfiguration();
            (visiting, focusField) = (false, true);
            return;
        }

        plugin.Configuration.CaretakerQuiet = !Quiet;
        plugin.SaveConfiguration();
        light.Clear();
        (reply, asked, question) = (null, string.Empty, string.Empty);
        if (!Quiet)
        {
            focusField = true;
            Greet();
        }
    }

    // The pointer is on it: a click, the start of being carried, or its menu.
    private void Touch(Vector2 size)
    {
        ImGui.SetCursorScreenPos(ImGui.GetWindowPos());
        ImGui.InvisibleButton("##caretaker", size);
        var clicked = ImGui.IsItemDeactivated() && held is not null && !carried && ImGui.IsItemHovered();
#if TEST_COMMANDS
        Qa.TestHook.Press("caretaker.body", ref clicked);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            hovered += ImGui.GetIO().DeltaTime;
            if (held is null && hovered > 0.7f)
            {
                using var room = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, usual.Padding).Push(ImGuiStyleVar.WindowBorderSize, usual.Border);
                Widgets.Tooltip(Quiet || visiting ? "Click to ask a question. Drag me anywhere, or onto something you'd like explained." : "Click to hide the question field. Drag me anywhere, or onto something you'd like explained.");
            }
        }

        else
        {
            hovered = 0;
        }

        if (ImGui.IsItemActivated())
        {
            held = ImGui.GetMousePos() - place.Feet;
        }

        if (ImGui.IsItemActive() && held is not null && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4 * Scale))
        {
            // From here on the pointer is free for what's under it.
            carried = true;
            (over, overFor) = (null, 0);
            ImGuiP.ClearActiveID();
            light.Clear();
            light.Seek(true);
        }
        else if (ImGui.IsItemDeactivated())
        {
            held = null;
        }

        if (clicked)
        {
            ToggleField();
        }

        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            ImGui.OpenPopup(Menu);
        }

        DrawMenu();
    }

    private void DrawMenu()
    {
        using var content = Theme.PushContent();
        using var items = Widgets.Popup(Menu);
        if (!items)
        {
            return;
        }

        var field = ImGui.MenuItem(Quiet || visiting ? "Show the question field" : "Hide the question field");
        var back = ImGui.MenuItem("Back to the window", plugin.Configuration.CaretakerAt is not null);
        var rest = ImGui.MenuItem("Close");
#if TEST_COMMANDS
        Qa.TestHook.MenuLine("caretaker.field", ref field);
        Qa.TestHook.MenuLine("caretaker.back", ref back);
        Qa.TestHook.MenuLine("caretaker.close", ref rest);
#endif
        if (field)
        {
            ToggleField();
        }

        if (back)
        {
            PutDown(null);
        }

        if (rest)
        {
            Leave();
        }
    }

    /// <summary>It hangs from the pointer, its lantern swinging, until it's let go.</summary>
    private void Carry()
    {
        if (!carried || held is not { } hold)
        {
            return;
        }

        var io = ImGui.GetIO();
        var now = io.DeltaTime > 0 ? io.MouseDelta.X / io.DeltaTime / (CaretakerPlace.Unit * Scale) : 0;
        speed += (now - speed) * Math.Min(1, io.DeltaTime * 14);
        held = Theme.Moving ? Vector2.Lerp(hold, Hat * Scale, Math.Min(1, io.DeltaTime * 12)) : Hat * Scale;

        var found = light.Found();
        overFor = found is not null && over is not null && (found.Key, found.Tip) == (over.Key, over.Tip) ? overFor + io.DeltaTime : 0;
        over = found;
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            return;
        }

        // Let go: over something it explains that, from its own place. Anywhere else it stays.
        var (feet, about) = (place.Feet, overFor >= Settles ? over : null);
        (held, carried, speed, over) = (null, false, 0, null);
        light.Seek(false);
        if (about is null)
        {
            PutDown(feet);
        }
        else if (Theme.Moving)
        {
            flight = (feet, 0, about);
        }
        else
        {
            Explain(about);
        }
    }

    private void Fly(float seconds)
    {
        if (flight is not { } hop)
        {
            return;
        }

        flight = hop with { Time = hop.Time + seconds };
        if (hop.Time + seconds >= FlightSeconds)
        {
            flight = null;
            since = 0;
            Explain(hop.About);
        }
    }

    private void Explain(CaretakerFind about) => Tell(window.Explain(about.Tip, about.Key));

    /// <summary>Lights up what it's held over, and says what happens when it's let go there.</summary>
    private void DrawAsk(ImDrawListPtr draw, CaretakerFind about)
    {
        var scale = Scale;
        var edge = new Vector2(4 * scale);
        var (from, to) = (about.From - edge, about.To + edge);
        for (var i = 1; i <= 6; i++)
        {
            var more = new Vector2(i * 2f * scale);
            draw.AddRect(from - more, to + more, ImGui.GetColorU32(new Vector4(1, 0.706f, 0.353f, 0.26f * (1 - (i / 7f)))), (10 * scale) + more.X, ImDrawFlags.None, 2.2f * scale);
        }

        draw.AddRectFilled(from, to, ImGui.GetColorU32(new Vector4(1, 0.706f, 0.353f, 0.08f)), 10 * scale);
        draw.AddRect(from, to, ImGui.GetColorU32(CaretakerLight.Warm), 10 * scale, ImDrawFlags.None, 2 * scale);

        // Beside its head, where nothing is held.
        const string Words = "Drop me here, and I'll explain this";
        var fonts = plugin.Fonts;
        var pen = new Lettering(draw, Vector2.Zero);
        var wide = pen.Width(fonts.NoteStrong, Words) + 28;
        var screen = window.OnScreen;
        var right = screen is not var (at, room) || place.Feet.X + ((60 + wide) * scale) < at.X + room.X;
        var corner = Vector2.Round(place.Feet + (new Vector2(right ? 58 : -58 - wide, -150) * scale));
        var size = new Vector2(wide, 32) * scale;
        DrawShadow(draw, corner, corner + size, size.Y / 2, 0.9f);
        draw.AddRectFilled(corner, corner + size, ImGui.GetColorU32(Theme.Surface), size.Y / 2);
        draw.AddRect(corner, corner + size, ImGui.GetColorU32(Theme.Border), size.Y / 2, ImDrawFlags.None, 1.5f * scale);
        new Lettering(draw, corner).Write(fonts.NoteStrong, 14, 0, 32, Theme.Text, Words);
    }

    // The field rolls out under its feet, and in again while it's carried or hidden.
    private void Roll(float seconds)
    {
        var wants = phase == Phase.Here && (Unseen || (!Quiet && !visiting)) && !carried && flight is null;
        rollingOut = wants;
        rolled = !Theme.Moving ? wants ? 1 : 0 : Math.Clamp(rolled + (wants ? seconds / 0.35f : -seconds / 0.22f), 0, 1);
    }
}
