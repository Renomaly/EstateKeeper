using System.Numerics;
using System.Runtime.InteropServices;

namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>One corner to draw: where on the screen, where on the surface's picture, and its colour.</summary>
/// <param name="At">On the screen, in pixels.</param>
/// <param name="Skin">On the surface's picture, 0 to 1.</param>
/// <param name="Colour">Red, green, blue and see-through, the lowest byte first.</param>
public readonly record struct CaretakerCorner(Vector2 At, Vector2 Skin, uint Colour);

/// <summary>
/// Turns Caretaker's model and pose into flat triangles, in the order they're painted: what's behind first. The plugin's
/// windows draw triangles anyway, so real 3D needs no graphics code of its own, which could disturb the game's.
/// </summary>
/// <param name="model">The model.</param>
/// <param name="outfit">What it wears, or null for its own scarf.</param>
public sealed class CaretakerFigure(CaretakerModel model, CaretakerOutfit? outfit = null)
{
    /// <summary>How many of the model's units one of the lantern's is.</summary>
    internal const float LanternSize = 0.42f;

    // The view of the profile picture: from far off and a little above.
    private const float Far = 90;
    private const float ViewUp = 0.0472f;

    private const int Around = 12;
    private const int Along = 22;

    // Where the arms' and hands' surfaces, and plain white, are on the surface's picture.
    private static readonly Vector4 Cream = new(0.505f, 0.404f, 0.48f, 0.192f);
    private static readonly Vector4 Blue = new(0.505f, 0.604f, 0.48f, 0.184f);
    private static readonly Vector2 White = new(0.9961f, 0.7969f);
    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(-0.65f, -0.545f, 0.53f));
    private static readonly Vector3 SunColour = new(0.46f, 0.29f, 0.26f);
    private static readonly Vector3 SkyColour = new(0.67f, 0.65f, 0.69f);
    private static readonly Vector3 GroundColour = new(0.36f, 0.33f, 0.26f);
    private static readonly Vector3 FlameColour = new(0.9f, 0.5f, 0.3f);

    // Where the free hand takes the roof, seen from the neck, and the edge it's tipped over.
    private static readonly Vector3 Edge = new(-2.8f, -1.9f, 2.1f);
    private static readonly Vector3 Hinge = new(2.3f, 0, 2.3f);

    private readonly bool[] roof = Roof(model.Head);
    private readonly bool[] wornRoof = outfit is null ? [] : Roof(outfit.Head);
    private readonly List<CaretakerCorner> corners = new(16_384);
    private readonly List<ushort> triangles = new(32_768);

    // The part that's being painted, and what the outfit adds to it.
    private readonly Placed own = new();
    private readonly Placed worn = new();
    private readonly List<(float Depth, int Triangle)> order = new(4_096);

    private Vector2 feet;
    private float unit;
    private Vector3 flame;
    private float flameStrength;

    /// <summary>Gets what it wears, or null for its own scarf.</summary>
    public CaretakerOutfit? Outfit => outfit;

    /// <summary>Gets the corners of the last picture.</summary>
    public ReadOnlySpan<CaretakerCorner> Corners => CollectionsMarshal.AsSpan(corners);

    /// <summary>Gets three corners for each triangle of the last picture, in the order they're painted.</summary>
    public ReadOnlySpan<ushort> Triangles => CollectionsMarshal.AsSpan(triangles);

    /// <summary>Gets where the lantern's flame was in the last picture, on the screen.</summary>
    public Vector2 Flame { get; private set; }

    /// <summary>Makes the picture of a pose.</summary>
    /// <param name="pose">How it stands.</param>
    /// <param name="ground">The middle of its feet on the screen.</param>
    /// <param name="scale">How many pixels one of the model's units is.</param>
    public void Build(CaretakerPose pose, Vector2 ground, float scale)
    {
        if (outfit is { Lift: > 0 and var lift })
        {
            pose = pose with { HandR = pose.HandR + new Vector3(0, 0, lift), ElbowR = pose.ElbowR + new Vector3(0, 0, lift / 2) };
        }

        corners.Clear();
        triangles.Clear();
        (feet, unit) = (ground, scale);

        var round = 2 - pose.Stretch;
        var root = Matrix4x4.CreateScale(round, round, pose.Stretch) * Matrix4x4.CreateRotationZ(Degrees(pose.Spin)) * Matrix4x4.CreateTranslation(pose.Aside, 0, pose.Up);
        var neck = Matrix4x4.CreateRotationX(Degrees(pose.Nod)) * Matrix4x4.CreateRotationY(Degrees(pose.Tilt)) * Matrix4x4.CreateRotationZ(Degrees(pose.Turn)) * Matrix4x4.CreateTranslation(0, 0, 3.3f);
        var hat = Matrix4x4.CreateTranslation(-Hinge) * Matrix4x4.CreateRotationY(Degrees(15 * pose.Hat)) * Matrix4x4.CreateTranslation(Hinge + new Vector3(0, 0, 0.3f * pose.Hat)) * neck;
        var head = neck * root;
        var lantern = Matrix4x4.CreateScale(LanternSize) * Matrix4x4.CreateRotationZ(Degrees(22)) * Matrix4x4.CreateRotationY(Degrees(pose.Swing)) * Matrix4x4.CreateTranslation(pose.HandR + new Vector3(0.02f, 0.02f, -0.05f)) * root;

        var fire = Vector3.Transform(new Vector3(0, 0, -5), lantern);
        flame = fire;
        flameStrength = 0.25f + (Math.Max(0, pose.Light - 0.8f) * 1.6f);
        Flame = OnScreen(fire);

        var free = pose with { HandL = Vector3.Lerp(pose.HandL, Vector3.Transform(Edge, hat), pose.Hold) };
        if (outfit is { Wide: true })
        {
            free = OverRing(free);
        }

        // An arm whose hand is further off than the shoulder goes behind the body, the other in front of it. The end of the scarf
        // lies on a free arm that's held out to the side.
        var (leftBehind, rightBehind) = (Behind(root, free.HandL, pose.ElbowL, -1.5f), Behind(root, pose.HandR, pose.ElbowR, 1.5f));
        var scarfLast = !leftBehind && free.HandL.X < -1.2f && pose.ElbowL.X < -1.2f;
        if (leftBehind)
        {
            LeftArm(free, root);
        }

        if (rightBehind)
        {
            RightArm(pose, root, lantern);
        }

        Part(model.Body, outfit?.Body, root, skipFront: scarfLast);
        if (scarfLast)
        {
            LeftArm(free, root);
            Front(model.Body, outfit?.Body, root);
        }

        Part(model.Head, outfit?.Head, head, on: pose.Hat > 0.001f ? hat * root : null);
        Face(pose, head);
        if (outfit is not null)
        {
            // Over the face, like the fangs under its mouth, and over all of it, like a hat.
            if (FacesUs(head))
            {
                Layer(worn, CaretakerLayer.Front);
            }

            Layer(worn, CaretakerLayer.Top);
        }

        if (!leftBehind && !scarfLast)
        {
            LeftArm(free, root);
        }

        if (!rightBehind)
        {
            RightArm(pose, root, lantern);
        }

        // What stands beside it stays on the ground. It's gone while it leaps, or it would get in its way as it turns around.
        if (outfit is not null && pose.Up < 0.9f)
        {
            var turned = Math.Clamp(MathF.IEEERemainder(pose.Spin, 360), -60, 45);
            Place(worn, outfit.Ground, Matrix4x4.CreateScale(Math.Min((0.9f - pose.Up) / 0.3f, 1), outfit.Beside) * Matrix4x4.CreateRotationZ(Degrees(turned)));
            Layer(worn, CaretakerLayer.Sorted);
        }
    }

    private void LeftArm(in CaretakerPose pose, in Matrix4x4 root)
    {
        Arm(root, new Vector3(-1.5f, 0, 2.5f), pose.ElbowL, pose.HandL);
        var holds = outfit is { Hand.Triangles.Length: > 0 };
        if (holds)
        {
            // It puts that away to hold its roof, or its hand on its heart.
            var there = Math.Min(1 - pose.Hold, Math.Clamp((-0.9f - pose.HandL.X) / 1.2f, 0, 1));
            Place(worn, there < 0.05f ? null : outfit!.Hand, Matrix4x4.CreateScale(there) * Matrix4x4.CreateTranslation(pose.HandL) * root);
            Layer(worn, CaretakerLayer.Base);
        }

        Ball(root, pose.HandL, 0.5f, Blue);
        if (holds)
        {
            Layer(worn, CaretakerLayer.Sorted);
            Layer(worn, CaretakerLayer.Top);
        }
    }

    // Its arms rest on a ring around its waist, and don't go through it.
    private static CaretakerPose OverRing(in CaretakerPose pose)
    {
        var (hand, elbow) = (pose.HandL, pose.ElbowL);
        hand.Z = Math.Max(hand.Z, 2.35f);
        elbow.Z = Math.Max(elbow.Z, 2.45f);
        return pose with { HandL = hand.X < -1.5f ? hand with { X = Math.Min(hand.X, -3.1f) } : hand, ElbowL = elbow with { X = Math.Min(elbow.X, -2.6f) } };
    }

    private void RightArm(in CaretakerPose pose, in Matrix4x4 root, in Matrix4x4 lantern)
    {
        Arm(root, new Vector3(1.5f, 0, 2.45f), pose.ElbowR, pose.HandR);
        Part(model.Lantern, outfit?.Lantern, lantern, glow: 0.2f * pose.Light);
        Ball(root, pose.HandR, 0.5f, Blue);
    }

    // Which of the head's corners go along when the roof is tipped: its own, and the walls' under its ridge.
    private static bool[] Roof(CaretakerPart head)
    {
        const float Brow = 2.9f;
        var goes = new bool[head.Points.Length];
        var first = head.Layers[..(int)CaretakerLayer.LeftSlope].Sum(l => l.Count);
        for (var i = 0; i < head.Triangles.Length; i += 3)
        {
            var three = head.Triangles.AsSpan(i, 3);
            if (i / 3 >= first || head.Points[three[0]].Z > Brow || head.Points[three[1]].Z > Brow || head.Points[three[2]].Z > Brow)
            {
                (goes[three[0]], goes[three[1]], goes[three[2]]) = (true, true, true);
            }
        }

        return goes;
    }

    private static float Degrees(float value) => value * MathF.PI / 180;

    private static bool Behind(in Matrix4x4 root, Vector3 hand, Vector3 elbow, float shoulder) =>
        Vector3.TransformNormal(((hand + elbow) / 2) - new Vector3(shoulder, 0, 0), root).Y > 0.2f;

    private static bool FacesUs(in Matrix4x4 place) => Vector3.TransformNormal(-Vector3.UnitY, place).Y < 0;

    /// <summary>Gets where a point is on the screen: things further off are a little smaller.</summary>
    private Vector2 OnScreen(Vector3 point)
    {
        var away = Far / (Far + point.Y);
        return feet + (new Vector2(point.X, -point.Z - (point.Y * ViewUp)) * (unit * away));
    }

    /// <summary>Gets the colour the light gives a surface that faces this way. The screen's colours are about the square root of the light.</summary>
    /// <param name="at">Where it is.</param>
    /// <param name="normal">Which way it faces.</param>
    /// <param name="glow">Light it has besides.</param>
    /// <param name="alpha">How solid it is.</param>
    /// <param name="ink">Its own colour, with how much it glows by itself as the fourth. Without one, that's on the surface's picture.</param>
    private uint Shade(Vector3 at, Vector3 normal, float glow = 0, float alpha = 1, Vector4? ink = null)
    {
        var sky = (normal.Z * 0.5f) + 0.5f;
        var light = Vector3.Lerp(GroundColour, SkyColour, sky) + (SunColour * Math.Max(0, Vector3.Dot(normal, Sun))) + new Vector3(glow);
        var toFlame = flame - at;
        var distance = toFlame.LengthSquared();
        light += FlameColour * (flameStrength * Math.Max(0, Vector3.Dot(normal, toFlame) / MathF.Sqrt(distance + 0.01f)) / (1 + (distance * 0.35f)));
        light = Vector3.SquareRoot(Vector3.Min(light, Vector3.One));
        if (ink is { } own)
        {
            light = Vector3.Lerp(light, Vector3.One, own.W) * own.AsVector3();
        }

        return Colour(light * 255, alpha);
    }

    private static uint Colour(Vector3 light, float alpha) =>
        (uint)light.X | ((uint)light.Y << 8) | ((uint)light.Z << 16) | ((uint)(alpha * 255) << 24);

    private ushort Add(Vector2 at, Vector2 skin, uint colour)
    {
        corners.Add(new CaretakerCorner(at, skin, colour));
        return (ushort)(corners.Count - 1);
    }

    private void Add(int a, int b, int c)
    {
        triangles.Add((ushort)a);
        triangles.Add((ushort)b);
        triangles.Add((ushort)c);
    }

    /// <summary>Paints a stiff part and what's worn on it, layer by layer: what's further off from this side comes first.</summary>
    private void Part(CaretakerPart part, CaretakerPart? wears, in Matrix4x4 place, float glow = 0, bool skipFront = false, Matrix4x4? on = null)
    {
        Place(own, part, place, glow, on, roof);
        Place(worn, wears, place, glow, on, wornRoof);
        var front = FacesUs(place);
        var right = Vector3.TransformNormal(Vector3.UnitX, place).Y < 0;
        Both(front ? CaretakerLayer.BackTrim : CaretakerLayer.FrontTrim);
        Both(right ? CaretakerLayer.LeftSlope : CaretakerLayer.RightSlope);
        var middle = Vector3.Transform(new Vector3(0, 0, 2), place).Y;
        Layer(worn, CaretakerLayer.Hoop, from: middle);
        Both(CaretakerLayer.Base);
        Both(CaretakerLayer.Around);
        Both(CaretakerLayer.Sorted);
        Layer(worn, CaretakerLayer.Hoop, to: middle);
        if (front && !skipFront)
        {
            Layer(own, CaretakerLayer.Front);
            if (part != model.Head)
            {
                Layer(worn, CaretakerLayer.Front);
            }
        }

        Both(right ? CaretakerLayer.RightSlope : CaretakerLayer.LeftSlope);
        Both(CaretakerLayer.Ridge);
        Both(front ? CaretakerLayer.FrontTrim : CaretakerLayer.BackTrim);
    }

    /// <summary>Paints what's on a part's front once more is painted behind it.</summary>
    private void Front(CaretakerPart part, CaretakerPart? wears, in Matrix4x4 place)
    {
        if (FacesUs(place))
        {
            Place(own, part, place);
            Place(worn, wears, place);
            Both(CaretakerLayer.Front);
        }
    }

    private void Both(CaretakerLayer layer)
    {
        Layer(own, layer);
        Layer(worn, layer);
    }

    /// <summary>Places a part's corners and sees which triangles face this way.</summary>
    private void Place(Placed placed, CaretakerPart? part, in Matrix4x4 place, float glow = 0, Matrix4x4? on = null, bool[]? goes = null)
    {
        if (part is null || part.Triangles.Length == 0 || (part == model.Lantern && outfit is not null && outfit.TakesOff(CaretakerPiece.Lantern)))
        {
            placed.Part = null;
            return;
        }

        (placed.Part, placed.First) = (part, corners.Count);
        for (var i = 0; i < part.Points.Length; i++)
        {
            var by = on is { } tipped && goes![i] ? tipped : place;
            var at = Vector3.Transform(part.Points[i], by);
            placed.Seen[i] = at;
            corners.Add(new CaretakerCorner(OnScreen(at), part.Skin[i], Shade(at, Vector3.Normalize(Vector3.TransformNormal(part.Normals[i], by)), glow, ink: part.Colours.Length > 0 ? part.Colours[i] : null)));
        }

        var all = CollectionsMarshal.AsSpan(corners)[placed.First..];
        for (var i = 0; i < part.Triangles.Length / 3; i++)
        {
            var (p, q, r) = (all[part.Triangles[i * 3]].At, all[part.Triangles[(i * 3) + 1]].At, all[part.Triangles[(i * 3) + 2]].At);
            placed.Facing[i] = ((q.X - p.X) * (r.Y - p.Y)) - ((q.Y - p.Y) * (r.X - p.X)) < 0
                && (outfit is null || part.Pieces.Length == 0 || !outfit.TakesOff(part.Pieces[i]));
        }
    }

    /// <summary>Paints a layer: the model's own in the order of its file, and its sorted one and an outfit's from the back to the front.</summary>
    /// <param name="placed">The part.</param>
    /// <param name="layer">Which of its layers.</param>
    /// <param name="from">Only what's this far off or further.</param>
    /// <param name="to">Only what's nearer than this.</param>
    private void Layer(Placed placed, CaretakerLayer layer, float from = float.MinValue, float to = float.MaxValue)
    {
        if (placed.Part is not { } part)
        {
            return;
        }

        var (start, count) = part.Layers[(int)layer];
        if (part.Colours.Length == 0 && layer != CaretakerLayer.Sorted)
        {
            for (var i = start; i < start + count; i++)
            {
                if (placed.Facing[i])
                {
                    Triangle(placed, part, i);
                }
            }

            return;
        }

        order.Clear();
        for (var i = start; i < start + count; i++)
        {
            if (placed.Facing[i])
            {
                var away = placed.Seen[part.Triangles[i * 3]].Y + placed.Seen[part.Triangles[(i * 3) + 1]].Y + placed.Seen[part.Triangles[(i * 3) + 2]].Y;
                if (away >= from * 3 && away < to * 3)
                {
                    order.Add((-away, i));
                }
            }
        }

        order.Sort((x, y) => x.Depth.CompareTo(y.Depth));
        foreach (var (_, i) in order)
        {
            Triangle(placed, part, i);
        }
    }

    /// <summary>Paints one triangle, with a soft edge of a pixel where the outline is.</summary>
    private void Triangle(Placed placed, CaretakerPart part, int triangle)
    {
        var (at, first) = (triangle * 3, placed.First);
        Add(first + part.Triangles[at], first + part.Triangles[at + 1], first + part.Triangles[at + 2]);
        for (var side = 0; side < 3; side++)
        {
            var other = part.Beside[at + side];
            if (other >= 0 && placed.Facing[other])
            {
                continue;
            }

            Soften(first + part.Triangles[at + side], first + part.Triangles[at + ((side + 1) % 3)]);
        }
    }

    /// <summary>Fades an edge out over a pixel. The triangle is on the left of the way from one corner to the other, seen on the screen.</summary>
    private void Soften(int from, int to)
    {
        var (a, b) = (corners[from], corners[to]);
        var along = b.At - a.At;
        var length = along.Length();
        if (length < 0.01f)
        {
            return;
        }

        var outward = new Vector2(-along.Y, along.X) / length;
        const uint Clear = 0x00FFFFFF;
        var c = Add(b.At + outward, b.Skin, b.Colour & Clear);
        var d = Add(a.At + outward, a.Skin, a.Colour & Clear);
        Add(from, to, c);
        Add(from, c, d);
    }

    /// <summary>Paints an arm: a soft bend from the shoulder through the elbow to the hand.</summary>
    private void Arm(in Matrix4x4 root, Vector3 shoulder, Vector3 elbow, Vector3 hand)
    {
        const float Thick = 0.4f;
        var bend = (elbow * 2) - ((shoulder + hand) / 2);
        var first = corners.Count;
        var side = Vector3.Zero;
        for (var i = 0; i <= Along; i++)
        {
            var t = i / (float)Along;
            var middle = Vector3.Lerp(Vector3.Lerp(shoulder, bend, t), Vector3.Lerp(bend, hand, t), t);
            var way = Vector3.Normalize(Vector3.Lerp(bend - shoulder, hand - bend, t));
            side = Vector3.Normalize(i == 0 ? Vector3.Cross(way, Vector3.UnitY) : side - (way * Vector3.Dot(side, way)));
            var up = Vector3.Cross(way, side);
            for (var j = 0; j <= Around; j++)
            {
                var (sin, cos) = MathF.SinCos(j * MathF.Tau / Around);
                var normal = (side * cos) + (up * sin);
                var place = middle + (normal * Thick);
                var point = Vector3.Transform(place, root);
                own.Seen[(i * (Around + 1)) + j] = point;
                corners.Add(new CaretakerCorner(OnScreen(point), new Vector2(Cream.X + (Cream.Z * t), Cream.Y + (Cream.W * j / Around)), Shade(point, Vector3.Normalize(Vector3.TransformNormal(normal, root)), alpha: InBody(place) ? 0 : 1)));
            }
        }

        Grid(first, Along, Around);
    }

    /// <summary>Whether a point is inside the body, a box with round corners.</summary>
    private static bool InBody(Vector3 point) =>
        point.Z is > 0.1f and < 3.1f && MathF.Pow(point.X / 1.75f, 4) + MathF.Pow(point.Y / 1.3f, 4) < 1;

    /// <summary>Paints a hand.</summary>
    private void Ball(in Matrix4x4 root, Vector3 middle, float thick, Vector4 skin)
    {
        var first = corners.Count;
        const int Rows = 9;
        for (var i = 0; i <= Rows; i++)
        {
            var (high, across) = MathF.SinCos((i / (float)Rows * MathF.PI) - (MathF.PI / 2));
            for (var j = 0; j <= Around + 4; j++)
            {
                var (sin, cos) = MathF.SinCos(j * MathF.Tau / (Around + 4));
                var normal = new Vector3(across * cos, across * sin, high);
                var point = Vector3.Transform(middle + (normal * thick), root);
                own.Seen[(i * (Around + 5)) + j] = point;
                corners.Add(new CaretakerCorner(OnScreen(point), new Vector2(skin.X + (skin.Z * j / (Around + 4)), skin.Y + (skin.W * i / Rows)), Shade(point, Vector3.Normalize(Vector3.TransformNormal(normal, root)))));
            }
        }

        Grid(first, Rows, Around + 4);
    }

    /// <summary>Paints the squares of a tube or a ball that face the viewer, the far ones first, with a soft outline.</summary>
    private void Grid(int first, int rows, int around)
    {
        var all = CollectionsMarshal.AsSpan(corners);
        order.Clear();
        for (var i = 0; i < rows; i++)
        {
            for (var j = 0; j < around; j++)
            {
                var n = (i * (around + 1)) + j;
                var (p, q, r, s) = (all[first + n].At, all[first + n + 1].At, all[first + n + around + 2].At, all[first + n + around + 1].At);
                own.Facing[n] = ((r.X - p.X) * (s.Y - q.Y)) - ((r.Y - p.Y) * (s.X - q.X)) < 0;
                if (own.Facing[n])
                {
                    order.Add((-(own.Seen[n].Y + own.Seen[n + 1].Y + own.Seen[n + around + 1].Y + own.Seen[n + around + 2].Y), n));
                }
            }
        }

        order.Sort((x, y) => x.Depth.CompareTo(y.Depth));
        foreach (var (_, n) in order)
        {
            var (i, j) = (n / (around + 1), n % (around + 1));
            var (a, b, c, d) = (first + n, first + n + 1, first + n + around + 2, first + n + around + 1);
            Add(a, b, c);
            Add(a, c, d);
            if (!own.Facing[(i * (around + 1)) + ((j + 1) % around)])
            {
                Soften(b, c);
            }

            if (!own.Facing[(i * (around + 1)) + ((j + around - 1) % around)])
            {
                Soften(d, a);
            }

            if (i == 0 || !own.Facing[n - around - 1])
            {
                Soften(a, b);
            }

            if (i == rows - 1 || !own.Facing[n + around + 1])
            {
                Soften(c, d);
            }
        }
    }

    /// <summary>Paints the eyes and the mouth: light on a dark screen, so nothing shades them.</summary>
    private void Face(in CaretakerPose pose, in Matrix4x4 head)
    {
        if (Vector3.TransformNormal(new Vector3(0, -1, 0), head).Y > -0.12f)
        {
            return;
        }

        const float On = -1.77f;
        var glow = Colour(new Vector3(147, 238, 198), 1);
        var (x, z) = (pose.Look.X, pose.Look.Y);
        Span<Vector3> line = stackalloc Vector3[13];
        foreach (var eye in (ReadOnlySpan<float>)[-0.8f, 0.8f])
        {
            if (pose.Happy)
            {
                for (var i = 0; i < line.Length; i++)
                {
                    var (sin, cos) = MathF.SinCos(-1.3f + (i * 2.6f / (line.Length - 1)));
                    line[i] = new Vector3(eye + (0.4f * sin), On, 1.32f + (0.42f * cos));
                }

                Line(line, 0.11f, head, glow);
            }
            else
            {
                Oval(new Vector3(eye + x, On, 1.55f + z), 0.36f, 0.45f * Math.Max(0.1f, pose.Open), head, glow);
            }
        }

        if (pose.Say > 0.12f)
        {
            Oval(new Vector3(x * 0.8f, On, 0.9f + (z * 0.4f)), 0.36f * (0.75f + (0.3f * pose.Wide) - (0.25f * pose.Say)), 0.36f * (0.2f + (0.62f * pose.Say)), head, glow);
            return;
        }

        for (var i = 0; i < line.Length; i++)
        {
            var (sin, cos) = MathF.SinCos(-1.05f + (i * 2.1f / (line.Length - 1)));
            line[i] = new Vector3((0.45f * pose.Wide * sin) + (x * 0.8f), On, 1.06f + (z * 0.4f) + (0.15f * pose.Smile) - (0.3f * pose.Smile * cos));
        }

        Line(line, 0.07f, head, glow);
    }

    private void Oval(Vector3 middle, float wide, float high, in Matrix4x4 place, uint colour)
    {
        const int Sides = 28;
        var centre = Add(OnScreen(Vector3.Transform(middle, place)), White, colour);
        var ring = corners.Count;
        for (var i = 0; i < Sides; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / Sides);
            Add(OnScreen(Vector3.Transform(middle + new Vector3(wide * cos, 0, high * sin), place)), White, colour);
        }

        for (var i = 0; i < Sides; i++)
        {
            Add(centre, ring + i, ring + ((i + 1) % Sides));
            Soften(ring + i, ring + ((i + 1) % Sides));
        }
    }

    /// <summary>Paints a bent line with round ends.</summary>
    private void Line(ReadOnlySpan<Vector3> points, float thick, in Matrix4x4 place, uint colour)
    {
        var first = corners.Count;
        for (var i = 0; i < points.Length; i++)
        {
            var way = points[Math.Min(i + 1, points.Length - 1)] - points[Math.Max(i - 1, 0)];
            var aside = Vector3.Normalize(new Vector3(-way.Z, 0, way.X)) * thick;
            Add(OnScreen(Vector3.Transform(points[i] + aside, place)), White, colour);
            Add(OnScreen(Vector3.Transform(points[i] - aside, place)), White, colour);
        }

        for (var i = 0; i < points.Length - 1; i++)
        {
            var n = first + (i * 2);
            Add(n, n + 1, n + 3);
            Add(n, n + 3, n + 2);
            Soften(n + 2, n);
            Soften(n + 1, n + 3);
        }

        Oval(points[0], thick, thick, place, colour);
        Oval(points[^1], thick, thick, place, colour);
    }

    /// <summary>A part whose corners are on the screen.</summary>
    private sealed class Placed
    {
        /// <summary>Gets where each corner is, seen from where the feet are.</summary>
        public Vector3[] Seen { get; } = new Vector3[8_192];

        /// <summary>Gets a value indicating whether each triangle faces this way and is there.</summary>
        public bool[] Facing { get; } = new bool[8_192];

        /// <summary>Gets or sets the part, or null when there's nothing.</summary>
        public CaretakerPart? Part { get; set; }

        /// <summary>Gets or sets its first corner's number.</summary>
        public int First { get; set; }
    }
}
