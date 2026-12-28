using System.Text.RegularExpressions;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Props;
using EstateKeeper.Windows;

namespace EstateKeeper.Run.Tests;

/// <summary>The paintings and fonts that ship with the plugin, and whether the checks on the way to the player let them through.</summary>
public sealed class ShippedFilesTests
{
    private static readonly string Output = AppContext.BaseDirectory;

    [Fact]
    public void Every_painting_the_windows_ask_for_ships_and_can_be_read()
    {
        var folder = Path.Combine(Output, "images", "paintings");
        var pictures = Pictures().ToList();
        Assert.Equal(pictures.Select(p => p.Name).Order(), Directory.GetFiles(folder).Select(Path.GetFileNameWithoutExtension).Order());
        Assert.All(pictures, picture =>
        {
            var painting = Painting.Read(File.ReadAllBytes(Path.Combine(folder, picture.Name + ".png")));
            Assert.Equal(picture.Pixels, painting.Width);
            Assert.Equal(picture.Height / picture.Width, painting.Height / (float)painting.Width, 0.01f);
        });
    }

    [Fact]
    public void The_fonts_are_inside_the_plugin_and_their_licence_lies_beside_it()
    {
        Assert.All(Fonts.Faces, face =>
        {
            using var file = Fonts.Open(face.File);
            Assert.True(file.CanSeek && file.Length > 10_000);
        });
        Assert.Contains("SIL OPEN FONT LICENSE", File.ReadAllText(Path.Combine(Output, "fonts", "OFL.txt")), StringComparison.Ordinal);
    }

    /// <summary>The package check refuses every file it doesn't know, so a new kind of file has to be allowed there first.</summary>
    [Fact]
    public void The_public_package_may_hold_every_file_that_ships() =>
        AssertAllowed(["fonts", "history", "images", "sounds"], Read(".github", "scripts", "Assert-PublicPackage.ps1"));

    /// <summary>
    /// The Dev build only takes along the folders its job names, and the sync on the developer's PC stops at any file it
    /// doesn't know. That PC keeps its own copy of the script, so a new kind of file needs it installed again.
    /// </summary>
    [Fact]
    public void The_dev_build_brings_every_file_that_the_plugin_reads()
    {
        var folders = Regex.Matches(Read(".github", "workflows", "build.yml"), @"^ +src/EstateKeeper/bin/Dev/([a-z]+)/\r?$", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Order().ToList();
        Assert.Equal(["history", "images", "sounds"], folders);
        AssertAllowed(folders, Read("tools", "dev-sync", "Sync-DevBuild.ps1"));
    }

    private static void AssertAllowed(IEnumerable<string> folders, string script)
    {
        var allowed = Regex.Matches(script, @"'(\^[^']+\$)'").Select(m => new Regex(m.Groups[1].Value)).ToList();
        var files = folders.Select(f => Path.Combine(Output, f)).Where(Directory.Exists)
            .SelectMany(f => Directory.GetFiles(f, "*", SearchOption.AllDirectories))
            .Select(f => Path.GetRelativePath(Output, f).Replace('\\', '/')).ToList();
        Assert.Contains("images/paintings/home-mist.png", files);
        Assert.DoesNotContain(files, f => !allowed.Any(a => a.IsMatch(f)));
    }

    private static string Read(params string[] path)
    {
        var folder = new DirectoryInfo(Output);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "EstateKeeper.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        return File.ReadAllText(Path.Combine([folder.FullName, .. path]));
    }

    private static IEnumerable<Picture> Pictures()
    {
        List<Picture> pictures = [Picture.Market, Picture.Storeroom, Picture.Terrace, Picture.Garden, Picture.Market.AtNight, Picture.Storeroom.AtNight, Picture.Terrace.AtNight, Picture.Garden.AtNight, Picture.Plot, Picture.Win(ResidentialDistrict.Goblet), Picture.Clouds("soft"), Picture.Glow, Picture.CaretakerFace, .. VisitorLook.All.Select(Picture.Visitor), .. PropScene.Sheets.Select(Picture.Prop)];
        pictures.AddRange(new[] { "day", "dawn", "night" }.SelectMany(light => new[] { Picture.Sea(light), Picture.Clouds(light) }));
        foreach (var district in Enum.GetValues<ResidentialDistrict>())
        {
            pictures.AddRange([Picture.Home(district, false), Picture.Home(district, true), Picture.Island(district, false), Picture.Island(district, true), Picture.Disc(district), Picture.Door(district)]);
        }

        return pictures;
    }
}
