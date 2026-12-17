using EstateKeeper.QA;

namespace EstateKeeper.QA.Tests;

public class IsolationGuardTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ekqa-tests", "pluginConfigs");
    private static readonly string QaFolder = Path.Combine(Root, "EstateKeeperQA");
    private static readonly string QaFile = Path.Combine(Root, "EstateKeeperQA.json");
    private static readonly string ProdFolder = Path.Combine(Root, "EstateKeeper");
    private static readonly string ProdFile = Path.Combine(Root, "EstateKeeper.json");

    private static QaPaths Ok() => IsolationGuard.Verify(QaIdentity.InternalName, QaFolder, QaFile, _ => false);

    [Fact]
    public void Accepts_the_qa_identity_folders()
    {
        var paths = Ok();
        Assert.True(IsolationGuard.SamePath(ProdFolder, paths.ProductionFolder));
        Assert.True(IsolationGuard.SamePath(ProdFile, paths.ProductionSettingsFile));
    }

    [Theory]
    [InlineData("EstateKeeper")]
    [InlineData("estatekeeperqa")]
    [InlineData("")]
    public void Rejects_any_other_internal_name(string name) =>
        Assert.Throws<QaIsolationException>(() => IsolationGuard.Verify(name, QaFolder, QaFile, _ => false));

    [Fact]
    public void Rejects_the_real_plugin_folder() =>
        Assert.Throws<QaIsolationException>(() => IsolationGuard.Verify(QaIdentity.InternalName, ProdFolder, QaFile, _ => false));

    [Fact]
    public void Rejects_the_real_settings_file() =>
        Assert.Throws<QaIsolationException>(() => IsolationGuard.Verify(QaIdentity.InternalName, QaFolder, ProdFile, _ => false));

    [Fact]
    public void Rejects_a_qa_folder_inside_the_real_one() =>
        Assert.Throws<QaIsolationException>(() => IsolationGuard.Verify(
            QaIdentity.InternalName, Path.Combine(ProdFolder, "EstateKeeperQA"), Path.Combine(ProdFolder, "EstateKeeperQA.json"), _ => false));

    [Fact]
    public void Rejects_a_settings_file_somewhere_else() =>
        Assert.Throws<QaIsolationException>(() => IsolationGuard.Verify(
            QaIdentity.InternalName, QaFolder, Path.Combine(Path.GetTempPath(), "EstateKeeperQA.json"), _ => false));

    [Fact]
    public void Rejects_traversal_back_into_the_real_folder() =>
        Assert.Throws<QaIsolationException>(() => IsolationGuard.Verify(
            QaIdentity.InternalName, Path.Combine(QaFolder, "..", "EstateKeeper"), QaFile, _ => false));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Rejects_links_or_junctions_anywhere_on_the_path(int which)
    {
        var linked = new[] { QaFolder, QaFile, Root }[which];
        Assert.Throws<QaIsolationException>(() =>
            IsolationGuard.Verify(QaIdentity.InternalName, QaFolder, QaFile, p => IsolationGuard.SamePath(p, linked)));
    }

    [Fact]
    public void Rejects_a_real_symlink_into_the_production_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "ekqa-link-" + Guid.NewGuid().ToString("N"), "pluginConfigs");
        var prod = Directory.CreateDirectory(Path.Combine(root, "EstateKeeper"));
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(root, "EstateKeeperQA"), prod.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // Creating links needs extra rights on some Windows machines; the injected test above still covers it.
        }

        try
        {
            Assert.Throws<QaIsolationException>(() => IsolationGuard.Verify(
                QaIdentity.InternalName, Path.Combine(root, "EstateKeeperQA"), Path.Combine(root, "EstateKeeperQA.json")));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
    }

    [Fact]
    public void Fails_closed_when_link_status_cannot_be_read() =>
        Assert.Throws<QaIsolationException>(() => IsolationGuard.Verify(QaIdentity.InternalName, QaFolder, QaFile, _ => true));

    [Theory]
    [InlineData("estate-data.json")]
    [InlineData("photos/a.png")]
    [InlineData("../EstateKeeper/estate-data.json")]
    [InlineData("../EstateKeeper.json")]
    [InlineData("../EstateKeeperQA2/x.json")]
    public void Only_qa_paths_may_be_written(string relative)
    {
        var paths = Ok();
        var target = Path.Combine(QaFolder, relative);
        var full = Path.GetFullPath(target);
        var expectedOk = full.StartsWith(QaFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (expectedOk)
        {
            paths.RequireQaPath(target);
        }
        else
        {
            Assert.Throws<QaIsolationException>(() => paths.RequireQaPath(target));
        }
    }

    [Fact]
    public void Real_plugin_paths_are_recognised_whatever_the_case()
    {
        var paths = Ok();
        Assert.True(paths.IsProductionPath(Path.Combine(Root, "ESTATEKEEPER", "estate-data.json")));
        Assert.True(paths.IsProductionPath(Path.Combine(Root, "estatekeeper.json")));
        Assert.False(paths.IsQaPath(Path.Combine(Root, "EstateKeeper", "estate-data.json")));
    }

    [Fact]
    public void Production_conflict_is_detected_only_when_loaded()
    {
        Assert.True(ProductionConflict.ProductionLoaded([("EstateKeeper", true), ("EstateKeeperQA", true)]));
        Assert.False(ProductionConflict.ProductionLoaded([("EstateKeeper", false), ("EstateKeeperQA", true)]));
        Assert.False(ProductionConflict.ProductionLoaded([("EstateKeeperQA", true)]));
        Assert.True(ProductionConflict.ProductionLoaded([("EstateKeeperDev", true), ("EstateKeeperQA", true)]));
    }
}
