// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using System.Numerics;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Dev;

/// <summary>
/// "/estatedev walkcheck": looks at every yard nearby and at the streets between their gates, and says where a walk would get
/// into trouble. It only looks, a little every frame, and never moves the character (Renomaly, 2026-12-28). Each place
/// without a way is listed, to tell whether jumping would be worth adding.
/// </summary>
internal sealed class WalkCheck
{
    public const string Argument = "walkcheck";

    private const string Tag = "[walkcheck]";

    // The game has what is within 120 yalms of the camera, and a yard reaches some 20 beyond its gate.
    private const float Loaded = 85f;
    private const float StreetReach = 60f;

    private readonly Queue<(int Plot, YardCheck Check)> yards = new();
    private readonly Queue<(int From, int To, Vector3 Start, Vector3 Goal)> streets = new();
    private readonly List<(int Plot, YardCheck.Report Report)> seen = [];
    private readonly Dictionary<string, int> inTheWay = [];
    private (int From, int To, Vector3 Start, Task<List<Vector3>> Path)? asked;
    private (long Looks, TimeSpan Took) before;
    private uint territory;
    private int noGate;
    private int clear;
    private int blocked;
    private int unknown;
    private int noPath;

    /// <summary>Gets a value indicating whether it's still looking.</summary>
    public bool Running { get; private set; }

    /// <summary>Starts it, or stops it when it's running.</summary>
    /// <returns>A line for the chat.</returns>
    public string Toggle()
    {
        if (Running)
        {
            return Finish("stopped");
        }

        territory = Plugin.ClientState.TerritoryType;
        if (Plugin.ObjectTable.LocalPlayer?.Position is not { } me || PaissaMapping.DistrictWithId((int)territory) is not { } district)
        {
            return "Stand on a street in a housing district first.";
        }

        if (!GameSolids.CanSee(me))
        {
            Say($"collision: {GameSolids.State()}");
            return $"The game's collision can't be read here ({GameSolids.State()}). Try again in a moment, on open ground.";
        }

        yards.Clear();
        streets.Clear();
        seen.Clear();
        inTheWay.Clear();
        (asked, before, noGate, clear, blocked, unknown, noPath) = (null, GameSolids.Cost, 0, 0, 0, 0, 0);
        List<(int Plot, Vector3 Gate)> gates = [];
        for (var plot = 1; plot <= HousingInfo.PlotsPerWard; plot++)
        {
            if (PlotMap.PlaceOf(district, plot) is not { } middle || Vector2.Distance(middle, new Vector2(me.X, me.Z)) > Loaded)
            {
                continue;
            }

            if (LifestreamTravel.PlotEntrance(territory, plot) is not { } gate)
            {
                noGate++;
                Say($"plot {plot}: its gate isn't known");
                continue;
            }

            yards.Enqueue((plot, new YardCheck(GameSolids.Instance, gate, middle, GameSolids.WhatIs)));
            foreach (var (other, start) in gates.Where(g => Vector3.Distance(g.Gate, gate) < StreetReach).TakeLast(3))
            {
                streets.Enqueue((other, plot, start, gate));
            }

            gates.Add((plot, gate));
        }

        Running = gates.Count > 0;
        Say($"{district}, from {me}: {gates.Count} yards and {streets.Count} walks between their gates within {Loaded:0} yalms; collision {GameSolids.State()}; walking with {NavmeshWalker.Provider ?? "nothing"}");
        return Running ? $"Looking at {gates.Count} yards and {streets.Count} walks between their gates. This can take a few minutes. Stay here. The character doesn't move." : "No gates known nearby. Is Lifestream on?";
    }

    /// <summary>Goes on looking. Called every frame.</summary>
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

        if (yards.TryPeek(out var yard))
        {
            if (yard.Check.Tick(GameSolids.ThisFrame()))
            {
                yards.Dequeue();
                Yard(yard.Plot, yard.Check.Result!);
            }
        }
        else if (asked is { } path)
        {
            if (path.Path.IsCompleted)
            {
                asked = null;
                Street(path.From, path.To, path.Start, path.Path.IsCompletedSuccessfully ? path.Path.Result : []);
            }
        }
        else if (streets.TryDequeue(out var street))
        {
            if (NavmeshWalker.FindPath(street.Start, street.Goal) is { } walk)
            {
                asked = (street.From, street.To, street.Start, walk);
            }
            else
            {
                noPath++;
            }
        }
        else
        {
            Plugin.ChatGui.Print(Finish("done"), "EstateKeeper Dev");
        }
    }

    private void Yard(int plot, YardCheck.Report report)
    {
        seen.Add((plot, report));
        if (!report.Known)
        {
            Say($"plot {plot}: can't say, {(report.GateSeen ? string.Empty : "no room to stand at its gate, ")}{report.Seen:P0} of its ground in sight");
            return;
        }

        var ways = report.Exits.Where(e => e.Outcome == YardCheck.Outcome.Way).ToList();
        Say($"plot {plot}: {ways.Count} of {report.Exits.Count} places have a way out, {ways.Count(e => e.Narrow)} through a narrow gap, {ways.Count(e => e.Other == true)} of {ways.Count(e => e.Other is not null)} with a second way; straight to the gate {report.Exits.Count(e => e.Straight == string.Empty)} are clear and {report.Exits.Count(e => e.Straight is null)} unknown; {report.OnTop} places left out on top of something; {report.Seen:P0} of its ground in sight");
        foreach (var exit in report.Exits)
        {
            if (exit.Straight is { Length: > 0 } thing)
            {
                inTheWay[thing] = inTheWay.GetValueOrDefault(thing) + 1;
            }

            if (exit.Outcome != YardCheck.Outcome.Way)
            {
                Say($"plot {plot}: {(exit.Outcome == YardCheck.Outcome.NoWay ? "no way" : "too much to look at")} from {exit.From}, {exit.Looked} places looked at; straight on: {(exit.Straight == string.Empty ? "clear" : exit.Straight ?? "unknown")}");
            }
        }
    }

    private void Street(int from, int to, Vector3 start, List<Vector3> path)
    {
        if (path.Count == 0)
        {
            noPath++;
            Say($"plot {from}'s gate to plot {to}'s: no path");
            return;
        }

        var strides = LookAhead.Strides(start, path);
        var (sight, at) = LookAhead.Look(GameSolids.Instance, strides, 1_000);
        switch (sight)
        {
            case LookAhead.Sight.Clear:
                clear++;
                return;
            case LookAhead.Sight.Unknown:
                unknown++;
                Say($"plot {from}'s gate to plot {to}'s: no ground in sight at {strides[at]}");
                return;
        }

        blocked++;
        var chest = new Vector3(0, LookAhead.Middle, 0);
        Say($"plot {from}'s gate to plot {to}'s: in the way at {strides[at]} is {GameSolids.WhatIs(strides[at - 1] + chest, strides[at] + chest, LookAhead.Radius) ?? "something"}");
    }

    private string Finish(string how)
    {
        Running = false;
        foreach (var (thing, count) in inTheWay.OrderByDescending(t => t.Value).Take(40))
        {
            Say($"in the way straight to a gate, {count} times: {thing}");
        }

        var known = seen.Where(s => s.Report.Known).ToList();
        var exits = known.SelectMany(s => s.Report.Exits).ToList();
        var ways = exits.Where(e => e.Outcome == YardCheck.Outcome.Way).ToList();
        var (looks, took) = (GameSolids.Cost.Looks - before.Looks, GameSolids.Cost.Took - before.Took);
        var left = yards.Count + streets.Count + (asked is null ? 0 : 1);
        var result = $"Walk check {how}: {known.Count} yards looked at, {seen.Count - known.Count} can't be seen well enough, {noGate} without a known gate. "
            + $"{ways.Count} of {exits.Count} places have a way out ({ways.Count(e => e.Narrow)} narrow, {ways.Count(e => e.Other == true)} of {ways.Count(e => e.Other is not null)} with a second way). "
            + $"Between gates: {clear} clear, {blocked} with something in the way, {unknown} unknown, {noPath} without a path.{(left > 0 ? $" {left} not looked at." : string.Empty)}";
        Say($"{result} {looks} looks took {took.TotalMilliseconds:0} ms, {(looks > 0 ? took.TotalMicroseconds / looks : 0):0.0} microseconds each. At most {(exits.Count > 0 ? exits.Max(e => e.Looked) : 0)} places looked at for one way. Collision {GameSolids.State()}");
        return $"{result} Details are in the log.";
    }

    private static void Say(string line) => Plugin.Log.Information($"{Tag} {line}");
}
#endif
