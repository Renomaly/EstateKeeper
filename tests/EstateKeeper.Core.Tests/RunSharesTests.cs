using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class RunSharesTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    [Fact]
    public void AnItemWantedByTwoListsIsTaggedWithEach()
    {
        RunShare[] shares = [new(A, 1, 1), new(B, 1, 1), new(B, 2, 3)];

        Assert.Equal([(A, 1), (B, 1)], RunShares.Of(shares, 1));
        Assert.Equal([((Guid?)B, 3)], RunShares.Of(shares, 2));
        Assert.Empty(RunShares.Of(shares, 9));
    }

    [Fact]
    public void WantedAddsUpPerListInPickedOrder()
    {
        RunShare[] shares = [new(A, 1, 2), new(null, 1, 1), new(A, 2, 4), new(B, 3, 0)];

        Assert.Equal([(A, 6), ((Guid?)null, 1)], RunShares.Wanted(shares));
    }

    [Fact]
    public void AShortRunFillsTheFirstListFirst()
    {
        RunShare[] shares = [new(A, 1, 2), new(B, 1, 2), new(B, 2, 1)];

        var given = RunShares.Allocate(shares, new Dictionary<uint, int> { [1] = 3 });

        Assert.Equal([(A, 2), (B, 1)], given);
    }

    [Fact]
    public void ExtraPiecesGoToNoList()
    {
        RunShare[] shares = [new(A, 1, 1), new(null, 1, 1)];

        var given = RunShares.Allocate(shares, new Dictionary<uint, int> { [1] = 5, [7] = 2 });

        Assert.Equal([(A, 1), ((Guid?)null, 1)], given);
    }

    [Fact]
    public void NothingBoughtStillListsEveryList()
    {
        RunShare[] shares = [new(A, 1, 1), new(B, 2, 1)];

        Assert.Equal([(A, 0), (B, 0)], RunShares.Allocate(shares, new Dictionary<uint, int>()));
    }
}
