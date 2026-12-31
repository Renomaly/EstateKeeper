using System.Numerics;

namespace EstateKeeper.Core.Travel;

/// <summary>
/// Looks for a way on foot past everything solid, before the character takes a step. It goes from place to place half a yalm
/// apart, the likeliest first, and only looks at what it needs. Each look at the game takes time, so it goes on a little every
/// frame.
/// </summary>
/// <param name="solids">What is solid.</param>
/// <param name="from">Where the character stands.</param>
/// <param name="to">Where it goes.</param>
/// <param name="farthest">How long the way may be, in yalms; null for three times the distance and 60 more.</param>
/// <param name="near">How near to there is enough, when any free place around it will do; null for the very place.</param>
public sealed class WaySearch(ISolids solids, Vector3 from, Vector3 to, float? farthest = null, float? near = null)
{
    // The room it would like to keep to both sides, and the least it takes: the body and a little.
    private const float Room = 0.75f;
    private const float Tight = 0.58f;

    // vnavmesh turns to the next corner this far before it gets to one.
    private const float Cut = 0.25f;

    // The character may already stand against something. This near to where it starts it only needs to fit, and when there's no
    // way like that, it may lean on something there. Where it goes it takes the least it needs.
    private const float Ends = 1.2f;

    // It's what it stands against that shuts it in when it got to fewer places than this.
    private const int Few = 60;

    private const float There = 0.6f;
    private const int MostPlaces = 12_000;

    private static readonly (int X, int Z)[] Around = [(1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1)];

    private readonly float longest = farthest ?? ((Flat(to - from) * 3) + 60);
    private readonly Dictionary<(int X, int Z, int Level), Place> places = [];
    private readonly PriorityQueue<Place, float> open = new();
    private float room;
    private float leaving = Footing.Fits;
    private List<Vector3>? found;
    private List<Vector3>? straight;
    private int anchor;
    private int upTo;
    private Vector3? nearest;

    /// <summary>Gets the way, without the place it starts at; null until it's found, and when there is none.</summary>
    public IReadOnlyList<Vector3>? Way { get; private set; }

    /// <summary>Gets a value indicating whether the way goes through a gap with little more room than the body needs.</summary>
    public bool Narrow => Way is not null && room < Room;

    /// <summary>Gets a value indicating whether it stopped before it had looked everywhere, so there may be a way after all.</summary>
    public bool Unfinished { get; private set; }

    /// <summary>Gets how many places it has looked at.</summary>
    public int Looked { get; private set; }

    /// <summary>Gets the place nearest to where it goes that it got to, which says where the way ends when there is none.</summary>
    public Vector3 Nearest => nearest ?? from;

    /// <summary>Goes on looking.</summary>
    /// <param name="goOn">Whether there's time for another look.</param>
    /// <returns>Null while it's looking, then whether there's a way.</returns>
    public bool? Tick(Func<bool> goOn)
    {
        ArgumentNullException.ThrowIfNull(goOn);
        if (Way is not null)
        {
            return true;
        }

        if (room == 0)
        {
            Start(Room);
        }

        while (goOn())
        {
            if (found is not null)
            {
                if (Straighten())
                {
                    return true;
                }

                continue;
            }

            if (open.TryDequeue(out var place, out _))
            {
                if (!place.Done)
                {
                    LookAround(place);
                }
            }
            else if (room > Tight)
            {
                Start(Tight);
            }
            else if (leaving > Footing.Leans && places.Count < Few)
            {
                leaving = Footing.Leans;
                Start(Tight);
            }
            else
            {
                return false;
            }
        }

        return null;
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    private void Start(float width)
    {
        room = width;
        places.Clear();
        open.Clear();
        var first = new Place(from, null, 0, (0, 0));
        places[(0, 0, Level(from.Y))] = first;
        open.Enqueue(first, 0);
    }

    private int Level(float height) => (int)MathF.Floor((height - from.Y + 0.75f) / 1.5f);

    // How much room to keep at a place.
    private float Keep(Vector3 at) => Flat(at - from) < Ends ? leaving : Flat(at - to) < Ends ? Tight : room;

    private void LookAround(Place place)
    {
        place.Done = true;
        Looked++;
        if (Flat(place.At - to) < Flat(Nearest - to))
        {
            nearest = place.At;
        }

        if (near is { } enough ? Vector3.Distance(place.At, to) <= enough : Flat(place.At - to) <= There && MathF.Abs(place.At.Y - to.Y) < 2f)
        {
            found = [];
            for (var on = place; on is not null; on = on.Before)
            {
                found.Add(on.At);
            }

            found.Reverse();

            // The very place, when it can be stood on.
            if (near is null && Footing.Line(solids, place.At, to, Tight) is { } exact && Turns(place, new Vector2(to.X, to.Z)))
            {
                found.Add(exact);
            }

            straight = [];
            (anchor, upTo) = (0, 1);
            return;
        }

        if (places.Count > MostPlaces)
        {
            open.Clear();
            Unfinished = true;
            return;
        }

        foreach (var (x, z) in Around)
        {
            var cell = (X: place.Cell.X + x, Z: place.Cell.Z + z);
            var on = new Vector2(from.X + (cell.X * Footing.Stride), from.Z + (cell.Z * Footing.Stride));
            var length = place.Length + (x != 0 && z != 0 ? Footing.Stride * 1.4142f : Footing.Stride);
            var left = Vector2.Distance(on, new Vector2(to.X, to.Z));
            if (length + left > longest || (places.TryGetValue((cell.X, cell.Z, Level(place.At.Y)), out var known) && known.Length <= length + 0.01f))
            {
                continue;
            }

            var width = Keep(new Vector3(on.X, 0, on.Y));
            if (Footing.Step(solids, place.At, on, width) is not { } feet || !Turns(place, on))
            {
                continue;
            }

            var key = (cell.X, cell.Z, Level(feet.Y));
            if (places.TryGetValue(key, out var other) && other.Length <= length + 0.01f)
            {
                continue;
            }

            var next = new Place(feet, place, length, cell);
            places[key] = next;
            open.Enqueue(next, length + (left * 1.1f));
        }
    }

    // One look: whether the way from the last corner still goes straight to the next place. True once the whole way is done.
    private bool Straighten()
    {
        var all = found!;
        if (upTo < all.Count)
        {
            var next = upTo == anchor + 1;
            var width = next ? Math.Min(Footing.Body, Narrowest(anchor, upTo)) : Narrowest(anchor, upTo);
            if ((next && anchor == 0) || (Footing.Line(solids, Turning(), all[upTo], width) is { } end && MathF.Abs(end.Y - all[upTo].Y) < 0.6f))
            {
                upTo++;
                return false;
            }

            if (next)
            {
                // Straightened, it would touch something as it turns here. The way it was found is free at every turn.
                Way = all.GetRange(1, all.Count - 1);
                return true;
            }

            anchor = upTo - 1;
            straight!.Add(all[anchor]);
            return false;
        }

        straight!.Add(all[^1]);
        Way = straight;
        return true;
    }

    // Where the character turns off at the last corner.
    private Vector3 Turning() => anchor == 0 ? found![0] : TurnsAt(straight!.Count > 1 ? straight[^2] : from, found![anchor]);

    // It turns before it gets to the corner, so the next leg starts beside it.
    private Vector3 TurnsAt(Vector3 before, Vector3 corner)
    {
        var back = new Vector2(before.X - corner.X, before.Z - corner.Z);
        if (back.Length() <= Cut)
        {
            return corner;
        }

        back = Vector2.Normalize(back) * Cut;
        return Footing.Settle(solids, corner.Y, new Vector2(corner.X + back.X, corner.Z + back.Y)) ?? corner;
    }

    // Whether the body stays free when it turns at a place and goes on from there.
    private bool Turns(Place place, Vector2 on)
    {
        if (place.Before is not { } before)
        {
            return true;
        }

        var (came, goes) = (new Vector2(place.At.X - before.At.X, place.At.Z - before.At.Z), on - new Vector2(place.At.X, place.At.Z));
        return Math.Abs((came.X * goes.Y) - (came.Y * goes.X)) < 0.001f
            || Footing.Line(solids, TurnsAt(before.At, place.At), new Vector3(on.X, place.At.Y, on.Y), Math.Min(Footing.Body, Keep(place.At))) is not null;
    }

    // A line that leaves an end keeps the room it had there; between them it keeps the full room.
    private float Narrowest(int first, int last) =>
        last - first > 3 ? room : Math.Min(Keep(found![first]), Keep(found[last]));

    private sealed class Place(Vector3 at, Place? before, float length, (int X, int Z) cell)
    {
        public Vector3 At => at;

        public Place? Before => before;

        public float Length => length;

        public (int X, int Z) Cell => cell;

        public bool Done { get; set; }
    }
}
