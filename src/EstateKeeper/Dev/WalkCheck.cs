// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using System.Diagnostics;
using System.Numerics;
using EstateKeeper.Core.Decorating;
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

    // How long looking may take in one frame.
    private const double FrameMs = 4;

    // The slimmest ball LookAhead asks with.
    private const float Thin = 0.1f;

    private static readonly Vector3 Chest = new(0, LookAhead.Middle, 0);

    private readonly Queue<(int Plot, YardCheck Check)> yards = new();
    private readonly Queue<(int From, int To, Vector3 Start, Vector3 Goal)> streets = new();
    private readonly List<(int Plot, YardCheck.Report Report)> seen = [];
    private readonly Dictionary<string, int> inTheWay = [];
    private (int From, int To, Vector3 Start, Vector3 Goal, Task<List<Vector3>> Path)? asked;
    private (long Looks, TimeSpan Took) before;
    private uint territory;
    private int noGate;
    private int clear;
    private int brushed;
    private int blocked;
    private readonly Unreadable unreadable = new();
    private long lastFrame;
    private double longest;
    private double frames;
    private int counted;
    private int unknown;
    private int noPath;
    private int cut;

    /// <summary>A place on a street that the check calls blocked.</summary>
    /// <param name="Walk">The walk it's on.</param>
    /// <param name="At">Where the middle of the path meets it, on the ground.</param>
    /// <param name="Way">The way the path goes there, on the ground plane (x, z).</param>
    /// <param name="What">What is there.</param>
    public sealed record Spot(string Walk, Vector3 At, Vector2 Way, string What);

    /// <summary>Gets the places on the streets that the last look called blocked, for <see cref="WalkTrail"/> to check.</summary>
    public List<Spot> Spots { get; } = [];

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
        Spots.Clear();
        unreadable.Start();
        (asked, before, noGate, clear, brushed, blocked, unknown, noPath, cut) = (null, GameSolids.Cost, 0, 0, 0, 0, 0, 0, 0);
        (lastFrame, longest, frames, counted) = (0, 0, 0, 0);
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

        var frame = Stopwatch.GetTimestamp();
        if (lastFrame != 0)
        {
            var took = Stopwatch.GetElapsedTime(lastFrame, frame).TotalMilliseconds;
            (longest, frames, counted) = (Math.Max(longest, took), frames + took, counted + 1);
        }

        lastFrame = frame;
        if (Plugin.ObjectTable.LocalPlayer?.Position is not { } me || !GameSolids.CanSee(me))
        {
            if (Plugin.ClientState.TerritoryType == territory && unreadable.Wait())
            {
                return;
            }

            Plugin.ChatGui.Print(Finish("stopped, the collision can't be read any more"), "EstateKeeper Dev");
            return;
        }

        unreadable.Read();
        if (yards.TryPeek(out var yard))
        {
            if (yard.Check.Tick(GameSolids.ThisFrame(FrameMs)))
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
                Street(path.From, path.To, path.Start, path.Goal, path.Path.IsCompletedSuccessfully ? path.Path.Result : []);
            }
        }
        else if (streets.TryDequeue(out var street))
        {
            if (NavmeshWalker.FindPath(street.Start, street.Goal) is { } walk)
            {
                asked = (street.From, street.To, street.Start, street.Goal, walk);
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
                Say($"plot {plot}: {(exit.Outcome == YardCheck.Outcome.NoWay ? "no way" : "too much to look at")} from {exit.From}, {exit.Looked} places looked at; straight on: {Seen(exit.Straight)}; got as near to the gate as {exit.Nearest}, from there: {Seen(exit.Beyond)}");
            }
        }
    }

    private static string Seen(string? thing) => thing == string.Empty ? "clear" : thing ?? "unknown";

    private void Street(int from, int to, Vector3 start, Vector3 goal, List<Vector3> path)
    {
        if (path.Count == 0)
        {
            noPath++;
            Say($"plot {from}'s gate to plot {to}'s: no path");
            return;
        }

        // Without a way all the way, vnavmesh goes as near as it can and adds the goal itself. That last leg leads through
        // anything, so it says nothing about the streets (first runs in the game, 2026-12-29: 5 of 10 walks).
        var whole = MerchantApproach.Reaches(path, goal);
        if (!whole)
        {
            path = path.GetRange(0, path.Count - 1);
            cut++;
        }

        var strides = LookAhead.Strides(start, path);
        var along = LookAhead.Whole(GameSolids.Instance, strides);
        var through = along.Met.Count(m => m.Through);
        var name = $"plot {from}'s gate to plot {to}'s";
        if (through > 0)
        {
            blocked++;
        }
        else if (along.Lost.Count > 0 || strides.Count == 1)
        {
            unknown++;
        }
        else if (along.Met.Count > 0)
        {
            brushed++;
        }
        else
        {
            clear++;
        }

        Say($"{name}: {(whole ? "a whole way" : "vnavmesh knows no whole way, looked at the part it knows")}, {(strides.Count - 1) * Footing.Stride:0} yalms, goes through {through} things, brushes {along.Met.Count - through}, no ground at {along.Lost.Count} of {strides.Count} places; corners {string.Join(" ", path)}");
        foreach (var met in along.Met)
        {
            var number = -1;
            var what = What(strides[met.Worst - 1], strides[met.Worst]);
            if (met.Through)
            {
                var way = strides[met.Worst] - strides[met.Worst - 1];
                var at = strides[met.Worst - 1] + (way * GameSolids.PartUpTo(strides[met.Worst - 1] + Chest, strides[met.Worst] + Chest, Thin));
                number = Spots.FindIndex(s => Vector3.Distance(s.At, at) < 1);
                if (number < 0)
                {
                    number = Spots.Count;
                    Spots.Add(new Spot(name, at, Vector2.Normalize(new Vector2(way.X, way.Z)), what));
                }
            }

            Say($"{name}: {(met.Through ? $"blocked place {number + 1}, through" : $"{met.Free:0.00} yalms free beside")} {what}, {met.From * Footing.Stride:0.0} to {met.To * Footing.Stride:0.0} yalms along, at {strides[met.Worst]}");
        }

        if (along.Lost.Count > 0)
        {
            Say($"{name}: no ground first {along.Lost[0] * Footing.Stride:0.0} yalms along, at {strides[along.Lost[0]]}");
        }
    }

    // What is in the way of one stride, by the widest ball that says so.
    private static string What(Vector3 feet, Vector3 next)
    {
        return GameSolids.WhatIs(feet + Chest, next + Chest, LookAhead.Radius) ?? GameSolids.WhatIs(feet + Chest, next + Chest, Thin) ?? "something";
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
            + $"Between gates: {clear} clear, {brushed} only brush something, {blocked} go through something, {unknown} unknown, {noPath} without a path. For {cut} of them vnavmesh knows only part of the way. {Spots.Count} blocked places.{(left > 0 ? $" {left} not looked at." : string.Empty)}";
        Say($"{result} {looks} looks took {took.TotalMilliseconds:0} ms, {(looks > 0 ? took.TotalMicroseconds / looks : 0):0.0} microseconds each. At most {(exits.Count > 0 ? exits.Max(e => e.Looked) : 0)} places looked at for one way. Frames took {(counted > 0 ? frames / counted : 0):0.0} ms, {longest:0} at most. Collision {GameSolids.State()}");
        return $"{result} Details are in the log.";
    }

    private static void Say(string line) => Plugin.Log.Information($"{Tag} {line}");
}
#endif
