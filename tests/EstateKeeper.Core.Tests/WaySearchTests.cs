using System.Numerics;
using EstateKeeper.Core.Travel;
using Xunit;
using Xunit.Abstractions;
using Thing = EstateKeeper.Core.Tests.MadeUpWorld.Thing;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// Thousands of made-up yards, since nobody can try every plot by hand (Renomaly, 2026-12-28). Heights are counted
/// from a yalm below the ground, so things on a slope reach into it.
/// </summary>
public class WaySearchTests(ITestOutputHelper output)
{
    private static readonly (string Name, float Wide, float Deep, float House)[] Sizes = [("small", 20, 22, 5), ("medium", 28, 32, 7), ("large", 40, 44, 10)];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Out_of_made_up_yards_it_never_touches_anything(int size)
    {
        var (name, wide, deep, house) = Sizes[size];
        var (ways, none, most, all) = (0, 0, 0, 0L);
        for (var seed = 0; seed < 700; seed++)
        {
            var random = new Random((size * 10_000) + seed);
            var world = Yard(random, wide, deep, house);
            var gate = world.On(0, 1.5f);
            if (Start(random, world, wide, deep) is not { } me)
            {
                continue;
            }

            var search = new WaySearch(world, me, gate);
            var there = Look(search);
            most = Math.Max(most, world.Looks);
            all += world.Looks;
            if (!there)
            {
                // It may only say so when there's no easy way to be found by other means.
                Assert.False(Flood(world, me, gate, wide, deep), $"{name} yard {seed}: there is a way from {me}");
                none++;
                continue;
            }

            ways++;
            var (end, bumped) = world.Walk(me, search.Way!);
            Assert.True(bumped is null, $"{name} yard {seed}: walked into {bumped} at {end}, from {me} by {string.Join(' ', search.Way!)}");
            Assert.True(Vector3.Distance(end, gate) < 1, $"{name} yard {seed}: ended at {end}");
        }

        output.WriteLine($"{name}: {ways} ways, {none} yards without one, {most} looks at most, {all / 700} usually");
        Assert.True(ways > 400, $"only {ways} ways");
        Assert.True(none > 0);
    }

    [Theory]
    [InlineData(0.5f, false)]
    [InlineData(0.9f, false)]
    [InlineData(1.3f, true)]
    [InlineData(3, true)]
    public void A_gap_has_to_be_wide_enough_for_the_body(float gap, bool through)
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(-10 - (gap / 2), 0, 10, 0.1f, 2));
        world.Things.Add(new(10 + (gap / 2), 0, 10, 0.1f, 2));
        Assert.Equal(through, Look(new WaySearch(world, new(1, 0, -5), new(0, 0, 5), farthest: 14)));
    }

    // Counted from a yalm below the ground.
    [Theory]
    [InlineData(1.3f, true)]
    [InlineData(1.5f, true)]
    [InlineData(1.7f, false)]
    [InlineData(2, false)]
    public void It_steps_up_a_kerb_but_not_a_ledge(float tall, bool over)
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0, 7, 30, 5, tall));
        Assert.Equal(over, Look(new WaySearch(world, Vector3.Zero, new(0, tall - 1, 6), farthest: 14)));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void Slopes_can_be_walked_until_they_are_too_steep(float slope, bool walked)
    {
        var world = new MadeUpWorld(slope);
        Assert.Equal(walked, Look(new WaySearch(world, Vector3.Zero, world.On(6, 0), farthest: 9)));
    }

    [Fact]
    public void It_walks_under_an_arch_and_not_under_a_table()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(-11, 0, 10, 0.2f, 4));
        world.Things.Add(new(11, 0, 10, 0.2f, 4));
        world.Things.Add(new(0, 0, 1, 0.5f, 0.3f, Lift: 2.4f));
        Assert.True(Look(new WaySearch(world, new(0, 0, -4), new(0, 0, 4), farthest: 12)));

        world.Things[2] = new(0, 0, 1, 0.5f, 0.2f, Lift: 0.9f);
        Assert.False(Look(new WaySearch(world, new(0, 0, -4), new(0, 0, 4), farthest: 12)));
    }

    [Fact]
    public void Leaning_against_the_house_it_still_finds_a_way()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0, 0, 5, 5, 5));
        var search = new WaySearch(world, new(0, 0, -5.5f), new(0, 0, 8));
        Assert.True(Look(search));
        Assert.InRange(search.Way!.Count, 2, 8);
    }

    [Fact]
    public void Pressed_against_a_wall_it_does_not_take_the_wall_for_free()
    {
        var world = new MadeUpWorld();
        world.Things.Add(new(0, 0, 5, 5, 5));
        var search = new WaySearch(world, new(0, 0, -5.2f), new(0, 0, 8));
        Assert.True(Look(search));
        Assert.True(search.Way!.Count > 1);
        Assert.True(LookAhead.Strides(new(0, 0, -5.2f), search.Way!).TrueForAll(p => world.Things[0].Gap(p.X, p.Z) > 0));
    }

    private static bool Look(WaySearch search)
    {
        while (true)
        {
            // A few looks a frame, as in the game.
            var left = 50;
            if (search.Tick(() => left-- > 0) is { } answer)
            {
                return answer;
            }
        }
    }

    // A fence with a gate, the house, and pieces everywhere; some yards are shut, some full.
    internal static MadeUpWorld Yard(Random random, float wide, float deep, float house)
    {
        var world = new MadeUpWorld(Between(random, -0.12f, 0.12f));
        var (side, gate) = (wide / 2, Between(random, 1.2f, 2.2f));
        world.Things.Add(new(-(side + gate) / 2, 0, (side - gate) / 2, 0.15f, 2.6f, Name: "fence"));
        world.Things.Add(new((side + gate) / 2, 0, (side - gate) / 2, 0.15f, 2.6f, Name: "fence"));
        world.Things.Add(new(0, -deep, side, 0.15f, 2.6f, Name: "fence"));
        world.Things.Add(new(-side, -deep / 2, 0.15f, deep / 2, 4, Name: "fence"));
        world.Things.Add(new(side, -deep / 2, 0.15f, deep / 2, 4, Name: "fence"));
        world.Things.Add(new(Between(random, -1, 1), -deep * 0.55f, house, house * 0.8f, 9, Name: "house"));
        if (random.Next(20) == 0)
        {
            world.Things.Add(new(0, -1.5f, side, 0.3f, 3, Name: "hedge"));
        }

        var pieces = random.Next(0, (int)(wide * deep / 25));
        for (var i = 0; i < pieces; i++)
        {
            var (x, z) = (Between(random, -side, side), Between(random, -deep, -0.5f));
            world.Things.Add(random.Next(4) switch
            {
                0 => new(x, z, 0, Between(random, 0.1f, 0.8f), Between(random, 1.2f, 4), Name: "post"),
                1 => new(x, z, Between(random, 1.5f, 4), 0.1f, Between(random, 1.6f, 3), Between(random, 0, 3), Name: "wall"),
                2 => new(x, z, Between(random, 0.5f, 2), Between(random, 0.5f, 2), Between(random, 1.1f, 1.5f), Between(random, 0, 3), Name: "step"),
                _ => new(x, z, Between(random, 0.5f, 2.5f), Between(random, 0.5f, 2.5f), Between(random, 1.7f, 4), Between(random, 0, 3), Name: "stable"),
            });
        }

        return world;
    }

    private static Vector3? Start(Random random, MadeUpWorld world, float wide, float deep)
    {
        for (var i = 0; i < 50; i++)
        {
            var me = world.On(Between(random, -wide / 2, wide / 2), Between(random, -deep, -1));
            if (world.Things.TrueForAll(t => t.Gap(me.X, me.Z) > 0.5f))
            {
                return me;
            }
        }

        return null;
    }

    // Whether there's an easy way out, a yalm of room to both sides without steps, worked out on a fine grid of its own.
    private static bool Flood(MadeUpWorld world, Vector3 me, Vector3 gate, float wide, float deep)
    {
        const float Fine = 0.2f;
        HashSet<(int, int)> seen = [(0, 0)];
        Queue<(int X, int Z)> next = new(seen);
        while (next.TryDequeue(out var at))
        {
            foreach (var (x, z) in new[] { (at.X + 1, at.Z), (at.X - 1, at.Z), (at.X, at.Z + 1), (at.X, at.Z - 1) })
            {
                var on = new Vector2(me.X + (x * Fine), me.Z + (z * Fine));
                if (MathF.Abs(on.X) > (wide / 2) + 3 || on.Y < -deep - 3 || on.Y > 5 || !seen.Add((x, z))
                    || world.Things.Exists(t => t.Gap(on.X, on.Y) < 1.0f))
                {
                    continue;
                }

                if (Vector2.Distance(on, new Vector2(gate.X, gate.Z)) < 1)
                {
                    return true;
                }

                next.Enqueue((x, z));
            }
        }

        return false;
    }

    private static float Between(Random random, float from, float to) => from + ((float)random.NextDouble() * (to - from));
}
