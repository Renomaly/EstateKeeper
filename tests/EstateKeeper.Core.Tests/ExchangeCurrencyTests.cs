using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Tests;

public sealed class ExchangeCurrencyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 4, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(28u, true)] // Poetics
    [InlineData(33913u, true)] // Purple Crafters' Scrip
    [InlineData(41785u, true)] // Orange Gatherers' Scrip
    [InlineData(27u, true)] // Allied Seal
    [InlineData(10307u, true)] // Centurio Seal
    [InlineData(26533u, true)] // Sack of Nuts
    [InlineData(26807u, true)] // Bicolor Gemstone
    [InlineData(21073u, true)] // Ixali Oaknot
    [InlineData(48084u, true)] // Mamool Ja Nanook
    [InlineData(48u, true)] // Mathematics
    [InlineData(47u, false)] // Heliometry, no longer handed out
    [InlineData(49u, false)] // Mnemonics, a newer tomestone
    [InlineData(29u, false)] // MGP
    [InlineData(1u, false)] // gil
    [InlineData(28063u, false)] // Skybuilders' Scrip
    public void Only_known_currencies_are_spent(uint currency, bool supported)
    {
        Assert.Equal(supported, ExchangeCurrencies.Supported(currency));
    }

    [Theory]
    [InlineData(28u, "Poetics")]
    [InlineData(48u, "Mathematics")]
    [InlineData(33913u, "scrips")]
    [InlineData(27u, "seals")]
    [InlineData(10307u, "seals")]
    [InlineData(26533u, "nuts")]
    [InlineData(26807u, "gemstones")]
    [InlineData(22525u, "tokens")]
    public void Narrow_columns_get_one_word(uint currency, string word)
    {
        Assert.Equal(word, ExchangeCurrencies.Tiny(currency));
    }

    [Theory]
    [InlineData(0u, false)]
    [InlineData(82u, true)] // a shared FATE rank
    [InlineData(68089u, false)] // a quest
    public void A_rank_is_told_from_a_quest(uint quest, bool rank)
    {
        Assert.Equal(rank, ExchangeCurrencies.NeedsMoreThanAQuest(quest));
    }

    [Fact]
    public void The_elite_gear_of_a_company_is_for_its_members()
    {
        Assert.Equal([0u, 1u, 2u, 3u, 0u], new uint[] { 1769513, 1769514, 1769515, 1769516, 1769517 }.Select(ExchangeCurrencies.CompanyOf));
    }

    [Fact]
    public void Each_shadowbringers_trader_has_a_shop_of_their_own()
    {
        uint[] traders = [1027385, 1027497, 1027538, 1027665, 1027709, 1027766, 1027892, 1027998];
        Assert.Equal(Enumerable.Range(1769957, 8).Select(i => (uint?)i), traders.Select(ExchangeCurrencies.GemstoneShopOf).Order());
        Assert.Null(ExchangeCurrencies.GemstoneShopOf(1037055));
    }

    [Theory]
    [InlineData(1u, 28u)]
    [InlineData(2u, 33913u)]
    [InlineData(4u, 33914u)]
    [InlineData(6u, 41784u)]
    [InlineData(7u, 41785u)]
    public void Scrip_shop_costs_name_their_currency(uint index, uint currency)
    {
        Assert.Equal(currency, ExchangeCurrencies.ScripShopCurrency(index));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(3u)]
    [InlineData(25u)]
    public void Unknown_scrip_shop_costs_are_left_out(uint index)
    {
        Assert.Null(ExchangeCurrencies.ScripShopCurrency(index));
    }

    [Theory]
    [InlineData(1u, 2, 4, 28u)] // Poetics gear
    [InlineData(2u, 2, 4, 48u)] // Zircon's "Allagan Tomestones of Mathematics (Other)"
    [InlineData(3u, 2, 4, 49u)] // Mnemonics, which Supported turns down
    [InlineData(2u, 3, 4, null)] // Quinnana's Splendorous tools cost scrips, not Mathematics
    [InlineData(2u, 3, 16, 33913u)] // a purple scrip exchange
    [InlineData(1u, 2, 16, 28u)] // Poetics gear of a scrip shop
    [InlineData(27u, 0, 4, 27u)] // Allied Seals
    [InlineData(29u, 0, 4, null)] // MGP
    [InlineData(26807u, 0, 0, 26807u)] // an item by its own number
    public void A_shops_cost_names_its_currency(uint cost, byte costType, byte shopType, uint? currency)
    {
        // The game's list of tomestones as of patch 7.58.
        var tomestones = new Dictionary<uint, uint> { [1] = 28, [2] = 48, [3] = 49, [4] = 47 };
        Assert.Equal(currency, ExchangeCurrencies.CostItem(cost, costType, shopType, tomestones));
    }

    [Fact]
    public void Short_names_are_plural()
    {
        Assert.Equal("Poetics", ExchangeCurrencies.Short(28, "Allagan Tomestone of Poetics"));
        Assert.Equal("Mathematics", ExchangeCurrencies.Short(48, "Allagan Tomestone of Mathematics"));
        Assert.Equal("Purple Crafters' Scrips", ExchangeCurrencies.Short(33913, "Purple Crafters' Scrip"));
        Assert.Equal("Sacks of Nuts", ExchangeCurrencies.Short(26533, "Sack of Nuts"));
        Assert.Equal("Fae Fancies", ExchangeCurrencies.Short(28186, "Fae Fancy"));
    }

    [Theory]
    [InlineData(10, 375, 999, 2000, 5)] // the balance covers five
    [InlineData(2, 375, 999, 2000, 2)] // only what's still needed
    [InlineData(250, 1, 999, 10_000, 99)] // one exchange hands over at most 99
    [InlineData(250, 1, 20, 10_000, 20)] // or a stack
    [InlineData(3, 500, 999, 499, 0)] // not one
    public void One_exchange_is_limited_by_need_balance_stack_and_99(int left, long cost, int stack, long held, int amount)
    {
        Assert.Equal(amount, ExchangeCurrencies.Amount(left, cost, stack, held));
    }

    [Fact]
    public void Currency_purchases_count_towards_neither_the_gil_limit_nor_the_gil_to_keep()
    {
        var book = new RunLedger { Limit = 1_000, KeepGil = 100_000 };
        var exchange = book.Plan(23000, "Bracelet", "Exchange", false, 2, 750, Now, 28, "Poetics");
        Assert.NotNull(exchange);
        Assert.Equal("Poetics", exchange.CurrencyName);
        Assert.True(book.Send(exchange, 0, 2_000, Now)); // 2,000 Poetics on hand: no gil to keep applies
        Assert.Equal(0, book.Committed);
        Assert.Equal(PurchaseState.Confirmed, book.Observe(exchange, 2, 1_250, false, Now));
        Assert.Equal(0, book.Confirmed);

        // The gil limit is still whole for gil purchases.
        Assert.NotNull(book.Plan(5530, "Ingot", "Merchant", false, 1, 1_000, Now));
    }

    [Fact]
    public void A_currency_purchase_the_balance_does_not_cover_is_never_sent()
    {
        var book = new RunLedger { Limit = 1_000, KeepGil = 100_000 };
        var exchange = book.Plan(23000, "Bracelet", "Exchange", false, 2, 750, Now, 28, "Poetics")!;
        Assert.False(book.Send(exchange, 0, 700, Now));
        Assert.Equal(PurchaseState.Planned, exchange.State);
    }
}
