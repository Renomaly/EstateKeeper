using EstateKeeper.Core.Instances;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class InstanceGuardTests
{
    private const string Published = "EstateKeeper";
    private const string Dev = "EstateKeeperDev";
    private const string Qa = "EstateKeeperQA";

    private static (string, bool)[] Loaded(params string[] names) => names.Select(n => (n, true)).ToArray();

    [Theory]
    [InlineData("EstateKeeper", InstanceKind.Published)]
    [InlineData("EstateKeeperDev", InstanceKind.Developer)]
    [InlineData("EstateKeeperQA", InstanceKind.Qa)]
    [InlineData("EstateKeeperX", null)]
    [InlineData("estatekeeper", null)]
    [InlineData("ChromaLink", null)]
    [InlineData(null, null)]
    public void KnowsEachCopy(string? name, InstanceKind? kind) => Assert.Equal(kind, InstanceGuard.KindOf(name));

    [Fact]
    public void AloneEveryCopyRuns()
    {
        foreach (var self in new[] { Published, Dev, Qa })
        {
            Assert.Null(InstanceGuard.StandByReason(self, Loaded(self, "ChromaLink"), _ => false));
        }
    }

    [Fact]
    public void PublishedStandsByForDevAndQa()
    {
        Assert.NotNull(InstanceGuard.StandByReason(Published, Loaded(Published, Dev), _ => false));
        Assert.NotNull(InstanceGuard.StandByReason(Published, Loaded(Published, Qa), _ => false));
    }

    [Fact]
    public void DevRunsOnceThePublishedCopyHasSteppedAside()
    {
        Assert.Null(InstanceGuard.StandByReason(Dev, Loaded(Published, Dev), name => name == Published));
    }

    [Fact]
    public void DevWaitsForAPublishedCopyThatHasNotSteppedAside()
    {
        // e.g. a published build from before this guard: it never answers, so Dev must not start beside it.
        var reason = InstanceGuard.StandByReason(Dev, Loaded(Published, Dev), _ => false);
        Assert.Contains("hasn't stepped aside", reason);
    }

    [Fact]
    public void AFailingAnswerCountsAsNotStandingBy()
    {
        Assert.NotNull(InstanceGuard.StandByReason(Dev, Loaded(Published, Dev), _ => throw new InvalidOperationException("IPC not ready")));
    }

    [Fact]
    public void DevStandsByForQa()
    {
        Assert.Contains("QA", InstanceGuard.StandByReason(Dev, Loaded(Dev, Qa), _ => true));
    }

    [Fact]
    public void UnloadedCopiesAreIgnored()
    {
        Assert.Null(InstanceGuard.StandByReason(Published, [(Dev, false), (Qa, false), (Published, true)], _ => false));
    }

    [Fact]
    public void NeverBothRunForAnyAnswers()
    {
        // Whatever each copy says about standing by, at most one of any loaded pair decides to run.
        var copies = new[] { Published, Dev, Qa };
        foreach (var a in copies)
        {
            foreach (var b in copies.Where(c => c != a))
            {
                foreach (var aSays in new[] { true, false })
                {
                    foreach (var bSays in new[] { true, false })
                    {
                        var plugins = Loaded(a, b);
                        bool Says(string n) => n == a ? aSays : bSays;
                        var aRuns = InstanceGuard.StandByReason(a, plugins, Says) is null;
                        var bRuns = InstanceGuard.StandByReason(b, plugins, Says) is null;
                        // A copy that runs reports "not standing by"; only consistent states count.
                        if ((aRuns && aSays) || (bRuns && bSays))
                        {
                            continue;
                        }

                        Assert.False(aRuns && bRuns, $"{a} and {b} both ran");
                    }
                }
            }
        }
    }

    [Fact]
    public void ThisCopyMustBeAnEstateKeeperCopy()
    {
        Assert.Throws<ArgumentException>(() => InstanceGuard.StandByReason("ChromaLink", [], _ => false));
    }
}
