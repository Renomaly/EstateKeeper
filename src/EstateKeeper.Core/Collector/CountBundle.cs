using System.Globalization;
using System.IO.Compression;
using System.Text;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Collector;

/// <summary>When a lottery plot's winner claimed it (PaissaDB reported it sold during the results period).</summary>
/// <param name="World">The world.</param>
/// <param name="District">The district.</param>
/// <param name="Ward">The ward, 1-based.</param>
/// <param name="Plot">The plot, 1-based.</param>
/// <param name="CycleStart">When that period's entries opened (UTC).</param>
/// <param name="ClaimedAt">When the claim was reported (UTC).</param>
public sealed record PlotClaim(string World, ResidentialDistrict District, int Ward, int Plot, DateTimeOffset CycleStart, DateTimeOffset ClaimedAt)
{
    /// <summary>Gets the plot and period it belongs to.</summary>
    public PlotCycleKey Key => new PlotCycleKey(World, District, Ward, Plot, CycleStart).Normalised;
}

/// <summary>The collected entry counts shipped with EstateKeeper: how each lottery's count grew, plus when winners claimed.</summary>
public sealed class CountBundleData
{
    /// <summary>Gets the counts, thinned to a few per plot and period.</summary>
    public List<LotteryObservation> Observations { get; init; } = [];

    /// <summary>Gets when winners claimed their plots.</summary>
    public List<PlotClaim> Claims { get; init; } = [];
}

/// <summary>
/// Turns the collector's daily files into the shipped growth file (<see cref="FileName"/>) and final counts for
/// <see cref="HistoryBundle"/>. Every count passes the same checks as the plugin's own (<see cref="ObservationCheck"/>),
/// so a count the plugin would reject is never shipped. Gzipped CSV:
/// world,district,ward,plot,size,buyers,price,cycle_start,phase,observed_at,entries,freshness —
/// phase E (entry period), R (results: final) or C (claimed; no count), times as yyyy-MM-dd'T'HH:mm:ss'Z'.
/// </summary>
public static class CountBundle
{
    /// <summary>The file name inside the plugin folder.</summary>
    public const string FileName = "lottery-counts.csv.gz";

    /// <summary>Counts older than this are left out, matching how long the plugin keeps its own.</summary>
    public static readonly TimeSpan KeepFor = LotteryHistory.KeepObservations;

    /// <summary>Entry-period counts are thinned to the latest one in each slice of this length, per plot and period.</summary>
    public static readonly TimeSpan Slice = TimeSpan.FromHours(3);

    private const string Header = "world,district,ward,plot,size,buyers,price,cycle_start,phase,observed_at,entries,freshness";
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>
    /// Reads one collector CSV file (any version: files from before the event column count every line as an update).
    /// Unreadable lines are skipped.
    /// </summary>
    public static IEnumerable<CountRecord> ReadCollectorCsv(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var header = reader.ReadLine()?.Split(',');
        if (header is null)
        {
            yield break;
        }

        var column = header.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i, StringComparer.Ordinal);
        string[] needed = ["received_at", "scanned_at", "world_id", "world", "district_id", "ward", "plot", "size", "purchase_system", "price", "lotto_phase", "lotto_phase_until", "lotto_entries"];
        if (needed.Any(n => !column.ContainsKey(n)))
        {
            yield break;
        }

        column.TryGetValue("event", out var eventColumn);
        var hasEvent = column.ContainsKey("event");
        while (reader.ReadLine() is { } line)
        {
            var f = SplitCsv(line);
            if (f.Count < header.Length)
            {
                continue;
            }

            string F(string name) => f[column[name]];
            static int? Int(string s) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;
            static long? Long(string s) => long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;
            if (Long(F("received_at")) is not { } received || Long(F("scanned_at")) is not { } scanned
                || Int(F("world_id")) is not { } worldId || Int(F("district_id")) is not { } district
                || Int(F("ward")) is not { } ward || Int(F("plot")) is not { } plot || Int(F("size")) is not { } size
                || Int(F("purchase_system")) is not { } system || Long(F("price")) is not { } price)
            {
                continue;
            }

            var kind = hasEvent ? f[eventColumn] : "update";
            yield return new CountRecord(
                DateTimeOffset.FromUnixTimeSeconds(received), DateTimeOffset.FromUnixTimeSeconds(scanned), worldId, F("world"), district,
                ward, plot, size, system, price, Int(F("lotto_phase")), Long(F("lotto_phase_until")), Int(F("lotto_entries")), kind);
        }
    }

    /// <summary>
    /// Builds the shipped data from collector records, keeping counts seen since <paramref name="since"/> (by default
    /// within <see cref="KeepFor"/> of <paramref name="now"/>).
    /// </summary>
    public static CountBundleData Build(IEnumerable<CountRecord> records, LotteryClock clock, DateTimeOffset now, DateTimeOffset? since = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(clock);
        var cutoff = since ?? now - KeepFor;
        var observations = new List<LotteryObservation>();
        var claims = new Dictionary<PlotCycleKey, PlotClaim>();
        foreach (var r in records)
        {
            if (r.World.StartsWith('#') || PaissaMapping.DistrictWithId(r.DistrictId) is not { } district)
            {
                continue; // a world without a known name can't be matched to the player's worlds
            }

            if (r.Event == "sold")
            {
                var cycle = clock.CycleAt(r.ReceivedAt);
                if (r.ReceivedAt < cutoff || cycle.PhaseAt(r.ReceivedAt) != LotteryPhase.Results
                    || r.Ward is < 0 or >= HousingInfo.Wards || r.Plot is < 0 or >= HousingInfo.PlotsPerWard)
                {
                    continue; // a sale outside the results period isn't a lottery claim
                }

                var claim = new PlotClaim(r.World, district, r.Ward + 1, r.Plot + 1, cycle.EntryStartsAt, r.ReceivedAt);
                if (!claims.TryGetValue(claim.Key, out var earlier) || claim.ClaimedAt < earlier.ClaimedAt)
                {
                    claims[claim.Key] = claim;
                }

                continue;
            }

            var paissa = new PaissaPlot
            {
                WorldId = r.WorldId,
                DistrictId = r.DistrictId,
                WardNumber = r.Ward,
                PlotNumber = r.Plot,
                Size = r.Size,
                Price = r.Price,
                LastUpdatedTime = r.ScannedAt.ToUnixTimeSeconds(),
                PurchaseSystem = r.PurchaseSystem,
                LottoEntries = r.Entries,
                LottoPhase = r.Phase,
                LottoPhaseUntil = r.PhaseUntil,
            };
            if (PaissaMapping.ToPlot(r.World, district, paissa) is { } live
                && ObservationCheck.Check(live, clock, r.ReceivedAt, null, out var observation) == RejectReason.None
                && observation!.ObservedAt >= cutoff)
            {
                observations.Add(observation);
            }
        }

        return new CountBundleData { Observations = Thin(observations), Claims = [.. claims.Values] };
    }

    /// <summary>
    /// Keeps, per plot and period, the latest entry-period count in each <see cref="Slice"/> and the latest results
    /// count (the final). Counts lower than an earlier one in the same period can't be right and are dropped.
    /// </summary>
    public static List<LotteryObservation> Thin(IEnumerable<LotteryObservation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);
        var kept = new List<LotteryObservation>();
        foreach (var period in observations.GroupBy(o => o.Key))
        {
            var highest = -1;
            var slices = new Dictionary<long, LotteryObservation>();
            LotteryObservation? final = null;
            foreach (var o in period.OrderBy(o => o.ObservedAt).ThenBy(o => o.Entries))
            {
                if (o.Entries < highest)
                {
                    continue;
                }

                highest = o.Entries;
                if (o.Phase == ObservedPhase.Results)
                {
                    final = o;
                }
                else
                {
                    slices[(o.ObservedAt - o.CycleStart).Ticks / Slice.Ticks] = o;
                }
            }

            kept.AddRange(slices.Values);
            if (final is not null)
            {
                kept.Add(final);
            }
        }

        return [.. kept.OrderBy(o => o.World, StringComparer.Ordinal).ThenBy(o => o.District).ThenBy(o => o.Ward).ThenBy(o => o.Plot).ThenBy(o => o.ObservedAt)];
    }

    /// <summary>Gets the final counts (results-period counts) as rows for <see cref="HistoryBundle"/>.</summary>
    public static IEnumerable<BundledLottery> Finals(CountBundleData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Observations
            .Where(o => o.Phase == ObservedPhase.Results)
            .GroupBy(o => o.Key)
            .Select(g => g.MaxBy(o => o.ObservedAt)!)
            .Select(o => new BundledLottery(o.World, o.District, o.Ward, o.Plot, o.Size, o.Personal, o.FreeCompany, o.Price, o.CycleStart, o.Entries, o.ObservedAt));
    }

    /// <summary>Writes the data as a gzipped CSV.</summary>
    public static void Write(Stream stream, CountBundleData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var gzip = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var writer = new StreamWriter(gzip, new UTF8Encoding(false)) { NewLine = "\n" };
        writer.WriteLine(Header);
        static string Time(DateTimeOffset t) => t.ToUniversalTime().ToString(TimeFormat, CultureInfo.InvariantCulture);
        foreach (var o in data.Observations)
        {
            var size = o.Size switch { PlotSize.Small => "S", PlotSize.Medium => "M", PlotSize.Large => "L", _ => string.Empty };
            var buyers = (o.Personal == true ? "P" : string.Empty) + (o.FreeCompany == true ? "F" : string.Empty);
            var freshness = o.Freshness switch { ObservationFreshness.Fresh => "F", ObservationFreshness.Recent => "R", ObservationFreshness.Stale => "S", _ => string.Empty };
            writer.WriteLine(string.Join(',', o.World, o.District, o.Ward.ToString(CultureInfo.InvariantCulture), o.Plot.ToString(CultureInfo.InvariantCulture),
                size, buyers, o.Price?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, Time(o.CycleStart),
                o.Phase == ObservedPhase.Results ? "R" : "E", Time(o.ObservedAt), o.Entries.ToString(CultureInfo.InvariantCulture), freshness));
        }

        foreach (var c in data.Claims.OrderBy(c => c.ClaimedAt))
        {
            writer.WriteLine(string.Join(',', c.World, c.District, c.Ward.ToString(CultureInfo.InvariantCulture), c.Plot.ToString(CultureInfo.InvariantCulture),
                string.Empty, string.Empty, string.Empty, Time(c.CycleStart), "C", Time(c.ClaimedAt), string.Empty, string.Empty));
        }
    }

    /// <summary>Reads a bundle. Bad lines are skipped, never guessed at.</summary>
    public static CountBundleData Read(Stream stream)
    {
        using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        var data = new CountBundleData();
        if (reader.ReadLine() != Header)
        {
            return data;
        }

        static bool TryTime(string s, out DateTimeOffset t)
        {
            var ok = DateTimeOffset.TryParseExact(s, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out t);
            t = t.ToUniversalTime();
            return ok;
        }

        while (reader.ReadLine() is { } line)
        {
            var f = line.Split(',');
            if (f.Length != 12
                || f[0].Length == 0
                || !Enum.TryParse<ResidentialDistrict>(f[1], out var district) || !Enum.IsDefined(district)
                || !int.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out var ward) || ward is < 1 or > HousingInfo.Wards
                || !int.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out var plot) || plot is < 1 or > HousingInfo.PlotsPerWard
                || !TryTime(f[7], out var start) || !TryTime(f[9], out var at))
            {
                continue;
            }

            if (f[8] == "C")
            {
                data.Claims.Add(new PlotClaim(f[0], district, ward, plot, start, at));
                continue;
            }

            if (f[8] is not ("E" or "R") || !int.TryParse(f[10], NumberStyles.None, CultureInfo.InvariantCulture, out var entries))
            {
                continue;
            }

            data.Observations.Add(new LotteryObservation
            {
                World = f[0],
                District = district,
                Ward = ward,
                Plot = plot,
                Size = f[4] switch { "S" => PlotSize.Small, "M" => PlotSize.Medium, "L" => PlotSize.Large, _ => null },
                Personal = f[5].Length == 0 ? null : f[5].Contains('P', StringComparison.Ordinal),
                FreeCompany = f[5].Length == 0 ? null : f[5].Contains('F', StringComparison.Ordinal),
                Price = long.TryParse(f[6], NumberStyles.None, CultureInfo.InvariantCulture, out var price) ? price : null,
                CycleStart = start,
                Phase = f[8] == "R" ? ObservedPhase.Results : ObservedPhase.Entry,
                ObservedAt = at,
                RecordedAt = at,
                Entries = entries,
                Source = ObservationSource.PaissaDB,
                Freshness = f[11] switch { "F" => ObservationFreshness.Fresh, "R" => ObservationFreshness.Recent, "S" => ObservationFreshness.Stale, _ => ObservationFreshness.Unknown },
            });
        }

        return data;
    }

    /// <summary>
    /// Adds shipped counts to the player's own (a copy for building projections), skipping any the player already has
    /// for the same plot, period and moment, and any older than the player's history keeps.
    /// </summary>
    public static void AddTo(List<LotteryObservation> own, IEnumerable<LotteryObservation> shipped, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(shipped);
        var seen = own.Select(o => (o.Key, o.ObservedAt)).ToHashSet();
        foreach (var o in shipped)
        {
            if (now - o.ObservedAt <= KeepFor && seen.Add((o.Key, o.ObservedAt)))
            {
                own.Add(o);
            }
        }
    }

    // Splits one CSV line, allowing quoted fields (world names never have commas, but the collector quotes if one did).
    private static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }
}
