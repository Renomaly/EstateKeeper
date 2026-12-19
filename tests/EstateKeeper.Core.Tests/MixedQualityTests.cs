using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class MixedQualityTests
{
    private const uint Shard = 2;
    private static readonly Guid Cm05 = Guid.NewGuid();
    private static readonly Guid Mats = Guid.NewGuid();
    private static readonly Guid Gifts = Guid.NewGuid();

    private static MarketListing L(int quantity, long unit, bool hq) => new("Faerie", quantity, unit, hq, 0, DateTimeOffset.UnixEpoch);

    [Fact]
    public void KeysKeepHqApartAndMapBack()
    {
        Assert.Equal(Shard, MixedQuality.Of(Shard, false));
        Assert.Equal(Shard + HeldQuality.HqOffset, MixedQuality.Of(Shard, true));
        Assert.Equal(Shard + HeldQuality.HqOffset, MixedQuality.Of(Shard, ItemQuality.HqOnly));
        Assert.Equal(Shard, MixedQuality.Of(Shard, ItemQuality.Any));
        Assert.Equal(Shard, MixedQuality.ItemOf(MixedQuality.Of(Shard, true)));
        Assert.True(MixedQuality.IsHq(MixedQuality.Of(Shard, true)));
        Assert.False(MixedQuality.IsHq(Shard));
    }

    [Fact]
    public void StrictLinesCountTheirOwnQualityFirst()
    {
        // An Any line picked first doesn't take the HQ piece the HQ-only line needs.
        var owned = MixedQuality.Owned([(ItemQuality.Any, 2), (ItemQuality.HqOnly, 1)], nq: 1, hq: 1);
        Assert.Equal([1, 1], owned);
    }

    [Fact]
    public void OwnedPiecesAreNeverCountedTwice()
    {
        var owned = MixedQuality.Owned([(null, 3), (ItemQuality.NqOnly, 2), (ItemQuality.HqOnly, 2), (ItemQuality.Any, 5)], nq: 3, hq: 1);
        Assert.Equal(4, owned.Sum());
        Assert.Equal([1, 2, 1, 0], owned);
    }

    [Fact]
    public void NqOnlyAndHqOnlyDoNotHoldEachOtherBack()
    {
        // The over-count the audit found: an earlier NQ-only line held back the HQ-only line's own piece.
        var owned = MixedQuality.Owned([(ItemQuality.NqOnly, 1), (ItemQuality.HqOnly, 1)], nq: 1, hq: 1);
        Assert.Equal([1, 1], owned);
        Assert.False(MixedQuality.CountsBefore(ItemQuality.HqOnly, 1, ItemQuality.NqOnly, 0));
    }

    [Fact]
    public void FlexibleLinesShareWhatIsLeftInPickedOrder()
    {
        var owned = MixedQuality.Owned([(ItemQuality.Any, 2), (null, 2)], nq: 3, hq: 0);
        Assert.Equal([2, 1], owned);
    }

    [Fact]
    public void AnyPiecesGoWhereTheNextPieceIsCheaper()
    {
        // NQ only takes the two cheapest NQ; then HQ at 50 beats NQ at 80 for the Any pieces until HQ runs out.
        var split = MixedQuality.Split(nq: 2, hq: 0, any: 3, [L(2, 10, false), L(5, 80, false), L(2, 50, true)]);
        Assert.Equal((3, 2), split);
    }

    [Fact]
    public void StrictNeedsKeepTheirSideEvenWhenTheOtherIsCheaper()
    {
        var split = MixedQuality.Split(nq: 1, hq: 2, any: 0, [L(9, 10, false), L(1, 500, true)]);
        Assert.Equal((1, 2), split);
    }

    [Fact]
    public void NoHqListingsDoNotHoldUpOtherPieces()
    {
        // HQ only can't be bought here, but NQ only and Any still go ahead on NQ listings.
        var split = MixedQuality.Split(nq: 1, hq: 2, any: 3, [L(9, 10, false)]);
        Assert.Equal((4, 2), split);

        // Nothing listed at all: Any stays with NQ rather than waiting on HQ.
        Assert.Equal((3, 0), MixedQuality.Split(nq: 0, hq: 0, any: 3, []));
    }

    [Fact]
    public void PartialAvailabilityLeavesTheRestUnplaced()
    {
        // Only one HQ listed: the Any pieces beyond the NQ supply still count on NQ; the route reports what it can't place.
        var split = MixedQuality.Split(nq: 0, hq: 1, any: 4, [L(2, 30, false), L(1, 10, true)]);
        Assert.Equal((4, 1), split);
    }

    [Fact]
    public void SharesFillStrictLinesFirstThenAnyByKey()
    {
        var shares = MixedQuality.Shares([(Cm05, null, 3), (Mats, ItemQuality.HqOnly, 2), (Gifts, ItemQuality.NqOnly, 1)], Shard, anyToNq: 1);
        var hq = MixedQuality.Of(Shard, true);
        Assert.Equal(
            [new RunShare(Mats, hq, 2), new RunShare(Gifts, Shard, 1), new RunShare(Cm05, Shard, 1), new RunShare(Cm05, hq, 2)],
            shares);
    }

    [Fact]
    public void PurchasesAreAttributedByQuality()
    {
        var hq = MixedQuality.Of(Shard, true);
        var shares = MixedQuality.Shares([(Cm05, null, 3), (Mats, ItemQuality.HqOnly, 2), (Gifts, ItemQuality.NqOnly, 1)], Shard, anyToNq: 1);

        // A partial run: 1 NQ and 3 HQ bought. NQ goes to the NQ-only list first; HQ to the HQ-only list, then the Any line.
        var given = RunShares.Allocate(shares, new Dictionary<uint, int> { [Shard] = 1, [hq] = 3 });
        Assert.Equal(2, given.Single(g => g.ProjectId == Mats).Quantity);
        Assert.Equal(1, given.Single(g => g.ProjectId == Gifts).Quantity);
        Assert.Equal(1, given.Single(g => g.ProjectId == Cm05).Quantity);
        Assert.Equal(6, RunShares.Wanted(shares).Sum(w => w.Quantity));
    }

    [Fact]
    public void HqPiecesNeverGoToAnNqOnlyLine()
    {
        var hq = MixedQuality.Of(Shard, true);
        var shares = MixedQuality.Shares([(Gifts, ItemQuality.NqOnly, 2), (Mats, ItemQuality.HqOnly, 1)], Shard, anyToNq: 0);
        var given = RunShares.Allocate(shares, new Dictionary<uint, int> { [hq] = 5 });
        Assert.Equal(0, given.Single(g => g.ProjectId == Gifts).Quantity);
        Assert.Equal(1, given.Single(g => g.ProjectId == Mats).Quantity);
    }

    [Fact]
    public void The_hq_flag_is_saved_only_when_set_so_older_saves_look_the_same()
    {
        var nq = System.Text.Json.JsonSerializer.Serialize(new RunRecordLine { ItemId = Shard, Name = "Fire Shard" });
        var hq = System.Text.Json.JsonSerializer.Serialize(new RunRecordLine { ItemId = Shard, Name = "Fire Shard (HQ)", Hq = true });

        Assert.DoesNotContain("Hq", nq, StringComparison.Ordinal);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<RunRecordLine>(hq)!.Hq);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<RunRecordLine>(nq)!.Hq);

        // Lines of both qualities of one item are kept apart in the report and in Retry.
        Assert.NotEqual(ShoppingRunRecord.KeyOf(Shard, "a", true), ShoppingRunRecord.KeyOf(Shard, "a", false));
        Assert.Equal(ShoppingRunRecord.KeyOf(Shard, "a"), ShoppingRunRecord.KeyOf(Shard, "a", false));
    }
}
