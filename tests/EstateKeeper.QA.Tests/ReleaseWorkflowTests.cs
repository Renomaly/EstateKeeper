using System.Text.RegularExpressions;

namespace EstateKeeper.QA.Tests;

/// <summary>
/// Pins the release policy in .github/workflows/build.yml so it can't be loosened by accident: only a manual run on main
/// publishes stable (a push to main publishes testing only), only after the tests pass, only the Release package, and the publishing secret is used nowhere else.
/// </summary>
public class ReleaseWorkflowTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Workflow = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "build.yml")).Replace("\r\n", "\n");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EstateKeeper.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    /// <summary>The text of one job, from its key to the next top-level job key.</summary>
    private static string Job(string name)
    {
        var match = Regex.Match(Workflow, $@"\n  {Regex.Escape(name)}:\n(.*?)(?=\n  [a-z][a-z0-9-]*:\n|\z)", RegexOptions.Singleline);
        Assert.True(match.Success, $"job {name} not found");
        return match.Groups[1].Value;
    }

    [Fact]
    public void Only_main_can_publish_and_only_a_manual_run_publishes_stable()
    {
        var publish = Job("publish");
        var condition = Regex.Match(publish, @"if: >-\n(.*?)\n    runs-on", RegexOptions.Singleline).Groups[1].Value;
        Assert.StartsWith("      github.ref == 'refs/heads/main' &&", condition, StringComparison.Ordinal);
        Assert.Contains("github.event_name == 'workflow_dispatch' && (inputs.release == 'testing' || inputs.release == 'stable')", condition, StringComparison.Ordinal);
        Assert.DoesNotContain("pull_request", condition, StringComparison.Ordinal);
        // A push always maps to testing, and the release gate refuses stable from anything but a manual run.
        Assert.Contains("CHANNEL: ${{ github.event_name == 'push' && 'testing' || inputs.release }}", publish, StringComparison.Ordinal);
        Assert.Contains("only a manual run can publish stable", publish, StringComparison.Ordinal);
        Assert.Contains("environment: ${{ inputs.release == 'stable' && 'stable-release' || 'testing-release' }}", publish, StringComparison.Ordinal);
        Assert.Contains("name: Release gate", publish, StringComparison.Ordinal);
    }

    [Fact]
    public void Failed_tests_or_package_checks_prevent_publication()
    {
        var needs = Regex.Match(Job("publish"), @"needs: \[(.*?)\]").Groups[1].Value.Split(',').Select(n => n.Trim()).ToList();
        Assert.Contains("test", needs);
        Assert.Contains("plugin", needs);
        Assert.Contains("qa-build", needs);
        var test = Job("test");
        Assert.Contains("dotnet test tests/EstateKeeper.Core.Tests", test, StringComparison.Ordinal);
        Assert.Contains("dotnet test tests/EstateKeeper.QA.Tests", test, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_release_configuration_is_packaged_and_checked()
    {
        var plugin = Job("plugin");
        Assert.Matches(@"dotnet build src/EstateKeeper/EstateKeeper.csproj --configuration Release ", plugin);
        Assert.DoesNotMatch(@"--configuration (QA|Dev|Debug)", plugin);
        Assert.Contains("Assert-PublicPackage.ps1 -Zip latest.zip -InternalName EstateKeeper", plugin, StringComparison.Ordinal);
    }

    /// <summary>What only testing has is told by TestingFeatures (Features.cs), so stable is always built without it.</summary>
    [Fact]
    public void Stable_is_built_without_what_only_testing_has()
    {
        Assert.Contains("-p:TestingFeatures=${{ inputs.release == 'stable' && 'false' || 'true' }}", Job("plugin"), StringComparison.Ordinal);
        Assert.Single(Regex.Matches(Workflow, "-p:TestingFeatures"));

        // The switch that has a QA or Dev build leave the same things out never reaches a published one.
        Assert.DoesNotContain("AsStable", Workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void The_published_zip_must_be_the_validated_one()
    {
        var publish = Job("publish");
        Assert.Contains("-ExpectedSha256 ${{ needs.plugin.outputs.sha256 }}", publish, StringComparison.Ordinal);
        Assert.Contains("-Commit ${{ github.sha }}", publish, StringComparison.Ordinal);
        Assert.Contains("name: Check the package is the validated build", publish, StringComparison.Ordinal);
        var script = File.ReadAllText(Path.Combine(Root, ".github", "scripts", "Publish-Plugin.ps1"));
        Assert.Contains("Assert-PublicPackage.ps1", script, StringComparison.Ordinal);
        Assert.Contains("Assert-UploadedAsset", script, StringComparison.Ordinal);
    }

    [Fact]
    public void The_publishing_secret_is_used_only_by_the_publish_job()
    {
        foreach (var job in new[] { "test", "plugin", "dev-build", "qa-build" })
        {
            Assert.DoesNotContain("PLUGINS_REPO_TOKEN", Job(job), StringComparison.Ordinal);
            Assert.DoesNotContain("./.github/scripts/Publish-Plugin.ps1", Job(job), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Qa_and_dev_builds_are_never_uploaded_for_publishing()
    {
        Assert.DoesNotContain("upload-artifact", Job("qa-build"), StringComparison.Ordinal);
        var dev = Job("dev-build");
        Assert.DoesNotContain("publish-package", dev, StringComparison.Ordinal);
        Assert.Contains("name: EstateKeeperDev", dev, StringComparison.Ordinal);
        Assert.Contains("name: publish-package", Job("plugin"), StringComparison.Ordinal);
    }
}
