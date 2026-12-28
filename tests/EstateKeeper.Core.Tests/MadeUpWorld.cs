using System.Numerics;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// A made-up piece of a ward: sloping ground with things standing on it, and a character that walks it the way vnavmesh has it
/// walk, from corner to corner. What it bumps into is worked out here on its own, not with the rules being tested.
/// </summary>
internal sealed class MadeUpWorld(float slope = 0) : ISolids
{
    public List<Thing> Things { get; } = [];

    public int Looks { get; private set; }

    public float Height(float x) => x * slope;

    public Vector3 On(float x, float z) => new(x, Height(x), z);

    public Vector3? Ground(Vector3 above, float down)
    {
        Looks++;
        var best = Height(above.X) is var ground && ground <= above.Y && MathF.Abs(slope) < 1.45f ? ground : float.MinValue;
        foreach (var thing in Things)
        {
            if (thing.Bottom(this) + thing.Tall is var top && top <= above.Y && top > best && thing.Gap(above.X, above.Z) <= 0)
            {
                best = top;
            }
        }

        return best >= above.Y - down ? above with { Y = best } : null;
    }

    public bool Touches(Vector3 from, Vector3 to, float radius)
    {
        // As in the game, what the ball is in already when it starts isn't noticed.
        Looks++;
        var parts = Math.Max(1, (int)(Vector3.Distance(from, to) / 0.1f));
        var reach = Vector3.Distance(from, to) + radius;
        var near = Things.FindAll(t => t.Distance(this, from) is var away && away >= radius && away < reach);
        for (var i = 1; near.Count > 0 && i <= parts; i++)
        {
            var at = Vector3.Lerp(from, to, i / (float)parts);
            if (near.Exists(t => t.Distance(this, at) < radius))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What a character standing there touches. The game's body is a ball half a yalm in radius, a yalm above the feet.</summary>
    public Thing? Bump(Vector3 feet, float body = 0.47f) => Things.Find(t => t.Distance(this, feet with { Y = feet.Y + 1.01f }) < body);

    /// <summary>Walks a way at 6 yalms a second, 30 times a second, and cuts corners by a quarter of a yalm.</summary>
    public (Vector3 End, Thing? Bumped) Walk(Vector3 me, IEnumerable<Vector3> way)
    {
        var from = me;
        foreach (var corner in way)
        {
            while (new Vector2(corner.X - me.X, corner.Z - me.Z) is var left && left.Length() > 0.25f)
            {
                me = Stride(me, left);

                // Between two things it stands against, it may brush past them on its first steps.
                if (Bump(me, Vector3.Distance(me, from) < 1.5f ? 0.38f : 0.47f) is { } thing)
                {
                    return (me, thing);
                }
            }
        }

        return (me, null);
    }

    public Vector3 Stride(Vector3 me, Vector2 left)
    {
        var step = Vector2.Normalize(left) * Math.Min(0.2f, left.Length());
        var (x, z) = (me.X + step.X, me.Z + step.Y);
        return new Vector3(x, Ground(new Vector3(x, me.Y + 0.55f, z), 5)?.Y ?? me.Y, z);
    }

    /// <summary>A box turned by an angle, or a round post when it has no length.</summary>
    internal sealed record Thing(float X, float Z, float HalfLong, float HalfWide, float Tall, float Angle = 0, float Lift = 0, string Name = "")
    {
        public float Bottom(MadeUpWorld world) => world.Height(X) + Lift - (Lift > 0 ? 0 : 1);

        // From a place on the ground plane to its side; below zero inside.
        public float Gap(float x, float z)
        {
            var (sin, cos) = MathF.SinCos(Angle);
            var (dx, dz) = (x - X, z - Z);
            if (HalfLong == 0)
            {
                return MathF.Sqrt((dx * dx) + (dz * dz)) - HalfWide;
            }

            var (a, b) = (MathF.Abs((dx * cos) + (dz * sin)) - HalfLong, MathF.Abs((dz * cos) - (dx * sin)) - HalfWide);
            return a <= 0 && b <= 0 ? Math.Max(a, b) : MathF.Sqrt((Math.Max(a, 0) * Math.Max(a, 0)) + (Math.Max(b, 0) * Math.Max(b, 0)));
        }

        public float Distance(MadeUpWorld world, Vector3 at)
        {
            var (side, bottom) = (Math.Max(Gap(at.X, at.Z), 0), Bottom(world));
            var up = Math.Max(0, Math.Max(at.Y - (bottom + Tall), bottom - at.Y));
            return MathF.Sqrt((side * side) + (up * up));
        }
    }
}
