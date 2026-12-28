#if QA_BUILD
using System.Numerics;
using Dalamud.Bindings.ImGui;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>A test that draws with the real ImGui, which ships with Dalamud. Skipped where it isn't there.</summary>
public sealed class DrawnFactAttribute : FactAttribute
{
    public DrawnFactAttribute()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "cimgui.dll" : "cimgui.so")))
        {
            Skip = "Dalamud's cimgui isn't here for this system.";
        }
    }
}

/// <summary>The same, for a test that runs with several values.</summary>
public sealed class DrawnTheoryAttribute : TheoryAttribute
{
    public DrawnTheoryAttribute() => Skip = new DrawnFactAttribute().Skip;
}

/// <summary>Reading windows, the test pointer and the test scale, against real ImGui windows without the game.</summary>
[Collection("ImGui")]
public sealed unsafe class QaStageTests : IDisposable
{
    private static readonly Vector2 Away = new(1200, 700);
    private readonly ImGuiContextPtr context;
    private readonly QaCommands commands = new(() => Environment.TickCount64);
    private Action draw = () => { };
    private int pressed;
    private Vector2 realMouse = Away;

    public QaStageTests()
    {
        context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);
        var io = ImGui.GetIO();
        io.Handle->IniFilename = null;
        io.DisplaySize = new Vector2(1280, 720);
        io.DeltaTime = 1 / 60f;
        io.BackendFlags |= ImGuiBackendFlags.HasMouseCursors; // as Dalamud's does; window edges need it
        io.Fonts.AddFontDefault();
        io.Fonts.Build();
        commands.SetBackground(true);
        QaStage.Fonts = () => [];
        Frame();
    }

    public void Dispose()
    {
        commands.SetBackground(false);
        QaStage.Begin(commands);
        QaStage.End(commands);
        ImGui.DestroyContext(context);
    }

    private void Frame(int times = 1, Action? before = null, Action? after = null)
    {
        for (var i = 0; i < times; i++)
        {
            commands.BeginFrame();
            ImGui.GetIO().AddMousePosEvent(realMouse.X, realMouse.Y); // elsewhere, unless a test moves it
            ImGui.NewFrame();
            before?.Invoke();
            QaStage.Begin(commands);
            draw();
            QaStage.End(commands);
            after?.Invoke();
            ImGui.Render();
        }
    }

    private static void InWindow(string name, Action content, float width = 400, float height = 300)
    {
        ImGui.SetNextWindowPos(new Vector2(100, 100), ImGuiCond.Once);
        ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Once);
        ImGui.Begin(name);
        content();
        ImGui.End();
    }

    private QaPage Read()
    {
        QaStage.Ask();
        Frame(2);
        return QaStage.Page!;
    }

    private string Point(QaCommand command)
    {
        var (seq, refused) = commands.QueuePointer(command);
        Assert.Null(refused);
        Assert.NotEqual(0, seq);
        for (var i = 0; i < 60 && commands.Outcome.ToString()!.Contains("waiting", StringComparison.Ordinal); i++)
        {
            Frame();
        }

        return commands.Outcome.ToString()!;
    }

    // The same click with the real mouse, to compare the test pointer with.
    private void ClickForReal(string words)
    {
        var text = Assert.Single(Read().Text, t => t.T == words);
        realMouse = new Vector2(text.X + (text.W / 2), text.Y + (text.H / 2));
        Frame(3);
        ImGui.GetIO().AddMouseButtonEvent(0, true);
        Frame(2);
        ImGui.GetIO().AddMouseButtonEvent(0, false);
        Frame(2);
        realMouse = Away;
        Frame(2);
    }

    private static void Says(string part, string outcome) => Assert.True(outcome.Contains(part, StringComparison.Ordinal), outcome);

    private static QaCommand On(string op, string? text = null, string id = "") => new(0, op, id, text, false, 0);

    [DrawnFact]
    public void Reads_the_words_on_a_page_and_where_they_are()
    {
        draw = () => InWindow("Title###test-window", () =>
        {
            ImGui.TextUnformatted("About 210 gil with tax");
            ImGui.Button("Review items");
        });

        var page = Read();

        var line = Assert.Single(page.Text, t => t.T == "About 210 gil with tax");
        Assert.Null(line.Cut);
        Assert.False(line.Partly);
        Assert.InRange(line.X, 100, 120);
        Assert.Equal("test-window", page.Windows[line.Win].Name);
        Assert.Contains(page.Text, t => t.T == "Review items");
        Assert.Contains(page.Text, t => t.T == "Title");
    }

    [DrawnFact]
    public void Only_reads_the_plugins_own_windows()
    {
        draw = () => InWindow("Mine", () => ImGui.TextUnformatted("inside"));
        void Other(string name)
        {
            ImGui.SetNextWindowPos(new Vector2(600, 100), ImGuiCond.Once);
            ImGui.Begin(name);
            ImGui.TextUnformatted("someone else's");
            ImGui.End();
        }

        QaStage.Ask();
        Frame(3, () => Other("Before"), () => Other("After"));

        Assert.Contains(QaStage.Page!.Text, t => t.T == "inside");
        Assert.DoesNotContain(QaStage.Page.Text, t => t.T.Contains("someone", StringComparison.Ordinal));
    }

    [DrawnFact]
    public void Says_when_words_are_cut_off_sideways()
    {
        draw = () => InWindow("Narrow", () =>
        {
            ImGui.TextUnformatted("This sentence is much too long for such a narrow window");
            ImGui.Button("A label wider than its button", new Vector2(78, 0));
            ImGui.TextUnformatted("Short");
        }, 160);

        var page = Read();

        Assert.StartsWith("right", Assert.Single(page.Text, t => t.T.StartsWith("This sentence", StringComparison.Ordinal)).Cut, StringComparison.Ordinal);
        Assert.Equal("right", Assert.Single(page.Text, t => t.T.StartsWith("A label", StringComparison.Ordinal)).Cut);
        Assert.Null(Assert.Single(page.Text, t => t.T == "Short").Cut);
    }

    [DrawnFact]
    public void Says_when_a_button_is_outside_altogether()
    {
        var wide = false;
        draw = () => InWindow("Row", () =>
        {
            ImGui.TextUnformatted("First");
            if (wide)
            {
                ImGui.SameLine(300);
                ImGui.Button("Out of sight");
            }
        }, 200);

        Assert.Equal(0, Read().Windows[0].Over);
        wide = true;
        var page = Read();
        Assert.DoesNotContain(page.Text, t => t.T.StartsWith("Out", StringComparison.Ordinal));
        Assert.True(page.Windows[0].Over > 100);
    }

    [DrawnFact]
    public void A_sliver_of_a_letters_blank_rim_is_not_cut_off()
    {
        // As a game typeface does at a window's left edge: its letters' rectangles start a little before the text.
        void Shifted(float by)
        {
            var at = ImGui.GetCursorScreenPos();
            ImGui.PushClipRect(at, at + new Vector2(300, 40), true);
            ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), 26, at - new Vector2(by, 0), 0xFFFFFFFF, "Housing");
            ImGui.PopClipRect();
        }

        var by = 4f;
        draw = () => InWindow("Rims", () => Shifted(by));
        Assert.Null(Assert.Single(Read().Text, t => t.T == "Housing").Cut);
        by = 9;
        Assert.Equal("left", Assert.Single(Read().Text, t => t.T == "Housing").Cut);
    }

    [DrawnFact]
    public void Clicks_the_words_named_while_the_real_mouse_is_elsewhere()
    {
        draw = () => InWindow("Buttons", () =>
        {
            pressed += ImGui.Button("Review items") ? 1 : 0;
            pressed += ImGui.Button("Other") ? 100 : 0;
        });
        Frame(2);

        Says("done", Point(On("click", "Review items")));
        Frame(5);

        Assert.Equal(1, pressed);
        Assert.Equal(new Vector2(1200, 700), ImGui.GetIO().MousePos);
        Assert.False(ImGui.GetIO().Handle->MouseDown_0);
    }

    [DrawnFact]
    public void Refuses_what_a_player_could_not_click()
    {
        draw = () => InWindow("Refusals", () =>
        {
            ImGui.BeginDisabled();
            pressed += ImGui.Button("Greyed out") ? 1 : 0;
            ImGui.EndDisabled();
            ImGui.TextUnformatted("Only text");
            pressed += ImGui.Button("Same##1") ? 1 : 0;
            pressed += ImGui.Button("Same##2") ? 10 : 0;
        });
        Frame(2);

        Says("nothing there takes a click", Point(On("click", "Greyed out")));
        Says("nothing there takes a click", Point(On("click", "Only text")));
        Says("2 places say that", Point(On("click", "Same")));
        Says("dropped", Point(On("click", "Not there")));
        Assert.Equal(0, pressed);

        Says("done", Point(On("click", "Same") with { Nth = 2 }));
        Assert.Equal(10, pressed);
    }

    [DrawnFact]
    public void Refuses_to_click_through_another_window()
    {
        draw = () => InWindow("Behind", () => pressed += ImGui.Button("Covered") ? 1 : 0);
        void Cover()
        {
            ImGui.SetNextWindowPos(new Vector2(90, 90));
            ImGui.SetNextWindowSize(new Vector2(500, 400));
            ImGui.SetNextWindowFocus();
            ImGui.Begin("Someone else's");
            ImGui.End();
        }

        Frame(3, null, Cover);
        commands.QueuePointer(On("click", "Covered"));
        Frame(10, null, Cover);

        Assert.Contains("another window is in front", commands.Outcome.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, pressed);
    }

    [DrawnFact]
    public void Hovering_brings_up_the_tooltip_and_stays_until_told_to_leave()
    {
        draw = () => InWindow("Tips", () =>
        {
            ImGui.Button("Travel");
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("You're already travelling.");
            }
        });
        Frame(2);

        Says("done", Point(On("hover", "Travel")));
        var page = Read();
        var tip = Assert.Single(page.Text, t => t.T == "You're already travelling.");
        Assert.Equal("tooltip", page.Windows[tip.Win].Kind);

        Says("done", Point(On("leave")));
        Assert.DoesNotContain(Read().Text, t => t.T == "You're already travelling.");
    }

    [DrawnFact]
    public void Opens_a_menu_picks_a_line_and_the_menu_closes()
    {
        draw = () => InWindow("Menus", () =>
        {
            if (ImGui.Button("Open menu"))
            {
                ImGui.OpenPopup("menu");
            }

            if (ImGui.BeginPopup("menu"))
            {
                pressed += ImGui.Selectable("Remove") ? 1 : 0;
                ImGui.EndPopup();
            }
        });
        Frame(2);

        Point(On("click", "Open menu"));
        var remove = Assert.Single(Read().Text, t => t.T == "Remove");
        Assert.Equal("popup", QaStage.Page!.Windows[remove.Win].Kind);
        Says("done", Point(On("click", "Remove")));

        Assert.Equal(1, pressed);
        Assert.DoesNotContain(Read().Text, t => t.T == "Remove");
    }

    [DrawnTheory]
    [InlineData("item", false)]
    [InlineData("item", true)]
    [InlineData("row", false)]
    [InlineData("row", true)]
    [InlineData("nothing", false)]
    [InlineData("nothing", true)]
    public void A_right_click_does_what_a_real_one_does(string where, bool real)
    {
        var spot = Vector2.Zero;
        var shows = false;
        draw = () => InWindow("Right", () =>
        {
            if (where == "item")
            {
                pressed += ImGui.Button("Maple Lumber") ? 1 : 0;
            }
            else
            {
                ImGui.TextUnformatted("Maple Lumber");
            }

            var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            spot = (min + max) / 2;
            if (where == "row" && ImGui.IsMouseHoveringRect(min, max) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                ImGui.OpenPopup("menu");
            }

            shows = where == "item" ? ImGui.BeginPopupContextItem("menu") : ImGui.BeginPopup("menu");
            if (shows)
            {
                ImGui.TextUnformatted("Move to");
                ImGui.EndPopup();
            }
        });
        Frame(3);

        if (real)
        {
            realMouse = spot;
            Frame(3);
            ImGui.GetIO().AddMouseButtonEvent(1, true);
            Frame(2);
            ImGui.GetIO().AddMouseButtonEvent(1, false);
            Frame(3);
        }
        else
        {
            Says(where == "nothing" ? "nothing there opens a menu" : "done", Point(On("rightclick", "Maple Lumber")));
            Frame(3);
            Assert.False(ImGui.GetIO().Handle->MouseDown_1);
        }

        Assert.Equal(where != "nothing", shows);
        Assert.Equal(0, pressed);
    }

    [DrawnTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_right_click_while_a_menu_is_open_swaps_it_or_closes_it(bool real)
    {
        var row = 0;
        var shown = 0;
        var spots = new Vector2[3];
        draw = () => InWindow("Rows", () =>
        {
            shown = 0;
            for (var i = 1; i <= 2; i++)
            {
                ImGui.TextUnformatted($"Row {i}");
                var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                spots[i] = (min + max) / 2;
                if (ImGui.IsMouseHoveringRect(min, max) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    row = i;
                    ImGui.OpenPopup("menu");
                }
            }

            ImGui.TextUnformatted("Plain");
            spots[0] = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
            ImGui.SetNextWindowPos(new Vector2(600, 100));
            if (ImGui.BeginPopup("menu"))
            {
                shown = row;
                ImGui.TextUnformatted("Move to");
                ImGui.EndPopup();
            }
        });
        Frame(3);

        void Right(int at, string says)
        {
            if (real)
            {
                realMouse = spots[at];
                Frame(3);
                ImGui.GetIO().AddMouseButtonEvent(1, true);
                Frame(2);
                ImGui.GetIO().AddMouseButtonEvent(1, false);
                Frame(2);
            }
            else
            {
                Says(says, Point(On("rightclick", at == 0 ? "Plain" : $"Row {at}")));
            }

            Frame(3);
        }

        Right(1, "done");
        Assert.Equal(1, shown);
        Right(2, "done");
        Assert.Equal(2, shown);
        Right(0, "only closed it");
        Assert.Equal(0, shown);
        Right(0, "nothing there opens a menu");
        Assert.Equal(0, shown);
    }

    [DrawnFact]
    public void A_click_behind_an_open_menu_only_closes_the_menu()
    {
        var show = false;
        draw = () => InWindow("Menus", () =>
        {
            pressed += ImGui.Button("Behind") ? 1 : 0;
            if (show)
            {
                ImGui.OpenPopup("menu");
                show = false;
            }

            ImGui.SetNextWindowPos(new Vector2(600, 100));
            if (ImGui.BeginPopup("menu"))
            {
                ImGui.Selectable("Remove");
                ImGui.EndPopup();
            }
        });

        foreach (var real in new[] { true, false })
        {
            pressed = 0;
            show = true;
            Frame(3);
            Assert.Contains(Read().Text, t => t.T == "Remove");

            if (real)
            {
                ClickForReal("Behind");
            }
            else
            {
                Says("only closed it", Point(On("click", "Behind")));
            }

            Assert.Equal(0, pressed);
            Assert.DoesNotContain(Read().Text, t => t.T == "Remove");

            // With the menu gone the same click gets there.
            if (real)
            {
                ClickForReal("Behind");
            }
            else
            {
                Says("done", Point(On("click", "Behind")));
            }

            Assert.Equal(1, pressed);
        }
    }

    [DrawnFact]
    public void A_click_in_a_menu_behind_another_closes_only_the_one_in_front()
    {
        var show = false;
        draw = () => InWindow("Menus", () =>
        {
            if (show)
            {
                ImGui.OpenPopup("first");
            }

            ImGui.SetNextWindowPos(new Vector2(600, 100));
            if (ImGui.BeginPopup("first"))
            {
                pressed += ImGui.Selectable("In the first") ? 1 : 0;
                if (show)
                {
                    ImGui.OpenPopup("second");
                }

                ImGui.SetNextWindowPos(new Vector2(600, 300));
                if (ImGui.BeginPopup("second"))
                {
                    ImGui.Selectable("In the second");
                    ImGui.EndPopup();
                }

                ImGui.EndPopup();
            }

            show = false;
        });

        foreach (var real in new[] { true, false })
        {
            show = true;
            Frame(3);
            Assert.Contains(Read().Text, t => t.T == "In the second");

            if (real)
            {
                ClickForReal("In the first");
            }
            else
            {
                Says("only closed it", Point(On("click", "In the first")));
            }

            Assert.Equal(0, pressed);
            var page = Read();
            Assert.DoesNotContain(page.Text, t => t.T == "In the second");
            Assert.Contains(page.Text, t => t.T == "In the first");
        }
    }

    [DrawnFact]
    public void Drags_the_edge_of_a_window()
    {
        var width = 0f;
        draw = () => InWindow("Edges###edges", () => width = ImGui.GetWindowWidth());
        Frame(3);

        Says("done", Point(On("drag") with { Window = "edges", X = -1, Y = 150, Dx = -120 }));
        Frame(2);

        Assert.InRange(width, 275, 285);
    }

    [DrawnFact]
    public void Scrolls_what_is_under_the_pointer()
    {
        draw = () => InWindow("Long###long", () =>
        {
            for (var i = 0; i < 80; i++)
            {
                ImGui.TextUnformatted($"Row {i}");
            }
        });
        Frame(3);

        Assert.DoesNotContain(Read().Text, t => t.T == "Row 40");
        Says("done", Point(On("scroll") with { Window = "long", X = 100, Y = 100, Dy = 600 }));
        Assert.Contains(Read().Text, t => t.T == "Row 40");
        Says("done", Point(On("scroll") with { Window = "long", X = 100, Y = 100, Dy = 9_000 }));
        Frame(2);
        Says("nothing there scrolls", Point(On("scroll") with { Window = "long", X = 100, Y = 100, Dy = 100 }));
    }

    [DrawnFact]
    public void Draws_the_windows_at_the_scale_asked_for_and_nothing_else()
    {
        var mine = (Font: 0f, Scale: 0f, Pad: 0f);
        var other = mine;
        static (float Font, float Scale, float Pad) Look() => (ImGui.GetFontSize(), ImGui.GetIO().FontGlobalScale, ImGui.GetStyle().FramePadding.X);
        draw = () => InWindow("Big", () => mine = Look());
        void Other()
        {
            ImGui.Begin("Other");
            other = Look();
            ImGui.End();
        }

        Assert.Null(QaStage.SetScale(2));
        Frame(2, null, Other);
        Assert.Equal((26f, 2f, 8f), mine);
        Assert.Equal((13f, 1f, 4f), other);
        Assert.Equal(2, Read().Scale);

        Assert.NotNull(QaStage.SetScale(9));
        QaStage.SetScale(null);
        Frame(2, null, Other);
        Assert.Equal((13f, 1f, 4f), mine);
    }

    [DrawnFact]
    public void Turning_background_mode_off_ends_everything()
    {
        draw = () => InWindow("Off", () => pressed += ImGui.Button("Press") ? 1 : 0);
        Frame(2);
        QaStage.SetScale(1.5f);
        commands.QueuePointer(On("click", "Press"));

        commands.SetBackground(false);
        Frame(6);

        Assert.Equal(0, pressed);
        Assert.Null(QaStage.Scale);
        Assert.Contains("dropped", commands.Outcome.ToString(), StringComparison.Ordinal);
        Assert.Equal((0L, "background mode is off"), commands.QueuePointer(On("click", "Press")));
    }
}
#endif
