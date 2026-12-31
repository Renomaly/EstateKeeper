using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>EstateKeeper as Caretaker sees it: its windows, its look, the player's choices, and what it knows.</summary>
internal sealed class CaretakerHost(Plugin plugin, MainWindow main) : ICaretakerHost, ICaretakerSettings
{
    private readonly MomentWatch watch = new();
    private readonly List<Moment> moments = [];

    public string Name => "EstateKeeper";

    public ICaretakerSettings Settings => this;

    public ICaretakerLook Look { get; } = new HostLook(main);

    public ICaretakerWindow Window { get; } = new Page(plugin, main);

    public ICaretakerWindow? SetUp { get; } = new SetUpPage(plugin);

    public bool Busy => MainWindow.InDutyOrCombat();

    // The game's own status for "Away from Keyboard".
    public bool Away => Plugin.ObjectTable.LocalPlayer?.OnlineStatus.RowId == 17;

    public bool HasNews => moments.Count > 0;

#if TEST_COMMANDS
    public ICaretakerTests? Tests { get; } = new Hooks();

#endif
    public bool Shown { get => plugin.Configuration.Caretaker; set => plugin.Configuration.Caretaker = value; }

    public bool Brings { get => plugin.Configuration.CaretakerBrings; set => plugin.Configuration.CaretakerBrings = value; }

    public bool Outfits { get => plugin.Configuration.CaretakerOutfits; set => plugin.Configuration.CaretakerOutfits = value; }

    public long ChangedAt { get => plugin.Configuration.CaretakerChangedAt; set => plugin.Configuration.CaretakerChangedAt = value; }

    public int Size { get => plugin.Configuration.CaretakerSize; set => plugin.Configuration.CaretakerSize = value; }

    public bool Met { get => plugin.Configuration.CaretakerMet; set => plugin.Configuration.CaretakerMet = value; }

    public bool Quiet { get => plugin.Configuration.CaretakerQuiet; set => plugin.Configuration.CaretakerQuiet = value; }

    public Vector2? At { get => plugin.Configuration.CaretakerAt; set => plugin.Configuration.CaretakerAt = value; }

    public Vector2? Corner { get => plugin.Configuration.CaretakerCorner; set => plugin.Configuration.CaretakerCorner = value; }

    public string? CalledBy { get => plugin.Configuration.CaretakerCallsYou; set => plugin.Configuration.CaretakerCallsYou = value; }

    public string? FavouriteCrop { get => plugin.Configuration.CaretakerFavouriteCrop; set => plugin.Configuration.CaretakerFavouriteCrop = value; }

    public void Save() => plugin.SaveConfiguration();

    public CaretakerClaim Claim(string words) => plugin.Answers.Claim(words);

    public CaretakerReply To(string words) => plugin.Answers.To(words);

    public void Interrupt() => plugin.Answers.Interrupt();

    public string? CropCalled(string name) => plugin.Answers.CropCalled(name);

    public CaretakerReply Greeting() => plugin.Answers.Greeting();

    public CaretakerReply Failed(Exception error) => plugin.Answers.Failed(error);

    public CaretakerReply Explain(string? tip, string? key)
    {
        main.Talk.Leaves();
        return main.Explain(tip, key);
    }

    public void Forget() => plugin.Answers.Forget();

    public void LookForNews()
    {
        var now = DateTimeOffset.UtcNow;
        moments.AddRange(watch.Look(plugin.Store.Entries.All, Features.Gardening ? plugin.Store.Data.Harvests : null, plugin.Store.Clock.StateAt(now).Cycle.EntryStartsAt, plugin.GardenTime.Now));
    }

    public (CaretakerReply Says, string About) ShareNews()
    {
        var told = plugin.Answers.Share(moments);
        moments.Clear();
        return told;
    }

    public void ForgetNews() => moments.Clear();

    private sealed class Page(Plugin plugin, MainWindow main) : ICaretakerWindow
    {
        public string Name => main.WindowName;

        public Vector2 At => main.Place.At;

        public (Vector2 At, Vector2 Size)? Place => plugin.MainWindowPlace;

        public (Vector2 At, Vector2 Size)? Screen => main.OnScreen;

        public bool IsFocused => main.IsFocused;
    }

    private sealed class SetUpPage(Plugin plugin) : ICaretakerWindow
    {
        public string Name => plugin.Setup.WindowName;

        public Vector2 At => Place?.At ?? default;

        public (Vector2 At, Vector2 Size)? Place => plugin.Setup.Place;

        public (Vector2 At, Vector2 Size)? Screen => plugin.Setup.Screen;

        public bool IsFocused => plugin.Setup.IsFocused;
    }

    private sealed class HostLook(MainWindow main) : ICaretakerLook
    {
        public bool Moving => Theme.Moving;

        public Vector4 Surface => Theme.Surface;

        public Vector4 Surface2 => Theme.Surface2;

        public Vector4 Surface3 => Theme.Surface3;

        public Vector4 Border => Theme.Border;

        public Vector4 Text => Theme.Text;

        public Vector4 Muted => Theme.Muted;

        public Vector4 Faint => Theme.Faint;

        public Vector4 Accent => Theme.Accent;

        public Vector4 AccentHover => Theme.AccentHover;

        public Vector4 OnAccent => Theme.OnAccent;

        public Vector4 Of(Tone tone) => Theme.Of(tone);

        public IDisposable Push() => Theme.Push(main.PageLook);

        public IDisposable PushContent() => Theme.PushContent();

        public ICaretakerPen Pen(ImDrawListPtr draw, Vector2 origin) => new Pen(new Lettering(draw, origin));

        public bool Chip(string label) => Widgets.Chip(label, false, tick: false);

        public void DrawPicture(uint icon, Vector2 at, float side) => Widgets.PiecePicture(icon, at, side);
    }

    private sealed class Pen(Lettering pen) : ICaretakerPen
    {
        public Vector2 At(float x, float y) => pen.At(x, y);

        public float Width(CaretakerFace face, string text) => pen.Width(Of(face), text);

        public float Write(CaretakerFace face, float x, float top, float line, Vector4 ink, string text) => pen.Write(Of(face), x, top, line, ink, text);

        public string Fit(CaretakerFace face, string text, float width) => pen.Fit(Of(face), text, width);

        public IReadOnlyList<string> Wrap(CaretakerFace face, string text, float width) => pen.Wrap(Of(face), text, width);

        public void Icon(FontAwesomeIcon icon, float x, float y, float size, Vector4 ink) => pen.Icon(icon, x, y, size, ink);

        private static IFontHandle Of(CaretakerFace face) => face switch
        {
            CaretakerFace.Strong => Theme.Fonts.Strong,
            CaretakerFace.Note => Theme.Fonts.Note,
            CaretakerFace.NoteStrong => Theme.Fonts.NoteStrong,
            CaretakerFace.Speech => Theme.Fonts.Speech,
            CaretakerFace.SpeechStrong => Theme.Fonts.SpeechStrong,
            _ => Theme.Fonts.Body,
        };
    }

#if TEST_COMMANDS
    private sealed class Hooks : ICaretakerTests
    {
        public void Press(string id, ref bool clicked, string? value = null) => Qa.TestHook.Press(id, ref clicked, value);

        public void Text(string id, ref string text, ref bool entered, int maxLength) => Qa.TestHook.Text(id, ref text, ref entered, maxLength);
    }
#endif
}
