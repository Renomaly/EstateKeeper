// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using System.Diagnostics;
using System.Numerics;
using EstateKeeper.Core.Travel;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace EstateKeeper.Dev;

/// <summary>
/// Sees what is solid by asking the game, which knows every fence and piece of furniture that stands there now (Renomaly,
/// 2026-12-28: "Can you build anything that can see and avoid obstacles?"). It only asks, and never moves anything. The game
/// has what is within 120 yalms of the camera; other players aren't solid.
/// </summary>
internal sealed unsafe class GameSolids : ISolids
{
    // What stops a character: 0x2000 without 0x800, as MappingTheRealm asks for its floors (2026-12-28).
    private const ulong Mask = 0x2800;
    private const ulong Value = 0x2000;

    // Ground nobody can stand on.
    private const ulong Unwalkable = 0x2000000;

    // The steepest ground that can be walked, about 55 degrees, as the height of its normal.
    private const float Steepest = 0.57f;

    // How long looking may take in one frame.
    private const double FrameMs = 4;

    private static bool? ballsWork;
    private static int ballTries;
    private static long looks;
    private static long ticks;

    private GameSolids()
    {
    }

    /// <summary>Gets the only one there is.</summary>
    public static GameSolids Instance { get; } = new();

    private static BGCollisionModule* Module => Framework.Instance() is var framework && framework != null ? framework->BGCollisionModule : null;

    /// <summary>Gets how often it has asked the game, and how long that took altogether.</summary>
    public static (long Looks, TimeSpan Took) Cost => (looks, Stopwatch.GetElapsedTime(0, ticks));

    /// <summary>Says how well the collision can be read right now.</summary>
    /// <returns>A few words for the log.</returns>
    public static string State() => Module == null
        ? "no collision"
        : $"{(Module->LoadInProgressCounter == 0 ? "loaded" : $"loading ({Module->LoadInProgressCounter})")}, balls {(ballsWork is { } work ? work ? "stop where they should" : "don't stop where they should" : "not checked")}{(Module->ForcedStreamingSphere.W >= 0 ? $", only loaded within {Module->ForcedStreamingSphere.W:0} yalms of {Module->ForcedStreamingSphere.X:0},{Module->ForcedStreamingSphere.Z:0}" : string.Empty)}";

    /// <summary>Gets something that says for this frame whether there's still time to look.</summary>
    /// <returns>True until the time is up.</returns>
    public static Func<bool> ThisFrame()
    {
        var from = Stopwatch.GetTimestamp();
        return () => Stopwatch.GetElapsedTime(from).TotalMilliseconds < FrameMs;
    }

    /// <summary>Whether what is around the character can be seen: in a housing district, with the ground under its feet.</summary>
    /// <param name="me">Where the character is.</param>
    /// <returns>True when it can.</returns>
    public static bool CanSee(Vector3 me)
    {
        var housing = HousingManager.Instance();
        return housing != null && housing->IsOutside() && Module != null && !Module->ShuttingDown && Module->LoadInProgressCounter == 0
            && Instance.Ground(me with { Y = me.Y + 1 }, 3) is { } ground && BallsWork(ground);
    }

    /// <inheritdoc/>
    public Vector3? Ground(Vector3 above, float down)
    {
        if (Hit(new Vector4(above, 0), -Vector3.UnitY, down) is not { } hit)
        {
            return null;
        }

        return (hit.Material & Unwalkable) == 0 && (hit.Material & 0x1F) != 0x11 && Up(hit) >= Steepest ? above with { Y = above.Y - hit.Distance } : null;
    }

    /// <inheritdoc/>
    public bool Touches(Vector3 from, Vector3 to, float radius)
    {
        var way = to - from;
        var length = way.Length();
        return length > 0.001f && Hit(new Vector4(from, radius), way / length, length) is not null;
    }

    /// <summary>Says what a ball going from one place to another touches first.</summary>
    /// <param name="from">Where its middle starts.</param>
    /// <param name="to">Where its middle ends.</param>
    /// <param name="radius">How big it is.</param>
    /// <returns>What it is, as far as the game says, or null when it touches nothing.</returns>
    public static string? WhatIs(Vector3 from, Vector3 to, float radius)
    {
        var way = to - from;
        if (way.Length() < 0.001f || Hit(new Vector4(from, radius), Vector3.Normalize(way), way.Length()) is not { } hit || hit.Object == null)
        {
            return null;
        }

        // Placed pieces have ids of their own (MappingTheRealm's ColliderSurvey.cs, 2026-12-28).
        var id = (uint)hit.Object->LayoutObjectId;
        var type = hit.Object->GetColliderType();
        var kind = id >= 0xFE000000 ? "a placed furnishing" : "part of the district or a house";
        if ((hit.Material & 0x410) == 0x400)
        {
            kind += " that can switch off";
        }

        var mesh = type == ColliderType.Mesh ? (ColliderMesh*)hit.Object : null;
        return $"{kind} ({type}{(mesh != null && mesh->Resource != null ? $" {mesh->Resource->PathString}" : string.Empty)}, material {hit.Material:X}{Size(hit.Object)})";
    }

    /// <summary>How much of the way a ball goes until it touches something: 1 when it touches nothing.</summary>
    /// <param name="from">Where its middle starts.</param>
    /// <param name="to">Where its middle ends.</param>
    /// <param name="radius">How big it is.</param>
    /// <returns>The part of the way.</returns>
    public static float PartUpTo(Vector3 from, Vector3 to, float radius)
    {
        var way = to - from;
        return way.Length() >= 0.001f && Hit(new Vector4(from, radius), Vector3.Normalize(way), way.Length()) is { } hit ? Math.Clamp((hit.Distance + radius) / way.Length(), 0, 1) : 1;
    }

    // Boxes and cylinders have no file to name them, but their size and height tell a wall from a step.
    private static string Size(Collider* thing) => thing->GetColliderType() switch
    {
        ColliderType.Box => Shape(((ColliderBox*)thing)->Translation, ((ColliderBox*)thing)->Scale, ((ColliderBox*)thing)->Rotation),
        ColliderType.Cylinder => Shape(((ColliderCylinder*)thing)->Translation, ((ColliderCylinder*)thing)->Scale, ((ColliderCylinder*)thing)->Rotation),
        _ => string.Empty,
    };

    private static string Shape(Vector3 middle, Vector3 half, Vector3 turned) =>
        $", {half.X * 2:0.0} by {half.Z * 2:0.0} yalms and {half.Y * 2:0.0} tall, from {middle.Y - half.Y:0.0} to {middle.Y + half.Y:0.0} high, middle {middle.X:0.0},{middle.Z:0.0}, turned {turned.Y * 180 / MathF.PI:0} degrees";

    // A ball let down onto the ground stops its own size above it. If it doesn't, the game isn't read right and nothing is
    // worked out from it.
    private static bool BallsWork(Vector3 ground)
    {
        if (ballsWork is { } known)
        {
            return known;
        }

        const float Radius = 0.4f, High = 1.2f;
        var stopped = Hit(new Vector4(ground with { Y = ground.Y + High }, Radius), -Vector3.UnitY, High + 0.5f)?.Distance;
        if (stopped is > High - (Radius * 1.8f) and < High - (Radius * 0.6f))
        {
            ballsWork = true;
            Plugin.Log.Information($"[sight] the game's collision can be read (a ball stopped after {stopped:0.00} yalms)");
            return true;
        }

        // Something else can be in its way, so a few more places are tried first.
        if (++ballTries >= 20)
        {
            ballsWork = false;
            Plugin.Log.Warning($"[sight] the game's collision can't be read: a ball stopped after {stopped?.ToString("0.00") ?? "nothing"} yalms, not {High - Radius:0.00}");
        }

        return false;
    }

    private static RaycastHit? Hit(Vector4 from, Vector3 direction, float far)
    {
        var module = Module;
        if (module == null)
        {
            return null;
        }

        RaycastHit hit = default;
        var filter = new RaycastMaterialFilter { Mask = Mask, Value = Value };

        // For a ball the game reads its size after the place.
        var began = Stopwatch.GetTimestamp();
        var struck = from.W > 0
            ? module->SweepSphereMaterialFilter(&hit, (Vector3*)&from, &direction, far, 1, (int*)&filter)
            : module->RaycastMaterialFilter(&hit, (Vector3*)&from, &direction, far, 1, (int*)&filter);
        looks++;
        ticks += Stopwatch.GetTimestamp() - began;
        return struck ? hit : null;
    }

    // How much a surface faces up. The game leaves its direction out for some shapes; then the corners say it.
    private static float Up(RaycastHit hit)
    {
        if (hit.Normal.LengthSquared() > 0.5f)
        {
            return MathF.Abs(hit.Normal.Y);
        }

        var across = Vector3.Cross(hit.V2 - hit.V1, hit.V3 - hit.V1);
        return across.LengthSquared() > 0.000001f ? MathF.Abs(Vector3.Normalize(across).Y) : 1;
    }
}
#endif
