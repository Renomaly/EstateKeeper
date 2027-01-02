// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Qa;

namespace EstateKeeper.Dev;

/// <summary>
/// Lets DalamudQA listen in while automatic gardening works in the game: <c>EstateKeeperDev.Record.Taps</c> is handed what wraps
/// the gardening's interfaces, and nothing once the recording ends. It starts no gardening. What may be kept is decided by
/// DalamudQA's own list, and the gardening does the same with and without it.
/// </summary>
internal sealed class DevRecord : IDisposable
{
    /// <summary>IPC name suffix.</summary>
    public const string TapsSuffix = ".Record.Taps";

    private readonly ICallGateProvider<Func<Type, object, object>?, string?> taps;
    private readonly GardenTap gardening;

    public DevRecord(IDalamudPluginInterface pi, GardenTap gardening)
    {
        this.gardening = gardening;
        taps = pi.GetIpcProvider<Func<Type, object, object>?, string?>(pi.InternalName + TapsSuffix);
        taps.RegisterFunc(gardening.Tap);
    }

    public void Dispose()
    {
        taps.UnregisterFunc();
        gardening.Tap(null);
    }
}

/// <summary>The gardening that is listened to.</summary>
/// <param name="gardener">What gardens.</param>
/// <param name="beds">Another pair of eyes and hands on the game's beds, like the gardener's own.</param>
/// <param name="window">The same for the planting window.</param>
/// <param name="clock">The time that the garden goes by.</param>
/// <param name="ticks">The time in milliseconds; a test has its own.</param>
internal sealed class GardenTap(GardenTender gardener, Func<IBedGame> beds, Func<IPlantingGame> window, Func<DateTimeOffset> clock, Func<long>? ticks = null)
{
    private readonly IGardenHands? own = gardener.Hands;

    /// <summary>Has whoever records listen in, or stop listening.</summary>
    /// <param name="wrap">What an interface is handed to, and what's to be used in its place. Null ends it.</param>
    /// <returns>Why not, or null.</returns>
    public string? Tap(Func<Type, object, object>? wrap)
    {
        if (wrap is null)
        {
            // A round that's still going on keeps its hands to the end.
            gardener.Hands = own;
            return null;
        }

        if (own is null)
        {
            return "automatic gardening isn't there";
        }

        if (gardener.Working)
        {
            return "it's working in a garden, so the start would be missing";
        }

        T Heard<T>(T real)
            where T : class => (T)wrap(typeof(T), real);
        var notes = new Notes();
        gardener.Hands = Heard<IGardenHands>(new Noting(GardenReplay.Hands(Heard(beds()), Heard(window()), ticks ?? (() => Environment.TickCount64), clock), notes, Heard<IBedNotes>(notes)));
        return null;
    }

    // What EstateKeeper knows about the bed that's worked on.
    private sealed class Notes : IBedNotes
    {
        private Bed bed = new();
        private (DateTimeOffset? At, int Times) seen, planted, watered;

        public BedLook Look => bed.Look;

        public int Crop => bed.Crop;

        public int Seen => Count(ref seen, bed.SeenAt);

        public int Planted => Count(ref planted, bed.PlantedAt);

        public int Watered => Count(ref watered, bed.WateredAt);

        public int Fertilized => bed.Fertilized;

        public void Take(Bed next) =>
            (bed, seen.At, planted.At, watered.At) = (next, next.SeenAt, next.PlantedAt, next.WateredAt);

        private static int Count(ref (DateTimeOffset? At, int Times) last, DateTimeOffset? now)
        {
            if (now != last.At)
            {
                last = (now, last.Times + 1);
            }

            return last.Times;
        }
    }

    // Reads the notes right before the hands do, so that a replay can tell them at the same point.
    private sealed class Noting(IGardenHands hands, Notes notes, IBedNotes heard) : IGardenHands
    {
        public TendEnd Hindered => hands.Hindered;

        public void Begin(TendStep step)
        {
            notes.Take(step.Bed);
            hands.Begin(step);
        }

        public TendReply Work()
        {
            _ = (heard.Look, heard.Crop, heard.Seen, heard.Planted, heard.Watered, heard.Fertilized);
            return hands.Work();
        }

        public void LetGo() => hands.LetGo();
    }
}
#endif
