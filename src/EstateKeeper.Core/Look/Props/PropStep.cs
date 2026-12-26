using System.Numerics;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Look.Props;

/// <summary>
/// Something to draw for a thing on a card, in turn. Every place and size is at 100% UI scale, counted from a point 118
/// above the floor.
/// </summary>
public abstract record PropStep;

/// <summary>A part from a painting.</summary>
/// <param name="Part">The part.</param>
/// <param name="Place">How it stands: moved, turned and sized.</param>
/// <param name="Alpha">How much of it shows, 0 to 1.</param>
public sealed record PartStep(PropPart Part, Matrix3x2 Place, float Alpha) : PropStep;

/// <summary>Words on something, as many as fit on one line.</summary>
/// <param name="Text">The words.</param>
/// <param name="Size">How tall the letters are.</param>
/// <param name="Place">How they stand. Their middle is at its origin.</param>
/// <param name="Ink">Their colour.</param>
/// <param name="Alpha">How much of them shows, 0 to 1.</param>
public sealed record WordsStep(string Text, float Size, Matrix3x2 Place, Rgb Ink, float Alpha) : PropStep;

/// <summary>A shape without dents, in one colour.</summary>
/// <param name="Corners">Its corners in turn.</param>
/// <param name="Colour">Its colour.</param>
/// <param name="Alpha">How much of it shows, 0 to 1.</param>
public sealed record FillStep(IReadOnlyList<Vector2> Corners, Rgb Colour, float Alpha) : PropStep;

/// <summary>A line through some places.</summary>
/// <param name="Along">The places.</param>
/// <param name="Wide">How wide it is.</param>
/// <param name="Colour">Its colour.</param>
/// <param name="Alpha">How much of it shows, 0 to 1.</param>
/// <param name="Closed">Whether it ends where it starts.</param>
public sealed record LineStep(IReadOnlyList<Vector2> Along, float Wide, Rgb Colour, float Alpha, bool Closed = false) : PropStep;

/// <summary>A dot.</summary>
/// <param name="At">Its middle.</param>
/// <param name="Round">How far it reaches.</param>
/// <param name="Colour">Its colour.</param>
/// <param name="Alpha">How much of it shows, 0 to 1.</param>
public sealed record DotStep(Vector2 At, float Round, Rgb Colour, float Alpha) : PropStep;

/// <summary>Light that gets weaker outwards.</summary>
/// <param name="At">Its middle.</param>
/// <param name="Round">How far it reaches.</param>
/// <param name="Colour">Its colour.</param>
/// <param name="Alpha">How strong it is in the middle, 0 to 1.</param>
public sealed record GlowStep(Vector2 At, float Round, Rgb Colour, float Alpha) : PropStep;

/// <summary>A box that changes from one colour at its top to another at its foot.</summary>
/// <param name="From">Its top left corner.</param>
/// <param name="To">Its bottom right corner.</param>
/// <param name="Top">The colour at its top.</param>
/// <param name="Foot">The colour at its foot.</param>
/// <param name="Alpha">How much of it shows, 0 to 1.</param>
public sealed record SkyStep(Vector2 From, Vector2 To, Rgb Top, Rgb Foot, float Alpha) : PropStep;

/// <summary>The paintings of places that a card can show again, smaller.</summary>
public enum PropPlace
{
    /// <summary>The district as an island by day.</summary>
    Island,

    /// <summary>A home in the district by day.</summary>
    Home,

    /// <summary>A home in the district by night.</summary>
    HomeAtNight,

    /// <summary>An empty plot.</summary>
    Plot,

    /// <summary>The small round painting of the district.</summary>
    Disc,
}

/// <summary>A painting of a place.</summary>
/// <param name="Place">Which one.</param>
/// <param name="District">The district it's in.</param>
/// <param name="From">Its top left corner.</param>
/// <param name="Size">Its size. A height of 0 follows from the painting.</param>
/// <param name="Alpha">How much of it shows, 0 to 1.</param>
public sealed record PlaceStep(PropPlace Place, ResidentialDistrict District, Vector2 From, Vector2 Size, float Alpha) : PropStep;

/// <summary>Leaves out what the next steps draw outside a box, until <see cref="CutEndStep"/>.</summary>
/// <param name="From">The box's top left corner.</param>
/// <param name="To">Its bottom right corner.</param>
public sealed record CutStep(Vector2 From, Vector2 To) : PropStep;

/// <summary>Ends the last <see cref="CutStep"/>.</summary>
public sealed record CutEndStep : PropStep;
