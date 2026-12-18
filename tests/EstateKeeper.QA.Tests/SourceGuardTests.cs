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
        Assert.Equal(allowed, FilesMatching(QaSources(), @"GetIpcSubscriber"));

        // The QA build offers only: the answer other EstateKeeper copies read to know it is running, and DalamudQA's two
        // read-only test hooks (Phase 3b), which exist in no other build.
        Assert.Equal(new[] { "EntryPoint.cs", "Qa/QaIpc.cs" }, FilesMatching(QaSources(), @"GetIpcProvider"));
        var hooks = StripComments(QaSources()["Qa/QaIpc.cs"]);
        Assert.Equal(2, Regex.Matches(hooks, @"GetIpcProvider").Count);
        Assert.Contains("pi.InternalName + SnapshotSuffix", hooks, StringComparison.Ordinal);
        Assert.Contains("pi.InternalName + ReloadFixturesSuffix", hooks, StringComparison.Ordinal);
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
    public void Qa_build_never_records_the_automatic_shopping_opt_in()
    {
        // Found live 2026-12-18: the QA build accepted the beta warning and saved the switch as on. Shopping stayed off
        // (Features.AutomaticShopping is false), but the QA build must not record or report it as on.
        var hits = FilesMatching(QaSources(), @"AutomaticShoppingOn\s*=\s*true|AutomaticShoppingAcknowledgedAt\s*=");
        Assert.Empty(hits);
    }

    [Fact]
    public void Qa_and_dev_windows_get_their_own_imgui_ids()
    {
        var qa = QaSources()["Qa/QaMode.cs"];
        Assert.Contains("WindowIdentity.Mark(window.WindowName, QaIdentity.TitlePrefix, \"-qa\")", qa, StringComparison.Ordinal);
        var dev = File.ReadAllText(Path.Combine(PluginDir, "Dev", "DevMode.cs"));
        Assert.Contains("WindowIdentity.Mark(window.WindowName, TitlePrefix, \"-dev\")", dev, StringComparison.Ordinal);
    }

    [Fact]
    public void Game_actions_only_exist_where_automatic_shopping_gates_them()
    {
        // Buying, talking to NPCs, teleporting and retainer handling: the game calls live only in GameShopping (the
        // shopping run's seam to the game, DalamudQA Phase 3c), which only the shopping run drives, and every run file
        // that asks it to act checks Features.Shopping first (off in QA, see the test above).
        // LifestreamTravel.cs names Lifestream's own "ExecuteCommand" IPC; it is covered by the integration tests above.
        var hits = FilesMatching(QaSources(), @"->\s*FireCallback|->\s*InteractWithObject|Telepo\.Instance|ExecuteCommand\b|UseAction|ProcessChatBox|SendChat|RaptureShellModule|SendPurchaseRequestPacket|MoveItemSlot")
            .Where(f => f != "LifestreamTravel.cs").ToList();
        Assert.Equal(new[] { "Shopping/GameShopping.cs" }, hits);

        // Only Plugin creates the game seam, and only to hand it to the shopping run.
        var creators = FilesMatching(QaSources(), @"new\s+(Shopping\.)?GameShopping\s*\(");
        Assert.Equal(new[] { "Plugin.cs" }, creators);
        Assert.Matches(@"new ShoppingRun\(this, new Shopping\.GameShopping\(\), new Shopping\.PluginShoppingHost\(this\), Features\.Shopping\)", StripComments(QaSources()["Plugin.cs"]));

        // Every run file that asks the game to act checks the opt-in.
        var acts = FilesMatching(QaSources(), @"game\.(Teleport|Interact|BuyListing|BuyFromShop|FireCallbackInt|CallRetainer|MoveItem|WalkTo|ChangeWorldViaLimsa|GoToWard|HousingShard|AethernetTeleport|AdvanceTalk|RequestListings)\(");
        Assert.NotEmpty(acts);
        Assert.All(acts, f => Assert.StartsWith("ShoppingRun", f, StringComparison.Ordinal));
        foreach (var f in acts)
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
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Dev{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (f, QaPreprocessor.Resolve(File.ReadAllText(f), qaBuild: false)));
        foreach (var (file, code) in release)
        {
            Assert.DoesNotMatch(@"\bQA\.|QaMode|QaProbe|QaIpc|QaState|QaTabName|SimulatedNetwork|ActionGate|\bDev\.DevMode|DevDataCopy", StripComments(code));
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

    [Fact]
    public void Preprocessor_resolves_elif_chains()
    {
        const string code = "#if QA_BUILD\nqa\n#elif DEV_BUILD\ndev\n#else\nprod\n#endif\n#if !QA_BUILD\nnotqa\n#endif\n";
        Assert.Equal("qa\n", QaPreprocessor.Resolve(code, qaBuild: true));
        Assert.Equal("dev\nnotqa\n", QaPreprocessor.Resolve(code, qaBuild: false, devBuild: true));
        Assert.Equal("prod\nnotqa\n", QaPreprocessor.Resolve(code, qaBuild: false));
    }

    [Fact]
    public void Release_and_qa_builds_contain_no_dev_code()
    {
        var project = File.ReadAllText(Path.Combine(PluginDir, "EstateKeeper.csproj"));
        Assert.Contains("<ItemGroup Condition=\"'$(Configuration)' != 'Dev'\">", project, StringComparison.Ordinal);
        Assert.Contains("<Compile Remove=\"Dev\\**\" />", project, StringComparison.Ordinal);
        foreach (var (file, code) in QaSources())
        {
            Assert.DoesNotMatch(@"\bDev\.DevMode|DevDataCopy|DEV_BUILD", StripComments(code));
        }
    }
}

/// <summary>
/// Resolves #if / #elif / #else / #endif for QA_BUILD and DEV_BUILD (each optionally negated). Any other condition keeps
/// its code (the conservative choice).
/// </summary>
internal static class QaPreprocessor
{
    public static string Resolve(string code, bool qaBuild, bool devBuild = false)
    {
        bool? Eval(string cond)
        {
            var negate = cond.StartsWith('!');
            var symbol = cond.TrimStart('!').Trim();
            bool? value = symbol switch { "QA_BUILD" => qaBuild, "DEV_BUILD" => devBuild, _ => null };
            return value is null ? null : value.Value != negate;
        }

        var output = new System.Text.StringBuilder();
        var stack = new Stack<(bool Known, bool Active, bool Taken)>();
        bool Active() => stack.All(s => s.Active);
        foreach (var raw in code.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("#if ", StringComparison.Ordinal))
            {
                var value = Eval(line[4..].Trim());
                stack.Push((value is not null, value ?? true, value ?? true));
                continue;
            }

            if (line.StartsWith("#elif ", StringComparison.Ordinal) && stack.Count > 0)
            {
                var top = stack.Pop();
                var value = Eval(line[6..].Trim());
                stack.Push(top.Known && value is not null ? (true, !top.Taken && value.Value, top.Taken || value.Value) : (false, true, true));
                continue;
            }

            if (line.StartsWith("#else", StringComparison.Ordinal) && stack.Count > 0)
            {
                var top = stack.Pop();
                stack.Push((top.Known, !top.Known || !top.Taken, true));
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
