using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// House Hunt's Plan, all on one page (Renomaly approved the Daylight mock-ups, 2026-12-23): what the player is saving for, the
/// gil there is, and how to use a lottery's entries. Each of the three has a file of its own. Every size here is at 100% UI
/// scale.
/// </summary>
internal sealed partial class MainWindow
{
    private SavingPlan saving = SavingPlan.Empty;
    private long savingAt = long.MinValue;
    private readonly Dictionary<Guid, (DateTimeOffset At, int Open, int Expected)> openPlotsCache = [];

    /// <summary>Works the page out again, along with who enters for what.</summary>
    private void RefreshPlan(LotteryState state, DateTimeOffset now)
    {
        RefreshHunt(state, now);
        if (savingAt == huntAt || huntFrom is not { } from)
        {
            return;
        }

        savingAt = huntAt;
        saving = SavingFor(hunt, now);
        RefreshEntries(from, state, now);
    }

    /// <summary>Works out what each goal still needs and the gil there is for it.</summary>
    /// <param name="board">Who enters for which goal, so that a deposit counts for the right one.</param>
    /// <param name="now">The time.</param>
    private SavingPlan SavingFor(HuntBoard board, DateTimeOffset now)
    {
        var store = plugin.Store;
        return SavingPlan.Build(new SavingSources
        {
            Now = now,
            Goals = store.Data.Budgets,
            Characters = store.Characters.All,
            Entries = store.Entries,
            Gil = store.Data.Gil,
            Moves = store.Data.Relocations,
            Keep = plugin.Configuration.ShoppingMinGil,
            Furnishing = goal => HousingGoals.ItemsFor(goal, store.Data.Wishlist).Sum(plugin.WishCost),
            Board = board,
        });
    }

    /// <summary>Draws the page over the window's full width: the goals beside the gil, or above it in a small window, then the entries.</summary>
    private void DrawPlan(DateTimeOffset now, LotteryState state)
    {
        RefreshPlan(state, now);
        var scale = ImGuiHelpers.GlobalScale;
        var window = ImGui.GetWindowSize();
        var top = ImGui.GetCursorPosY() <= ImGui.GetCursorStartPos().Y + 1 ? 0 : ImGui.GetCursorPosY();
        var at = ImGui.GetWindowPos() + new Vector2(0, top);
        var room = new Vector2(window.X, window.Y - top);
        var width = room.X / scale;
        var side = HuntSide(width);

        // The panel that the entries stand on is drawn first, under the page.
        var behind = ImGui.GetWindowDrawList();
        ImGui.PushClipRect(at, at + room, false);
        ImGui.SetCursorScreenPos(at);
        ImGui.SetNextWindowContentSize(new Vector2(room.X - (side * scale), 0));
        using (var content = ImRaii.Child("##plan", room, false))
        {
            if (content)
            {
                using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
                var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                var inner = width - (2 * side);
                float y;
                if (width < 700)
                {
                    y = DrawGoals(pen, side, 10, inner, now, state);
                    y = DrawGilToSpend(pen, side, y, inner, small: true, now);
                }
                else
                {
                    var gap = width >= BesideFrom ? 48 : 32;
                    var goals = MathF.Round((inner - gap) * 1.55f / 2.55f);
                    y = 4 + Math.Max(
                        DrawGoals(pen, side, 18, goals, now, state),
                        DrawGilToSpend(pen, side + goals + gap, 18, inner - goals - gap, small: false, now));
                }

                if (GoesOn("plan's entries"))
                {
                    y = DrawEntries(pen, behind, side, y, inner, small: width < 700, now, state);
                }

                DrawDeleteGoal(now);
                ImGui.SetCursorScreenPos(pen.At(0, y));
                ImGui.Dummy(Vector2.Zero);
                if (ImGui.GetScrollMaxY() <= 0)
                {
                    footView?.Invoke(pen.At(0, y), at + room);
                }
            }
        }

        ImGui.PopClipRect();
    }

    /// <summary>
    /// Gets how many plots that fit a goal take entries now, and how many more are expected in the next lottery, counted
    /// every 30 seconds; null without live data.
    /// </summary>
    private (int Open, int Expected)? OpenPlotsFor(Budget goal, DateTimeOffset now)
    {
        if (openPlotsCache.TryGetValue(goal.Id, out var cached) && now - cached.At < TimeSpan.FromSeconds(30))
        {
            return (cached.Open, cached.Expected);
        }

        var worlds = plugin.Store.Data.LiveWorlds;
        if (worlds.Count == 0)
        {
            return null;
        }

        int open = 0, expected = 0;
        foreach (var plot in worlds.SelectMany(w => w.Plots).Where(p => p.IsLottery && HousingGoals.Wants(goal, p)))
        {
            switch (plugin.Store.Status(plot, now)?.Status)
            {
                case PlotAvailabilityStatus.TakingEntries: open++; break;
                case PlotAvailabilityStatus.ExpectedRelist: expected++; break;
            }
        }

        openPlotsCache[goal.Id] = (now, open, expected);
        return (open, expected);
    }

    /// <summary>Opens Plots on what a goal is after.</summary>
    private void FindPlotsFor(Budget goal)
    {
        HousingGoals.Apply(goal, plugin.Store.Data.PlotFilter);
        plugin.Store.Save();
        Navigate(NavTarget.Open(MainTab.Plots));
    }

    // Has the page worked out again after a goal has changed. What fits it may have changed too.
    private void GoalsChanged()
    {
        openPlotsCache.Clear();
        HuntChanged();
    }
}
