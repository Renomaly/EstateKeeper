using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look.Caretaker;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says to a win, a loss and the first harvest.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Gets what it says to what has just happened, and what's over it in small words.</summary>
    /// <param name="moments">What has happened, at least one thing.</param>
    internal (CaretakerReply Says, string About) Share(IReadOnlyList<Moment> moments)
    {
        var now = DateTimeOffset.UtcNow;
        List<LotteryEntry> Those(MomentKind kind) => [.. moments.Where(m => m.Kind == kind).Select(m => m.Entry!).OrderByDescending(e => e.CharacterId == LoggedInCharacter)];
        return Those(MomentKind.Won) is { Count: > 0 } won ? (WonWords(won, now), "The lottery")
            : Those(MomentKind.Lost) is { Count: > 0 } lost ? (LostWords(lost, now), "The lottery")
            : (HarvestWords(moments[0].Harvest!), "Your garden");
    }

    private CaretakerReply WonWords(List<LotteryEntry> won, DateTimeOffset now)
    {
        var claims = PlacardAnswer(NowKind.Claim, [.. won.Select(e => new ActionItem(ActionKind.ClaimPlot, e, ClaimBy(e)))], now);
        var first = won[0];
        var there = Speech.Name(HousingInfo.ShortAddress(first.District, first.Ward, first.Plot));
        var claimed = first.Outcome == EntryOutcome.Claimed;
        var by = ClaimBy(first) is { } due && due > now ? $" {ClockNow(now).SpokenBy(due)}" : string.Empty;
        return claims with
        {
            Says = Speech.Of(won.Count > 1 ? $"You've won! {GoalWords.Listed([.. won.Take(3).Select(e => $"{FirstName(e)} with {Speech.Name(HousingInfo.ShortAddress(e.District, e.Ward, e.Plot))}")])}! Claim them at their placards{by}."
                : $"You've won, {FirstName(first)}! {there} is yours!{(claimed ? " Welcome to your new home." : $" Claim it at the placard{by}, and move in.")}"),
            Looks = false,
            Glad = false,
            Mood = CaretakerAct.Dance,
            Opens = IsOpen ? () => ShowPage(MainTab.Overview) : null,
            Main = claimed ? null : claims.Main,
        };

        DateTimeOffset? ClaimBy(LotteryEntry entry) => plugin.Store.Entries.CycleOf(entry).EndsAt;
    }

    private CaretakerReply LostWords(List<LotteryEntry> lost, DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(now);
        var clock = ClockNow(now);
        var first = lost[0];
        var gil = lost.Where(e => e.Outcome == EntryOutcome.Lost).Sum(e => e.Deposit);
        var next = state.Phase == LotteryPhase.Entry ? $"You can enter again until {Lead(clock.Spoken(state.PhaseEndsAt))}." : $"The next entries open {clock.Spoken(state.Cycle.EndsAt)}.";
        var waits = plugin.Store.Entries.InCycle(now).Where(e => e.Outcome == EntryOutcome.Entered && lost.TrueForAll(l => l.Id != e.Id)).ToList();
        return new($"I'm sorry, {FirstName(first)}. {(lost.Count > 1 ? "Those plots" : Speech.Name(HousingInfo.ShortAddress(first.District, first.Ward, first.Plot)))} went to someone else this time.{(gil > 0 ? $" You get all *{MillionsOf(gil)}* back at the placard." : string.Empty)} {next}")
        {
            Looks = false,
            Mood = CaretakerAct.Comfort,
            Note = waits.Count == 0 ? null : waits.Count == 1 ? $"{FirstName(waits[0])}'s result is still to come. I'm keeping my fingers crossed!" : $"{HeaderWords.Capital(HeaderWords.Spelled(waits.Count))} results are still to come. I'm keeping my fingers crossed!",
            Chips = [Ask("Which plots come next?", "show me the plots that come next"), Ask("What should I do now?")],
        };
    }

    private CaretakerReply HarvestWords(Harvest harvest)
    {
        var crops = harvest.Each.GroupBy(e => e.Crop).Select(g => (Crop: Crops.Find(g.Key)!, Count: g.Sum(e => e.Crops))).Where(c => c.Count > 0).OrderByDescending(c => c.Count).ToList();
        var some = crops.Count == 0 ? null : GoalWords.Listed([.. crops.Take(3).Select((c, i) => Speech.Name(i == 0 ? HeaderWords.Capital(Some(c.Crop, c.Count)) : Some(c.Crop, c.Count)))]);
        return new($"Your *first harvest*!{(some is null ? string.Empty : $" {some}, from your own garden.")} I tip my roof to you!")
        {
            Looks = false,
            Mood = CaretakerAct.TipRoof,
            Rows = [.. crops.Take(3).Select(c => new CaretakerRow(HeaderWords.Capital(plugin.Crops.Names.Several(c.Crop) ? plugin.Crops.Names.Kind(c.Crop) : plugin.Crops.Name(c.Crop)), FontAwesomeIcon.Seedling) { Picture = plugin.Crops.Icon(c.Crop), Value = $"{c.Count}" })],
            Chips = [Ask("What should I plant now?", "what should i plant"), Ask("What sells best?")],
        };
    }
}
