using System.Globalization;
using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Housing;

/// <summary>What a plot's placard shows while the plot is for sale.</summary>
/// <param name="District">The district.</param>
/// <param name="Ward">The ward, 1 to 30.</param>
/// <param name="Plot">The plot, 1 to 60.</param>
/// <param name="Size">The plot size.</param>
/// <param name="Price">The asking price in gil, which is the lottery deposit.</param>
/// <param name="AllowsFreeCompany">Whether free companies may enter.</param>
/// <param name="AllowsPersonal">Whether private buyers may enter.</param>
public sealed record PlacardInfo(
    ResidentialDistrict District,
    int Ward,
    int Plot,
    PlotSize Size,
    long Price,
    bool AllowsFreeCompany,
    bool AllowsPersonal)
{
    /// <summary>Gets a short label such as "The Lavender Beds, Ward 14, Plot 27".</summary>
    public string Label => $"{HousingInfo.Name(District)}, Ward {Ward}, Plot {Plot}";

    /// <summary>Gets the entry count the placard shows ("Current participants: 2"), or null when it shows none.</summary>
    public int? Participants { get; init; }

    /// <summary>Gets the buyer type to record: personal when private buyers may enter, else Free Company.</summary>
    public BuyerType DefaultBuyer => AllowsPersonal || !AllowsFreeCompany ? BuyerType.Personal : BuyerType.FreeCompany;
}

/// <summary>Reads plot details from the text of the game's placard window (English client).</summary>
public static partial class PlacardReader
{
    /// <summary>
    /// Reads the game's confirmation after a lottery entry (Renomaly's capture, 2026-12-12): "You have submitted a lottery
    /// entry for plot 1, ward 6, Empyreum. Your lottery number is 5. Results will be available from …". English client.
    /// </summary>
    public static (ResidentialDistrict District, int Ward, int Plot, int? Number)? ParseEntrySubmitted(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var match = SubmittedPattern().Match(message);
        if (!match.Success || !Districts.TryGetValue(match.Groups["district"].Value.Trim(), out var district))
        {
            return null;
        }

        int? number = match.Groups["number"].Success ? int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture) : null;
        return (district, int.Parse(match.Groups["ward"].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups["plot"].Value, CultureInfo.InvariantCulture), number);
    }

    /// <summary>
    /// Reads the result the game shows at the placard after the draw (Renomaly's capture, 2026-12-13): "The winning number
    /// is...1. May you have better luck in the future!" is a loss; "The winning number is...4! Congratulations! You are the winner of this
    /// lottery. …" (Renomaly's capture, 2026-12-21) is a win. Won is null when the wording says neither.
    /// </summary>
    public static (int WinningNumber, bool? Won)? ParseResult(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var match = ResultPattern().Match(message);
        if (!match.Success)
        {
            return null;
        }

        bool? won = message.Contains("better luck", StringComparison.OrdinalIgnoreCase) ? false
            : message.Contains("congratulations", StringComparison.OrdinalIgnoreCase) || message.Contains("you are the winner", StringComparison.OrdinalIgnoreCase) ? true
            : null;
        return (int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture), won);
    }

    /// <summary>
    /// Reads the claim deadline from the win prompt, exactly as the game wrote it: "※Plot available until 1:59 a.m.
    /// 26/12/2026." gives "1:59 a.m. 26/12/2026". The date order follows the player's client settings, so it is kept as
    /// text rather than parsed. Null when the message has no deadline.
    /// </summary>
    public static string? ParseClaimDeadline(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var match = ClaimDeadlinePattern().Match(message);
        return match.Success ? match.Groups["when"].Value.Trim() : null;
    }

    [GeneratedRegex(@"available until (?<when>[^\r\n]*?\d{4})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ClaimDeadlinePattern();

    /// <summary>
    /// Reads the game's message after a won plot is bought (Renomaly's capture, 2026-12-21, log message 3350): "You
    /// purchase the deed to plot 48, ward 20, the Goblet." English client.
    /// </summary>
    public static (ResidentialDistrict District, int Ward, int Plot)? ParseDeedPurchased(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var match = DeedPattern().Match(message);
        if (!match.Success || !Districts.TryGetValue(match.Groups["district"].Value.Trim(), out var district))
        {
            return null;
        }

        return (district, int.Parse(match.Groups["ward"].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups["plot"].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Reads who a won plot is being bought for from the purchase prompt (Renomaly's capture, 2026-12-21): "Confirm the
    /// purchase of this free company plot? ※The amount of your deposit will be applied in full …". Null for other text.
    /// </summary>
    public static BuyerType? ParsePurchaseBuyer(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!message.Contains("Confirm the purchase of this", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return message.Contains("free company plot", StringComparison.OrdinalIgnoreCase) ? BuyerType.FreeCompany
            : message.Contains("personal plot", StringComparison.OrdinalIgnoreCase) ? BuyerType.Personal
            : null;
    }

    [GeneratedRegex(@"You purchase the deed to plot (?<plot>\d+), ward (?<ward>\d+), (?<district>[^.]+)\.", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DeedPattern();

    /// <summary>
    /// Reads who the entry is for from the deposit prompt (Renomaly's capture, 2026-12-17): "Do you wish to deposit
    /// 18,000,000 gil to enter the lottery for this personal plot? …". "personal plot" sits inside colour codes, which
    /// don't matter here. Null when the text isn't the deposit prompt or names neither. English client.
    /// </summary>
    public static BuyerType? ParseDepositBuyer(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!message.Contains("enter the lottery", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return message.Contains("free company plot", StringComparison.OrdinalIgnoreCase) ? BuyerType.FreeCompany
            : message.Contains("personal plot", StringComparison.OrdinalIgnoreCase) ? BuyerType.Personal
            : null;
    }

    [GeneratedRegex(@"The winning number is\.*\s*(?<number>\d+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ResultPattern();

    [GeneratedRegex(@"You have submitted a lottery entry for plot (?<plot>\d+), ward (?<ward>\d+), (?<district>[^.]+)\.(?: Your lottery number is (?<number>\d+)\.)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SubmittedPattern();

    private static readonly Dictionary<string, ResidentialDistrict> Districts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Mist"] = ResidentialDistrict.Mist,
        ["The Lavender Beds"] = ResidentialDistrict.LavenderBeds,
        ["Lavender Beds"] = ResidentialDistrict.LavenderBeds,
        ["The Goblet"] = ResidentialDistrict.Goblet,
        ["Goblet"] = ResidentialDistrict.Goblet,
        ["Shirogane"] = ResidentialDistrict.Shirogane,
        ["Empyreum"] = ResidentialDistrict.Empyreum,
    };

    /// <summary>Finds the address on any placard, for sale or owned: "Plot 12, 5th Ward, Mist".</summary>
    public static (ResidentialDistrict District, int Ward, int Plot)? ParseAddress(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var raw in lines)
        {
            var match = AddressPattern().Match(raw.Trim());
            if (match.Success && Districts.TryGetValue(match.Groups["district"].Value.Trim(), out var district))
            {
                var ward = int.Parse(match.Groups["ward"].Value, CultureInfo.InvariantCulture);
                var plot = int.Parse(match.Groups["plot"].Value, CultureInfo.InvariantCulture);
                if (ward is >= 1 and <= HousingInfo.Wards && plot is >= 1 and <= HousingInfo.PlotsPerWard)
                {
                    return (district, ward, plot);
                }
            }
        }

        return null;
    }

    /// <summary>Parses the placard's text lines. Returns null until the address and price have loaded.</summary>
    public static PlacardInfo? Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        (ResidentialDistrict District, int Ward, int Plot)? address = null;
        PlotSize? size = null;
        long? price = null;
        bool freeCompany = false, personal = false;
        int? participants = null;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            // The lottery line can share a text node with the buyer line, so it's searched for anywhere.
            var count = ParticipantsPattern().Match(line);
            if (count.Success)
            {
                participants = int.Parse(count.Groups["count"].Value, CultureInfo.InvariantCulture);
            }

            var match = AddressPattern().Match(line);
            if (match.Success && Districts.TryGetValue(match.Groups["district"].Value.Trim(), out var district))
            {
                address = (district, int.Parse(match.Groups["ward"].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups["plot"].Value, CultureInfo.InvariantCulture));
                continue;
            }

            if (Enum.TryParse<PlotSize>(line, ignoreCase: false, out var parsedSize) && Enum.IsDefined(parsedSize))
            {
                size = parsedSize;
                continue;
            }

            var gil = PricePattern().Match(line);
            if (gil.Success)
            {
                price = long.Parse(gil.Groups["amount"].Value.Replace(",", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture);
                continue;
            }

            if (line.Contains("Available to", StringComparison.OrdinalIgnoreCase))
            {
                freeCompany |= line.Contains("free compan", StringComparison.OrdinalIgnoreCase);
                personal |= line.Contains("private buyer", StringComparison.OrdinalIgnoreCase);
            }
        }

        if (address is not { } a || price is not { } p || a.Ward is < 1 or > HousingInfo.Wards || a.Plot is < 1 or > HousingInfo.PlotsPerWard)
        {
            return null;
        }

        return new PlacardInfo(a.District, a.Ward, a.Plot, size ?? PlotSize.Small, p, freeCompany, personal) { Participants = participants };
    }

    [GeneratedRegex(@"^Plot (?<plot>\d+), (?<ward>\d+)(?:st|nd|rd|th) Ward(?: \(Subdivision\))?, (?<district>.+?)(?: \((?:Small|Medium|Large)\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    [GeneratedRegex(@"Current participants: (?<count>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex ParticipantsPattern();

    [GeneratedRegex(@"^(?<amount>\d{1,3}(?:,\d{3})*) Gil$", RegexOptions.CultureInvariant)]
    private static partial Regex PricePattern();

    /// <summary>Reads the gil amount from "You obtain 47,500,000 gil.", or null for any other message.</summary>
    public static long? ParseGilObtained(string message)
    {
        var match = Regex.Match(message ?? string.Empty, @"^You obtain (?<gil>[\d,]+) gil\.");
        return match.Success && long.TryParse(match.Groups["gil"].Value.Replace(",", string.Empty, StringComparison.Ordinal), out var gil) ? gil : null;
    }
}
