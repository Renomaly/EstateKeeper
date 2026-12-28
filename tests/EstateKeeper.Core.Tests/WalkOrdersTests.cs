using System.Numerics;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// vnavmesh as its source has it (AsyncMoveRequest.cs and FollowPath.cs): it walks what it found even after a stop, and looks
/// for a path to the same place by itself when stuck.
/// </summary>
public class WalkOrdersTests
{
    private readonly Vnavmesh nav = new();
    private readonly WalkOrders orders;

    public WalkOrdersTests() => orders = new WalkOrders(nav);

    [Fact]
    public void Stopped_while_it_looks_for_a_path_it_does_not_walk_off_afterwards()
    {
        Assert.True(orders.MoveCloseTo(new(10, 0, 0), 2));
        Assert.True(orders is { Moving: true, Searching: true });
        orders.Stop();
        Frames(10);

        Assert.Null(nav.Going);
        Assert.False(orders.Moving);
    }

    [Fact]
    public void Stuck_on_a_line_it_does_not_try_again_by_itself()
    {
        orders.MoveAlong([new(10, 0, 0)]);
        Frames(3);
        nav.GetStuck();
        Frames(10);

        // It still counts as on its way, so whoever asked for the line sees that it's stuck.
        Assert.Null(nav.Going);
        Assert.True(orders is { Moving: true, Searching: false });

        orders.MoveAlong([new(0, 0, 10)]);
        Frames(3);
        Assert.Equal(new Vector3(0, 0, 10), nav.Going);
    }

    [Fact]
    public void The_next_line_waits_for_the_path_nobody_wants()
    {
        orders.MoveAlong([new(10, 0, 0)]);
        nav.GetStuck();
        Assert.True(orders.MoveAlong([new(0, 0, 10)]));
        Assert.True(orders.Searching);
        Frames(10);

        Assert.Equal(new Vector3(0, 0, 10), nav.Going);
        Assert.True(orders is { Moving: true, Searching: false });
    }

    [Fact]
    public void A_walk_asked_for_while_it_looks_for_another_goes_to_the_new_place()
    {
        orders.MoveCloseTo(new(10, 0, 0), 2);
        Assert.True(orders.MoveCloseTo(new(0, 0, 10), 2));
        Frames(10);

        Assert.Equal(new Vector3(0, 0, 10), nav.Going);
    }

    [Fact]
    public void Stuck_on_its_way_to_a_place_it_does_not_take_the_same_path_again()
    {
        // DalamudQA's simulated streets, 2026-12-28: it went back to the same fence.
        orders.MoveCloseTo(new(10, 0, 0), 2);
        Frames(6);
        Assert.Equal(new Vector3(10, 0, 0), nav.Going);
        nav.GetStuck();
        Frames(10);

        // It counts as on its way, and whoever asked for it is told that it's stuck.
        Assert.Null(nav.Going);
        Assert.True(orders is { Moving: true, Searching: false, Held: true });

        orders.Stop();
        Assert.False(orders.Moving || orders.Held);
        orders.MoveCloseTo(new(0, 0, 10), 2);
        Frames(6);
        Assert.Equal(new Vector3(0, 0, 10), nav.Going);
    }

    [Fact]
    public void MappingTheRealm_may_look_for_another_path()
    {
        var its = new WalkOrders(nav, () => true);
        its.MoveCloseTo(new(10, 0, 0), 2);
        for (var i = 0; i < 20; i++)
        {
            if (i == 8)
            {
                nav.GetStuck();
            }

            nav.Update();
            its.Tick();
        }

        Assert.Equal(new Vector3(10, 0, 0), nav.Going);
    }

    [Fact]
    public void A_place_it_got_to_leaves_the_players_own_walks_alone()
    {
        orders.MoveCloseTo(new(10, 0, 0), 2);
        Frames(6);
        nav.Arrive();
        Frames(2);
        Assert.False(orders.Watching || orders.Moving);

        nav.MoveCloseTo(new(5, 0, 5), 0);
        Frames(10);
        Assert.Equal(new Vector3(5, 0, 5), nav.Going);
    }

    [Fact]
    public void A_line_walked_to_its_end_leaves_the_players_own_walks_alone()
    {
        orders.MoveAlong([new(10, 0, 0)]);
        Frames(2);
        nav.Arrive();
        Frames(2);
        Assert.False(orders.Watching);

        nav.MoveCloseTo(new(5, 0, 5), 0);
        Frames(10);
        Assert.Equal(new Vector3(5, 0, 5), nav.Going);
    }

    private void Frames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            nav.Update();
            orders.Tick();
        }
    }

    private sealed class Vnavmesh : IWalkCalls
    {
        private (Vector3 To, int Frames)? search;

        public Vector3? Going { get; private set; }

        public bool Searching => search is not null;

        public bool Running => Going is not null;

        public bool MoveCloseTo(Vector3 target, float range)
        {
            if (search is not null)
            {
                return false;
            }

            search = (target, 3);
            return true;
        }

        public bool MoveAlong(List<Vector3> points)
        {
            Going = points[^1];
            return true;
        }

        public void Stop() => Going = null;

        public void Arrive() => Going = null;

        public void GetStuck()
        {
            var to = Going!.Value;
            Stop();
            MoveCloseTo(to, 0);
        }

        public void Update()
        {
            if (search is not { } looking)
            {
                return;
            }

            search = looking.Frames > 1 ? (looking.To, looking.Frames - 1) : null;
            Going = search is null ? looking.To : Going;
        }
    }
}
