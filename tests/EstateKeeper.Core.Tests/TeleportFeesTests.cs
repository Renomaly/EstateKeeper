using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Tests;

public sealed class TeleportFeesTests
{
    private const uint Limsa = 129;
    private const uint UpperDecks = 128;
    private const uint Mist = 339;
    private const uint Uldah = 130;

    private static readonly Dictionary<uint, long> Fees = new() { [8] = 70, [9] = 200 };

    private static RunLeg To(uint zone, uint aetheryte, bool free = false) => new(zone, aetheryte, free);

    private static TeleportFees Of(uint here, params RunLeg[] legs) => TeleportFees.Of(here, legs, id => Fees.TryGetValue(id, out var fee) ? fee : null);

    [Fact]
    public void A_run_that_stays_where_it_is_teleports_nowhere() =>
        Assert.Equal(new TeleportFees(0, 0), Of(Limsa, To(Limsa, 8), To(UpperDecks, 8, free: true)));

    [Fact]
    public void One_teleport_to_the_merchant_costs_its_fee() =>
        Assert.Equal(new TeleportFees(1, 70), Of(Uldah, To(Limsa, 8)));

    [Fact]
    public void A_move_within_a_city_costs_its_fee_when_the_run_teleports_for_it() =>
        Assert.Equal(new TeleportFees(1, 70), Of(Limsa, To(UpperDecks, 8)));

    [Fact]
    public void Each_stop_counts_from_the_one_before() =>
        Assert.Equal(new TeleportFees(3, 340), Of(Uldah, To(Mist, 8), To(Uldah, 9), To(Limsa, 8)));

    [Fact]
    public void An_unknown_fee_makes_the_sum_unknown_but_still_counts_the_teleport() =>
        Assert.Equal(new TeleportFees(2, null), Of(Uldah, To(Limsa, 8), To(500, 99)));
}
