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
/// An open row of a project's furnishings: how many it needs and the player has, where they go, what they cost today, and
/// what can be done with them.
/// </summary>
internal sealed partial class MainWindow
{
    // How many of the places a furnishing is in are named.
    private const int PlacesShown = 6;

    /// <summary>Draws the card under an open row.</summary>
    /// <param name="project">The project, or null for the furnishings that aren't in one.</param>
    /// <param name="row">The furnishing.</param>
    /// <param name="width">How wide the row is, at 100% UI scale.</param>
    /// <param name="height">How tall the row is, at 100% UI scale.</param>
    /// <param name="narrow">Whether the window is a small one.</param>
    private void DrawFurnishingDetails(DecorProject? project, FurnishingRow row, float width, float height, bool narrow)
    {
        const float Between = 26, Card = 16, Picture = 104, Floors = 142, Yours = 190, Prices = 250;
        var many = plugin.Furniture.IsMarketable(row.Item.ItemId) ? 154f : 126f;
        List<(float Wide, Func<CardPart, float> Draw)> parts = [(many, p => DrawHowMany(p, project, row))];
        var rest = width + Card - (Card * 2) - Picture - Between - many;
        if (row.Item.Floors is { Count: > 0 })
        {
            parts.Add((Floors, p => DrawWhereItGoes(p, project, row)));
            rest -= Between + Floors;
        }

        // Where the player's own pieces are: beside the prices only where both fit, and "Have" says it too.
        rest -= row.Amount > 0 ? Between + Prices : 0;
        if (row.Have.Places.Count > 0 && (row.Amount == 0 || (!narrow && rest >= Between + Yours)))
        {
            parts.Add((Yours, p => DrawWhereOwned(p, row)));
        }

        if (row.Amount > 0)
        {
            parts.Add((Prices, p => DrawWhereToGet(p, row)));
        }

        DrawOpenCard("decor", row.Item.Id, row.Icon, width, height, narrow, parts, ActionsOf(project, row, menu: false), Between);
    }

    /// <summary>How many the project needs, how many the player has, and the price to be told about.</summary>
    private float DrawHowMany(CardPart part, DecorProject? project, FurnishingRow row)
    {
        var alert = plugin.Furniture.IsMarketable(row.Item.ItemId);
        var values = alert ? 58f : 50f;
        var scale = ImGuiHelpers.GlobalScale;
        var (item, have) = (row.Item, row.Have);
        var y = part.Name("How many");
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10 * scale, ((26 * scale) - ImGui.GetTextLineHeight()) / 2));
        Field("Want");
        var want = item.Quantity;
        var changed = Widgets.Stepper("want", ref want, 1, ShoppingLists.MaxQuantity);
#if TEST_COMMANDS
        Qa.TestHook.Number("decor.want", ref want);
        changed |= want != item.Quantity;
#endif
        if (changed)
        {
            item.Quantity = Math.Clamp(want, 1, ShoppingLists.MaxQuantity);
            KeepWhatItNeeds(project, item.ItemId);
            SaveListChange();
        }

        // What was seen can't be taken away here; what the player adds counts on top of it, up to what's needed.
        Field("Have");
        var seen = have.Seen;
        var own = have.Counted;
        changed = Widgets.Stepper("have", ref own, seen, have.Required);
        var pointed = ImGui.IsItemHovered();
#if TEST_COMMANDS
        Qa.TestHook.Number("decor.have", ref own);
        changed |= own != have.Counted;
#endif
        if (changed)
        {
            own = Math.Clamp(own, seen, have.Required);
            item.Acquired = own <= seen ? 0 : own - have.AlreadyDyed;
            SaveListChange();
        }

        if (pointed)
        {
            var spare = DecorProjects.Surplus(item, plugin.OwnedFurnishings, have.AlreadyDyed);
            var more = have.Counted < have.Required ? "\nIf you have more, set how many you have in all."
                : spare > 0 ? $"\nYou own {Figure(spare)} more than this project needs."
                : string.Empty;
            Widgets.Tooltip(seen == 0 ? "If you have some that EstateKeeper hasn't seen, set how many."
                : $"EstateKeeper has seen {Figure(seen)}: {string.Join(", ", PlacesOf(row).Where(p => p.Counts).Select(p => $"{Figure(p.Pieces)} {LowerFirst(p.Words)}"))}.{more}");
        }

        if (alert)
        {
            Field("Alert at");
            DrawPriceAlertBox(item, 96 * scale);
        }

        return y;

        void Field(string name)
        {
            part.Pen.Write(plugin.Fonts.Body, part.X, y, 26, Theme.Muted, name);
            ImGui.SetCursorScreenPos(part.Pen.At(part.X + values, y));
            y += 32;
        }
    }

    /// <summary>On which floors the layout puts them, and the way to its plan.</summary>
    private float DrawWhereItGoes(CardPart part, DecorProject? project, FurnishingRow row)
    {
        // On a line of its own the figures would stand far from their words.
        part = part with { Width = Math.Min(part.Width, 180) };
        var y = part.Name("Where it goes");
        foreach (var floor in row.Item.Floors!.Where(f => f.Count > 0).OrderByDescending(f => f.Floor))
        {
            y = part.Fact(y, FurnishingRows.NameOf(floor.Floor), Figure(floor.Count));
        }

        if (project is null || plugin.Layouts.Of(project) is null)
        {
            return y;
        }

        ImGui.SetCursorScreenPos(part.Pen.At(part.X, y + 1));
        var clicked = Widgets.LinkText("See the layout", "Shows where they go on a plan of each floor.");
#if TEST_COMMANDS
        Qa.TestHook.Press("decor.layout", ref clicked);
#endif
        if (clicked)
        {
            OpenLayout(project, row.Item.ItemId);
        }

        return y + 24;
    }

    // The places a furnishing is in: those that count first, then those that don't.
    private List<(string Words, OwnershipState State, int Pieces, DateTimeOffset Seen, bool Counts)> PlacesOf(FurnishingRow row)
    {
        var options = plugin.Plans.CountingOf(row.Item);
        return
        [
            .. row.Have.Places
                .GroupBy(p => (Words: p.Words(), p.State))
                .Select(g => (g.Key.Words, g.Key.State, Pieces: g.Sum(p => p.Location.Count), Seen: g.Max(p => p.Location.Stock.SeenAt), Counts: Availability.Counts(g.Key.State, options)))
                .OrderByDescending(p => p.Counts).ThenBy(p => p.State).ThenByDescending(p => p.Pieces),
        ];
    }

    private float DrawWhereOwned(CardPart part, FurnishingRow row)
    {
        var have = row.Have;
        var y = part.Name("Where yours are");
        var places = PlacesOf(row);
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

        y = have.Typed > 0 ? part.Fact(y, "Added by you", Figure(have.Typed), tip: "EstateKeeper hasn't seen these.") : y;
        y = have.InFlight > 0 ? part.Fact(y, "Being bought", Figure(have.InFlight), Theme.Shop, "Bought or being bought by the shopping run.") : y;
        y = have.Reserved > 0 ? part.Fact(y, "Reserved for another project", Figure(have.Reserved), Theme.Caution, "Needs review asks what to do about these.") : y;
        return have.AlreadyDyed > 0 ? part.Fact(y, "Dyed already", Figure(have.AlreadyDyed), tip: "Furnishings you own in the right colour need no dye.") : y;
    }

    /// <summary>
    /// What sells the missing pieces, and what the materials for one cost. White is what the total counts, and quiet what it
    /// doesn't.
    /// </summary>
    private float DrawWhereToGet(CardPart part, FurnishingRow row)
    {
        const int Worlds = 3;
        var item = row.Item;
        var sources = plugin.Sources;
        var buys = row.Way == GetBy.Buy;
        var onBoard = plugin.Furniture.IsMarketable(item.ItemId);
        var market = onBoard && plugin.Prices.LastRegion is { Length: > 0 } region ? plugin.Prices.Book.Market(item.ItemId, region) : null;
        var y = part.Name(!onBoard ? "Where to get it" : market is not null && market.FetchedAt.ToLocalTime().Date == DateTime.Now.Date ? "Cheapest today" : "Cheapest prices");
        if (item.ItemId == 0)
        {
            return part.Note(y + 2, "It was added by name, so EstateKeeper doesn't know where it comes from.");
        }

        if (onBoard)
        {
            // The link was missed when it was gone (Renomaly, 2026-12-13).
            ImGui.SetCursorScreenPos(part.Pen.At(part.X + part.Width - (Widgets.LinkWidth("Universalis") / ImGuiHelpers.GlobalScale), part.Y - 1));
            if (Widgets.LinkText("Universalis", "Opens its page on Universalis in your browser."))
            {
                OpenOnUniversalis(item.ItemId);
            }

#if QA_BUILD
            Qa.QaProbe.MarkItem("decor.universalis");
#endif
        }

        var from = y;
        if (market is { Listings.Count: > 0 })
        {
            var planned = row.Line.Lines.Where(l => l.Kind == SourceKind.Market).SelectMany(l => l.Listings).Select(l => l.World).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var world in market.Listings.GroupBy(l => l.World, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Name: g.Key, Unit: g.Min(l => l.Unit), Pieces: g.Sum(l => l.Quantity)))
                .OrderBy(w => w.Unit).Take(Worlds))
            {
                y = part.Fact(y, $"{world.Name}, {Figure(world.Pieces)} for sale", Figure(MarketRun.WithTax(world.Unit)) + Lettering.Coin, buys && planned.Contains(world.Name) ? Theme.Text : Theme.Muted);
            }
        }
        else if (onBoard && row.Cheaper && item.PriceDrop is { World: { } on } drop)
        {
            y = part.Fact(y, on, Figure(MarketRun.WithTax(drop.Price)) + Lettering.Coin, buys ? Theme.Good : Theme.Muted, CheaperTip(item));
        }
        else if (onBoard)
        {
            y = item.EstimatedPrice > 0 && item.PriceWorld is { Length: > 0 } world
                ? part.Fact(y, world, Figure(MarketRun.WithTax(item.EstimatedPrice)) + Lettering.Coin, buys ? Theme.Text : Theme.Muted, MarketTip(item))
                : part.Fact(y, "Market board", plugin.Prices.NoListings(item.ItemId), Theme.Muted);
        }

        if (sources.GilPrice(item.ItemId) is { } gil)
        {
            var needed = sources.MerchantLockedBy(item.ItemId);
            var vendors = sources.GilVendors(item.ItemId);
            var planned = buys && row.Line.Lines.Any(l => l.Kind == SourceKind.Merchant);
            y = part.Fact(y, SellerOf(vendors), Figure(gil) + Lettering.Coin, planned ? Theme.Text : Theme.Muted, SellersOf(vendors));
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

        if (row.HasRecipe && sources.Recipe(item.ItemId) is { } recipe)
        {
            var words = row.ToCraft is { } made ? $"Materials to craft one: {Figure(made)}{Lettering.Coin}" : "Some materials to craft it have no price yet.";
            var top = y + 2;
            y = part.Note(top, words, row.Way == GetBy.Craft ? Theme.Text : Theme.Muted);
            if (OnRow(part.Pen.At(part.X, top), part.Pen.At(part.X + part.Width, y)))
            {
                Widgets.Tooltip($"{recipe.Job} level {recipe.Level}, from {recipe.Ingredients.Count} material{(recipe.Ingredients.Count == 1 ? string.Empty : "s")}.");
            }
        }

        if (y == from)
        {
            // Approved mock-up, 2026-12-21.
            return part.Note(y + 2, "No market board or merchant sells it. It's usually from the Mog Station, an event or a reward. If you get one, set how many you have.");
        }

        return row.LeftOut ? part.Note(y + 2, "Left out of shopping trips. Tick it in Shopping to buy it on one.") : y;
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

    private static void OpenOnUniversalis(uint itemId) => Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{itemId}");

    // In a menu only. What stands under an open row stays in the game, so tests may press all of it (NameAction).
    private const string OnUniversalis = "Open on Universalis";

#if TEST_COMMANDS
    /// <summary>Names something that can be done with a furnishing or an item, for the tests.</summary>
    /// <param name="list">The list it's in.</param>
    /// <param name="words">What it says.</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    private static void NameAction(string list, string words, ref bool clicked)
    {
        if (words != OnUniversalis)
        {
            Qa.TestHook.Press($"{list}-action.{words}", ref clicked);
        }
    }

    /// <summary>Names a column's heading for the tests. All it does is sort.</summary>
    /// <param name="mark">Its name.</param>
    /// <param name="on">Whether the list is sorted by it.</param>
    /// <param name="clicked">Set to true when a test presses it.</param>
    private static void NameHeading(string mark, bool on, ref bool clicked) => Qa.TestHook.Press(mark, ref clicked, on);
#endif

    /// <summary>What can be done with a furnishing, in its menu or under its open row.</summary>
    /// <param name="project">The project, or null for the furnishings that aren't in one.</param>
    /// <param name="row">The furnishing.</param>
    /// <param name="menu">Whether it's for the menu, which also has what's needed less.</param>
    private List<(string Words, Action Do, bool Deletes)> ActionsOf(DecorProject? project, FurnishingRow row, bool menu)
    {
        var item = row.Item;
        List<(string, Action, bool)> actions = [];
        if (row.HasRecipe)
        {
            actions.Add(("Crafting details", () => craftItem = item.Id, false));
        }

        // Pieces kept for one project don't count for another, until the player says otherwise in Needs review.
        if (item.ItemId != 0)
        {
            var kept = Reservations.Of(plugin.Store.Data.DecorReservations, project?.Id, item.ItemId) > 0;
            if (kept || project is not null)
            {
                actions.Add((kept ? "Stop reserving" : "Reserve for this project", () => Reserve(project, [item], !kept), false));
            }
        }

        actions.Add((project is null ? "Move to a project" : "Move to another project", () =>
        {
            moveFilter = string.Empty;
            moving = (item.Id, true);
        }, false));
        if (row.Amount > 0 && item.ItemId != 0)
        {
            actions.Add(("Compare prices", () => OpenShoppingItem(ShoppingSource.Of(project), item), false));
        }

        if (menu && plugin.Furniture.IsMarketable(item.ItemId))
        {
            actions.Add((OnUniversalis, () => OpenOnUniversalis(item.ItemId), false));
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

        if (menu && row.Cheaper)
        {
            // The price a drop is measured from becomes this one.
            actions.Add(("Alert only below this price", () => plugin.PriceDrops.UsePrices([item.Id]), false));
        }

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
}
