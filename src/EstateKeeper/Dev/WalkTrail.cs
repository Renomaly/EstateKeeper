// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using System.Numerics;
using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Dev;

/// <summary>
/// "/estatedev walktrail": follows the character while the player walks by hand, and asks for every half yalm whether the
/// check would have called it blocked. The character got through, so everything it names is a mistake of the check. It never
/// moves the character (DalamudQA, 2026-12-29: 11 of 11 public streets counted as blocked, and nothing said if that's true).
/// </summary>
/// <param name="spots">The places the last walk check called blocked. They are marked in the game, to be walked through.</param>
internal sealed class WalkTrail(Func<IReadOnlyList<WalkCheck.Spot>> spots) : IDisposable
{
    public const string Argument = "walktrail";

    private const string Tag = "[walktrail]";

    // Farther than this in one frame it was moved, not walked.
    private const float Jumped = 3f;

    // The character walked through a place when its middle crossed it this near to where the path does: its body is half a yalm
    // to each side.
    private const float Beside = 0.3f;

    // Marks farther off than this aren't drawn.
    private const float InView = 60f;

    // How many points of the trail go into one line of the log.
    private const int InALine = 20;

    private readonly Unreadable unreadable = new();
    private readonly List<Vector3> trail = [];
    private List<(WalkCheck.Spot Spot, float Nearest, bool Crossed)> marks = [];

    private Vector3? last;
    private Vector3? before;
    private uint territory;
    private int strides;
    private int clear;
    private int brushed;
    private int through;
    private int lost;

    /// <summary>Gets a value indicating whether it's following.</summary>
    public bool Running { get; private set; }

    /// <summary>Starts it, or stops it when it's running.</summary>
    /// <returns>A line for the chat.</returns>
    public string Toggle()
    {
        if (Running)
        {
            return Finish("done");
        }

        if (Plugin.ObjectTable.LocalPlayer?.Position is not { } me || !GameSolids.CanSee(me))
        {
            return $"The game's collision can't be read here ({GameSolids.State()}). Stand on open ground in a housing district.";
        }

        (last, territory, strides, clear, brushed, through, lost) = (me, Plugin.ClientState.TerritoryType, 0, 0, 0, 0, 0);
        before = null;
        trail.Clear();
        trail.Add(me);
        marks = [.. spots().Select(s => (s, float.MaxValue, false))];
        unreadable.Start();
        Running = true;
        Plugin.PluginInterface.UiBuilder.Draw += Draw;
        Say($"begins at {me}, {marks.Count} blocked places to check");
        if (marks.Count > 0)
        {
            return $"{marks.Count} places that the check calls blocked are marked with red numbers. Walk to each on foot, without jumping, and try to walk right through it. It turns green once you walked through it. Leave one out when something solid is there. Type it again when you're done.";
        }

        return "No blocked places to check, run walkcheck first to have them marked. Or walk around by hand, on foot and without jumping, also close along fences. Type it again when you're done. It only watches.";
    }

    /// <summary>Looks at the last stride. Called every frame.</summary>
    public void Tick()
    {
        if (!Running)
        {
            return;
        }

        var here = Plugin.ObjectTable.LocalPlayer?.Position;
        if (here is { } at && Plugin.ClientState.TerritoryType == territory)
        {
            Near(at);
        }

        before = here;

        if (here is not { } me || !GameSolids.CanSee(me))
        {
            if (Plugin.ClientState.TerritoryType == territory && unreadable.Wait())
            {
                return;
            }

            Plugin.ChatGui.Print(Finish("stopped, the collision can't be read any more"), "EstateKeeper Dev");
            return;
        }

        unreadable.Read();
        if (last is not { } from || Vector3.Distance(from, me) > Jumped)
        {
            last = me;
            return;
        }

        if (Vector2.Distance(new(from.X, from.Z), new(me.X, me.Z)) < Footing.Stride)
        {
            return;
        }

        last = me;
        strides++;
        trail.Add(me);
        if (Footing.Settle(GameSolids.Instance, from.Y, new Vector2(me.X, me.Z)) is not { } ground)
        {
            lost++;
            Say($"no ground in sight at {me}, where the character stands");
            return;
        }

        if (LookAhead.Room(GameSolids.Instance, from, me) is not { } free)
        {
            clear++;
            return;
        }

        if (free > 0)
        {
            brushed++;
        }
        else
        {
            through++;
        }

        var chest = new Vector3(0, LookAhead.Middle, 0);
        var what = GameSolids.WhatIs(from + chest, me + chest, LookAhead.Radius) ?? GameSolids.WhatIs(from + chest, me + chest, 0.1f) ?? "something";
        Say($"walked from {from} to {me} (ground seen {ground.Y - me.Y:0.00} off) with {free:0.00} yalms free beside {what}");
    }

    private string Finish(string how)
    {
        Stop();
        for (var i = 0; i < trail.Count; i += InALine)
        {
            Say($"trail from stride {i}: {string.Join(" ", trail.Skip(i).Take(InALine).Select(p => $"{p.X:0.0},{p.Y:0.0},{p.Z:0.0}"))}");
        }

        for (var i = 0; i < marks.Count; i++)
        {
            var (spot, nearest, crossed) = marks[i];
            Say($"blocked place {i + 1}, {spot.Walk}, {spot.What}: {(crossed ? "the character walked through it, so the check is wrong there" : nearest > InView ? "not visited" : $"the character got within {nearest:0.00} yalms of it")}");
        }

        var result = $"Walk trail {how}: {strides} strides walked, {marks.Count(m => m.Crossed)} of {marks.Count} blocked places walked through, {unreadable.Frames} frames not readable. The check calls {clear} clear, {brushed} brushing something, {through} going through something, and {lost} without ground.";
        Say(result);
        return $"{result} Details are in the log.";
    }

    /// <summary>Stops watching without a word.</summary>
    public void Dispose() => Stop();

    private void Stop()
    {
        Running = false;
        Plugin.PluginInterface.UiBuilder.Draw -= Draw;
    }

    private void Near(Vector3 me)
    {
        for (var i = 0; i < marks.Count; i++)
        {
            var (spot, nearest, crossed) = marks[i];
            if (MathF.Abs(spot.At.Y - me.Y) > 1.5f)
            {
                continue;
            }

            var off = new Vector2(me.X - spot.At.X, me.Z - spot.At.Z);
            if (before is { } then && Vector3.Distance(then, me) < Jumped)
            {
                var (from, side) = (new Vector2(then.X - spot.At.X, then.Z - spot.At.Z), new Vector2(-spot.Way.Y, spot.Way.X));
                var (along, now) = (Vector2.Dot(from, spot.Way), Vector2.Dot(off, spot.Way));
                crossed |= along * now <= 0 && along != now
                    && MathF.Abs(Vector2.Dot(Vector2.Lerp(from, off, along / (along - now)), side)) < Beside;
            }

            marks[i] = (spot, Math.Min(nearest, off.Length()), crossed);
        }
    }

    private void Draw()
    {
        if (Plugin.ObjectTable.LocalPlayer?.Position is not { } me)
        {
            return;
        }

        var draw = ImGui.GetBackgroundDrawList();
        for (var i = 0; i < marks.Count; i++)
        {
            var (spot, _, crossed) = marks[i];
            if (Vector3.Distance(spot.At, me) > InView || !Plugin.GameGui.WorldToScreen(spot.At, out var at))
            {
                continue;
            }

            var colour = ImGui.GetColorU32(crossed ? new Vector4(0.2f, 0.8f, 0.3f, 1) : new Vector4(0.95f, 0.2f, 0.2f, 1));
            draw.AddCircleFilled(at, 7, colour);
            draw.AddText(at + new Vector2(11, -9), colour, $"{i + 1}");
        }
    }

    private static void Say(string line) => Plugin.Log.Information($"{Tag} {line}");
}
#endif
