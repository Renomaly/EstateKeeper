using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Tests;

public sealed class ExchangeCurrencyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 4, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Allagan Tomestone of Poetics", true)]
    [InlineData("Purple Crafters' Scrip", true)]
    [InlineData("Orange Gatherers' Scrip", true)]
    [InlineData("Allagan Tomestone of Heliometry", false)]
    [InlineData("Bicolor Gemstone", false)]
    [InlineData("Gil", false)]
    [InlineData(null, false)]
    public void Only_poetics_and_scrips_are_spent(string? name, bool supported)
    {
        Assert.Equal(supported, ExchangeCurrencies.Supported(name));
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

    [Fact]
    public void Short_names_are_plural()
    {
        Assert.Equal("Poetics", ExchangeCurrencies.Short("Allagan Tomestone of Poetics"));
        Assert.Equal("Purple Crafters' Scrips", ExchangeCurrencies.Short("Purple Crafters' Scrip"));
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
