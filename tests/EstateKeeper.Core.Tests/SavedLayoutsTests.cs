using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class SavedLayoutsTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static SavedLayout Layout(string name, int hours) => new(In(name + ".json"), Noon.AddHours(hours));

    private static string In(string file, string folder = "designs") => Path.Combine(Path.GetTempPath(), folder, file);

    [Fact]
    public void Folders_come_from_earlier_imports_the_newest_first_and_once()
    {
        List<DecorProject> projects =
        [
            new() { FilePath = In("Cabin.json", "old"), CreatedAt = Noon.AddDays(-9) },
            new() { FilePath = In("Loft.json"), CreatedAt = Noon.AddDays(-2) },
            new() { FilePath = In("Garden.json"), CreatedAt = Noon.AddDays(-1) },
            new() { CreatedAt = Noon },
        ];
        Assert.Equal([Path.GetDirectoryName(In("x"))!, Path.GetDirectoryName(In("x", "old"))!], SavedLayouts.Folders(projects));
        Assert.Empty(SavedLayouts.Folders([]));
    }

    [Theory]
    [InlineData("{\"lightLevel\":0,\"houseSize\":\"Small\"", true)]
    [InlineData("{\"interiorScale\":1,", true)]
    [InlineData("{\"name\":\"something else\"}", false)]
    [InlineData("", false)]
    public void Only_layouts_are_listed(string start, bool layout) => Assert.Equal(layout, SavedLayouts.IsLayout(start));

    [Fact]
    public void The_newest_five_stand_first()
    {
        var rows = SavedLayouts.Rows(Enumerable.Range(0, 8).Select(i => Layout($"Room {i}", i)), []);
        Assert.Equal(["Room 7", "Room 6", "Room 5", "Room 4", "Room 3"], rows.Select(r => r.Layout.Name));
        Assert.All(rows, r => Assert.Equal((SavedLayoutUse.Import, null), (r.Use, r.Project)));
    }

    [Fact]
    public void A_layout_that_was_saved_again_updates_its_project()
    {
        var project = new DecorProject { FilePath = In("Loft.json").ToUpperInvariant(), CreatedAt = Noon, LayoutSavedAt = Noon.AddHours(-3) };
        Assert.Equal((SavedLayoutUse.Open, project), Use(-3));
        Assert.Equal((SavedLayoutUse.Update, project), Use(-1));

        // A project from before the time was kept goes by the day it was made.
        project.LayoutSavedAt = null;
        Assert.Equal((SavedLayoutUse.Open, project), Use(-1));
        Assert.Equal((SavedLayoutUse.Update, project), Use(1));

        (SavedLayoutUse, DecorProject?) Use(int hours) => SavedLayouts.Rows([Layout("Loft", hours)], [project]) is [var row] ? (row.Use, row.Project) : default;
    }

    [Fact]
    public void Of_an_interior_and_an_exterior_the_one_behind_is_updated()
    {
        var inside = new DecorProject { FilePath = In("Loft.json"), LayoutSavedAt = Noon };
        var outside = new DecorProject { FilePath = In("Loft.json"), LayoutSavedAt = Noon.AddHours(-5) };
        var row = Assert.Single(SavedLayouts.Rows([Layout("Loft", 0)], [inside, outside]));
        Assert.Equal((SavedLayoutUse.Update, outside), (row.Use, row.Project));
    }
}
