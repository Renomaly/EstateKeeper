using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// The light of Caretaker's lantern on what it speaks about: sparks fly there, it lights up, and the rest of the page is a
/// little darker. A page says where its things are with <see cref="Spot"/>, which costs next to nothing while nothing is lit.
/// </summary>
internal sealed partial class CaretakerLight
{
    // How long a spark flies, and when after the first one a thing begins to shine and does so fully, in seconds.
    private const float Flight = 0.5f, Reaches = 0.45f, Shines = 0.35f;
    private const float Dimmed = 0.44f;
    private const int Sparks = 9;
    private const float Rounding = 14;

    // A whole patch lights up at once, and sparks to every tenth bed of it would be no more to look at.
    private const int Flights = 12;

    private readonly Dictionary<string, Lit> all = [];
    private readonly List<Lit> fading = [];
    private IReadOnlyList<string> pointed = [];
    private float dim;
    private float dimTop;
    private double drawnAt;

    /// <summary>Gets the colour of its light, and of the names in what Caretaker says.</summary>
    public static Vector4 Warm { get; } = new(1, 0.851f, 0.627f, 1);

    /// <summary>Gets a value indicating whether pages say where their things are: something is lit, or Caretaker is carried around.</summary>
    public bool Any => all.Count > 0 || seeking == this;

    /// <summary>Gets a value indicating whether something is lit.</summary>
    public bool Shows => all.Count > 0;

    /// <summary>Lights things up, if they aren't yet.</summary>
    /// <param name="keys">What the page calls them.</param>
    public void Show(IReadOnlyList<string> keys)
    {
        foreach (var key in keys)
        {
            if (!all.ContainsKey(key))
            {
                all[key] = new Lit(key, Now(), all.Count);
            }
        }
    }

    /// <summary>Says what the pointer is on in the bubble, which shines more than the rest.</summary>
    /// <param name="keys">What the page calls it, or nothing.</param>
    public void Point(IReadOnlyList<string> keys) => pointed = keys;

    /// <summary>Puts the lights out.</summary>
    public void Clear()
    {
        fading.Clear();
        foreach (var lit in all.Values)
        {
            lit.OutSince = Now();
            fading.Add(lit);
        }

        all.Clear();
        pointed = [];
    }

    /// <summary>A page tells where something is. The first time something lit is out of sight, the page scrolls to it.</summary>
    /// <param name="key">What it's called: its kind and its number, such as "bed:…".</param>
    /// <param name="from">Its upper left corner on the screen.</param>
    /// <param name="to">Its lower right corner.</param>
    public void Spot(string key, Vector2 from, Vector2 to)
    {
        if (seeking == this)
        {
            Seek(key, from, to);
        }

        if (all.Count == 0 || !all.TryGetValue(key, out var lit))
        {
            return;
        }

        // A thing can be in two places at once, such as a bed and the row about it. The first one shines.
        var frame = ImGui.GetFrameCount();
        if (lit.SeenIn == frame)
        {
            return;
        }

        var (min, max) = (ImGui.GetWindowDrawList().GetClipRectMin(), ImGui.GetWindowDrawList().GetClipRectMax());
        if (!lit.Scrolled)
        {
            lit.Scrolled = true;
            if (lit.Order == 0 && (from.Y < min.Y || to.Y > max.Y))
            {
                ImGui.SetScrollFromPosY(((from.Y + to.Y) / 2) - ImGui.GetWindowPos().Y, 0.45f);
            }
        }

        (lit.From, lit.To, lit.SeenIn) = (Vector2.Clamp(from, min, max), Vector2.Clamp(to, min, max), frame);
    }

    /// <summary>Whether something is lit, for a list that only draws the rows in sight and has to scroll to it.</summary>
    /// <param name="key">What it's called.</param>
    /// <returns>True once for a thing that hasn't been drawn since it was lit.</returns>
    public bool WantsScroll(string key) => all.Count > 0 && all.TryGetValue(key, out var lit) && !lit.Scrolled && (lit.Scrolled = true);

    /// <summary>Draws the light over a page. Called after all of it was drawn, inside its window.</summary>
    /// <param name="top">The window's upper left corner on the screen. The header over the page gets darker too when something in it is lit.</param>
    /// <param name="from">The page's upper left corner.</param>
    /// <param name="to">Its lower right corner.</param>
    public void DrawOver(Vector2 top, Vector2 from, Vector2 to)
    {
        var now = Now();
        fading.RemoveAll(l => now - l.OutSince > 0.4f);
        var frame = ImGui.GetFrameCount();
        List<(Lit Lit, float Part)> lit = [];
        foreach (var one in all.Values)
        {
            if (one.SeenIn == frame && one.To.X - one.From.X > 4 && one.To.Y - one.From.Y > 4)
            {
                lit.Add((one, Theme.Moving ? Math.Clamp((float)(now - one.Since - Reaches) / Shines, 0, 1) : 1));
            }
        }

        var seconds = (float)Math.Clamp(now - drawnAt, 0, 0.1);
        drawnAt = now;
        dim = Towards(dim, lit.Exists(l => l.Part > 0));
        dimTop = Towards(dimTop, lit.Exists(l => l.Part > 0 && l.Lit.From.Y < from.Y));
        if (dim <= 0.01f && dimTop <= 0.01f && lit.Count == 0)
        {
            return;
        }

        // On top of the page's own parts, and out of the mouse's way.
        ImGui.SetCursorScreenPos(from);
        using var none = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        using var clear = ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero);
        using var child = ImRaii.Child("##caretaker-light", to - from, false, ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoScrollbar);
        if (!child)
        {
            return;
        }

        // The page keeps a margin free, and that gets darker too.
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(top, to, false);
        DrawDark(draw, from, to, lit, dim, ImDrawFlags.RoundCornersBottom);
        DrawDark(draw, top, new Vector2(to.X, from.Y), lit, dimTop, ImDrawFlags.RoundCornersTop);
        foreach (var (one, part) in lit)
        {
            var breathes = Theme.Moving ? 0.86f + (0.14f * MathF.Sin((float)(now * 5 % MathF.Tau) + one.Order)) : 1;
            DrawGlow(draw, one, part * breathes * (pointed.Count == 0 || pointed.Contains(one.Key) ? 1 : 0.55f));
        }

        draw.PopClipRect();

        float Towards(float now, bool on) => Theme.Moving ? now + Math.Clamp((on ? 1 : 0) - now, -seconds * 2.5f, seconds * 2.5f) : on ? 1 : 0;
    }

    /// <summary>Draws the sparks on their way from the lantern.</summary>
    /// <param name="draw">What draws over the window with the page.</param>
    /// <param name="lantern">Where the lantern's flame is on the screen.</param>
    public void DrawSparks(ImDrawListPtr draw, Vector2 lantern)
    {
        if (!Theme.Moving || all.Count == 0)
        {
            return;
        }

        var now = Now();
        var scale = ImGuiHelpers.GlobalScale;
        var recent = ImGui.GetFrameCount() - 2;
        foreach (var one in all.Values)
        {
            var time = (float)(now - one.Since);
            if (time > Flight + (Sparks * 0.035f) || one.SeenIn < recent || one.Order >= Flights)
            {
                continue;
            }

            var goal = (one.From + one.To) / 2;
            for (var i = 0; i < Sparks; i++)
            {
                var u = (time - (i * 0.035f)) / Flight;
                if (u is <= 0 or >= 1)
                {
                    continue;
                }

                var way = u * u * (3 - (2 * u));
                var at = Vector2.Lerp(lantern, goal, way) - new Vector2(0, ((MathF.Sin(u * MathF.PI) * (90 + (one.Order % 3 * 36))) - (MathF.Sin(i * 7) * 7)) * scale);
                var size = (4.2f - (i * 0.3f)) * (1 - (0.35f * u)) * scale;
                draw.AddCircleFilled(at, size * 3.2f, ImGui.GetColorU32(new Vector4(1, 0.67f, 0.28f, 0.10f)), 20);
                draw.AddCircleFilled(at, size * 2f, ImGui.GetColorU32(new Vector4(1, 0.75f, 0.38f, 0.28f)), 16);
                draw.AddCircleFilled(at, size, ImGui.GetColorU32(new Vector4(1, 0.9f, 0.66f, 0.95f)), 12);
            }
        }
    }

    // Everything but what's lit, cut along the edges of what is.
    private static void DrawDark(ImDrawListPtr draw, Vector2 from, Vector2 to, List<(Lit Lit, float Part)> lit, float dark, ImDrawFlags corners)
    {
        if (dark <= 0.01f || to.Y - from.Y < 1)
        {
            return;
        }

        var ink = ImGui.GetColorU32(new Vector4(0.04f, 0.055f, 0.047f, Dimmed * dark));
        var gap = new Vector2(4 * ImGuiHelpers.GlobalScale);
        var corner = ImGui.GetStyle().WindowRounding;
        List<(Vector2 From, Vector2 To)> free = [.. lit.Select(l => (Vector2.Max(l.Lit.From - gap, from), Vector2.Min(l.Lit.To + gap, to)))];
        free.RemoveAll(f => f.To.Y <= f.From.Y);
        List<float> lines = [from.Y, to.Y, .. free.SelectMany(f => new[] { f.From.Y, f.To.Y })];
        lines.Sort();
        for (var i = 0; i < lines.Count - 1; i++)
        {
            var (top, foot) = (lines[i], lines[i + 1]);
            if (foot - top < 0.01f)
            {
                continue;
            }

            // The window's corners are round.
            var last = corners == ImDrawFlags.RoundCornersBottom ? foot >= to.Y : top <= from.Y;
            var x = from.X;
            foreach (var (left, right) in free.Where(f => f.From.Y < foot && f.To.Y > top).OrderBy(f => f.From.X).Select(f => (f.From.X, f.To.X)))
            {
                if (left > x)
                {
                    draw.AddRectFilled(new Vector2(x, top), new Vector2(left, foot), ink, last && x <= from.X ? corner : 0, corners & ImDrawFlags.RoundCornersLeft);
                }

                x = Math.Max(x, right);
            }

            if (x < to.X)
            {
                draw.AddRectFilled(new Vector2(x, top), new Vector2(to.X, foot), ink, last ? corner : 0, x <= from.X ? corners : corners & ImDrawFlags.RoundCornersRight);
            }
        }

        DrawCorners(draw, free, ink);
    }

    // What's lit has round corners, so what's outside of them is dark too.
    private static void DrawCorners(ImDrawListPtr draw, List<(Vector2 From, Vector2 To)> free, uint ink)
    {
        const int Steps = 8;
        var round = Rounding * ImGuiHelpers.GlobalScale;
        var smooth = draw.Flags;
        draw.Flags &= ~ImDrawListFlags.AntiAliasedFill;
        foreach (var rect in free)
        {
            var reach = Math.Min(round, Math.Min(rect.To.X - rect.From.X, rect.To.Y - rect.From.Y) / 2);
            foreach (var (corner, inward) in new[] { (rect.From, new Vector2(1, 1)), (new Vector2(rect.To.X, rect.From.Y), new Vector2(-1, 1)), (rect.To, new Vector2(-1, -1)), (new Vector2(rect.From.X, rect.To.Y), new Vector2(1, -1)) })
            {
                if (free.Exists(f => f != rect && corner.X > f.From.X && corner.X < f.To.X && corner.Y > f.From.Y && corner.Y < f.To.Y))
                {
                    continue;
                }

                var middle = corner + (inward * reach);
                var before = middle - new Vector2(inward.X * reach, 0);
                for (var i = 1; i <= Steps; i++)
                {
                    var (sin, cos) = MathF.SinCos(i * MathF.PI / 2 / Steps);
                    var next = middle - (inward * new Vector2(cos, sin) * reach);
                    draw.AddTriangleFilled(corner, before, next, ink);
                    before = next;
                }
            }
        }

        draw.Flags = smooth;
    }

    private static void DrawGlow(ImDrawListPtr draw, Lit one, float part)
    {
        if (part <= 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var (round, edge) = (Rounding * scale, new Vector2(4 * scale));
        for (var i = 1; i <= 8; i++)
        {
            var more = edge + new Vector2(i * 2f * scale);
            draw.AddRect(one.From - more, one.To + more, ImGui.GetColorU32(new Vector4(1, 0.706f, 0.353f, 0.30f * part * (1 - (i / 9f)))), round + more.X, ImDrawFlags.None, 2.2f * scale);
        }

        draw.AddRectFilled(one.From - edge, one.To + edge, ImGui.GetColorU32(new Vector4(1, 0.706f, 0.353f, 0.07f * part)), round);
        draw.AddRect(one.From - edge, one.To + edge, ImGui.GetColorU32(Warm with { W = part }), round, ImDrawFlags.None, 2 * scale);
    }

    private static double Now() => ImGui.GetTime();

    private sealed class Lit(string key, double since, int order)
    {
        public string Key { get; } = key;

        public double Since { get; } = since;

        public int Order { get; } = order;

        public double OutSince { get; set; }

        public Vector2 From { get; set; }

        public Vector2 To { get; set; }

        public int SeenIn { get; set; } = -1;

        public bool Scrolled { get; set; }
    }
}
