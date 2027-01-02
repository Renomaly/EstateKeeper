using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The player's own lists: making one, and adding to it from a paste or from the search, which finds what is on the list
/// and anything a trip can buy. Lists that nothing is added to have a plain search.
/// </summary>
internal sealed partial class MainWindow
{
    // Whether what a search found to add is showing, and whether the mouse is over it.
    private bool foundOpen;
    private bool foundHovered;

    /// <summary>Something a search found that can be added to the open list.</summary>
    /// <param name="ItemId">The item.</param>
    /// <param name="Icon">Its picture.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Tag">A word after the name.</param>
    /// <param name="Note">A few words at the right.</param>
    private readonly record struct Found(uint ItemId, uint Icon, string Name, string? Tag, string? Note);

    /// <summary>The search over the player's own list, which also adds any item a trip can buy.</summary>
    /// <param name="list">The open list.</param>
    /// <param name="width">How wide the field is, in pixels.</param>
    private void DrawListSearch(DecorProject list, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        if (Lantern.Any)
        {
            LightAct("list-search", at, at + new Vector2(width, ImGui.GetFrameHeight()));
        }

        DrawAddSearch(
            "##buy-search",
            "Add any item, or find one here",
            ref buySearch,
            width,
            text => [.. plugin.Market.Search(text).Take(10).Select(i => new Found(i.ItemId, i.Icon, i.Name, null, PriceNote(i)))],
            "Nothing for sale has that name.",
            "From the market board, a merchant for gil, or an exchange for Poetics, Mathematics, scrips, seals or gemstones.",
            Take);

        void Take(uint itemId)
        {
            // One that is on the list already opens instead: its row says how many.
            var line = plugin.Store.Data.Wishlist.FirstOrDefault(w => w.ProjectId == list.Id && w.ItemId == itemId);
            if (line is null && plugin.Market.Find(itemId) is { } item)
            {
                line = AddLine(list, item, 1, ItemQuality.Any);
                SaveListChange();
            }

            if (line is not null)
            {
                OpenBuyRow(line.Id);
            }
        }
    }

    /// <summary>A search that only leaves rows out, unlike the ones that also add. A cross empties it.</summary>
    /// <param name="list">What DalamudQA calls the list.</param>
    /// <param name="hint">What it says while it's empty.</param>
    /// <param name="text">What was typed.</param>
    /// <param name="width">How wide it is, in pixels.</param>
    /// <returns>Whether Enter was pressed in it.</returns>
    private static bool DrawFindField(string list, string hint, ref string text, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        var side = ImGui.GetFrameHeight();
        ImGui.SetNextItemWidth(width);
        Widgets.SearchField($"##{list}-search", hint, ref text, 80);
        var entered = ImGui.IsItemDeactivated() && (ImGui.IsKeyPressed(ImGuiKey.Enter) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter));
#if TEST_COMMANDS
        Qa.TestHook.Text($"{list}.search", ref text, ref entered, 80);
#endif
        if (text.Length == 0)
        {
            return entered;
        }

        // The cross lies over the field's end.
        ImGui.SetItemAllowOverlap();
        ImGui.SetCursorScreenPos(at + new Vector2(width - side, 0));
        var clear = ImGui.InvisibleButton($"##{list}-search-clear", new Vector2(side, side));
#if TEST_COMMANDS
        Qa.TestHook.Press($"{list}.search-clear", ref clear);
#endif
        if (clear)
        {
            text = string.Empty;
        }

        var ink = ImGui.IsItemHovered() ? Theme.Text : Theme.Muted;
        Widgets.DrawIcon(FontAwesomeIcon.Times, at + new Vector2(width - (side / 2) - (2 * ImGuiHelpers.GlobalScale), side / 2), 13 * ImGuiHelpers.GlobalScale, ImGui.GetColorU32(ink));
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return entered;
    }

    /// <summary>Draws a search over the open list with what it finds to add under it. Enter takes the first.</summary>
    /// <param name="id">The field's id.</param>
    /// <param name="hint">What the empty field says.</param>
    /// <param name="search">What was typed.</param>
    /// <param name="width">How wide the field is, in pixels.</param>
    /// <param name="find">Finds what can be added, at most ten.</param>
    /// <param name="nothing">What to say when there's nothing.</param>
    /// <param name="foot">A note under what was found.</param>
    /// <param name="take">Adds one.</param>
    private void DrawAddSearch(string id, string hint, ref string search, float width, Func<string, IReadOnlyList<Found>> find, string nothing, string? foot, Action<uint> take)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextItemWidth(width);
        var enter = Widgets.SearchField(id, hint, ref search, 80, ImGuiInputTextFlags.EnterReturnsTrue, shorter: "Find or add");
        var active = ImGui.IsItemActive();
#if TEST_COMMANDS
        Qa.TestHook.Text($"{id.TrimStart('#')}.text", ref search, ref enter, 80, ref active);
#endif
        var below = new Vector2(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y + (4 * scale));
        var room = ImGui.GetWindowPos().X + ImGui.GetWindowWidth() - below.X - (18 * scale);
        if (active)
        {
            foundOpen = true;
        }
        else if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !foundHovered)
        {
            foundOpen = false;
        }

        if (search.Trim().Length < 2 || !(foundOpen || enter))
        {
            foundHovered = false;
            return;
        }

        var results = find(search);
        if (enter && results.Count > 0)
        {
            foundOpen = false;
            take(results[0].ItemId);
            return;
        }

        // What it finds floats over the rows, in its own window.
        var wide = Math.Min(room, 560 * scale);
        ImGui.SetNextWindowPos(below);
        ImGui.SetNextWindowSizeConstraints(new Vector2(wide, 0), new Vector2(wide, 440 * scale));
        using var shape = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 12 * scale).Push(ImGuiStyleVar.WindowPadding, new Vector2(12, 10) * scale).Push(ImGuiStyleVar.WindowBorderSize, scale);
        using var colours = ImRaii.PushColor(ImGuiCol.WindowBg, Theme.Surface).Push(ImGuiCol.Border, Theme.Border);
        const ImGuiWindowFlags Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin("##list-search-drop", Flags))
        {
            using var panel = Theme.OnPanel();
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            foundHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
            if (results.Count == 0)
            {
                ImGui.TextColored(Theme.Muted, nothing);
            }

            foreach (var item in results)
            {
                if (DrawItemPickRow($"drop-{item.ItemId}", item.Icon, item.Name, item.Tag, item.Note, Theme.Muted, wide - (24 * scale)))
                {
                    foundOpen = false;
                    take(item.ItemId);
                }
            }

            if (foot is not null)
            {
                ImGui.PushTextWrapPos(wide - (12 * scale));
                Widgets.Note(foot);
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.End();
    }

    // "Materials, from 1,450 gil": what an item found costs, as far as it's known.
    private string PriceNote(MarketCatalog.MarketItem item)
    {
        List<string> words = [item.Category];
        if (plugin.Prices.Book.Aggregated(item.ItemId)?.Cheapest?.Price is { } price)
        {
            words.Add($"from {Figure(price)} gil");
        }
        else if (!item.Marketable && plugin.Sources.GilPrice(item.ItemId) is { } gil)
        {
            words.Add($"{Figure(gil)} gil from a merchant");
        }

        if (plugin.Sources.ReachableCurrencyOffers(item.ItemId).FirstOrDefault() is { } trade)
        {
            words.Add($"{Figure(trade.Each)} {trade.Short}");
        }

        return string.Join(", ", words.Where(w => w.Length > 0));
    }

    private DecorProject NewShoppingList(string name)
    {
        var list = new DecorProject { Name = name, Kind = ListKind.Shopping, CreatedAt = DateTimeOffset.UtcNow };
        plugin.Store.Data.DecorProjects.Insert(0, list);
        plugin.Store.Save();

        // It opens alone. With nothing to plan yet it opens on its items (DalamudQA, 2026-12-18).
        SelectShoppingAlone(ShoppingSource.Of(list));
        ShowShoppingView(0);
        return list;
    }

    /// <summary>Adds the pasted lines to the open list (or a new one), and lists the names that matched no market board item.</summary>
    private void PasteIntoList(DecorProject? into)
    {
        var lines = ShoppingLists.Parse(pastedList);
        if (lines.Count == 0)
        {
            pasteMessage = (into is null ? shoppingOpen : ShoppingSource.Of(into), "Nothing to add: paste one item per line, such as \"3x Hi-Cordial\".");
            return;
        }

        into ??= NewShoppingList("Pasted list");
        var unknown = new List<string>();
        var added = 0;
        foreach (var line in lines)
        {
            if (plugin.Market.FindByName(line.Name) is not { } item)
            {
                unknown.Add(line.Name);
                continue;
            }

            var quality = line.Hq ? ItemQuality.HqOnly : ItemQuality.Any;
            AddLine(into, item, line.Quantity, ItemQualities.For(quality, item.CanBeHq));
            added++;
        }

        // One save for the whole paste: a save writes the data file and its safety copy, so one per line froze the game
        // for about 120 ms on a list of 17 (DalamudQA on PRs 95 and 97).
        if (added > 0)
        {
            SaveListChange();
        }

        pastedList = string.Empty;
        pasteMessage = unknown.Count == 0 ? null
            : (ShoppingSource.Of(into), $"Added {added} of {lines.Count}. Not sold on the market board or by a merchant: {string.Join(", ", unknown.Take(12))}{(unknown.Count > 12 ? $" and {unknown.Count - 12} more" : string.Empty)}.");
    }

    // Adds without saving, for adding several at once; SaveListChange follows.
    private WishlistItem AddLine(DecorProject list, MarketCatalog.MarketItem item, int quantity, ItemQuality quality)
    {
        var line = ShoppingLists.Add(plugin.Store.Data.Wishlist, list.Id, item.ItemId, item.Name, quantity, quality);
        if (item.Unique)
        {
            // A character can only hold one.
            line.Quantity = 1;
        }

        return line;
    }

    private void SaveListChange()
    {
        plugin.Store.Save();
        plugin.Plans.Invalidate();
        plugin.Planner.Invalidate();
    }

    /// <summary>What a pasted list held that nothing sells, until the player has seen it. Only on the list it was pasted into.</summary>
    private void DrawPasteMessage(List<SourceItems> sources)
    {
        if (pasteMessage is not { } message || !sources.Exists(s => s.Source == message.List))
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Dummy(new Vector2(0, 4 * scale));
        Widgets.WrappedText(Theme.Attention, message.Text);
        if (Widgets.LinkText("Got it"))
        {
            pasteMessage = null;
        }

        ImGui.Dummy(new Vector2(0, 8 * scale));
    }
}
