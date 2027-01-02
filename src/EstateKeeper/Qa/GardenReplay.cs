// Compiled only into QA and Dev builds. See EstateKeeper.csproj.
#if TEST_COMMANDS
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Qa;

/// <summary>
/// What EstateKeeper knows about the bed it works on, in the words that a recording may hold: no home, no place and no time of
/// day. Each of the counts goes up when what it's about is written down anew while the bed is worked on, and never down.
/// </summary>
public interface IBedNotes
{
    /// <summary>Gets what it looked like when it was last seen.</summary>
    BedLook Look { get; }

    /// <summary>Gets its crop, or 0.</summary>
    int Crop { get; }

    /// <summary>Gets how often a bed was seen.</summary>
    int Seen { get; }

    /// <summary>Gets how often one was planted.</summary>
    int Planted { get; }

    /// <summary>Gets how often one was watered.</summary>
    int Watered { get; }

    /// <summary>Gets how often it was ever fertilized.</summary>
    int Fertilized { get; }
}

/// <summary>
/// Automatic gardening as DalamudQA records it in the game (Dev/DevRecord.cs) and plays it back with the game closed. Both have
/// the real <see cref="BedHands"/> and <see cref="PlantingHands"/> do the work. Only who answers them for the game differs.
/// </summary>
internal static class GardenReplay
{
    /// <summary>What DalamudQA calls it, in its recordings/lists.</summary>
    public const string List = "estatekeeper-gardening";

    /// <summary>The real hands on any beds and any planting window.</summary>
    /// <param name="beds">The beds.</param>
    /// <param name="window">What the game shows after "Plant Seeds" or "Fertilize Crop".</param>
    /// <param name="ticks">The time in milliseconds.</param>
    /// <param name="clock">The time that the garden goes by.</param>
    public static BedHands Hands(IBedGame beds, IPlantingGame window, Func<long> ticks, Func<DateTimeOffset> clock) =>
        new(new BedsAndWindow(beds, new PlantingHands(window, ticks)), clock);

#if QA_BUILD
    /// <summary>Has the real hands work on a made-up bed that answers as the recorded one did.</summary>
    /// <param name="list">What the recording is of.</param>
    /// <param name="answers">What the game and the clocks say.</param>
    /// <returns>How they are told what they were told in the game, or null when it isn't a recording of gardening.</returns>
    public static Func<string, string[], string?>? Play(string list, Func<Type, object> answers)
    {
        if (list != List)
        {
            return null;
        }

        T Of<T>() => (T)answers(typeof(T));
        var clock = Of<Func<DateTimeOffset>>();
        var (hands, notes) = (Hands(Of<IBedGame>(), Of<IPlantingGame>(), Of<Func<long>>(), clock), Of<IBedNotes>());
        (int Seen, int Planted, int Watered) Counts() => (notes.Seen, notes.Planted, notes.Watered);
        var (bed, before) = (new Bed(), (Seen: 0, Planted: 0, Watered: 0));
        return (member, with) =>
        {
            switch (member)
            {
                case nameof(IGardenHands.Begin):
                    bed = new Bed();
                    before = Counts();
                    hands.Begin(new TendStep(
                        new Planter { Beds = [bed] },
                        bed,
                        Enum.Parse<TendJob>(with[0]),
                        int.TryParse(with[1], out var crop) ? Crops.Find(crop) : null,
                        uint.Parse(with[2], System.Globalization.CultureInfo.InvariantCulture)));
                    return null;
                case nameof(IGardenHands.LetGo):
                    hands.LetGo();
                    return null;
                case nameof(IGardenHands.Hindered):
                    return hands.Hindered.ToString();
                default:
                    Tell();
                    return hands.Work().ToString();
            }
        };

        // What the garden's watcher wrote down about the bed in the game, at the same point.
        void Tell()
        {
            var now = Counts();
            (bed.Look, bed.Crop, bed.Fertilized) = (notes.Look, notes.Crop, notes.Fertilized);
            bed.SeenAt = now.Seen > before.Seen ? clock() : bed.SeenAt;
            bed.PlantedAt = now.Planted > before.Planted ? clock() : bed.PlantedAt;
            bed.WateredAt = now.Watered > before.Watered ? clock() : bed.WateredAt;
            before = now;
        }
    }
#endif

    // The planting window as its own part, so that what the game shows there is recorded too.
    private sealed class BedsAndWindow(IBedGame beds, PlantingHands window) : IBedGame
    {
        public TendEnd Hindered => beds.Hindered;

        public bool Free => beds.Free;

        public (DateTimeOffset At, bool ForToday)? Refusal => beds.Refusal;

        public bool HasRoom => beds.HasRoom;

        public bool Talks => beds.Talks;

        public bool Asks => beds.Asks;

        public IReadOnlyList<BedLine?>? Menu => beds.Menu;

        public bool? Reaches(TendStep step) => beds.Reaches(step);

        public TendEnd Approach(TendStep step) => beds.Approach(step);

        public void Stay() => beds.Stay();

        public void Click(TendStep step) => beds.Click(step);

        public void HearOn() => beds.HearOn();

        public void Choose(int line) => beds.Choose(line);

        public void Answer(bool yes) => beds.Answer(yes);

        public bool Give(TendStep step) => window.Give(step);

        public void TakeBack() => window.TakeBack();
    }
}
#endif
