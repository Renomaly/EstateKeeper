using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Caretaker;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Windows;

/// <summary>
/// Caretaker: hops out of EstateKeeper's window, stands beside it, and says the answer itself
/// (Renomaly, 2026-12-27: "Maybe its better if Caretaker pops out of the EstateKeeper window?"). The player can carry it
/// anywhere, and it stays there. It comes only when it's called, and it never buys, enters, plants or travels by itself.
/// </summary>
internal sealed partial class CaretakerStage : IDisposable
{
    private const ImGuiWindowFlags Loose = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
        | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking;

    private const string BubbleWindow = "##estatekeeper-caretaker-bubble";
    private const string FigureWindow = "##estatekeeper-caretaker";
    private static readonly string[] Mine = [BubbleWindow, FigureWindow];
    private const int LongestQuestion = 160;

    // How long it takes to hop out of the window or back into it, in seconds, and how small it is in there.
    private const float HopSeconds = 0.75f;
    private const float InWindow = 0.12f;

    private readonly Plugin plugin;
    private readonly MainWindow window;
    private readonly CaretakerArt art = new();
    private readonly CaretakerLight light = new();
    private readonly CaretakerWardrobe wardrobe = new();
    private CaretakerMotion motion = new();

    private Phase phase;
    private float since;

    // Where its face is in the window's header, from the window's corner, and where it stands.
    private Vector2 faceAt;
    private CaretakerPlace place;
    private float bubbleTall;

    // While it's carried: where the pointer holds it, from its feet, and how fast it goes, in its own units a second.
    private Vector2? held;
    private bool carried;
    private float speed;

    // What it's held over and for how long, and where it hops back from once it was dropped there.
    private CaretakerFind? over;
    private float overFor;
    private (Vector2 From, float Time, CaretakerFind About)? flight;

    // How far the field for questions is there at the end of the bubble, from 0 to 1.
    private float rolled;

    private string question = string.Empty;
    private bool typing;
    private bool focusField;
    private bool toFront;

    // Whether the field has the keyboard.
    private bool inField;

    private enum Phase
    {
        /// <summary>It's in the window: only its face shows, on its button.</summary>
        Home,

        /// <summary>It hops out.</summary>
        Out,

        /// <summary>It stands there.</summary>
        Here,

        /// <summary>It hops back.</summary>
        Back,
    }

    /// <summary>Initializes a new instance of the <see cref="CaretakerStage"/> class.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="window">The window it belongs to.</param>
    public CaretakerStage(Plugin plugin, MainWindow window)
    {
        this.plugin = plugin;
        this.window = window;
    }

    /// <summary>Gets a value indicating whether it's out of the window, or on its way.</summary>
    public bool IsOut => phase != Phase.Home;

    /// <summary>Gets the light of its lantern on the page.</summary>
    public CaretakerLight Light => light;

    private static float Scale => ImGuiHelpers.GlobalScale;

    /// <summary>Has it wear what fits the event that runs in the game, or its own scarf (Renomaly, 2026-12-27: "Build them as drawn").</summary>
    public void Dress()
    {
        var season = wardrobe.At(DateTimeOffset.UtcNow, EventRuns());
#if QA_BUILD
        season = QaWears ?? season;
#endif
        Wears = plugin.Configuration.CaretakerOutfits ? season : CaretakerSeason.None;
        art.Wear(Wears);
    }

    /// <summary>Gets what it wears now.</summary>
    internal CaretakerSeason Wears { get; private set; }

    /// <summary>Gets or sets what says whether one of the game's events runs. A test without the game has its own.</summary>
    internal Func<bool> EventRuns { get; set; } = GameHasEvent;

#if QA_BUILD
    /// <summary>Gets or sets what a test has it wear, at any time of the year.</summary>
    internal CaretakerSeason? QaWears { get; set; }

#endif
    // The player has switched it off: only the bubble with the field comes, without the figure.
    private bool Unseen => !plugin.Configuration.Caretaker;

    /// <summary>Calls it out of the window, or sends it back.</summary>
    /// <param name="face">Where its face is on the screen.</param>
    public void Toggle(Vector2 face)
    {
        faceAt = face - window.Place.At;
        if (phase is Phase.Home or Phase.Back)
        {
            Come();
        }
        else
        {
            Leave();
        }
    }

    /// <summary>Calls it out of the window.</summary>
    public void Come()
    {
        if (phase is Phase.Out or Phase.Here)
        {
            return;
        }

        phase = Phase.Out;
        (since, rolled, flight, settles) = (0, 0, null, false);
        (errand, visiting, alone, meets) = (null, false, false, false);
        motion = new CaretakerMotion();
        question = string.Empty;
        focusField = true;
        toFront = true;
        light.Clear();
        reply = null;
        asked = string.Empty;
        Dress();
        if (!Theme.Moving || Unseen)
        {
            Arrive();
        }
    }

    /// <summary>Sends it back into the window.</summary>
    public void Leave()
    {
        if (phase is Phase.Home or Phase.Back)
        {
            return;
        }

        light.Clear();
        light.Seek(false);
        (since, held, carried, flight, over) = (0, null, false, null, null);
        errand = null;
        phase = Theme.Moving && !Unseen && (alone || Beside is not null) ? Phase.Back : Phase.Home;
        plugin.Answers.Forget();
    }

    /// <summary>Tells where its face is in the window's header, which can change while it's out.</summary>
    /// <param name="face">The face's middle on the screen.</param>
    public void FaceIs(Vector2 face) => faceAt = face - window.Place.At;

    /// <summary>Draws it and its bubble. Called every frame, after the windows.</summary>
    public void Draw()
    {
        art.Tidy();
        Notice(ImGui.GetIO().DeltaTime);
        if (phase == Phase.Home)
        {
            return;
        }

        Carry();
        Stay(ImGui.GetIO().DeltaTime);

        // The window went away under it. Where the player put it, it stays.
        var put = Unseen ? null : meets ? shownTo : plugin.Configuration.CaretakerAt;
        if (Beside is null && ((put is null && !alone) || visiting && !alone))
        {
            phase = Phase.Home;
            light.Clear();
            light.Seek(false);
            return;
        }

        var seconds = ImGui.GetIO().DeltaTime;
        since += seconds;
        Grow(seconds);
        using var look = Theme.Push(window.PageLook);
        var where = CaretakerPlace.Find(carried ? held is { } hold ? ImGui.GetMousePos() - hold : place.Feet : put, alone ? null : Beside, Around, Scale, bubbleTall, art.Taller * CaretakerPlace.Unit, drawnSize);
        place = where;
        Attend();
        Hop(seconds);
        if (phase == Phase.Home)
        {
            return;
        }

        Fly(seconds);
        if (phase == Phase.Here && !carried && flight is null)
        {
            Speak(seconds);
        }

        Roll(seconds);
        BringToFront();
        DrawBubble();
        if (!Unseen)
        {
            DrawFigure();
            light.DrawSparks(place.Feet + art.Flame);
            DrawJoy();
        }
    }

    public void Dispose() => art.Dispose();

    // Every event of the game's year has a number there while it runs.
    private static unsafe bool GameHasEvent()
    {
        var game = GameMain.Instance();
        if (game is null)
        {
            return false;
        }

        foreach (var one in game->ActiveFestivals)
        {
            if (one.Id != 0)
            {
                return true;
            }
        }

        return false;
    }

    private void Arrive()
    {
        phase = Phase.Here;
        since = 0;
        if (errand is not null)
        {
            Deliver();
        }
        else if (!Cheer())
        {
            Greet();
        }
    }

    private void Hop(float seconds)
    {
        if (phase is Phase.Out or Phase.Back && since >= HopSeconds)
        {
            if (phase == Phase.Out)
            {
                Arrive();
            }
            else
            {
                phase = Phase.Home;
            }
        }

        if (Theme.Moving)
        {
            motion.Move(Cue(), seconds);
        }
        else
        {
            motion.Settle(Cue());
        }
    }

    private CaretakerCue Cue()
    {
        if (phase is Phase.Out or Phase.Back)
        {
            var part = phase == Phase.Out ? since / HopSeconds : 1 - (since / HopSeconds);
            return new CaretakerCue(part < 0.72f ? CaretakerAct.Jump : CaretakerAct.Fall);
        }

        if (carried)
        {
            return new CaretakerCue(CaretakerAct.Carried) { Speed = speed, Say = Protests };
        }

        if (flight is { } hop)
        {
            return new CaretakerCue(hop.Time < FlightSeconds * 0.7f ? CaretakerAct.Jump : CaretakerAct.Fall);
        }

        if (Theme.Moving && settles && since < CaretakerMotion.SettleSeconds && !typing)
        {
            return new CaretakerCue(CaretakerAct.Settle);
        }

        if (since < CaretakerMotion.LandSeconds && Theme.Moving && !settles)
        {
            return new CaretakerCue(CaretakerAct.Land);
        }

        var act = typing ? CaretakerAct.Listen : Act();
        return new CaretakerCue(act) { Pointer = Theme.Moving ? Pointer() : null, Say = Theme.Moving ? Mouth : 0, PageOnRight = place.PageOnRight };
    }

    // Where the pointer is from its face. Its eyes look as far as they can when it's about a hand's width away.
    private Vector2? Pointer()
    {
        var mouse = ImGui.GetMousePos();
        return ImGui.IsMousePosValid(ref mouse) ? (mouse - place.Feet + new Vector2(0, 112 * Own)) / (new Vector2(260, 200) * Scale) : null;
    }

    // In front of EstateKeeper's window whenever that one is in use, as it can stand over it. Every click brings the window
    // to the front, also when it was in use before (DalamudQA, 2026-12-30).
    private void BringToFront()
    {
        if (toFront || (window.IsFocused && Under(window.WindowName)) || (meets && plugin.Setup.IsFocused && Under(plugin.Setup.WindowName)))
        {
            foreach (var name in Mine)
            {
                if (ImGuiP.FindWindowByName(name) is { IsNull: false } mine)
                {
                    ImGuiP.BringWindowToDisplayFront(mine);
                }
            }
        }

        toFront = false;
    }

    // Whether its bubble or the figure is behind that window.
    private static bool Under(string window)
    {
        if (ImGuiP.FindWindowByName(window) is not { IsNull: false } other)
        {
            return false;
        }

        var at = ImGuiP.FindWindowDisplayIndex(other.RootWindowDockTree);
        foreach (var name in Mine)
        {
            if (ImGuiP.FindWindowByName(name) is { IsNull: false } mine && ImGuiP.FindWindowDisplayIndex(mine) < at)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Draws the field for questions, at the end of its bubble (chosen by Renomaly, 2026-12-29).</summary>
    private void DrawQuestion(ImDrawListPtr draw, Vector2 from, Vector2 size, bool ready)
    {
        var round = size.Y / 2;
        draw.AddRectFilled(from, from + size, ImGui.GetColorU32(Theme.Surface2), round);
        var (entered, active) = (false, false);
        if (ready)
        {
            var hint = reply?.Hint ?? (asked.Length == 0 ? "Ask a question" : "Ask another question");
            var line = ImGui.GetTextLineHeight();
            using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Vector4.Zero).Push(ImGuiCol.FrameBgActive, Vector4.Zero)
                .Push(ImGuiCol.Text, Theme.Text).Push(ImGuiCol.TextDisabled, Theme.Muted))
            using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(15 * Scale, (size.Y - line) / 2)))
            {
                ImGui.SetCursorScreenPos(from);
                ImGui.SetNextItemWidth(size.X - (40 * Scale));
                if (focusField)
                {
                    ImGui.SetKeyboardFocusHere();
                    focusField = false;
                }

                entered = ImGui.InputTextWithHint("##question", hint, ref question, LongestQuestion, ImGuiInputTextFlags.EnterReturnsTrue);
                active = inField = ImGui.IsItemActive();
                typing = active && question.Length > 0;
            }
        }

        draw.AddRect(from, from + size, ImGui.GetColorU32(active ? Theme.Accent : Theme.Border), round, ImDrawFlags.None, 1.5f * Scale);

        // The arrow at its end asks, as Enter does.
        var full = question.Trim().Length > 0;
        var middle = new Vector2(from.X + size.X - round, from.Y + round);
        var reach = 14 * Scale;
        ImGui.SetCursorScreenPos(middle - new Vector2(reach));
        var pressed = ImGui.InvisibleButton("##send", new Vector2(2 * reach));
        var hovered = ImGui.IsItemHovered();
#if TEST_COMMANDS
        Qa.TestHook.Text("caretaker.question", ref question, ref entered, LongestQuestion);
        Qa.TestHook.Press("caretaker.send", ref pressed);
        full = question.Trim().Length > 0;
#endif
        draw.AddCircleFilled(middle, reach, ImGui.GetColorU32(!full ? Theme.Surface3 : hovered ? Theme.AccentHover : Theme.Accent), 32);
        Widgets.DrawIcon(FontAwesomeIcon.ArrowRight, middle, 13 * Scale, ImGui.GetColorU32(full ? Theme.OnAccent : Theme.Muted));
        if ((entered || pressed) && full)
        {
            Ask(question.Trim());
            question = string.Empty;
        }
    }

    private void DrawFigure()
    {
        var unit = CaretakerPlace.Unit * Own;
        var feet = place.Feet;
        var size = 1f;
        if (flight is { } hop)
        {
            var way = Math.Clamp(hop.Time / FlightSeconds, 0, 1);
            feet = Vector2.Lerp(hop.From, place.Feet, way * way * (3 - (2 * way))) - new Vector2(0, MathF.Sin(way * MathF.PI) * 60 * Scale);
        }

        if (phase is Phase.Out or Phase.Back)
        {
            // It grows on its way out of the button and gets small on its way in.
            var u = Math.Clamp(phase == Phase.Out ? since / HopSeconds : 1 - (since / HopSeconds), 0, 1);
            var way = 1 - MathF.Pow(1 - u, 1.7f);
            size = InWindow + ((1 - InWindow) * MathF.Pow(way, 1.2f));

            // Without the window it hops up from where it's going to stand.
            var starts = Beside is not var (corner, _) ? place.Feet : corner + (meets ? cameFrom : faceAt) + new Vector2(0, 10 * Scale);
            feet = Vector2.Lerp(starts, place.Feet, way) - new Vector2(0, MathF.Sin(u * MathF.PI) * 70 * Scale);
        }

        var (from, to) = place.Body(Scale);
        ImGui.SetNextWindowPos(from, ImGuiCond.Always);
        ImGui.SetNextWindowSize(to - from, ImGuiCond.Always);
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero).Push(ImGuiStyleVar.WindowBorderSize, 0f).Push(ImGuiStyleVar.WindowMinSize, Vector2.One);
        var stands = phase == Phase.Here && !carried && flight is null;
        if (ImGui.Begin(FigureWindow, Loose | ImGuiWindowFlags.NoBackground | (stands ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoInputs)))
        {
            if (stands)
            {
                Touch(to - from);
            }

            var draw = ImGui.GetWindowDrawList();
            draw.PushClipRectFullScreen();
            if (stands)
            {
                DrawFootShadow(draw, feet + new Vector2(motion.Pose.Aside * unit, 0));
            }

            art.Draw(draw, motion.Pose, feet, unit * size);
            if (carried && over is { } about && overFor >= Settles)
            {
                DrawAsk(draw, about);
            }
            else if (carried && !meets && plugin.Configuration.CaretakerAt is not null && HeldHome)
            {
                DrawDrop(draw, "Drop me here, and I'll stay with the window");
            }
            else if (carried)
            {
                DrawLifted(draw);
            }

            draw.PopClipRect();
        }

        ImGui.End();
    }

    private void DrawFootShadow(ImDrawListPtr draw, Vector2 feet)
    {
        var up = Math.Clamp(1 - (motion.Pose.Up / 1.5f), 0.3f, 1);
        for (var i = 0; i < 6; i++)
        {
            var reach = new Vector2((52 - (i * 7)) * up, 6.5f - (i * 0.8f)) * Own;
            for (var j = 0; j < 32; j++)
            {
                var (sin, cos) = MathF.SinCos(j * MathF.Tau / 32);
                draw.PathLineTo(feet + new Vector2(0, -2 * Own) + (new Vector2(cos, sin) * reach));
            }

            draw.PathFillConvex(ImGui.GetColorU32(new Vector4(0, 0, 0, 0.09f)));
        }
    }

    // Softer the further from the edge, as if it stood a little over what's behind.
    private static void DrawShadow(ImDrawListPtr draw, Vector2 from, Vector2 to, float round, float strength)
    {
        draw.PushClipRectFullScreen();
        for (var i = 1; i <= 7; i++)
        {
            var more = new Vector2(i * 2.2f * Scale);
            var down = new Vector2(0, 5 * Scale);
            draw.AddRectFilled(from - more + down, to + more + down, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.045f * strength)), round + more.X);
        }

        draw.PopClipRect();
    }

    private void PutDown(Vector2? at)
    {
        (since, settles) = (0, true);
        plugin.Configuration.CaretakerAt = at;
        plugin.SaveConfiguration();
        if (meets)
        {
            Settled(at);
        }
    }

    /// <summary>Goes a little too far and comes back.</summary>
    private static float Springy(float part)
    {
        part = Math.Clamp(part, 0, 1);
        const float Back = 1.9f;
        return 1 + ((Back + 1) * MathF.Pow(part - 1, 3)) + (Back * MathF.Pow(part - 1, 2));
    }
}
