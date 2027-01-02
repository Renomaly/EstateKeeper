using System.Numerics;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>EstateKeeper as Caretaker sees it: its windows, its look, the player's choices, and what it knows.</summary>
internal sealed class CaretakerHost(Plugin plugin, MainWindow main) : ICaretakerHost, ICaretakerSettings
{
    private readonly MomentWatch watch = new();
    private readonly List<Moment> moments = [];

    public string Name => "EstateKeeper";

    public ICaretakerSettings Settings => this;

    public ICaretakerLook Look { get; } = new HostLook();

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

    public string? ChangeTimes { get => plugin.Configuration.CaretakerChangeTimes; set => plugin.Configuration.CaretakerChangeTimes = value; }

    public int Size { get => plugin.Configuration.CaretakerSize; set => plugin.Configuration.CaretakerSize = value; }

    public CaretakerColour Colour { get => plugin.Configuration.CaretakerColour; set => plugin.Configuration.CaretakerColour = value; }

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

    // His look is the shared code's. EstateKeeper has his typefaces already, in the same sizes, so they aren't loaded twice.
    private sealed class HostLook : ICaretakerLook
    {
        public bool Moving => Theme.Moving;

        public IDisposable Push(CaretakerFace face) => (face switch
        {
            CaretakerFace.Strong => Theme.Fonts.Strong,
            CaretakerFace.Note => Theme.Fonts.Note,
            CaretakerFace.NoteStrong => Theme.Fonts.NoteStrong,
            CaretakerFace.Speech => Theme.Fonts.Speech,
            CaretakerFace.SpeechStrong => Theme.Fonts.SpeechStrong,
            _ => Theme.Fonts.Body,
        }).Push();

        // His bubble is as large as he is, and its letters are made for that.
        public IDisposable Push(CaretakerFace face, float size) => Theme.Fonts.Bubble.Push(face, size) ?? Push(face);
    }

#if TEST_COMMANDS
    private sealed class Hooks : ICaretakerTests
    {
        public void Press(string id, ref bool clicked, string? value = null) => Qa.TestHook.Press(id, ref clicked, value);

        public void Text(string id, ref string text, ref bool entered, int maxLength) => Qa.TestHook.Text(id, ref text, ref entered, maxLength);
    }
#endif
}
