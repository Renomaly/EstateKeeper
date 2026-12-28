using System.Numerics;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Look.Props;

/// <summary>
/// The things that move on EstateKeeper's cards, one for each kind of news (Renomaly approved notifications.png,
/// 2026-12-26). They stand in the room of the front door, and the lamplight around them shrinks as the card's time runs out.
/// </summary>
public static partial class PropScene
{
    private static readonly Rgb Gold = new(0xF3, 0xCF, 0x7C);
    private static readonly Rgb Amber = new(0xF4, 0xC4, 0x65);
    private static readonly Rgb Red = new(0xA8, 0x38, 0x2F);
    private static readonly PropSheet Table = new("prop-table", 1);

    /// <summary>Gets every painting the things are made of.</summary>
    public static IReadOnlyList<PropSheet> Sheets => [Table, .. LotterySheets, .. PlotSheets, .. HomeSheets, .. SelfSheets, .. GardenSheets];

    /// <summary>Gets what to draw for a thing at a moment.</summary>
    /// <param name="prop">The thing.</param>
    /// <param name="time">How long the card has shown, in seconds.</param>
    /// <param name="left">How much of the card's time is left, 1 to 0. A card that waits for the player keeps 1.</param>
    /// <param name="about">What the card is about.</param>
    public static IReadOnlyList<PropStep> At(AlertProp prop, float time, float left, PropAbout about)
    {
        ArgumentNullException.ThrowIfNull(about);
        var painter = new PropPainter();
        Draw(painter, prop, Math.Max(time, 0), Math.Clamp(left, 0, 1), about);
        return painter.Steps;
    }

    /// <summary>Gets the moment that shows best what a thing says, for players who don't want moving pictures.</summary>
    public static float Still(AlertProp prop) => prop switch
    {
        AlertProp.RaffleDrum => 2.6f,
        AlertProp.BallotBox => 1.5f,
        AlertProp.Letter => 3.2f,
        AlertProp.Fireworks => 1.6f,
        AlertProp.FallingTicket => 5,
        AlertProp.SavingsJar => 5,
        AlertProp.NotesPinnedOn => 5,
        AlertProp.Camera => 5,
        AlertProp.Watering => 2.35f,
        AlertProp.Curtains => 5,
        AlertProp.Bell => 0.25f,
        AlertProp.FullChest => 0.2f,
        _ => 3,
    };

    private static void Draw(PropPainter p, AlertProp prop, float time, float left, PropAbout about)
    {
        switch (prop)
        {
            case AlertProp.Hourglass: Hourglass(p, time, left); break;
            case AlertProp.RaffleDrum: RaffleDrum(p, time); break;
            case AlertProp.BallotBox: BallotBox(p, time, about); break;
            case AlertProp.Letter: Letter(p, time); break;
            case AlertProp.Fireworks: Fireworks(p, time, about); break;
            case AlertProp.FallingTicket: FallingTicket(p, time); break;
            case AlertProp.KeyAndCandle: KeyAndCandle(p, time); break;
            case AlertProp.YoursSign: YoursSign(p, time); break;
            case AlertProp.SavingsJar: SavingsJar(p, time); break;
            case AlertProp.RattlingJar: RattlingJar(p, time); break;
            case AlertProp.Stamp: Stamp(p, time); break;
            case AlertProp.NotesBlownAway: NotesBlownAway(p, time); break;
            case AlertProp.NotesPinnedOn: NotesPinnedOn(p, time); break;
            case AlertProp.Telescope: Telescope(p, time, about); break;
            case AlertProp.StarOnSign: StarOnSign(p, time, about); break;
            case AlertProp.Camera: Photo(p, time); break;
            case AlertProp.PriceTag: PriceTag(p, time, about); break;
            case AlertProp.StormyWindow: StormyWindow(p, time, about); break;
            case AlertProp.Broom: Sweeping(p, time); break;
            case AlertProp.PopUpBook: PopUpBook(p, time, about); break;
            case AlertProp.Curtains: Curtains(p, time, about); break;
            case AlertProp.Cat: CatWakes(p, time); break;
            case AlertProp.Bell: BellRings(p, time); break;
            case AlertProp.FullChest: FullChest(p, time); break;
            case AlertProp.FlowerOpens: FlowerOpens(p, time); break;
            case AlertProp.Watering: Watering(p, time); break;
        }
    }

    // How far something that starts at a time and takes a while has come, 0 to 1, gently at both ends.
    private static float Step(float time, float start, float takes) => Gentle((time - start) / takes);

    private static float Gentle(float share)
    {
        var s = Math.Clamp(share, 0, 1);
        return s * s * (3 - (2 * s));
    }

    // Up and down again once.
    private static float Bump(float share) => MathF.Sin(Math.Clamp(share, 0, 1) * MathF.PI);

    // From 0 to 1 and a little past it on the way.
    private static float Pop(float share)
    {
        if (share <= 0)
        {
            return 0;
        }

        var rest = Math.Min(share, 1) - 1;
        return Math.Max(0, 1 + (2.4f * rest * rest * rest) + (1.4f * rest * rest));
    }

    // Falls from 0 to 1, and bounces there.
    private static float Bounce(float share)
    {
        const float n = 7.5625f, d = 2.75f;
        var x = Math.Clamp(share, 0, 1);
        var (off, height) = x switch
        {
            < 1 / d => (0f, 0f),
            < 2 / d => (1.5f / d, 0.75f),
            < 2.5f / d => (2.25f / d, 0.9375f),
            _ => (2.625f / d, 0.984375f),
        };
        return (n * (x - off) * (x - off)) + height;
    }

    private static float Sin(float x) => MathF.Sin(x);

    // The lines beside something that shakes.
    private static void Shaking(PropPainter p, Rgb colour, float shown, float y)
    {
        p.Bow(colour, 2.4f, shown, new Vector2(-2, y), new Vector2(-8, y + 6), new Vector2(-4, y + 14));
        p.Bow(colour, 2.4f, shown, new Vector2(76, y), new Vector2(82, y + 6), new Vector2(78, y + 14));
    }
}

/// <summary>What a card's thing has to know about its news.</summary>
/// <param name="District">The district it's about.</param>
public sealed record PropAbout(ResidentialDistrict District)
{
    /// <summary>Gets the lottery number, or null when it isn't known.</summary>
    public int? Number { get; init; }

    /// <summary>Gets a price in a few letters: the plot's, or a piece's before it got cheaper. Null when it isn't known.</summary>
    public string? Price { get; init; }

    /// <summary>Gets how many percent cheaper something got, or null when it's about several.</summary>
    public int? Off { get; init; }
}
