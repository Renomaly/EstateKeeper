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

    /// <summary>
    /// The source of every plugin file as the QA build sees it, with #if QA_BUILD resolved. GameShopping is left out
    /// because the QA build's project removes it (checked in Qa_build_shopping_run_only_gets_the_simulated_game).
    /// </summary>
    private static Dictionary<string, string> QaSources() =>
        Directory.GetFiles(PluginDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && Path.GetRelativePath(PluginDir, f).Replace('\\', '/') != "Shopping/GameShopping.cs")
            .ToDictionary(f => Path.GetRelativePath(PluginDir, f).Replace('\\', '/'), f => QaPreprocessor.Resolve(File.ReadAllText(f), qaBuild: true));

    /// <summary>The source of every plugin file as the published build sees it (no QA or Dev folders, #if resolved).</summary>
    private static Dictionary<string, string> ReleaseSources() =>
        Directory.GetFiles(PluginDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}Qa{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}Dev{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(f => Path.GetRelativePath(PluginDir, f).Replace('\\', '/'), f => QaPreprocessor.Resolve(File.ReadAllText(f), qaBuild: false));

    private static IEnumerable<string> FilesMatching(Dictionary<string, string> sources, string pattern) =>
        sources.Where(kv => Regex.IsMatch(StripComments(kv.Value), pattern)).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal);

    // The text from an opening bracket to the one that closes it.
    private static string Balanced(string code, int start)
    {
        var (opens, closes) = code[start] == '{' ? ('{', '}') : ('(', ')');
        var depth = 0;
        for (var i = start; i < code.Length; i++)
        {
            depth += code[i] == opens ? 1 : code[i] == closes ? -1 : 0;
            if (depth == 0)
            {
                return code[start..(i + 1)];
            }
        }

        return code[start..];
    }

    private static string StripComments(string code) =>
        Regex.Replace(code, @"//[^\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);

    /// <summary>
    /// The game counts normal and high quality pieces apart, so a count of one alone misses the other. A shopping run
    /// once paused on a high quality purchase it couldn't see (live Dev run, 2026-12-18). Every file that asks for the
    /// normal quality count must also ask for the high quality one.
    /// </summary>
    [Fact]
    public void Every_bag_count_includes_high_quality_pieces()
    {
        var all = Directory.GetFiles(PluginDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        var unpaired = new List<string>();
        foreach (var file in all)
        {
            var code = StripComments(File.ReadAllText(file));
            var normal = Regex.Matches(code, @"GetInventoryItemCount\(\s*[^,()]+\)").Count;
            var high = Regex.Matches(code, @"GetInventoryItemCount\(\s*[^,()]+,\s*true\s*\)").Count;
            if (normal != high)
            {
                unpaired.Add(Path.GetRelativePath(PluginDir, file).Replace('\\', '/'));
            }
        }

        Assert.Empty(unpaired);
    }

    /// <summary>
    /// The game font draws the minus sign U+2212 as "=", so "8.5M - 0.8M" read as "8.5M = 0.8M" in the Shopping planner
    /// (audit F-10, 2026-12-21). Text shown in the game uses a plain "-"; comments may use either.
    /// </summary>
    [Fact]
    public void No_text_uses_the_minus_sign_the_game_font_draws_as_equals()
    {
        var hits = new[] { PluginDir, Path.Combine(RepoRoot(), "src", "EstateKeeper.Core") }
            .SelectMany(dir => Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => Regex.IsMatch(StripComments(File.ReadAllText(f)), @"\u2212|\\u2212", RegexOptions.IgnoreCase))
            .Select(f => Path.GetFileName(f));

        Assert.Empty(hits);
    }

    // Renomaly, 2026-12-24: "Implement these as shared semantic colour tokens and centralised status definitions, rather than
    // assigning colours and wording independently within each window."
    [Fact]
    public void Statuses_get_their_words_and_colours_from_one_place()
    {
        var sources = ReleaseSources();
        // The legend in Settings and Caretaker's "What do the colours mean?" read the meanings out. Nobody else needs them.
        Assert.Equal(["Windows/ConfigWindow.Help.cs", "Windows/MainWindow.AnswersHelp.cs", "Windows/Theme.cs"], FilesMatching(sources, @"\bMeanings\."));

        // The words of a status belong to its definition in EstateKeeper.Core. A window only draws them.
        string[] words =
        [
            "Taking entries", "Unconfirmed", "In this draw", "Expected next cycle", "Expected to take entries", "Opens next cycle",
            "Can't enter", "Can enter", "Affordable", "Goal match", "Low competition", "High demand", "Entry count may be outdated",
            "Result not checked", "Refund to collect", "Refund collected", "No lottery",
        ];
        var typed = new Regex($"\"({string.Join('|', words.Select(Regex.Escape))})\"");
        Assert.Empty(sources.Where(s => typed.IsMatch(StripComments(s.Value))).Select(s => $"{s.Key}: {typed.Match(StripComments(s.Value)).Value}"));
    }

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
        var allowed = new[] { "GatherChillLink.cs", "LifestreamTravel.cs", "NavmeshWalker.cs" };
        Assert.Equal(allowed, FilesMatching(QaSources(), @"GetIpcSubscriber"));

        // The QA build offers only: the answer other EstateKeeper copies read to know it is running, and DalamudQA's
        // test hooks, which no published build has: the read-only snapshot and fixture reload (Phase 3b), and loading
        // a simulated shopping scenario (Phase 3c), which only changes the simulated game, and using this build's own
        // controls without the mouse, which can do nothing a click in this build can't, and working through a recording of
        // the game (phase 4 of testing with the game closed), which reaches nothing but what answers for the game.
        Assert.Equal(new[] { "EntryPoint.cs", "Qa/QaIpc.cs" }, FilesMatching(QaSources(), @"GetIpcProvider"));
        var hooks = StripComments(QaSources()["Qa/QaIpc.cs"]);
        Assert.Equal(5, Regex.Matches(hooks, @"GetIpcProvider").Count);
        Assert.Contains("pi.InternalName + QaCommandDesk.SnapshotSuffix", hooks, StringComparison.Ordinal);
        Assert.Contains("pi.InternalName + ReloadFixturesSuffix", hooks, StringComparison.Ordinal);
        Assert.Contains("pi.InternalName + SimulateShoppingSuffix", hooks, StringComparison.Ordinal);
        Assert.Contains("pi.InternalName + QaCommandDesk.CommandSuffix", hooks, StringComparison.Ordinal);
        Assert.Contains("pi.InternalName + ReplaySuffix", hooks, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Plugin\.|GameBeds|PlantingWindow\b|GardenWatcher|Gardener|FFXIVClientStructs|Dalamud", StripComments(QaSources()["Qa/GardenReplay.cs"]));
        var lifestream = StripComments(QaSources()["LifestreamTravel.cs"]);
        var abort = lifestream[lifestream.IndexOf("public static void Abort()", StringComparison.Ordinal)..];
        Assert.Matches(@"^\s*\{\s*destination = null;\s*return;", abort[abort.IndexOf('{')..]);
    }

    [Fact]
    public void Qa_build_keeps_caretaker_to_itself()
    {
        // The other builds share him with Renomaly's other plugins, through Dalamud (see DalamudWire in shared/Caretaker).
        Assert.Empty(FilesMatching(QaSources(), @"\bDalamudWire\b"));
        Assert.Matches(@"new CaretakerShare\([^;]*, null\);", StripComments(QaSources()["Plugin.cs"]));
        Assert.Equal(["Plugin.cs"], FilesMatching(ReleaseSources(), @"new DalamudWire\("));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Caretakers_windows_are_made_before_he_is(bool qaBuild)
    {
        // Without a wire he reads the names of both windows (CaretakerHost) while he's being made. The QA build stopped
        // loading when the set-up window came after him.
        var plugin = StripComments((qaBuild ? QaSources() : ReleaseSources())["Plugin.cs"]);
        var caretaker = plugin.IndexOf("new CaretakerShare(", StringComparison.Ordinal);
        Assert.True(caretaker > 0);
        Assert.InRange(plugin.IndexOf("mainWindow = new MainWindow(this);", StringComparison.Ordinal), 0, caretaker);
        Assert.InRange(plugin.IndexOf("setup = new SetupWindow(this);", StringComparison.Ordinal), 0, caretaker);
    }

    [Fact]
    public void Automatic_shopping_in_the_qa_build_only_follows_the_simulation()
    {
        // Never the player's settings: on only while a simulated shopping scenario is loaded, and then the run only has
        // the simulated game (Qa_build_shopping_run_only_gets_the_simulated_game).
        var features = StripComments(QaSources()["Features.cs"]);
        Assert.Contains("public static bool AutomaticShopping => Qa.ShoppingSimulation.Active;", features, StringComparison.Ordinal);
        Assert.DoesNotContain("ShoppingAutomation.IsOn", features, StringComparison.Ordinal);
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
        // that asks it to act checks Features.Shopping first. LifestreamTravel.cs names Lifestream's own
        // "ExecuteCommand" IPC; it is covered by the integration tests above.
        const string raw = @"->\s*FireCallback|->\s*InteractWithObject|Telepo\.Instance|ExecuteCommand\b|UseAction|ProcessChatBox|SendChat|RaptureShellModule|SendPurchaseRequestPacket|MoveItemSlot|MoveToEntry|Hotbar\.CancelCast";
        var release = ReleaseSources();
        Assert.Equal(new[] { "Shopping/GameShopping.cs" }, FilesMatching(release, raw).Where(f => f != "LifestreamTravel.cs"));

        // The QA build doesn't compile GameShopping at all, so it has none of those calls (Phase 3c).
        Assert.Equal(Array.Empty<string>(), FilesMatching(QaSources(), raw).Where(f => f != "LifestreamTravel.cs"));

        // Only Plugin creates the game seam, and only to hand it to the shopping run; never in the QA build.
        Assert.Equal(new[] { "Plugin.cs" }, FilesMatching(release, @"new\s+(Shopping\.)?GameShopping\s*\("));
        Assert.Matches(@"new ShoppingRun\(this, new Shopping\.GameShopping\(\), new Shopping\.PluginShoppingHost\(this\), Features\.Shopping\)", StripComments(release["Plugin.cs"]));
        Assert.Empty(FilesMatching(QaSources(), @"\bGameShopping\b"));

        // Every run file that asks the game to act checks the opt-in.
        // The way out of a yard acts for whoever sets it off, so setting it off counts as acting.
        var acts = FilesMatching(QaSources(), @"yard\.Begin\(|game\.(Teleport|Interact|BuyListing|BuyFromShop|FireCallbackInt|CallRetainer|MoveItem|WalkTo|WalkAlong|MoveToFrontGate|ChangeWorldViaLimsa|GoToWard|HousingShard|AethernetTeleport|AdvanceTalk|RequestListings)\(").Where(f => f != "WayOutOfYard.cs").ToList();
        Assert.NotEmpty(acts);
        Assert.All(acts, f => Assert.StartsWith("ShoppingRun", f, StringComparison.Ordinal));
        foreach (var f in acts)
        {
            Assert.Contains("Refused(AutomatedAction.", QaSources()[f], StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A trip inside the ward asks Lifestream for a shard on its way. Every other call forgets where the player is
    /// going, which left the rest of that trip without a Stop button (PR 116 QA, 2026-12-23).
    /// </summary>
    [Fact]
    public void A_trip_inside_the_ward_keeps_its_destination()
    {
        var hop = StripComments(ReleaseSources()["WardHop.cs"]);
        var calls = Regex.Matches(hop, @"LifestreamTravel\.(\w+)\(([^)]*)\)").Select(m => (Name: m.Groups[1].Value, With: m.Groups[2].Value)).ToList();
        Assert.Contains(calls, c => c.Name == "HousingShard");
        Assert.All(calls, c => Assert.True(c.Name is "PlotEntrance" or "Send" || c is ("HousingShard", "hopRow, onTheWay: true"), $"{c.Name}({c.With}) forgets the trip's destination"));
    }

    [Fact]
    public void Qa_build_shopping_run_only_gets_the_simulated_game()
    {
        // DalamudQA Phase 3c: the QA build's run is handed the simulator and nothing else, and its opt-in is on only
        // while a scenario is loaded. GameShopping is removed from the QA build's compile list.
        var qa = QaSources();
        Assert.Equal(new[] { "Plugin.cs" }, FilesMatching(qa, @"new\s+ShoppingRun\s*\("));
        Assert.Matches(@"new ShoppingRun\(this, Qa\.ShoppingSimulation\.Game, new Shopping\.PluginShoppingHost\(this\), Features\.Shopping\)", StripComments(qa["Plugin.cs"]));
        Assert.Matches(@"public static bool AutomaticShopping => Qa\.ShoppingSimulation\.Active;", StripComments(qa["Features.cs"]));
        Assert.Matches(@"public static SimulatedShopping Game \{ get; \} = new\(\(\) => Environment\.TickCount64, Print\);", StripComments(qa["Qa/ShoppingSimulation.cs"]));

        var project = File.ReadAllText(Path.Combine(PluginDir, "EstateKeeper.csproj"));
        Assert.Matches(@"<ItemGroup Condition=""'\$\(Configuration\)' == 'QA'"">\s*<Compile Remove=""Shopping\\GameShopping\.cs"" />", project);

        // The simulator reads nothing from the game: no Plugin services, no game structs, no unsafe code.
        foreach (var file in new[] { "Qa/SimulatedShopping.cs", "Qa/ShoppingScenario.cs" })
        {
            Assert.DoesNotMatch(@"\bPlugin\.|\bunsafe\b|Instance\(\)|FFXIVClientStructs\.FFXIV\.Client\.(UI|Game\.(Control|Object|UI))", StripComments(qa[file]));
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

        // A refused build leaves nothing running behind (DalamudQA, 2026-12-30).
        Assert.Matches(@"catch\s*\{\s*loadWatch\.Dispose\(\);\s*throw;", code[start..]);
    }

    [Fact]
    public void Control_names_for_tests_are_left_out_of_published_builds()
    {
        // The calls sit in #if TEST_COMMANDS and TestHook.cs is in the Qa folder. A [Conditional] attribute isn't enough: it
        // leaves an empty class and the text "QA_BUILD" in the published DLL.
        Assert.True(File.Exists(Path.Combine(PluginDir, "Qa", "TestHook.cs")));
        Assert.NotEmpty(FilesMatching(QaSources(), @"TestHook\.\w+\("));
        Assert.Empty(FilesMatching(ReleaseSources(), @"TestHook|\[Conditional\("));
    }

    [Fact]
    public void A_window_that_sets_its_title_while_drawing_keeps_the_qa_label()
    {
        // The label is put on before the windows draw, so a title set in PreDraw would lose it (first live background run).
        var setters = FilesMatching(QaSources(), @"(?s)void PreDraw\(\)\s*\{(?:(?!\n    \}).)*WindowName = ").ToList();
        Assert.Contains("Windows/ShoppingWindow.cs", setters);
        Assert.Equal(setters, FilesMatching(QaSources(), @"WindowName = [^;]*;\s*Qa\.QaMode\.Mark\(this\);"));
    }

    [Fact]
    public void No_question_takes_every_click_on_the_screen()
    {
        // ImGui's modals do: the game's chat and every other plugin stop answering until they close (Renomaly, 2026-12-25).
        // Windows/Question.cs asks in a window of its own.
        foreach (var (file, source) in QaSources())
        {
            Assert.False(Regex.IsMatch(StripComments(source), @"\b(?:Begin)?PopupModal\b"), $"{file}: use Question.Ask instead of a modal");
        }
    }

    [Fact]
    public void Test_commands_never_reach_links_or_the_clipboard()
    {
        // These act outside the plugin: a browser would open in front of whatever the player is doing, and the
        // clipboard is theirs. No control named for tests may lead to one.
        // What a control does is the first "if" after the hook that asks about the hook's own value.
        const string outside = "OpenLink|OpenOnUniversalis|SetClipboardText";
        var checkedHooks = 0;
        var buttons = 0;
        var lines = 0;
        var actions = 0;
        foreach (var (file, source) in QaSources())
        {
            var code = StripComments(source);
            foreach (Match hook in Regex.Matches(code, @"TestHook\.(?:Press|MenuLine)\((?:[^;]*,\s*)?ref (\w+)[^;]*;"))
            {
                var rest = code[(hook.Index + hook.Length)..];
                rest = rest[..Math.Max(0, rest.IndexOf("\n    }", StringComparison.Ordinal))];
                var asks = Regex.Match(rest, $@"\bif \([^\n]*\b{hook.Groups[1].Value}\b[^\n]*\)\s*\{{");
                if (asks.Success)
                {
                    Assert.False(Regex.IsMatch(Balanced(rest, asks.Index + asks.Length - 1), outside), $"{file}: a control named for tests opens a link or uses the clipboard");
                    checkedHooks++;
                }
            }

            // A window's buttons share one hook (WindowFrame.Draw), so what each one does is checked where it is made.
            foreach (Match button in Regex.Matches(code, @"new WindowFrame\.Button\("))
            {
                Assert.False(Regex.IsMatch(Balanced(code, button.Index + button.Length - 1), outside), $"{file}: a window's button opens a link or uses the clipboard");
                buttons++;
            }

            // So do the lines of a project's menu (ProjectLine), and what can be done with a furnishing (NameAction),
            // which leaves out the one that opens Universalis.
            foreach (Match line in Regex.Matches(code, @"\bif \([^\n]*\bProjectLine\([^\n]*\)\s*\{"))
            {
                Assert.False(Regex.IsMatch(Balanced(code, line.Index + line.Length - 1), outside), $"{file}: a line of the project's menu opens a link or uses the clipboard");
                lines++;
            }

            foreach (Match action in Regex.Matches(code, @"\bactions\.Add\("))
            {
                var does = Balanced(code, action.Index + action.Length - 1);
                Assert.True(!Regex.IsMatch(does, outside) || does.StartsWith("((OnUniversalis,", StringComparison.Ordinal), $"{file}: something tests can do with a furnishing opens a link or uses the clipboard");
                actions++;
            }
        }

        Assert.True(checkedHooks >= 20, $"only {checkedHooks} named controls were checked");
        Assert.True(buttons >= 15, $"only {buttons} window buttons were checked");
        Assert.True(lines >= 10, $"only {lines} lines of the project's menu were checked");
        Assert.True(actions >= 10, $"only {actions} things to do with a furnishing were checked");
        Assert.Matches(@"if \(words != OnUniversalis\)\s*\{\s*Qa\.TestHook\.Press\(", StripComments(QaSources()["Windows/MainWindow.FurnishingDetails.cs"]));
        Assert.DoesNotContain("TestHook", QaSources()["Windows/MainWindow.ListParts.cs"], StringComparison.Ordinal);
    }

    /// <summary>
    /// A test moves Gardening's clock by weeks, so all of it has to go by that one (Renomaly, 2026-12-26). Anything that
    /// asked the computer itself would still be at the day the test began.
    /// </summary>
    [Fact]
    public void All_of_gardening_goes_by_one_clock()
    {
        const string computer = @"\b(DateTime|DateTimeOffset)\.(Utc)?(Now|Today)\b|\bStopwatch\b|\bTimeProvider\b";
        var gardening = new Regex(@"^(Garden\w*|CrossPlans|IGardenHost|Qa/Qa(Garden|World)\w*|Windows/MainWindow\.(Garden\w*|OneGarden|OnePlan|PlanCalendar|PlanDetails|PlanQuestions|PlanToday|Grow\w*|KeepGrowing|Guide\w*|Research\w*|AnswersGardens|AnswersCrops)|Windows/AutomationNotice)\.cs$");
        var sources = QaSources().Where(s => gardening.IsMatch(s.Key)).ToDictionary(s => s.Key, s => s.Value);
        Assert.True(sources.Count >= 25, $"only {sources.Count} files of Gardening were found");
        Assert.Equal(["GardenTime.cs"], FilesMatching(sources, computer));

        var core = Directory.GetFiles(Path.Combine(RepoRoot(), "src", "EstateKeeper.Core", "Gardening"), "*.cs").ToDictionary(f => Path.GetFileName(f)!, File.ReadAllText);
        Assert.NotEmpty(core);
        Assert.Empty(FilesMatching(core, computer));

        // The published build can't move it, and nothing but Gardening asks it.
        Assert.Matches(@"public DateTimeOffset Now => DateTimeOffset\.UtcNow;", ReleaseSources()["GardenTime.cs"]);
        Assert.DoesNotMatch(@"Ahead|MoveOn|PutBack", ReleaseSources()["GardenTime.cs"]);
        var asks = FilesMatching(ReleaseSources(), @"\bGardenTime\b").Where(f => !gardening.IsMatch(f));
        Assert.Equal(["DeadlineNotifier.cs", "Plugin.cs", "Windows/CaretakerHost.cs", "Windows/MainWindow.AnswersAway.cs", "Windows/MainWindow.AnswersHomes.cs", "Windows/MainWindow.AnswersIf.cs", "Windows/MainWindow.AnswersNow.cs", "Windows/MainWindow.AnswersWhy.cs", "Windows/MainWindow.Places.cs", "Windows/MainWindow.cs"], asks);
    }

    /// <summary>
    /// What decides about the homes, the furnishings, the garden, the gil and the day asks for the game's own facts through the
    /// interfaces in Reading, so a test can give others. Only the classes there read the game for it, and only the QA build puts
    /// something else in their place.
    /// </summary>
    [Fact]
    public void What_reads_the_game_for_the_watchers_stays_in_reading()
    {
        string[] watchers = ["EstateTracker.cs", "FurnishingWatcher.cs", "GardenWatcher.cs", "GilWatcher.cs", "HouseworkWatcher.cs"];
        foreach (var build in new[] { ReleaseSources(), QaSources() })
        {
            var deciding = build.Where(s => watchers.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value);
            Assert.Equal(watchers, deciding.Keys.Order(StringComparer.Ordinal));
            Assert.Empty(FilesMatching(deciding, @"\.Instance\(\)|->|\b(HousingManager|InventoryManager|RetainerManager|QuestManager|UIState|AgentModule|AtkUnitBase)\b|Plugin\.(TargetManager|AddonLifecycle|GameGui|SigScanner)\b"));

            // What's in Reading has no opinion: it knows nothing of what EstateKeeper keeps.
            var reading = build.Where(s => s.Key.StartsWith("Reading/", StringComparison.Ordinal)).ToDictionary(s => s.Key, s => s.Value);
            Assert.True(reading.Count >= 9, $"only {reading.Count} files of Reading were found");
            Assert.Empty(FilesMatching(reading, @"\bplugin\b|\bStore\b|\bEstateBook\b|\bGardenSight\b"));
        }

        Assert.Empty(FilesMatching(ReleaseSources(), @"EstateTracker\.Place = "));
        Assert.Equal(["Plugin.cs"], FilesMatching(QaSources(), @"EstateTracker\.Place = "));
    }

    /// <summary>If the pretend world shared its rules with the planner, a mistake in them would look right to every test.</summary>
    [Fact]
    public void The_pretend_world_shares_nothing_with_the_planner_it_tests()
    {
        var dir = Path.Combine(RepoRoot(), "src", "EstateKeeper.QA");
        var world = Directory.GetFiles(dir, "Garden*.cs").ToDictionary(f => Path.GetFileName(f)!, File.ReadAllText);
        Assert.Equal(["GardenBooks.cs", "GardenLuck.cs", "GardenRules.cs", "GardenWorld.cs"], world.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(FilesMatching(world, @"\bCore\b|(?<!GardenRules\.)\b(Crops|CrossTable|Soils|Planter|PlanterKind|Bed|BedLook)\.|global::|Assembly"));
        Assert.DoesNotContain("Reference", File.ReadAllText(Path.Combine(dir, "EstateKeeper.QA.csproj")), StringComparison.Ordinal);

        // The planner doesn't read the world's rules either. Only what stands between the two knows both.
        var both = FilesMatching(QaSources(), @"\bWorld(Look|Reply|PatchKind)\b|\bGarden(World|Rules|Luck|Books)\b").ToList();
        Assert.NotEmpty(both);
        Assert.All(both, f => Assert.StartsWith("Qa/QaWorld", f, StringComparison.Ordinal));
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
            Assert.DoesNotMatch(@"\bQA\.|QaMode|QaProbe|QaIpc|QaCommand|QaWindows|QaState|QaTabName|QaPlaceName|QaOpenPage|QaStage|QaPointer|QaPage|QaDraw|QaFonts|SimulatedNetwork|ActionGate|ShoppingSimulation|SimulatedShopping|ShoppingScenario|QaShopping|QaLottery|QaGarden|QaWorld|GardenWorld|GardenRules|GardenLuck|GardenBooks|QaStanding|QaHome|qaHome|qaSeen|QaPretend|GardenReplay|IBedNotes|SimulateShopping|\bDev\.|DevDataCopy|DevIpc|DevRecord|GardenTap|DevState|RealRunLimit|TestLimit|TestGil|TEST_COMMANDS", StripComments(code));
        }

        var project = File.ReadAllText(Path.Combine(PluginDir, "EstateKeeper.csproj"));
        Assert.Contains("<ItemGroup Condition=\"'$(Configuration)' == 'QA'\">", project, StringComparison.Ordinal);
        Assert.Contains("<Compile Remove=\"Qa\\**\" />", project, StringComparison.Ordinal);

        // Only the QA and Dev groups switch the test commands on, and only Dev takes command files back in.
        var groups = Regex.Matches(project, @"<(PropertyGroup|ItemGroup)( Condition=""([^""]*)"")?>.*?</\1>", RegexOptions.Singleline);
        Assert.Equal(
            ["'$(Configuration)' == 'QA'", "'$(Configuration)' == 'Dev'"],
            groups.Where(g => g.Value.Contains("TEST_COMMANDS", StringComparison.Ordinal)).Select(g => g.Groups[3].Value));
        Assert.Equal("'$(Configuration)' == 'Dev'", Assert.Single(groups, g => g.Value.Contains("Include=\"Qa\\", StringComparison.Ordinal)).Groups[3].Value);
    }

    [Fact]
    public void Dev_build_takes_only_the_command_code_from_the_qa_folder()
    {
        var project = File.ReadAllText(Path.Combine(PluginDir, "EstateKeeper.csproj"));
        var taken = Regex.Match(project, @"<Compile Include=""(Qa\\[^""]*)"" />").Groups[1].Value.Split(';');
        Assert.Equal(["Qa\\QaCommands.cs", "Qa\\QaCommandDesk.cs", "Qa\\QaProbe.cs", "Qa\\QaWindows.cs", "Qa\\TestHook.cs", "Qa\\GardenReplay.cs"], taken);
        foreach (var file in taken)
        {
            Assert.DoesNotMatch(@"Simulat|QaMode\b|HttpClient", StripComments(File.ReadAllText(Path.Combine(PluginDir, file.Replace('\\', '/')))));
        }
    }

    [Fact]
    public void Everything_a_run_pays_for_passes_the_dev_builds_test_limit()
    {
        // The Dev build really buys. A trip or purchase added somewhere else would spend outside the 3,000 gil limit.
        var files = Directory.GetFiles(PluginDir, "ShoppingRun*.cs").ToDictionary(f => Path.GetFileName(f)!, f => StripComments(QaPreprocessor.Resolve(File.ReadAllText(f), qaBuild: false, devBuild: true)));
        Assert.Equal(["ShoppingRun.Trips.cs"], files.Where(f => Regex.IsMatch(f.Value, @"game\.(Teleport|GoToWard|ChangeWorldViaLimsa)\(")).Select(f => f.Key));
        Assert.Equal(3, Regex.Matches(files["ShoppingRun.Trips.cs"], @"if \(TripRefused\([^\n]*\n\s*\{\s*return false;\s*\}\s*return game\.(Teleport|GoToWard|ChangeWorldViaLimsa)\(").Count);
        foreach (var (name, code) in files)
        {
            foreach (Match buy in Regex.Matches(code, @"game\.(BuyListing|BuyFromShop|BuyFromExchange)\("))
            {
                Assert.True(code[Math.Max(0, buy.Index - 900)..buy.Index].Contains("if (Authorise(", StringComparison.Ordinal), $"{name}: {buy.Value} without Authorise");
            }
        }

        Assert.Matches(@"TestLimit\?\.Buy\(price, currency, game\.Gil\)[\s\S]*ledger\.Send\(", files["ShoppingRun.Ledger.cs"]);
    }

    /// <summary>
    /// "I'd rather release gardening to stable when it has all been tested" (Renomaly, 2026-12-28). It ships in every build
    /// now. One that holds it back (AS_STABLE) shows none of it and runs none of it, so each place where Gardening starts by
    /// itself or meets the rest of the plugin asks first.
    /// </summary>
    [Fact]
    public void Gardening_can_be_held_back()
    {
        var code = ReleaseSources().ToDictionary(kv => kv.Key, kv => StripComments(kv.Value));
        Assert.Matches(@"#if AS_STABLE\s+public static bool Gardening => false;\s+#else\s+public static bool Gardening => true;\s+#endif", File.ReadAllText(Path.Combine(PluginDir, "Features.cs")));

        // What runs by itself: reading gardens, the plans and rounds, the button on the game screen, and the shopping lists.
        var plugin = code["Plugin.cs"];
        Assert.Equal(["Plugin.cs"], code.Where(f => Regex.IsMatch(f.Value, @"new GardenWatcher\(")).Select(f => f.Key));
        Assert.Matches(@"gardenWatcher = Features\.Gardening \? new GardenWatcher\(this, new GardenReader\(\), belongings\) : null;", plugin);
        Assert.Matches(@"if \(Features\.Gardening && codeWarmup\.Done\)\s*\{\s*gardenWatcher\?\.Tick\(\);\s*gardens\.Tick\(\);", plugin);
        Assert.Single(Regex.Matches(plugin, @"gardens\.Tick\("));
        Assert.Matches(@"if \(Features\.Gardening\)\s*\{\s*mainWindow\.DrawGardenButton\(\);", plugin);
        Assert.Single(Regex.Matches(plugin, @"DrawGardenButton"));
        Assert.Contains("PlanLists.Settle(Data, Features.Gardening)", code["EstateStore.cs"], StringComparison.Ordinal);

        // What shows: the place and its pages, reminders and the login summary, lines under the homes, and the settings.
        Assert.DoesNotContain(code, f => Regex.IsMatch(f.Value, @"foreach \([^)]* in Places\.All\)|Places\.All\.(Sum|Select)"));
        Assert.Equal(["Plugin.cs", "Windows/MainWindow.Header.cs"], code.Where(f => f.Value.Contains("Configuration.RecentPages", StringComparison.Ordinal)).Select(f => f.Key).Order(StringComparer.Ordinal));
        Assert.Single(Regex.Matches(code["Windows/MainWindow.Header.cs"], @"Configuration\.RecentPages"));
        Assert.Matches(@"if \(!Features\.Gardening && Places\.Of\(page\) == MainPlace\.Gardening\)", code["Windows/MainWindow.cs"]);
        Assert.Matches(@"GardensAt\(DateTimeOffset now\) => !Features\.Gardening \? \[\] :", code["DeadlineNotifier.cs"]);
        Assert.Matches(@"if \(!Features\.Gardening \|\| home\.Garden is not", code["Windows/MainWindow.Garden.cs"]);
        Assert.Matches(@"bool HasGardens => Features\.Gardening && ", code["Windows/ConfigWindow.Notifications.cs"]);

        // Without it a garden has no reminders of its own, so the chore for it is suggested to everyone.
        Assert.Matches(@"Where\(s => !Features\.Gardening \|\| s\.Work != Housework\.Garden \|\|", code["Windows/MainWindow.Chores.cs"]);

        // What Caretaker says and suggests. A reminder for a crop keeps until the player is back in testing.
        Assert.Matches(@"if \(!Features\.Gardening && GardenAsk\.Is\(asked, plugin\.Crops\.Names\)\)", code["Windows/MainWindow.Answers.cs"]);
        Assert.Matches(@"GardeningFaq => gardeningFaq \?\?= Features\.Gardening \? Faq\.Gardening\(plugin\.Crops\.Names\) : \[\];", code["Windows/MainWindow.Answers.cs"]);
        Assert.Matches(@"\.\. Features\.Gardening \? AboutGardens : \[\],", code["Windows/MainWindow.AnswersAround.cs"]);
        Assert.Matches(@"if \(Features\.Gardening && asked\.About is not AskTopic\.Entries\)\s*\{\s*all\.AddRange\(GardenDoings\(now\)\);", code["Windows/MainWindow.AnswersNow.cs"]);
        Assert.Matches(@"steps\.Where\(s => s\.Item1 is not \{ \} page \|\| Plugin\.PlacesShown\.Contains\(Places\.Of\(page\)\)\)", code["Windows/MainWindow.AnswersTour.cs"]);
        Assert.Contains("Features.Gardening ? plugin.Store.Data.Harvests : null", code["Windows/CaretakerHost.cs"], StringComparison.Ordinal);
        Assert.Matches(@"if \(!Features\.Gardening\)\s*\{\s*return AskedState\.Waiting;", code["DeadlineNotifier.cs"]);
    }

    /// <summary>
    /// Automatic gardening is released later than the rest of Gardening (Renomaly, 2026-12-28). So it has its own answer in
    /// Features, which stays "no" in stable whatever the one for Gardening says, and all of it hangs on that.
    /// </summary>
    [Fact]
    public void Automatic_gardening_stays_out_of_stable_by_itself()
    {
        var code = ReleaseSources().ToDictionary(kv => kv.Key, kv => StripComments(kv.Value));
        Assert.Matches(@"#if \(TESTING_FEATURES \|\| QA_BUILD\) && !AS_STABLE\s+public static bool AutomaticGardening => Gardening;\s+#else\s+public static bool AutomaticGardening => false;\s+#endif", File.ReadAllText(Path.Combine(PluginDir, "Features.cs")));

        // Without hands, or with this off, nothing is done and nothing about it is shown.
        Assert.Matches(@"public bool Possible => Features\.AutomaticGardening && Hands is not null;", code["GardenTender.cs"]);
        Assert.Matches(@"public bool On => Possible && ", code["GardenTender.cs"]);
        Assert.Matches(@"if \(!On \|\| Working \|\| work\.Gathering\.Going\)\s*\{\s*return;", code["GardenTender.cs"]);
        Assert.Matches(@"if \(Features\.AutomaticGardening && gardenWatcher is \{ \} beds\)\s*\{\s*Gardener\.Hands = new Core\.Gardening\.BedHands\(", code["Plugin.cs"]);
        Assert.Equal(["Plugin.cs"], code.Where(f => Regex.IsMatch(f.Value, @"new GameBeds\(|Hands = new ")).Select(f => f.Key));
        Assert.Equal(["GardenTender.cs"], code.Where(f => Regex.IsMatch(f.Value, @"new (Core\.Gardening\.)?TendRun\(")).Select(f => f.Key));
        Assert.Matches(@"Features\.AutomaticGardening \? \[typeof\(GameBeds\), typeof\(PlantingWindow\)\]", code["CodeWarmup.cs"]);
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
        const string shared = "#if TEST_COMMANDS\ntest\n#endif\n";
        Assert.Equal("test\n", QaPreprocessor.Resolve(shared, qaBuild: true));
        Assert.Equal("test\n", QaPreprocessor.Resolve(shared, qaBuild: false, devBuild: true));
        Assert.Empty(QaPreprocessor.Resolve(shared, qaBuild: false).Trim());
    }

    [Fact]
    public void Release_and_qa_builds_contain_no_dev_code()
    {
        var project = File.ReadAllText(Path.Combine(PluginDir, "EstateKeeper.csproj"));
        Assert.Contains("<ItemGroup Condition=\"'$(Configuration)' != 'Dev'\">", project, StringComparison.Ordinal);
        Assert.Contains("<Compile Remove=\"Dev\\**\" />", project, StringComparison.Ordinal);
        foreach (var (file, code) in QaSources())
        {
            Assert.DoesNotMatch(@"\bDev\.|DevDataCopy|DevIpc|DevRecord|GardenTap|RealRunLimit|TestLimit|DEV_BUILD", StripComments(code));
        }
    }
}

/// <summary>
/// Resolves #if / #elif / #else / #endif for QA_BUILD, DEV_BUILD and TEST_COMMANDS, which both define (each optionally negated). Any other condition keeps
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
            bool? value = symbol switch { "QA_BUILD" => qaBuild, "DEV_BUILD" => devBuild, "TEST_COMMANDS" => qaBuild || devBuild, _ => null };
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
