using System.Text.RegularExpressions;

namespace EstateKeeper.QA.Tests;

/// <summary>
/// Reads the plugin's source as the QA build compiles it (QA_BUILD defined) and fails if anything that could reach
/// the real data, the network or the game is left switched on. A new call site anywhere in the plugin fails these
/// tests until it is gated and added here on purpose.
/// </summary>
public class SourceGuardTests
{
    private static readonly string PluginDir = Path.Combine(RepoRoot(), "src", "EstateKeeper");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EstateKeeper.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    /// <summary>The source of every plugin file as the QA build sees it, with #if QA_BUILD resolved.</summary>
    private static Dictionary<string, string> QaSources() =>
        Directory.GetFiles(PluginDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(f => Path.GetRelativePath(PluginDir, f).Replace('\\', '/'), f => QaPreprocessor.Resolve(File.ReadAllText(f), qaBuild: true));

    private static IEnumerable<string> FilesMatching(Dictionary<string, string> sources, string pattern) =>
        sources.Where(kv => Regex.IsMatch(StripComments(kv.Value), pattern)).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal);

    private static string StripComments(string code) =>
        Regex.Replace(code, @"//[^\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);

    [Fact]
    public void Qa_build_creates_no_real_http_client()
    {
        var hits = FilesMatching(QaSources(), @"new\s+HttpClient\s*[\({]|new\s+HttpClientHandler|new\s+SocketsHttpHandler");
        Assert.Empty(hits);
    }

    [Fact]
    public void Every_websocket_connect_is_preceded_by_the_qa_offline_throw()
    {
        foreach (var (file, code) in QaSources())
        {
            var lines = StripComments(code).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#pragma", StringComparison.Ordinal)).ToList();
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].Contains(".ConnectAsync(", StringComparison.Ordinal))
                {
                    Assert.True(i > 0 && lines[i - 1] == "throw new WebSocketException(QA.SimulatedNetwork.FeedOffline);", $"{file}: ConnectAsync is reachable in the QA build");
                }
            }
        }
    }

    [Fact]
    public void Qa_build_turns_off_every_other_plugin_integration()
    {
        var code = StripComments(QaSources()["Integrations.cs"]);
        var body = code[code.IndexOf("public static bool IsLoaded(string internalName)", StringComparison.Ordinal)..];
        var firstStatement = body[(body.IndexOf('{') + 1)..].TrimStart();
        Assert.StartsWith("return false;", firstStatement, StringComparison.Ordinal);
    }

    [Fact]
    public void Other_plugin_calls_only_exist_behind_the_integration_switch()
    {
        // Each of these files checks Integrations.IsLoaded (false in QA) before any call, or returns first in QA.
        var allowed = new[] { "LifestreamTravel.cs", "NavmeshWalker.cs" };
        Assert.Equal(allowed, FilesMatching(QaSources(), @"GetIpcSubscriber|GetIpcProvider"));
        var lifestream = StripComments(QaSources()["LifestreamTravel.cs"]);
        var abort = lifestream[lifestream.IndexOf("public static void Abort()", StringComparison.Ordinal)..];
        Assert.Matches(@"^\s*\{\s*destination = null;\s*return;", abort[abort.IndexOf('{')..]);
    }

    [Fact]
    public void Automatic_shopping_is_off_in_the_qa_build()
    {
        Assert.Contains("public static bool AutomaticShopping => false;", StripComments(QaSources()["Features.cs"]), StringComparison.Ordinal);
    }

    [Fact]
    public void Game_actions_only_exist_where_automatic_shopping_gates_them()
    {
        // Buying, talking to NPCs, teleporting and retainer handling: only in the shopping run, which every step
        // asks Features.Shopping first (off in QA, see the test above).
        // LifestreamTravel.cs names Lifestream's own "ExecuteCommand" IPC; it is covered by the integration tests above.
        var hits = FilesMatching(QaSources(), @"FireCallback|InteractWithObject|Telepo\.Instance|ExecuteCommand\b|UseAction|ProcessChatBox|SendChat|RaptureShellModule")
            .Where(f => f != "LifestreamTravel.cs").ToList();
        Assert.NotEmpty(hits);
        Assert.All(hits, f => Assert.StartsWith("ShoppingRun", f, StringComparison.Ordinal));
        foreach (var f in hits)
        {
            Assert.Contains("Refused(AutomatedAction.", QaSources()[f], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Estate_teleport_list_is_refused_in_the_qa_build()
    {
        var code = StripComments(QaSources()["FriendDirectory.cs"]);
        var ask = code[code.IndexOf("private void Ask(", StringComparison.Ordinal)..];
        Assert.Matches(@"^\{\s*Plugin\.ChatGui\.PrintError\(QA\.ActionGate\.Teleport[^;]*;\s*return;", ask[ask.IndexOf('{')..]);
        Assert.Equal(new[] { "FriendDirectory.cs" }, FilesMatching(QaSources(), @"OpenFriendEstateTeleportation"));
    }

    [Fact]
    public void No_hardcoded_paths_to_plugin_data()
    {
        Assert.Empty(FilesMatching(QaSources(), "pluginConfigs|XIVLauncher|\"EstateKeeper\\.json\""));
    }

    [Fact]
    public void Isolation_is_checked_before_any_data_folder_is_used()
    {
        var code = StripComments(QaSources()["Plugin.cs"]);
        var start = code.IndexOf("Qa.QaMode.Start(PluginInterface);", StringComparison.Ordinal);
        Assert.True(start >= 0, "QaMode.Start is not called");
        foreach (var use in new[] { "GetPluginConfigDirectory()", "ConfigFile", "GetPluginConfig()", "LoadConfiguration(" })
        {
            var first = code.IndexOf(use, StringComparison.Ordinal);
            Assert.True(first < 0 || first > start, $"{use} is used before isolation is checked");
        }
    }

    [Fact]
    public void Release_build_contains_no_qa_code()
    {
        var release = Directory.GetFiles(PluginDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}Qa{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (f, QaPreprocessor.Resolve(File.ReadAllText(f), qaBuild: false)));
        foreach (var (file, code) in release)
        {
            Assert.DoesNotMatch(@"\bQA\.|QaMode|SimulatedNetwork|ActionGate", StripComments(code));
        }

        var project = File.ReadAllText(Path.Combine(PluginDir, "EstateKeeper.csproj"));
        Assert.Contains("<ItemGroup Condition=\"'$(Configuration)' == 'QA'\">", project, StringComparison.Ordinal);
        Assert.Contains("<Compile Remove=\"Qa\\**\" />", project, StringComparison.Ordinal);
    }

    [Fact]
    public void Preprocessor_resolves_qa_blocks()
    {
        const string code = "a\n#if QA_BUILD\nqa\n#else\nprod\n#endif\nb\n#if TESTING_FEATURES\nt\n#endif\n";
        Assert.Equal("a\nqa\nb\nt\n", QaPreprocessor.Resolve(code, qaBuild: true));
        Assert.Equal("a\nprod\nb\nt\n", QaPreprocessor.Resolve(code, qaBuild: false));
    }
}

/// <summary>Resolves #if QA_BUILD / #else / #endif. Any other condition keeps its code (the conservative choice).</summary>
internal static class QaPreprocessor
{
    public static string Resolve(string code, bool qaBuild)
    {
        var output = new System.Text.StringBuilder();
        var stack = new Stack<(bool IsQa, bool Active)>();
        bool Active() => stack.All(s => s.Active);
        foreach (var raw in code.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("#if ", StringComparison.Ordinal))
            {
                var cond = line[4..].Trim();
                var isQa = cond is "QA_BUILD" or "!QA_BUILD";
                var value = !isQa || (cond == "QA_BUILD" ? qaBuild : !qaBuild);
                stack.Push((isQa, value));
                continue;
            }

            if (line.StartsWith("#else", StringComparison.Ordinal) && stack.Count > 0)
            {
                var top = stack.Pop();
                stack.Push((top.IsQa, top.IsQa ? !top.Active : true));
                continue;
            }

            if (line.StartsWith("#endif", StringComparison.Ordinal) && stack.Count > 0)
            {
                stack.Pop();
                continue;
            }

            if (Active())
            {
                output.Append(raw).Append('\n');
            }
        }

        var text = output.ToString();
        return text.EndsWith("\n\n", StringComparison.Ordinal) ? text[..^1] : text;
    }
}
