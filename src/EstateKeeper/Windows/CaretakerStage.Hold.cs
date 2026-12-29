using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Asking;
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

    private bool Quiet => plugin.Configuration.CaretakerQuiet;

    // Without EstateKeeper's window there's no picture in its header to send it back with, so a click does that once the field is there.
    private bool Goes => !Quiet && !visiting && Beside is null;

    // What it says when it's picked up, one after the other (written by Renomaly, 2026-12-29), and how long it stays.
    private static readonly Speech[] Lifted = [.. ((string[])["Oh! We're moving!", "Mind the roof!", "A change of scenery?", "Where are we going?", "I can walk, you know.", "Do give me a little warning next time!"]).Select(Speech.Of)];
    private const float LiftedSeconds = 2.6f;

    private int lifts = -1;
    private float liftedFor;

    // It was put down by the player, and straightens itself.
    private bool settles;

    private Speech Protest => Lifted[Math.Max(0, lifts) % Lifted.Length];

    private float Protests => Theme.Moving && liftedFor < Protest.Seconds ? Protest.Mouth(Protest.Said(liftedFor)) : 0;

    // Whether it's held beside the window, where it stands by itself. Let go there, it stays with the window again.
    private bool HeldHome => CaretakerPlace.IsHome(place.Feet, Beside, Around, Scale, drawnSize);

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

    // The pointer is on it: a click, or the start of being carried.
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
            // No tooltip: it says by itself what can be done with it (Renomaly, 2026-12-29).
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Wheel();
        }

        if (ImGui.IsItemActivated())
        {
            held = ImGui.GetMousePos() - place.Feet;
        }

        if (ImGui.IsItemActive() && held is not null && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4 * Scale))
        {
            // From here on the pointer is free for what's under it.
            carried = true;
            (over, overFor, liftedFor, settles) = (null, 0, 0, false);
            lifts++;
            ImGuiP.ClearActiveID();
            light.Clear();
            light.Seek(true);
        }
        else if (ImGui.IsItemDeactivated())
        {
            held = null;
        }

        if (clicked && Goes)
        {
            Leave();
        }
        else if (clicked)
        {
            ToggleField();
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
        var now = io.DeltaTime > 0 ? io.MouseDelta.X / io.DeltaTime / (CaretakerPlace.Unit * Own) : 0;
        speed += (now - speed) * Math.Min(1, io.DeltaTime * 14);
        held = Theme.Moving ? Vector2.Lerp(hold, Hat * Own, Math.Min(1, io.DeltaTime * 12)) : Hat * Own;

        liftedFor += io.DeltaTime;
        var found = light.Found();
        overFor = found is not null && over is not null && (found.Key, found.Tip) == (over.Key, over.Tip) ? overFor + io.DeltaTime : 0;
        over = found;
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            return;
        }

        // Let go: over something it explains that, from its own place. Beside the window it goes with that again, and anywhere else it stays.
        var (feet, about) = (HeldHome ? (Vector2?)null : place.Feet, overFor >= Settles ? over : null);
        (held, carried, speed, over) = (null, false, 0, null);
        light.Seek(false);
        if (about is null)
        {
            PutDown(feet);
        }
        else if (Theme.Moving)
        {
            flight = (place.Feet, 0, about);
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

        DrawDrop(draw, "Drop me here, and I'll explain this");
    }

    // What it says as it's picked up, for a moment.
    private void DrawLifted(ImDrawListPtr draw)
    {
        var part = Theme.Moving ? Math.Min(liftedFor / 0.12f, (LiftedSeconds - liftedFor) / 0.25f) : liftedFor < LiftedSeconds ? 1 : 0;
        if (part > 0)
        {
            using var fade = ImRaii.PushStyle(ImGuiStyleVar.Alpha, Math.Min(1, part));
            DrawDrop(draw, Protest.Text);
        }
    }

    // What happens when it's let go, beside its head, where nothing is held.
    private void DrawDrop(ImDrawListPtr draw, string words)
    {
        var scale = Scale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(draw, Vector2.Zero);
        var wide = pen.Width(fonts.NoteStrong, words) + 28;
        var screen = Around;
        var right = screen is not var (at, room) || place.Feet.X + (78 * Own) + (wide * scale) < at.X + room.X;
        var corner = Vector2.Round(place.Feet + (new Vector2(right ? 76 : -72, -150) * Own) - new Vector2(right ? 0 : wide * scale, 0));
        var size = new Vector2(wide, 32) * scale;
        DrawShadow(draw, corner, corner + size, size.Y / 2, 0.9f);
        draw.AddRectFilled(corner, corner + size, ImGui.GetColorU32(Theme.Surface), size.Y / 2);
        draw.AddRect(corner, corner + size, ImGui.GetColorU32(Theme.Border), size.Y / 2, ImDrawFlags.None, 1.5f * scale);
        new Lettering(draw, corner).Write(fonts.NoteStrong, 14, 0, 32, Theme.Text, words);
    }

    // The field comes with the bubble. In one that's there already, it slides in once it's asked for.
    private void Roll(float seconds)
    {
        var wants = Unseen || (!Quiet && !visiting);
        rolled = !Theme.Moving || bubbleTall <= 0 ? wants ? 1 : 0 : Math.Clamp(rolled + ((wants ? seconds : -seconds) / 0.25f), 0, 1);
    }
}
