using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Core.Dashboard;

/// <summary>What the login summary may cover (each can be switched off in Settings › Notifications › Delivery).</summary>
[Flags]
public enum SummarySections
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Claims, refunds and results to check or record.</summary>
    Lottery = 1,

    /// <summary>Real changes to watched plots since the last summary.</summary>
    Watchlist = 2,

    /// <summary>Homes at risk of demolition, chores that are due, and crops to water or harvest.</summary>
    Homes = 4,

    /// <summary>An interrupted shopping run, or a purchase left in doubt.</summary>
    Shopping = 8,

    /// <summary>Everything.</summary>
    All = Lottery | Watchlist | Homes | Shopping,
}

/// <summary>How much a summary row matters, which is also the rows' order.</summary>
public enum DigestTone
{
    /// <summary>Costs gil or a home if missed.</summary>
    Urgent,

    /// <summary>Has a deadline worth knowing.</summary>
    Soon,

    /// <summary>Something waits for the player and won't get lost, such as a ripe crop.</summary>
    Ready,

    /// <summary>A watched plot changed, or a result to record.</summary>
    Watch,

    /// <summary>A home chore that is due.</summary>
    Chore,

    /// <summary>The shopping run.</summary>
    Shopping,
}

/// <summary>What the summary's rows mean, in the tones everything has.</summary>
public static class DigestTones
{
    /// <summary>Gets that for a row.</summary>
    /// <param name="tone">How much it matters.</param>
    public static Tone Meaning(this DigestTone tone) => tone switch
    {
        DigestTone.Urgent => Tone.Lost,
        DigestTone.Soon or DigestTone.Chore => Tone.Attention,
        DigestTone.Ready => Tone.Good,
        DigestTone.Shopping => Tone.Pending,
        _ => Tone.Plain,
    };
}

/// <summary>What a summary row is about.</summary>
public enum SummaryRowKind
{
    /// <summary>A won plot to claim.</summary>
    Claim,

    /// <summary>A losing entry's deposit to collect.</summary>
    Refund,

    /// <summary>An entry whose result is waiting on the placard.</summary>
    CheckResult,

    /// <summary>A lottery that ended without a recorded result.</summary>
    RecordResult,

    /// <summary>A home that needs a visit or a check.</summary>
    Home,

    /// <summary>A home chore that is due.</summary>
    Chore,

    /// <summary>Crops to water.</summary>
    Water,

    /// <summary>Crops to harvest.</summary>
    Harvest,

    /// <summary>A watched plot that started taking entries.</summary>
    WatchOpened,

    /// <summary>A watched plot that got a lot more entries.</summary>
    WatchBusier,

    /// <summary>A watched plot that is no longer for sale.</summary>
    WatchSold,

    /// <summary>A shopping run that was cut off with items still to buy.</summary>
    ShoppingRun,

    /// <summary>A shopping run purchase the player must confirm.</summary>
    ShoppingDoubt,

    /// <summary>New plots that match a saved search.</summary>
    SavedSearch,

    /// <summary>Items still needed that got cheaper on the market board.</summary>
    PriceDrop,
}

/// <summary>A plot a summary row is about.</summary>
public sealed record SummaryPlace(ResidentialDistrict District, int Ward, int Plot)
{
    /// <summary>Gets "Shirogane, W21 P20" for the card.</summary>
    public string Short => HousingInfo.ShortAddress(District, Ward, Plot);

    /// <summary>Gets "Lavender, W21 P20" for a card with little room.</summary>
    public string Brief => HousingInfo.BriefAddress(District, Ward, Plot);

    /// <summary>Gets "Shirogane, Ward 21, Plot 20" for chat.</summary>
    public string Long => HousingInfo.Address(District, Ward, Plot);
}

/// <summary>One line of the login summary: title, a grey detail, a value on the right, and where clicking it leads.</summary>
public sealed record SummaryRow(SummaryRowKind Kind, DigestTone Tone, string Title, string Detail, string? Value, DateTimeOffset Due)
{
    /// <summary>Gets the plot it's about, if any.</summary>
    public SummaryPlace? Place { get; init; }

    /// <summary>Gets where clicking it leads; null for the shopping run, which opens its own window.</summary>
    public NavTarget? Target { get; init; }

    /// <summary>Gets the detail for chat, where it differs from the card's ("Aria" in brackets, longer wording).</summary>
    public string? ChatDetail { get; init; }

    /// <summary>Gets the value for chat ("23h left"), where it differs from the card's.</summary>
    public string? ChatValue { get; init; }

    /// <summary>Gets the card's second line: the plot's address and the detail.</summary>
    public string CardDetail => WithPlace(Place?.Short);

    /// <summary>Gets the same line where there's little room.</summary>
    public string BriefDetail => WithPlace(Place?.Brief);

    private string WithPlace(string? address) => string.Join(", ", new[] { address, Detail }.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>Gets the row as one chat line: "• Claim your winning plot: Shirogane, Ward 21, Plot 20 (Aria), 23h left."</summary>
    public string ChatLine
    {
        get
        {
            var parts = new List<string>();
            var detail = ChatDetail ?? Detail;
            if (Place is { } place)
            {
                parts.Add(detail.Length > 0 && ChatDetail is not null ? $"{place.Long} {detail}" : place.Long);
                if (ChatDetail is null && detail.Length > 0)
                {
                    parts.Add(detail);
                }
            }
            else if (detail.Length > 0)
            {
                parts.Add(detail);
            }

            if ((ChatValue ?? Value) is { Length: > 0 } value)
            {
                parts.Add(value);
            }

            return parts.Count == 0 ? $"• {Title}." : $"• {Title}: {string.Join(", ", parts)}.";
        }
    }
}

/// <summary>What a watched plot looked like at the last login summary.</summary>
public sealed class WatchSnapshot
{
    /// <summary>Gets or sets the watched plot's id.</summary>
    public Guid WatchId { get; set; }

    /// <summary>Gets or sets a value indicating whether it was listed for sale.</summary>
    public bool Listed { get; set; }

    /// <summary>Gets or sets a value indicating whether it was taking lottery entries.</summary>
    public bool Taking { get; set; }

    /// <summary>Gets or sets its entry count, if known.</summary>
    public int? Entries { get; set; }
}

/// <summary>The lottery line at the top of the summary.</summary>
/// <param name="Phase">The lottery phase now.</param>
/// <param name="Left">Time until the phase ends.</param>
/// <param name="Entered">Characters that entered this lottery.</param>
/// <param name="Characters">Characters EstateKeeper knows.</param>
public sealed record SummaryPhase(LotteryPhase Phase, TimeSpan Left, int Entered, int Characters)
{
    /// <summary>Gets what happens next: "Entries close in 2d 4h" or "Entries open again in 2d 4h".</summary>
    public string Countdown => Phase == LotteryPhase.Entry
        ? $"Entries close in {AlertMessages.Duration(Left)}"
        : $"Entries open again in {AlertMessages.Duration(Left)}";

    /// <summary>Gets "2 of 3 characters entered" during entries, when characters are known; otherwise null.</summary>
    public string? Progress => Phase == LotteryPhase.Entry && Characters > 0
        ? Characters == 1
            ? (Entered > 0 ? "entered" : "not entered yet")
            : $"{Math.Min(Entered, Characters)} of {Characters} characters entered"
        : null;

    /// <summary>Gets the opening chat line.</summary>
    public string ChatLine
    {
        get
        {
            var phase = Phase == LotteryPhase.Entry
                ? $"entries open, close in {AlertMessages.Duration(Left)}."
                : $"results period, next entries open in {AlertMessages.Duration(Left)}.";
            var progress = Progress switch
            {
                null => string.Empty,
                "entered" => " You've entered.",
                "not entered yet" => " You haven't entered yet.",
                { } p => $" {char.ToUpperInvariant(p[0])}{p[1..]}.",
            };
            return $"Login summary: {phase}{progress}";
        }
    }
}

/// <summary>The whole login summary, ready to show.</summary>
public sealed record LoginSummary(SummaryPhase Phase, IReadOnlyList<SummaryRow> Rows, IReadOnlyList<string> Missed)
{
    /// <summary>The most rows the card shows; the rest are left to the main window.</summary>
    public const int MaxRows = 5;

    /// <summary>Gets the rows the card shows.</summary>
    public IReadOnlyList<SummaryRow> Shown => [.. Rows.Take(MaxRows)];

    /// <summary>Gets how many rows didn't fit.</summary>
    public int More => Math.Max(0, Rows.Count - MaxRows);

    /// <summary>Gets a value indicating whether anything needs the player (or an alert they missed is folded in).</summary>
    public bool HasNews => Rows.Count > 0 || Missed.Count > 0;

    /// <summary>Gets a value indicating whether a row is red or amber, which picks the deadline sound.</summary>
    public bool Pressing => Rows.Any(r => r.Tone is DigestTone.Urgent or DigestTone.Soon);

    /// <summary>Gets the card's title.</summary>
    public string Title => Rows.Count switch
    {
        0 when Missed.Count > 0 => "While you were away",
        0 => "You're all caught up",
        1 => "1 thing needs you",
        var n => $"{n} things need you",
    };

    /// <summary>Gets the card's line under the title: when the player last played, or the alerts they missed.</summary>
    /// <param name="away">How long since the player was last seen, if known.</param>
    public string? Subtitle(TimeSpan? away)
    {
        if (Rows.Count == 0 && Missed.Count > 0)
        {
            return string.Join(" ", Missed.Select(m => m.EndsWith('.') ? m : m + "."));
        }

        if (Rows.Count == 0 || away is not { } span || span < TimeSpan.FromHours(1))
        {
            return null;
        }

        return $"Since you last played, {AlertMessages.Ago(span)}.";
    }

    /// <summary>Gets the "+2 more in EstateKeeper" line, naming the first one that didn't fit; null when all fit.</summary>
    public string? MoreLine => More switch
    {
        0 => null,
        _ => $"+{More} more in EstateKeeper: {Rows[MaxRows].Title}{(Rows[MaxRows].Place is { } p ? $", {p.Short}" : string.Empty)}",
    };

    /// <summary>Gets the chat lines: the lottery line, one per shown row, and "+N more" when some didn't fit.</summary>
    public IReadOnlyList<string> ChatLines()
    {
        var lines = new List<string> { Phase.ChatLine };
        if (Rows.Count == 0 && Missed.Count > 0)
        {
            lines.AddRange(Missed.Select(m => $"• {m.TrimEnd('.')}."));
        }

        lines.AddRange(Shown.Select(r => r.ChatLine));
        if (More > 0)
        {
            lines.Add($"+{More} more in EstateKeeper.");
        }

        return lines;
    }
}

/// <summary>
/// Builds the login summary (Renomaly approved estatekeeper/login-summary-concept.png, 2026-12-16): one card at login
/// listing what needs the player across every character, from data EstateKeeper already has.
/// </summary>
public static class LoginSummaries
{
    /// <summary>A watched plot is "busier" when its entries rose by at least this many and by half.</summary>
    public const int BusierBy = 3;

    /// <summary>Builds the lottery phase line.</summary>
    public static SummaryPhase Phase(LotteryClock clock, IEnumerable<LotteryEntry> entries, int characters, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(entries);
        var state = clock.StateAt(now);
        var entered = entries.Where(e => e.CycleStart == state.Cycle.EntryStartsAt).Select(e => e.CharacterId).Distinct().Count();
        return new SummaryPhase(state.Phase, state.Remaining, entered, characters);
    }

    /// <summary>Rows for claims, refunds and results, from the entries' action items.</summary>
    /// <param name="actions">The entry ledger's action items now.</param>
    /// <param name="nameOf">A character's name, or null.</param>
    /// <param name="showNames">Whether to name the character (more than one is known).</param>
    /// <param name="now">Now.</param>
    public static IEnumerable<SummaryRow> Lottery(IEnumerable<ActionItem> actions, Func<ulong, string?> nameOf, bool showNames, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(nameOf);
        foreach (var action in actions)
        {
            var entry = action.Entry;
            var name = showNames ? nameOf(entry.CharacterId) : null;
            var left = action.DueAt is { } at && at > now ? AlertMessages.Duration(at - now) : null;
            var place = new SummaryPlace(entry.District, entry.Ward, entry.Plot);
            var target = NavTarget.For(action);
            var due = action.DueAt ?? now;
            yield return action.Kind switch
            {
                ActionKind.ClaimPlot => new SummaryRow(SummaryRowKind.Claim, DigestTone.Urgent, "Claim your winning plot", name ?? string.Empty,
                    left is null ? "Deadline passed" : $"{left} left", due)
                {
                    Place = place, Target = target, ChatDetail = name is null ? null : $"({name})",
                },
                ActionKind.CollectRefund => new SummaryRow(SummaryRowKind.Refund, DigestTone.Soon, "Collect refund",
                    string.Join(", ", new[] { Gil.Short(entry.Deposit), name }.Where(s => !string.IsNullOrEmpty(s))),
                    left ?? "Window closed", due)
                {
                    Place = place, Target = target, ChatDetail = name is null ? null : $"({name})",
                    ChatValue = left is null ? $"{Gil.Short(entry.Deposit)}, refund window closed" : $"{Gil.Short(entry.Deposit)} to collect, {left} left",
                },
                ActionKind.CheckResult => new SummaryRow(SummaryRowKind.CheckResult, DigestTone.Soon, "Check your result", name ?? string.Empty,
                    left is null ? "Ended" : $"{left} left", due)
                {
                    Place = place, Target = target, ChatDetail = name is null ? null : $"({name})",
                    ChatValue = left is null ? "results period ended" : $"results close in {left}",
                },
                _ => new SummaryRow(SummaryRowKind.RecordResult, DigestTone.Watch, "Record your result", name ?? string.Empty, null, due)
                {
                    Place = place, Target = target, ChatDetail = name is null ? null : $"({name})",
                },
            };
        }
    }

    /// <summary>Rows for homes at risk and chores that are due.</summary>
    /// <param name="statuses">The homes' visit timers.</param>
    /// <param name="chores">The chores.</param>
    /// <param name="find">Finds the home a chore is for.</param>
    /// <param name="now">The time now.</param>
    public static IEnumerable<SummaryRow> Homes(IEnumerable<DemolitionStatus> statuses, IEnumerable<Chore> chores, Func<Guid, Estate?> find, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        ArgumentNullException.ThrowIfNull(chores);
        ArgumentNullException.ThrowIfNull(find);
        foreach (var status in statuses.Where(s => s.NeedsAttention))
        {
            var estate = status.Estate;
            var detail = status.Confirmed
                ? $"no visit seen in {(int)Math.Floor(status.Days)} days"
                : "no visit seen yet";
            var value = DemolitionText.Left(status, now);
            yield return new SummaryRow(SummaryRowKind.Home, status.IsUrgent ? DigestTone.Urgent : DigestTone.Soon, DemolitionText.Action(status), detail, value,
                status.EarliestAt ?? DateTimeOffset.MaxValue)
            {
                Place = new SummaryPlace(estate.District, estate.Ward, estate.Plot),
                Target = NavTarget.Estate(estate.Id),
                ChatValue = value switch
                {
                    null => null,
                    DemolitionText.AnyTime => $"could be demolished {value}",
                    _ => $"earliest demolition in {value}",
                },
            };
        }

        foreach (var chore in chores.Where(c => c.Remind && c.IsDue(now)))
        {
            var home = chore.HomeId is { } id && find(id) is { } only ? HomeText.Name(only, brief: false) : string.Empty;
            yield return new SummaryRow(SummaryRowKind.Chore, DigestTone.Chore, chore.Title, home, null, chore.DueAt(now))
            {
                Target = NavTarget.Chores,
            };
        }
    }

    /// <summary>
    /// Rows for the gardens (Renomaly approved the mock-up, 2026-12-24): one for everything there is to water and one for
    /// everything that's ready, however many homes that is.
    /// </summary>
    public static IEnumerable<SummaryRow> Gardens(IReadOnlyCollection<HomeGarden> gardens, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(gardens);
        var water = gardens.Where(g => g.Page.Counts.ToWater > 0).ToList();
        if (water.Count > 0)
        {
            var due = water.Min(g => g.Page.WaterBy);
            var clock = water[0].Page.Clock;
            yield return new SummaryRow(SummaryRowKind.Water, DigestTone.Soon, $"Water {HeaderWords.Counted(water.Sum(g => g.Page.Counts.ToWater), "crop")}", Homes(water), due is { } at ? clock.By(clock.Due(at)) : "now", due ?? now)
            {
                Target = Target(water),
            };
        }

        var ready = gardens.Where(g => g.Page.Counts.Ready > 0).ToList();
        if (ready.Count > 0)
        {
            // Ripe crops keep. What is due within a day comes first.
            yield return new SummaryRow(SummaryRowKind.Harvest, DigestTone.Ready, $"{HeaderWords.Counted(ready.Sum(g => g.Page.Counts.Ready), "crop")} ready to harvest", Homes(ready), null, now.AddDays(1))
            {
                Target = Target(ready),
            };
        }

        static string Homes(List<HomeGarden> homes) => homes.Count switch
        {
            1 => HomeText.Name(homes[0].Home, brief: false),
            2 => $"{HomeText.Name(homes[0].Home)} and {HomeText.Name(homes[1].Home)}",
            var n => $"{HeaderWords.Capital(HeaderWords.Spelled(n))} homes",
        };

        static NavTarget Target(List<HomeGarden> homes) => homes is [var only] ? NavTarget.GardenOf(only.Home.Id) : NavTarget.Open(MainTab.Gardens);
    }

    /// <summary>Whether a live plot is taking lottery entries, by its recorded phase alone (for callers without a schedule).</summary>
    private static bool PhaseTaking(LivePlot live) => live is { IsLottery: true, Phase: LottoPhase.Entry };

    /// <summary>
    /// Rows for real changes to watched plots since the last summary: started taking entries, got a lot busier, or
    /// may have sold. Plots whose world has no fresh data, and plots with no earlier snapshot, give no row.
    /// </summary>
    /// <param name="watched">The watchlist.</param>
    /// <param name="before">Snapshots from the last summary.</param>
    /// <param name="current">For a watched plot: whether its world's data is fresh this session, and its live plot.</param>
    /// <param name="taking">Whether a plot is confirmed taking entries now (<see cref="PlotAvailability"/>); an expired phase never counts.</param>
    public static IEnumerable<SummaryRow> Watchlist(IEnumerable<WatchedPlot> watched, IReadOnlyList<WatchSnapshot> before, Func<WatchedPlot, (bool Fresh, LivePlot? Live)> current, Func<LivePlot, bool>? taking = null)
    {
        taking ??= PhaseTaking;
        bool Taking(LivePlot? live) => live is not null && taking(live);
        ArgumentNullException.ThrowIfNull(watched);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(current);
        foreach (var watch in watched)
        {
            var (fresh, live) = current(watch);
            var was = before.FirstOrDefault(s => s.WatchId == watch.Id);
            if (!fresh || was is null)
            {
                continue;
            }

            var place = new SummaryPlace(watch.District, watch.Ward, watch.Plot);
            var target = NavTarget.Plot(watch.World, watch.District, watch.Ward, watch.Plot);
            var entries = live?.Entries;
            var count = entries is { } n ? (n == 1 ? "1 entry" : $"{n} entries") : null;
            if (live is null)
            {
                if (was.Listed)
                {
                    yield return new SummaryRow(SummaryRowKind.WatchSold, DigestTone.Watch, "Watched plot may have sold", string.Empty, null, DateTimeOffset.MaxValue)
                    {
                        Place = place, Target = target,
                    };
                }
            }
            else if (Taking(live) && !was.Taking)
            {
                yield return new SummaryRow(SummaryRowKind.WatchOpened, DigestTone.Watch, "Watched plot open for entries", string.Empty, count, DateTimeOffset.MaxValue)
                {
                    Place = place, Target = target,
                };
            }
            else if (Taking(live) && was.Taking && entries is { } now && was.Entries is { } then
                && now - then >= BusierBy && now >= then * 1.5)
            {
                yield return new SummaryRow(SummaryRowKind.WatchBusier, DigestTone.Watch, "Watched plot busier", $"was {then}", count, DateTimeOffset.MaxValue)
                {
                    Place = place, Target = target, ChatDetail = string.Empty, ChatValue = $"{count} (was {then})",
                };
            }
        }
    }

    /// <summary>
    /// The snapshots to keep for next time: fresh plots as they are now, the rest as they were (so a world that
    /// didn't load this session still compares against what was last seen).
    /// </summary>
    public static List<WatchSnapshot> Snapshot(IEnumerable<WatchedPlot> watched, IReadOnlyList<WatchSnapshot> before, Func<WatchedPlot, (bool Fresh, LivePlot? Live)> current, Func<LivePlot, bool>? taking = null)
    {
        taking ??= PhaseTaking;
        bool Taking(LivePlot? live) => live is not null && taking(live);
        ArgumentNullException.ThrowIfNull(watched);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(current);
        var result = new List<WatchSnapshot>();
        foreach (var watch in watched)
        {
            var (fresh, live) = current(watch);
            if (fresh)
            {
                result.Add(new WatchSnapshot { WatchId = watch.Id, Listed = live is not null, Taking = Taking(live), Entries = live?.Entries });
            }
            else if (before.FirstOrDefault(s => s.WatchId == watch.Id) is { } kept)
            {
                result.Add(kept);
            }
        }

        return result;
    }

    /// <summary>The shopping row: a purchase in doubt, or the latest interrupted run with items still to buy.</summary>
    /// <param name="doubt">Whether the open run ledger has a purchase the player must confirm.</param>
    /// <param name="latest">The character's most recent run record, if any.</param>
    /// <param name="now">Now.</param>
    /// <param name="listExists">
    /// Whether a list still exists (null is the unsorted wishlist). A run whose list was deleted can't be continued, so
    /// it gets no row, the same rule as the report's Continue run (PR 31 live check, 2026-12-18). Null treats every list as there.
    /// </param>
    public static SummaryRow? Shopping(bool doubt, ShoppingRunRecord? latest, DateTimeOffset now, Func<Guid?, bool>? listExists = null)
    {
        if (doubt)
        {
            return new SummaryRow(SummaryRowKind.ShoppingDoubt, DigestTone.Soon, "Shopping run: was it bought?", "answer before it carries on", "Answer", now);
        }

        if (latest is not { CutOff: true, ContinuedAt: null } record || now - record.Ended > TimeSpan.FromDays(7))
        {
            return null;
        }

        if (listExists is not null && !listExists(record.ProjectId))
        {
            return null;
        }

        var wanted = record.Lines.Sum(l => l.Wanted);
        var bought = record.Lines.Sum(l => l.Bought);
        if (wanted <= 0 || bought >= wanted)
        {
            return null;
        }

        return new SummaryRow(SummaryRowKind.ShoppingRun, DigestTone.Shopping, "Shopping run interrupted", $"{bought} of {wanted} bought", "Continue", record.Ended)
        {
            ChatValue = "Continue run is in the shopping run window (/estate shop)",
        };
    }

    /// <summary>
    /// Saved search matches found while the summary was due: one row per search. One plot gets its address and entry
    /// count; several read "3 new plots match "Big homes"" and open Plots.
    /// </summary>
    public static IEnumerable<SummaryRow> SavedSearches(IEnumerable<EstateKeeper.Core.Planning.SavedSearchAlert> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        foreach (var alert in found)
        {
            if (alert.Plots.Count == 1)
            {
                var plot = alert.Plots[0];
                var count = plot.Entries is { } n ? (n == 1 ? "1 entry" : $"{n} entries") : null;
                yield return new SummaryRow(SummaryRowKind.SavedSearch, DigestTone.Watch, $"New plot matches \"{alert.Search}\"", string.Empty, count, DateTimeOffset.MaxValue)
                {
                    Place = new SummaryPlace(plot.District, plot.Ward, plot.Plot),
                    Target = NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot),
                };
            }
            else
            {
                yield return new SummaryRow(SummaryRowKind.SavedSearch, DigestTone.Watch, $"{alert.Plots.Count} new plots match \"{alert.Search}\"", EstateKeeper.Core.Planning.SavedSearchAlerts.List(alert.Plots), null, DateTimeOffset.MaxValue)
                {
                    Target = NavTarget.Open(MainTab.Plots),
                };
            }
        }
    }

    /// <summary>
    /// Price drops found by the login check (wishlist price drop alerts, Renomaly 2026-12-18): one row, "Riviera Armoire
    /// is 22% cheaper" for one item, "3 items you need got cheaper" for several, both opening Decorate.
    /// </summary>
    public static SummaryRow? PriceDrops(IReadOnlyList<EstateKeeper.Core.Money.PriceDropAlert> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        if (found.Count == 0)
        {
            return null;
        }

        var target = NavTarget.Open(MainTab.Decorate);
        if (found.Count == 1)
        {
            var one = found[0];
            var title = one.ByTarget || one.PercentOff <= 0 ? $"{one.Name} is at your price" : $"{one.Name} is {one.PercentOff}% cheaper";
            var price = EstateKeeper.Core.Decorating.MarketRun.WithTax(one.Price).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            return new SummaryRow(SummaryRowKind.PriceDrop, DigestTone.Shopping, title, one.World is { } w ? $"{price} gil on {w}" : $"{price} gil", null, DateTimeOffset.MaxValue)
            {
                Target = target,
            };
        }

        var names = string.Join(", ", found.Take(3).Select(a => a.Name)) + (found.Count > 3 ? $" and {found.Count - 3} more" : string.Empty);
        return new SummaryRow(SummaryRowKind.PriceDrop, DigestTone.Shopping, $"{found.Count} items you need got cheaper", names, null, DateTimeOffset.MaxValue)
        {
            Target = target,
        };
    }

    /// <summary>
    /// Puts rows in order: red, amber, watchlist, chores, shopping; soonest first within each. What is ready stands among the
    /// amber ones, before those with more than a day to go.
    /// </summary>
    public static List<SummaryRow> Order(IEnumerable<SummaryRow> rows) => [.. rows.OrderBy(r => r.Tone == DigestTone.Ready ? DigestTone.Soon : r.Tone).ThenBy(r => r.Due)];
}
