using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.History;

/// <summary>Why a PaissaDB plot was not turned into an observation.</summary>
public enum RejectReason
{
    /// <summary>Accepted.</summary>
    None,

    /// <summary>Not a lottery plot (first come, first served).</summary>
    NotLottery,

    /// <summary>PaissaDB has no entry count. Unknown is never read as zero.</summary>
    UnknownCount,

    /// <summary>The count is negative.</summary>
    InvalidCount,

    /// <summary>The ward, plot or size is out of range.</summary>
    InvalidPlot,

    /// <summary>The plot's phase is unknown or "unavailable", so the count's meaning is unclear.</summary>
    UnclearPhase,

    /// <summary>No usable time for when the count was seen.</summary>
    MissingTimestamp,

    /// <summary>The count claims to be seen after it was downloaded.</summary>
    FutureTimestamp,

    /// <summary>The phase PaissaDB gives doesn't match the lottery schedule at the time the count was seen,
    /// for example an entry-period count carried over from an earlier period.</summary>
    PhaseMismatch,

    /// <summary>PaissaDB's phase end time disagrees with EstateKeeper's lottery schedule by more than an hour.</summary>
    ScheduleMismatch,
}

/// <summary>Turns PaissaDB plots into observations, rejecting anything that could mislead learning.</summary>
public static class ObservationCheck
{
    /// <summary>Earliest believable observation time (PaissaDB started long after).</summary>
    public static readonly DateTimeOffset EarliestPlausible = new(2021, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>How far in the future a timestamp may be, for clock differences.</summary>
    public static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(10);

    /// <summary>How far PaissaDB's phase end may be from the schedule.</summary>
    public static readonly TimeSpan ScheduleTolerance = TimeSpan.FromHours(1);

    /// <summary>Checks one plot and builds its observation.</summary>
    /// <param name="plot">The plot as downloaded.</param>
    /// <param name="clock">The lottery schedule.</param>
    /// <param name="downloadedAt">When it was downloaded.</param>
    /// <param name="dataCenter">The world's data centre, if known.</param>
    /// <param name="observation">The observation, when accepted.</param>
    public static RejectReason Check(LivePlot plot, LotteryClock clock, DateTimeOffset downloadedAt, string? dataCenter, out LotteryObservation? observation)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(clock);
        observation = null;

        if (!plot.IsLottery)
        {
            return RejectReason.NotLottery;
        }

        if (plot.Entries is not { } entries)
        {
            return RejectReason.UnknownCount;
        }

        if (entries < 0)
        {
            return RejectReason.InvalidCount;
        }

        if (plot.Ward is < 1 or > HousingInfo.Wards || plot.Plot is < 1 or > HousingInfo.PlotsPerWard || string.IsNullOrWhiteSpace(plot.World))
        {
            return RejectReason.InvalidPlot;
        }

        var phase = plot.Phase switch
        {
            LottoPhase.Entry => ObservedPhase.Entry,
            LottoPhase.Results => ObservedPhase.Results,
            _ => (ObservedPhase?)null,
        };
        if (phase is null)
        {
            return RejectReason.UnclearPhase;
        }

        var seen = plot.LastUpdated.ToUniversalTime();
        if (seen < EarliestPlausible)
        {
            return RejectReason.MissingTimestamp;
        }

        if (seen > downloadedAt.ToUniversalTime() + ClockSlack)
        {
            return RejectReason.FutureTimestamp;
        }

        // The cycle is decided by when the count was seen, never by when it was downloaded.
        var cycle = clock.CycleAt(seen);
        var schedulePhase = cycle.PhaseAt(seen) == LotteryPhase.Entry ? ObservedPhase.Entry : ObservedPhase.Results;
        if (schedulePhase != phase)
        {
            return RejectReason.PhaseMismatch;
        }

        if (plot.PhaseUntil is { } until)
        {
            var expected = phase == ObservedPhase.Entry ? cycle.ResultsStartAt : cycle.EndsAt;
            if ((until.ToUniversalTime() - expected).Duration() > ScheduleTolerance)
            {
                return RejectReason.ScheduleMismatch;
            }
        }

        var age = downloadedAt - seen;
        observation = new LotteryObservation
        {
            World = plot.World.Trim(),
            DataCenter = string.IsNullOrWhiteSpace(dataCenter) ? null : dataCenter,
            District = plot.District,
            Ward = plot.Ward,
            Plot = plot.Plot,
            Size = plot.Size,
            Personal = plot.AllowsPersonal,
            FreeCompany = plot.AllowsFreeCompany,
            Price = plot.Price > 0 ? plot.Price : null,
            CycleStart = cycle.EntryStartsAt,
            Phase = phase.Value,
            ObservedAt = seen,
            RecordedAt = downloadedAt.ToUniversalTime(),
            Entries = entries,
            Source = ObservationSource.PaissaDB,
            Freshness = Freshness(age),
        };
        return RejectReason.None;
    }

    /// <summary>Grades how old a count was when downloaded.</summary>
    public static ObservationFreshness Freshness(TimeSpan age) =>
        age <= TimeSpan.FromHours(1) ? ObservationFreshness.Fresh
        : age <= TimeSpan.FromDays(1) ? ObservationFreshness.Recent
        : ObservationFreshness.Stale;

    /// <summary>
    /// Gets a value indicating whether a live plot's count was seen in the current period. A count carried over
    /// from an earlier period says nothing about this one, so it must be shown as unknown, not as a low count.
    /// </summary>
    public static bool CountIsCurrent(LivePlot plot, LotteryClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(clock);
        if (plot.Entries is null)
        {
            return false;
        }

        var current = clock.CycleAt(now);
        var seen = plot.LastUpdated.ToUniversalTime();
        return seen >= current.EntryStartsAt && seen <= now.ToUniversalTime() + ClockSlack;
    }
}
