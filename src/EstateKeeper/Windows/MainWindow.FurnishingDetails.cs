using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// An open row of a project's furnishings: how many it needs and the player has, where those are, where the rest comes
/// from, and what can be done with it. A move or a removal can be undone for a few seconds.
/// </summary>
internal sealed partial class MainWindow
{
    // How many of the places a furnishing is in are named.
    private const int PlacesShown = 6;

    // The furnishing a menu is open for: where to move it, or which of its merchants to show on the map. A row asks, and
    // the page opens it, so the menu outlives the row's own.
    private (Guid Item, bool Asked)? moving;
    private (uint Item, bool Asked)? pickingMerchant;
    private string moveFilter = string.Empty;

    // What was just moved or removed, and how to take that back.
    private (string Text, Action Back, DateTimeOffset Until)? undo;

    private void DrawFurnishingDetails(DecorProject? project, FurnishingRow row, in FurnishingShape shape)
    {
        List<(float Wide, Func<CardPart, float> Draw)> parts =
        [
            (172, p => DrawHowMany(p, row)),
            (190, p => DrawWhereOwned(p, row)),
        ];
        if (row.Have.Missing > 0)
        {
            parts.Add((250, p => DrawWhereToGet(p, project, row)));
        }

        DrawOpenCard("decor", row.Item.Id, row.Icon, shape.Width, shape.Height, shape.Narrow, parts, ActionsOf(row));
    }

    /// <summary>How many the project needs, how many the player has, and the price to be told about.</summary>
    private float DrawHowMany(CardPart part, FurnishingRow row)
    {
        const float Values = 64;
        var scale = ImGuiHelpers.GlobalScale;
        var (item, have) = (row.Item, row.Have);
        var y = part.Name("How many");
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10 * scale, ((26 * scale) - ImGui.GetTextLineHeight()) / 2));
        Field("Want");
        var want = item.Quantity;
        if (Widgets.Stepper("want", ref want, 1, ShoppingLists.MaxQuantity))
        {
            item.Quantity = want;
            SaveListChange();
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("decor.want");
#endif

        // What was seen can't be taken away here; what the player adds counts on top of it, up to what's needed.
        Field("Have");
        var seen = Availability.Seen(have, plugin.Plans.CountingOf(item));
        var own = have.Counted;
        if (Widgets.Stepper("have", ref own, seen, have.Required))
        {
            item.Acquired = own <= seen ? 0 : own - have.AlreadyDyed;
            SaveListChange();
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("decor.have");
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(seen > 0
                ? $"EstateKeeper has seen {Figure(seen)}. If you have more, set how many you have in all."
                : "If you have some that EstateKeeper hasn't seen, set how many.");
        }

        if (plugin.Furniture.IsMarketable(item.ItemId))
        {
            Field("Alert at");
            DrawPriceAlertBox(item, 100 * scale);
        }

        return y;

        void Field(string name)
        {
            part.Pen.Write(plugin.Fonts.Body, part.X, y, 26, Theme.Muted, name);
            ImGui.SetCursorScreenPos(part.Pen.At(part.X + Values, y));
            y += 32;
        }
    }

    /// <summary>Where the player's pieces are: those that count first, then those that don't.</summary>
    private float DrawWhereOwned(CardPart part, FurnishingRow row)
    {
        var have = row.Have;
        var options = plugin.Plans.CountingOf(row.Item);
        var y = part.Name("Where yours are");
        var places = have.Places
            .GroupBy(p => (Words: PlaceOf(p.Location.Stock, p.State), p.State))
            .Select(g => (g.Key.Words, g.Key.State, Pieces: g.Sum(p => p.Location.Count), Seen: g.Max(p => p.Location.Stock.SeenAt), Counts: Availability.Counts(g.Key.State, options)))
            .OrderByDescending(p => p.Counts).ThenBy(p => p.State).ThenByDescending(p => p.Pieces)
            .ToList();
        foreach (var place in places.Take(PlacesShown))
        {
            var ink = !place.Counts ? Theme.Muted
                : place.State == OwnershipState.PlacedHere ? Theme.Good
                : place.State == OwnershipState.NeedsRetrieval ? Theme.Of(Meanings.Away)
                : Theme.Text;
            y = part.Fact(y, place.Words, Figure(place.Pieces), ink, $"Seen {Ago(DateTimeOffset.UtcNow - place.Seen)}.{(place.Counts ? string.Empty : "\nNot counted for this project. Settings, Decorate says what counts.")}");
        }

        if (places.Count > PlacesShown)
        {
            var rest = places.Skip(PlacesShown).ToList();
            y = part.Fact(y, $"{rest.Count} more place{(rest.Count == 1 ? string.Empty : "s")}", Figure(rest.Sum(p => p.Pieces)), Theme.Muted, string.Join('\n', rest.Select(p => $"{p.Words}: {Figure(p.Pieces)}")));
        }

        var typed = have.Counted - Availability.Seen(have, options);
        y = typed > 0 ? part.Fact(y, "Added by you", Figure(typed), tip: "EstateKeeper hasn't seen these.") : y;
        y = have.InFlight > 0 ? part.Fact(y, "Being bought", Figure(have.InFlight), Theme.Shop, "Bought or being bought by the shopping run.") : y;
        y = have.Counts.GetValueOrDefault(OwnershipState.Reserved) is > 0 and var kept ? part.Fact(y, "Kept for other projects", Figure(kept), Theme.Muted) : y;
        if (have.AlreadyDyed > 0)
        {
            y = part.Fact(y, "Dyed already", Figure(have.AlreadyDyed), tip: "Furnishings you own in the right colour need no dye.");
        }

        return have.Counted + have.InFlight + places.Count == 0 ? part.Note(y + 2, "EstateKeeper hasn't seen any yet.") : y;
    }

    private static string PlaceOf(FurnishingStock stock, OwnershipState state) => stock.Place switch
    {
        _ when state == OwnershipState.PlacedHere => "Placed here",
        StockPlace.PlacedIndoors or StockPlace.PlacedOutdoors => $"Placed in {stock.Label}",
        StockPlace.Storeroom => $"In {stock.Label}'s storeroom",
        StockPlace.Bags => state == OwnershipState.AvailableNow ? "In your bags" : $"In {stock.Label}'s bags",
        _ => $"With {stock.Label}",
    };

    /// <summary>What sells the missing pieces, and what one costs there.</summary>
    private float DrawWhereToGet(CardPart part, DecorProject? project, FurnishingRow row)
    {
        var item = row.Item;
        var sources = plugin.Sources;
        var y = part.Name(row.Have.Counted > 0 ? "Where to get the rest" : "Where to get it");
        if (item.ItemId == 0)
        {
            return part.Note(y + 2, "It was added by name, so EstateKeeper doesn't know where it comes from.");
        }

        var from = y;
        if (row.Cheaper && item.PriceDrop is { } drop)
        {
            y = part.Fact(y, $"Market, {drop.World ?? "cheaper now"}", Figure(MarketRun.WithTax(drop.Price)) + Lettering.Coin, Theme.Good, CheaperTip(item));
        }

        if (plugin.Furniture.IsMarketable(item.ItemId))
        {
            // The price in the list is quiet when there's a better one.
            y = item.EstimatedPrice > 0 && item.PriceWorld is { Length: > 0 } world
                ? part.Fact(y, row.Cheaper ? $"In your list, {world}" : $"Market, {world}", Figure(MarketRun.WithTax(item.EstimatedPrice)) + Lettering.Coin, row.Cheaper ? Theme.Muted : null, MarketTip(item))
                : part.Fact(y, "Market board", plugin.Prices.NoListings(item.ItemId), Theme.Muted);
        }

        if (sources.GilPrice(item.ItemId) is { } gil)
        {
            var needed = sources.MerchantLockedBy(item.ItemId);
            var vendors = sources.GilVendors(item.ItemId);
            y = part.Fact(y, SellerOf(vendors), Figure(gil) + Lettering.Coin, needed is null ? null : Theme.Muted, SellersOf(vendors));
            if (needed is not null)
            {
                y = part.Note(y, $"Only {needed.When}.{(needed.Hint is { } hint ? $" {hint}" : string.Empty)}", Theme.Caution);
            }
        }

        if (sources.SpecialCost(item.ItemId) is { } special)
        {
            var vendors = sources.SpecialVendors(item.ItemId);
            y = part.Fact(y, vendors.Count > 0 ? SellerOf(vendors) : "Another shop", special, CurrencyBlue, SellersOf(vendors));
        }

        if (sources.Recipe(item.ItemId) is { } recipe)
        {
            y = part.Fact(y, $"Crafted from {recipe.Ingredients.Count} material{(recipe.Ingredients.Count == 1 ? string.Empty : "s")}", $"{recipe.Job} {recipe.Level}");
        }

        if (y == from)
        {
            // Approved mock-up, 2026-12-21.
            return part.Note(y + 2, "No market board or merchant sells it. It's usually from the Mog Station, an event or a reward. If you get one, set how many you have.");
        }

        return plugin.Planner.OverridesOf(project)?.SkippedItems.Contains(item.ItemId) == true
            ? part.Note(y + 2, "Left out of shopping trips. Tick it in Shopping to buy it on one.")
            : y;
    }

    private static string SellerOf(IReadOnlyList<ItemSources.Vendor> vendors) => vendors.Count switch
    {
        0 => "A merchant",
        1 => vendors[0].Label,
        _ => $"{vendors[0].Label} and {vendors.Count - 1} more",
    };

    // Every merchant with where they stand, for a tooltip.
    private static string? SellersOf(IReadOnlyList<ItemSources.Vendor> vendors)
    {
        const int Most = 8;
        if (vendors.Count == 0)
        {
            return null;
        }

        var lines = vendors.Take(Most).Select(SellerAt);
        return "Sold by\n" + string.Join('\n', vendors.Count > Most ? lines.Append($"and {vendors.Count - Most} more") : lines);
    }

    private static string SellerAt(ItemSources.Vendor vendor) => vendor.Coords.Length > 0 ? $"{vendor.Label} ({vendor.Coords})" : vendor.Label;

    private static string MarketTip(WishlistItem item) =>
        $"The cheapest EstateKeeper knows{(item.PriceWorld is { Length: > 0 } world ? $", on {world}" : string.Empty)}, with the market's 5% tax.{(item.PriceFetchedAt is { } at ? $" Checked {Ago(DateTimeOffset.UtcNow - at)}." : string.Empty)}";

    /// <summary>What can be done with a furnishing, in its menu and under its open row.</summary>
    private List<(string Words, Action Do, bool Deletes)> ActionsOf(FurnishingRow row)
    {
        var item = row.Item;
        List<(string, Action, bool)> actions = [];
        if (row.Cheaper)
        {
            actions.Add(("Use the cheaper price", () => plugin.PriceDrops.UsePrices([item.Id]), false));
        }

        if (row.Have.Missing > 0 && item.ItemId != 0)
        {
            var project = plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == item.ProjectId);
            actions.Add(("Compare prices in Shopping", () => OpenShoppingItem(ShoppingSource.Of(project), item), false));
        }

        if (plugin.Sources.Recipe(item.ItemId) is not null)
        {
            actions.Add(("Crafting details", () => craftItem = item.Id, false));
        }

        if (MerchantsOnMap(item.ItemId) is { Count: > 0 } merchants)
        {
            actions.Add((merchants.Count == 1 ? "Show the merchant on the map" : "Show a merchant on the map", () =>
            {
                if (merchants.Count == 1)
                {
                    FlagVendor(merchants[0]);
                }
                else
                {
                    pickingMerchant = (item.ItemId, true);
                }
            }, false));
        }

        if (plugin.Furniture.IsMarketable(item.ItemId))
        {
            // The link was missed when it was gone (Renomaly, 2026-12-13).
            actions.Add(("Open on Universalis", () => Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{item.ItemId}"), false));
        }

        actions.Add((item.ProjectId is null ? "Move to a project" : "Move to another project", () =>
        {
            moveFilter = string.Empty;
            moving = (item.Id, true);
        }, false));
        actions.Add(("Remove", () => RemoveFurnishing(item), true));
        return actions;
    }

    private List<ItemSources.Vendor> MerchantsOnMap(uint item) =>
        [.. plugin.Sources.GilVendors(item).Concat(plugin.Sources.SpecialVendors(item)).Where(v => v.Map != 0).DistinctBy(SellerAt)];

    /// <summary>The merchants who sell a furnishing, to pick the one to show on the map.</summary>
    private void DrawVendorChoice()
    {
        const string Id = "##decor-merchants";
        if (pickingMerchant is not { } picking)
        {
            return;
        }

        if (picking.Asked)
        {
            pickingMerchant = (picking.Item, false);
            ImGui.OpenPopup(Id);
        }

        using var popup = Widgets.Popup(Id);
        if (!popup)
        {
            pickingMerchant = null;
            return;
        }

        Widgets.GroupName("Show on the map");
        foreach (var merchant in MerchantsOnMap(picking.Item))
        {
            if (ImGui.Selectable(SellerAt(merchant)))
            {
                FlagVendor(merchant);
            }
        }
    }

    /// <summary>Where a furnishing can be moved (Renomaly's mock-up F, 2026-12-19): one plain list.</summary>
    private void DrawMoveChoice()
    {
        const string Id = "##decor-move";
        if (moving is not { } move)
        {
            return;
        }

        if (move.Asked)
        {
            moving = (move.Item, false);
            ImGui.OpenPopup(Id);
        }

        using var popup = Widgets.Popup(Id);
        if (!popup || plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == move.Item) is not { } item)
        {
            moving = null;
            return;
        }

        DrawMoveList(item);
    }

    private void DrawMoveList(WishlistItem item)
    {
        const float Between = 28;
        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        var projects = data.DecorProjects.Where(p => p.Id != item.ProjectId && !p.IsShoppingList).ToList();
        Widgets.GroupName("Move to");
        if (projects.Count > 6)
        {
            ImGui.SetNextItemWidth(230 * scale);
            Widgets.SearchField("##move-filter", "Search projects", ref moveFilter, 60);
        }

        List<(Guid? Id, string Name, string About)> places = [.. projects.Select(p => ((Guid?)p.Id, p.Name, AboutProject(p)))];
        if (item.ProjectId is not null)
        {
            places.Add((null, "Unsorted wishlist", string.Empty));
        }

        places.RemoveAll(p => !p.Name.Contains(moveFilter.Trim(), StringComparison.OrdinalIgnoreCase));
        if (places.Count == 0)
        {
            Widgets.Note(moveFilter.Trim().Length > 0 ? "No project has that name." : "There's no other project yet.");
            return;
        }

        // The names in one column, what each project still misses in another.
        var wide = places.Max(p => ImGui.CalcTextSize(p.Name).X + (p.About.Length > 0 ? (Between * scale) + Widgets.NoteWidth(p.About) : 0));
        foreach (var (id, name, about) in places)
        {
            var start = ImGui.GetCursorPosX();
            if (ImGui.Selectable($"{name}##move-{id}", false, ImGuiSelectableFlags.None, new Vector2(wide, 0)))
            {
                MoveItem(item, id);
            }

            if (about.Length > 0)
            {
                ImGui.SameLine(start + wide - Widgets.NoteWidth(about));
                Widgets.Note(about);
            }
        }

        string AboutProject(DecorProject project)
        {
            var items = DecorProjects.ItemsOf(data.Wishlist, project.Id, data.DecorProjects).ToList();
            return items.Count == 0 ? "empty" : items.Sum(plugin.Plans.LeftAlone) is > 0 and var missing ? $"{Figure(missing)} missing" : "complete";
        }
    }

    /// <summary>Moves a furnishing to a project, or out of all of them.</summary>
    private void MoveItem(WishlistItem item, Guid? project)
    {
        var target = project is null ? null : plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == project);
        var (from, goal) = (item.ProjectId, item.GoalId);
        item.ProjectId = project;
        item.GoalId = target is null ? goal : target.GoalId;
        SaveListChange();
        OfferUndo($"{item.Name} is in {target?.Name ?? "Unsorted wishlist"} now.", () => (item.ProjectId, item.GoalId) = (from, goal));
    }

    private void RemoveFurnishing(WishlistItem item)
    {
        var list = plugin.Store.Data.Wishlist;
        var at = list.IndexOf(item);
        if (at < 0)
        {
            return;
        }

        list.RemoveAt(at);
        SaveListChange();
        OfferUndo($"{item.Name} is removed.", () => list.Insert(Math.Min(at, list.Count), item));
    }

    private void OfferUndo(string text, Action back) => undo = (text, back, DateTimeOffset.UtcNow.AddSeconds(6));

    /// <summary>
    /// What was just done with "Undo" beside it, for a few seconds. It lies over the page's end, so no row moves when it
    /// comes and goes (DalamudQA on PR 55).
    /// </summary>
    private void DrawUndo()
    {
        if (undo is not { } last)
        {
            return;
        }

        if (DateTimeOffset.UtcNow > last.Until)
        {
            undo = null;
            return;
        }

        const float Tall = 38, Side = 14;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var page = ImGui.GetContentRegionAvail().X / scale;
        var back = ImGui.GetCursorScreenPos();
        var measure = new Lettering(ImGui.GetWindowDrawList(), back);
        var link = Widgets.LinkWidth("Undo") / scale;
        var text = measure.Fit(fonts.Body, last.Text, page - (Side * 2) - 18 - link);
        var wide = (Side * 2) + measure.Width(fonts.Body, text) + 18 + link;
        var foot = decorSection == DecorSection.Project && plugin.Configuration.DecorProjectView == 0 ? PageFootHeight : 4;
        var at = new Vector2(ImGui.GetWindowPos().X + ImGui.GetCursorStartPos().X, ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - ((foot + 10 + Tall) * scale));
        ImGui.SetCursorScreenPos(at);
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Surface2))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 12 * scale))
        using (var toast = ImRaii.Child("##decor-undo", new Vector2(wide, Tall) * scale, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (toast)
            {
                var pen = new Lettering(ImGui.GetWindowDrawList(), at);
                var end = pen.Write(fonts.Body, Side, 0, Tall, Theme.Text, text);
                ImGui.SetCursorScreenPos(pen.At(end + 18, (Tall - (ImGui.GetTextLineHeight() / scale)) / 2));
                if (Widgets.LinkText("Undo"))
                {
                    last.Back();
                    undo = null;
                    SaveListChange();
                }

#if QA_BUILD
                Qa.QaProbe.MarkItem("decor.undo");
#endif
            }
        }

        ImGui.SetCursorScreenPos(back);
    }
}
