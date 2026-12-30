using EstateKeeper.Core.Asking;

namespace EstateKeeper.Core.Tests;

public class JobLinesTests
{
    // The game's list of jobs, crafters and gatherers in patch 7.56, by its own numbers. Classes that become a job aren't in it.
    private static readonly (int Id, string Name)[] Jobs =
    [
        (8, "Carpenter"), (9, "Blacksmith"), (10, "Armorer"), (11, "Goldsmith"), (12, "Leatherworker"), (13, "Weaver"), (14, "Alchemist"), (15, "Culinarian"), (16, "Miner"), (17, "Botanist"), (18, "Fisher"),
        (19, "Paladin"), (20, "Monk"), (21, "Warrior"), (22, "Dragoon"), (23, "Bard"), (24, "White Mage"), (25, "Black Mage"), (27, "Summoner"), (28, "Scholar"), (30, "Ninja"), (31, "Machinist"), (32, "Dark Knight"),
        (33, "Astrologian"), (34, "Samurai"), (35, "Red Mage"), (36, "Blue Mage"), (37, "Gunbreaker"), (38, "Dancer"), (39, "Reaper"), (40, "Sage"), (41, "Viper"), (42, "Pictomancer"), (43, "Beastmaster"),
    ];

    [Fact]
    public void EveryJobHasLinesOfItsOwn()
    {
        // Beastmaster gets its lines once they're approved.
        Assert.Equal(["Beastmaster"], Jobs.Where(j => !JobLines.Known.Contains(j.Id)).Select(j => j.Name));
        Assert.Empty(JobLines.Known.Except(Jobs.Select(j => j.Id)));
        var all = JobLines.Known.SelectMany(JobLines.For).Concat(JobLines.For(1)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Theory]
    [InlineData(24, "Lovely. The plants always perk up when you're a White Mage.")]
    [InlineData(22, "Mind the ceiling. I mean it.")]
    [InlineData(36, "Whatever you learned out there, don't do it in here.")]
    [InlineData(8, "At last, a professional.")]
    [InlineData(18, "Good luck! The fish stays outside.")]
    public void ALineBelongsToItsJob(int job, string line) => Assert.Equal(line, JobLines.For(job)[0]);

    // A Gladiator, and whatever the next expansion brings.
    [Theory]
    [InlineData(1)]
    [InlineData(44)]
    public void AnyOtherHasTheGeneralOne(int job) => Assert.Equal("Changed and ready. Very smart.", JobLines.For(job)[0]);

    [Fact]
    public void NeverSaysTheSameTwiceInARow()
    {
        var random = new Random(1);
        foreach (var (job, _) in Jobs.Append((1, "Gladiator")))
        {
            string? last = null;
            HashSet<string> said = [];
            for (var i = 0; i < 60; i++)
            {
                var line = JobLines.Pick(job, last, random);
                Assert.True(line != last || JobLines.For(job).Count == 1);
                said.Add(last = line);
            }

            Assert.Equal(JobLines.For(job).Order(), said.Order());
        }
    }
}
