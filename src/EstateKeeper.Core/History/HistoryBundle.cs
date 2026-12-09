using System.Globalization;
using System.IO.Compression;
using System.Text;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.History;

/// <summary>One past lottery for one plot, as shipped with EstateKeeper.</summary>
/// <param name="World">The world.</param>
/// <param name="District">The district.</param>
/// <param name="Ward">The ward, 1-based.</param>
/// <param name="Plot">The plot, 1-based.</param>
/// <param name="Size">The plot size, if known.</param>
/// <param name="Personal">Whether private buyers could enter, if known.</param>
/// <param name="FreeCompany">Whether Free Companies could enter, if known.</param>
/// <param name="Price">The price, if known.</param>
/// <param name="CycleStart">When that period's entries opened (UTC).</param>
/// <param name="Entries">The final entry count.</param>
public sealed record BundledLottery(string World, ResidentialDistrict District, int Ward, int Plot, PlotSize? Size, bool? Personal, bool? FreeCompany, long? Price, DateTimeOffset CycleStart, int Entries, DateTimeOffset? SeenAt = null);

/// <summary>
/// Past lottery results shipped with EstateKeeper, so new installs don't start from nothing. A gzipped CSV:
/// world,district,ward,plot,size,buyers,price,cycle_start,entries — district by name (Mist, LavenderBeds, ...),
/// size S/M/L, buyers P (private), F (Free Company) or PF, cycle_start as yyyy-MM-dd'T'HH:mm'Z'. Only final counts.
/// Kept apart from the player's own save file; for each period the most recently seen record is used.
/// </summary>
public static class HistoryBundle
{
    /// <summary>The file name inside the plugin folder.</summary>
    public const string FileName = "lottery-history.csv.gz";

    /// <summary>How far back the shipped history goes. Older periods are dropped when the file is built.</summary>
    public const int YearsKept = 3;

    /// <summary>Keeps only periods that started within <see cref="YearsKept"/> years of <paramref name="now"/>.</summary>
    public static IEnumerable<BundledLottery> Recent(IEnumerable<BundledLottery> rows, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var cutoff = now.AddYears(-YearsKept);
        return rows.Where(r => r.CycleStart >= cutoff);
    }

    private const string Header = "world,district,ward,plot,size,buyers,price,cycle_start,entries,seen_at";

    /// <summary>Writes rows as a gzipped CSV.</summary>
    public static void Write(Stream stream, IEnumerable<BundledLottery> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        using var gzip = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var writer = new StreamWriter(gzip, new UTF8Encoding(false));
        writer.WriteLine(Header);
        foreach (var r in rows.OrderBy(r => r.World, StringComparer.Ordinal).ThenBy(r => r.District).ThenBy(r => r.Ward).ThenBy(r => r.Plot).ThenBy(r => r.CycleStart))
        {
            var size = r.Size switch { PlotSize.Small => "S", PlotSize.Medium => "M", PlotSize.Large => "L", _ => string.Empty };
            var buyers = (r.Personal == true ? "P" : string.Empty) + (r.FreeCompany == true ? "F" : string.Empty);
            writer.WriteLine(string.Join(',',
                r.World, r.District, r.Ward.ToString(CultureInfo.InvariantCulture), r.Plot.ToString(CultureInfo.InvariantCulture), size, buyers,
                r.Price?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                r.CycleStart.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture),
                r.Entries.ToString(CultureInfo.InvariantCulture),
                r.SeenAt?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture) ?? string.Empty));
        }
    }

    /// <summary>Reads a bundle. Bad lines are skipped, never guessed at.</summary>
    public static List<BundledLottery> Read(Stream stream)
    {
        using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        var rows = new List<BundledLottery>();
        if (reader.ReadLine() != Header)
        {
            return rows;
        }

        while (reader.ReadLine() is { } line)
        {
            var f = line.Split(',');
            if (f.Length != 10
                || f[0].Length == 0
                || !Enum.TryParse<ResidentialDistrict>(f[1], out var district) || !Enum.IsDefined(district)
                || !int.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out var ward) || ward is < 1 or > HousingInfo.Wards
                || !int.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out var plot) || plot is < 1 or > HousingInfo.PlotsPerWard
                || !DateTimeOffset.TryParseExact(f[7], "yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var start)
                || !int.TryParse(f[8], NumberStyles.None, CultureInfo.InvariantCulture, out var entries))
            {
                continue;
            }

            PlotSize? size = f[4] switch { "S" => PlotSize.Small, "M" => PlotSize.Medium, "L" => PlotSize.Large, _ => null };
            bool? personal = f[5].Length == 0 ? null : f[5].Contains('P', StringComparison.Ordinal);
            bool? fc = f[5].Length == 0 ? null : f[5].Contains('F', StringComparison.Ordinal);
            long? price = long.TryParse(f[6], NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : null;
            DateTimeOffset? seen = DateTimeOffset.TryParseExact(f[9], "yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToUniversalTime() : null;
            rows.Add(new BundledLottery(f[0], district, ward, plot, size, personal, fc, price, start.ToUniversalTime(), entries, seen));
        }

        return rows;
    }

    /// <summary>Turns bundled rows into confirmed outcomes for learning, leaving out periods the player recorded themselves.</summary>
    public static List<CycleOutcome> ToOutcomes(IEnumerable<BundledLottery> rows, Func<string, string?>? dataCenterOf = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows
            .Select(r => new CycleOutcome
            {
                World = r.World,
                DataCenter = dataCenterOf?.Invoke(r.World),
                District = r.District,
                Ward = r.Ward,
                Plot = r.Plot,
                Size = r.Size,
                Personal = r.Personal,
                FreeCompany = r.FreeCompany,
                Price = r.Price,
                CycleStart = r.CycleStart,
                Status = OutcomeStatus.Confirmed,
                ConfirmedEntries = r.Entries,
                AtLeast = r.Entries,
                SeenAt = r.SeenAt,
            })
            .GroupBy(o => o.Key)
            .Select(g => g.Aggregate(Newer))
            .ToList();
    }

    /// <summary>
    /// Combines the player's own records with shipped history so each plot has one record per lottery period:
    /// whichever was seen most recently. If either has no time, a final count beats a partial one, then the player's own.
    /// </summary>
    public static List<CycleOutcome> Merge(IEnumerable<CycleOutcome> own, IEnumerable<CycleOutcome> shared)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(shared);
        var byKey = new Dictionary<PlotCycleKey, CycleOutcome>();
        foreach (var o in own.Concat(shared))
        {
            byKey[o.Key] = byKey.TryGetValue(o.Key, out var kept) ? Newer(kept, o) : o;
        }

        return [.. byKey.Values];
    }

    /// <summary>Picks the more recent of two records for the same period; <paramref name="first"/> wins ties.</summary>
    public static CycleOutcome Newer(CycleOutcome first, CycleOutcome second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (first.SeenAt is { } a && second.SeenAt is { } b && a != b)
        {
            return b > a ? second : first;
        }

        var firstFinal = first.Status == OutcomeStatus.Confirmed;
        var secondFinal = second.Status == OutcomeStatus.Confirmed;
        return secondFinal && !firstFinal ? second : first;
    }

    /// <summary>Turns the player's own confirmed outcomes into bundle rows (to build or check a bundle).</summary>
    public static IEnumerable<BundledLottery> FromOutcomes(IEnumerable<CycleOutcome> outcomes) =>
        outcomes.Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null)
            .Select(o => new BundledLottery(o.World, o.District, o.Ward, o.Plot, o.Size, o.Personal, o.FreeCompany, o.Price, o.CycleStart, o.ConfirmedEntries!.Value, o.SeenAt));
}

/// <summary>One period in a plot's lottery history, for display.</summary>
/// <param name="CycleStart">When that period's entries opened.</param>
/// <param name="Entries">The final count, or the last count seen, or null.</param>
/// <param name="Final">Whether <paramref name="Entries"/> is the confirmed final count.</param>
/// <param name="Shared">Whether it came from the history shipped with EstateKeeper rather than the player's own.</param>
public sealed record PlotPeriod(DateTimeOffset CycleStart, int? Entries, bool Final, bool Shared);

/// <summary>A plot's past lotteries, newest first, from the player's own history and the shipped history.</summary>
public static class PlotHistory
{
    /// <summary>Gets every known period for one plot.</summary>
    public static List<PlotPeriod> For(string world, ResidentialDistrict district, int ward, int plot, LotteryHistoryData own, IEnumerable<CycleOutcome> shared)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(shared);
        bool Here(CycleOutcome o) => o.World.Equals(world, StringComparison.OrdinalIgnoreCase) && o.District == district && o.Ward == ward && o.Plot == plot;
        var sharedHere = shared.Where(Here).ToHashSet();
        var periods = HistoryBundle.Merge((own.Outcomes ?? []).Where(Here), sharedHere).Select(o =>
        {
            var final = o.Status == OutcomeStatus.Confirmed;
            return new PlotPeriod(o.CycleStart, final ? o.ConfirmedEntries : o.AtLeast ?? o.EstimatedEntries, final, sharedHere.Contains(o));
        });
        return periods.OrderByDescending(p => p.CycleStart).ToList();
    }
}
