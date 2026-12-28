// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using System.Numerics;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Dev;

/// <summary>
/// "/estatedev walktrail": follows the character while the player walks by hand, and asks for every half yalm whether the
/// check would have called it blocked. The character got through, so everything it names is a mistake of the check. It never
/// moves the character (DalamudQA, 2026-12-29: 11 of 11 public streets counted as blocked, and nothing said if that's true).
/// </summary>
internal sealed class WalkTrail
{
    public const string Argument = "walktrail";

    private const string Tag = "[walktrail]";

    // Farther than this in one frame it was moved, not walked.
    private const float Jumped = 3f;

    private Vector3? last;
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
        Running = true;
        return "Walk around by hand, on foot and without jumping, also close along fences. Type it again when you're done. It only watches.";
    }

    /// <summary>Looks at the last stride. Called every frame.</summary>
    public void Tick()
    {
        if (!Running)
        {
            return;
        }

        if (Plugin.ClientState.TerritoryType != territory || Plugin.ObjectTable.LocalPlayer?.Position is not { } me || !GameSolids.CanSee(me))
        {
            Plugin.ChatGui.Print(Finish("stopped, the collision can't be read any more"), "EstateKeeper Dev");
            return;
        }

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
        Running = false;
        var result = $"Walk trail {how}: {strides} strides walked. The check calls {clear} clear, {brushed} brushing something, {through} going through something, and {lost} without ground.";
        Say(result);
        return $"{result} Details are in the log.";
    }

    private static void Say(string line) => Plugin.Log.Information($"{Tag} {line}");
}
#endif
