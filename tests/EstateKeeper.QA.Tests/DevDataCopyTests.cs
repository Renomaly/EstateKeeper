using System.Security.Cryptography;
using EstateKeeper.Dev;

namespace EstateKeeper.QA.Tests;

/// <summary>The Dev build's "copy my real data" must read the installed plugin's files and never change them.</summary>
public sealed class DevDataCopyTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ek-devcopy-" + Guid.NewGuid().ToString("N"));
    private readonly string configs;

    public DevDataCopyTests()
    {
        configs = Path.Combine(root, "pluginConfigs");
        Directory.CreateDirectory(Path.Combine(configs, "EstateKeeper", "photos"));
        File.WriteAllText(Path.Combine(configs, "EstateKeeper.json"), "{\"$type\":\"EstateKeeper.Configuration, EstateKeeper\",\"Inner\":{\"$type\":\"EstateKeeper.Core.Thing, EstateKeeper.Core\"}}");
        File.WriteAllText(Path.Combine(configs, "EstateKeeper", "estates.json"), "{\"estates\":[1,2,3]}");
        File.WriteAllText(Path.Combine(configs, "EstateKeeper", "settings.safety-copy.json"), "{\"$type\":\"EstateKeeper.Configuration, EstateKeeper\"}");
        File.WriteAllBytes(Path.Combine(configs, "EstateKeeper", "photos", "a.png"), [1, 2, 3]);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, true);
        }
        catch (IOException)
        {
        }
    }

    private string Fingerprint(string name)
    {
        var parts = new List<string>();
        var file = Path.Combine(configs, name + ".json");
        if (File.Exists(file))
        {
            parts.Add("settings:" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))) + File.GetLastWriteTimeUtc(file).Ticks);
        }

        var dir = Path.Combine(configs, name);
        if (Directory.Exists(dir))
        {
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                parts.Add(Path.GetRelativePath(dir, f) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) + File.GetLastWriteTimeUtc(f).Ticks);
            }
        }

        return string.Join("|", parts);
    }

    [Fact]
    public void Copies_everything_and_leaves_the_installed_plugins_files_untouched()
    {
        var before = Fingerprint("EstateKeeper");
        var result = DevDataCopy.Run(configs, DateTimeOffset.Now);
        Assert.Equal(before, Fingerprint("EstateKeeper"));
        Assert.Equal(4, result.Files);
        Assert.Null(result.Backup);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(configs, "EstateKeeperDev", "photos", "a.png")));
        Assert.Equal("{\"estates\":[1,2,3]}", File.ReadAllText(Path.Combine(configs, "EstateKeeperDev", "estates.json")));
    }

    [Fact]
    public void Settings_type_names_point_at_the_dev_assembly()
    {
        DevDataCopy.Run(configs, DateTimeOffset.Now);
        var settings = File.ReadAllText(Path.Combine(configs, "EstateKeeperDev.json"));
        Assert.Contains("EstateKeeper.Configuration, EstateKeeperDev\"", settings, StringComparison.Ordinal);
        Assert.Contains("EstateKeeper.Core.Thing, EstateKeeper.Core\"", settings, StringComparison.Ordinal);
        Assert.Contains(", EstateKeeperDev\"", File.ReadAllText(Path.Combine(configs, "EstateKeeperDev", "settings.safety-copy.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void Previous_dev_data_is_moved_aside_not_deleted()
    {
        Directory.CreateDirectory(Path.Combine(configs, "EstateKeeperDev"));
        File.WriteAllText(Path.Combine(configs, "EstateKeeperDev", "old.json"), "old dev data");
        File.WriteAllText(Path.Combine(configs, "EstateKeeperDev.json"), "old dev settings");
        var result = DevDataCopy.Run(configs, new DateTimeOffset(2026, 12, 17, 23, 0, 0, TimeSpan.Zero));
        Assert.NotNull(result.Backup);
        Assert.Equal("old dev data", File.ReadAllText(Path.Combine(result.Backup!, "EstateKeeperDev", "old.json")));
        Assert.Equal("old dev settings", File.ReadAllText(Path.Combine(result.Backup!, "EstateKeeperDev.json")));
        Assert.False(File.Exists(Path.Combine(configs, "EstateKeeperDev", "old.json")));
    }

    [Fact]
    public void Nothing_to_copy_changes_nothing()
    {
        Directory.Delete(Path.Combine(configs, "EstateKeeper"), true);
        File.Delete(Path.Combine(configs, "EstateKeeper.json"));
        Assert.Throws<InvalidOperationException>(() => DevDataCopy.Run(configs, DateTimeOffset.Now));
        Assert.False(Directory.Exists(Path.Combine(configs, "EstateKeeperDev")));
    }

    [Fact]
    public void A_linked_dev_folder_is_refused_and_the_real_data_is_untouched()
    {
        var before = Fingerprint("EstateKeeper");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(configs, "EstateKeeperDev"), Path.Combine(configs, "EstateKeeper"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // symlinks not permitted on this machine
        }

        Assert.Throws<InvalidOperationException>(() => DevDataCopy.Run(configs, DateTimeOffset.Now));
        Assert.Equal(before, Fingerprint("EstateKeeper"));
    }
}
