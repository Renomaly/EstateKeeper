using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>Budget tab: gil on hand, housing budgets and the furnishing wishlist.</summary>
internal sealed partial class MainWindow
{
    private Guid? editingBudget;
    private string lineTitle = string.Empty;
    private long lineAmount;
    private string furnitureSearch = string.Empty;
    private string worldSearch = string.Empty;

    private void DrawBudget(DateTimeOffset now)
    {
        DrawGil(now);
        ImGuiHelpers.ScaledDummy(8f);
        DrawBudgets(now);
        ImGuiHelpers.ScaledDummy(8f);
        DrawWishlist(now);
    }

    private void DrawGil(DateTimeOffset now)
    {
        var characters = plugin.Store.Characters.All;
        var gil = plugin.Store.Data.Gil;
        var total = gil.Sum(g => g.Total);
        Widgets.Eyebrow($"Gil · {Gil.Short(total)} across your characters");
        foreach (var character in characters)
        {
            var snapshot = gil.FirstOrDefault(g => g.CharacterId == character.ContentId);
            Widgets.Avatar(character.Name, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, character.Name);
            ImGui.TextColored(Theme.Faint, snapshot is null
                ? "Log in on this character to read its gil"
                : snapshot.RetainerGil is null
                    ? $"Retainers not read yet: open a summoning bell · seen {AlertMessages.Ago(now - snapshot.GilAt)}"
                    : $"{Gil.Short(snapshot.Gil)} carried · {Gil.Short(snapshot.RetainerGil.Value)} on retainers · seen {AlertMessages.Ago(now - snapshot.GilAt)}");
            ImGui.EndGroup();
            var amount = snapshot is null ? "—" : Gil.Full(snapshot.Total);
            Widgets.SameLineRight(ImGui.CalcTextSize(amount).X);
            ImGui.TextColored(Theme.Text, amount);
            ImGuiHelpers.ScaledDummy(2f);
        }
    }

    private void DrawBudgets(DateTimeOffset now)
    {
        var budgets = plugin.Store.Data.Budgets;
        Widgets.Eyebrow("Budgets");
        if (budgets.Count == 0)
        {
            Widgets.Hint("Set a savings goal for a plot. EstateKeeper adds up your gil, deposits sitting in lotteries, permits and your furnishing wishlist.");
        }

        Budget? remove = null;
        foreach (var budget in budgets)
        {
            if (DrawBudgetCard(budget))
            {
                remove = budget;
            }

            ImGuiHelpers.ScaledDummy(4f);
        }

        if (remove is not null)
        {
            budgets.Remove(remove);
            plugin.Store.Save();
        }

        ImGui.TextColored(Theme.Muted, "New budget:");
        foreach (var size in Enum.GetValues<PlotSize>())
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"{size} house##new-{size}"))
            {
                var (_, high) = HousingCosts.PlotPrice(size);
                var budget = new Budget
                {
                    Name = $"{size} house",
                    GoalGil = high,
                    Size = size,
                    Lines = [new BudgetLine { Title = $"{size} construction permit", Amount = HousingCosts.Permit(size) }],
                };
                budgets.Add(budget);
                editingBudget = budget.Id;
                plugin.Store.Save();
            }
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Apartment##new-apartment"))
        {
            budgets.Add(new Budget { Name = "Apartment", GoalGil = HousingCosts.Apartment, IncludeWishlist = false });
            plugin.Store.Save();
        }
    }

    /// <summary>Draws a budget card. Returns true when its remove button was clicked.</summary>
    private bool DrawBudgetCard(Budget budget)
    {
        var status = BudgetMath.Status(budget, plugin.Store.Characters.All, plugin.Store.Data.Gil, plugin.Store.Entries.All, plugin.Store.Data.Wishlist);
        var editing = editingBudget == budget.Id;
        var rows = 4.6f + (status.StaleCharacters > 0 ? 1 : 0) + (editing ? 9.8f + (budget.Lines.Count * 1.3f) : 0);
        var removed = false;

        Widgets.Card($"##budget-{budget.Id}", Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * rows), () =>
        {
            var done = status.Shortfall == 0;
            Widgets.IconTile(FontAwesomeIcon.PiggyBank, done ? Theme.Entry : Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, budget.Name);
            ImGui.TextColored(Theme.Muted, $"{ScopeLabel(budget)} · plan {Gil.Short(status.Needed)}");
            ImGui.EndGroup();

            var editWidth = ImGui.GetFrameHeight() * 2 + ImGui.GetStyle().ItemSpacing.X;
            Widgets.SameLineRight(editWidth);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##edit-{budget.Id}", editing ? FontAwesomeIcon.Check : FontAwesomeIcon.Pen))
            {
                editingBudget = editing ? null : budget.Id;
                plugin.Store.Save();
            }

            ImGui.SameLine();
            if (Widgets.IconButton($"##remove-budget-{budget.Id}", FontAwesomeIcon.TrashAlt))
            {
                removed = true;
            }

            ImGui.PopStyleColor();

            Widgets.ProgressLine(status.Progress, done ? Theme.Entry : Theme.Accent);
            ImGui.TextColored(done ? Theme.Entry : Theme.Text, done
                ? $"Fully covered: {Gil.Short(status.Available)} of {Gil.Short(status.Needed)}"
                : $"{Gil.Short(status.Shortfall)} to go · {Gil.Short(status.Available)} of {Gil.Short(status.Needed)}");
            ImGui.TextColored(Theme.Faint, $"On hand {Gil.Short(status.OnHand)} · in lotteries {Gil.Short(status.InLottery)} · plot {Gil.Short(status.Goal)} · other costs {Gil.Short(status.Planned)}");
            if (status.StaleCharacters > 0)
            {
                ImGui.TextColored(Theme.Results, $"{status.StaleCharacters} character(s) in this budget haven't been seen yet, so their gil isn't counted.");
            }

            if (editing)
            {
                DrawBudgetEditor(budget);
            }
        });

        return removed;
    }

    private static bool IsPermit(BudgetLine line) => line.Title.EndsWith("construction permit", StringComparison.OrdinalIgnoreCase);

    /// <summary>Replaces the budget's construction permit line with the one for <paramref name="size"/>.</summary>
    private static void SetPermit(Budget budget, PlotSize size)
    {
        var index = budget.Lines.FindIndex(IsPermit);
        var permit = new BudgetLine { Title = $"{size} construction permit", Amount = HousingCosts.Permit(size) };
        if (index >= 0)
        {
            budget.Lines[index] = permit;
        }
        else
        {
            budget.Lines.Insert(0, permit);
        }
    }

    private string ScopeLabel(Budget budget) => budget.Scope switch
    {
        BudgetScope.Account => $"Account \"{budget.AccountTag}\"",
        BudgetScope.Character => plugin.Store.Characters.Find(budget.CharacterId)?.Name ?? "One character",
        _ => "All characters",
    };

    private void DrawBudgetEditor(Budget budget)
    {
        ImGuiHelpers.ScaledDummy(4f);
        var changed = false;
        var labelWidth = 110 * ImGuiHelpers.GlobalScale;

        FormLabel("Name", labelWidth);
        ImGui.SetNextItemWidth(-1);
        var name = budget.Name;
        if (ImGui.InputText($"##bname-{budget.Id}", ref name, 40))
        {
            budget.Name = name;
            changed = true;
        }

        // Budgets made before sizes were stored get one from their goal.
        budget.Size ??= budget.GoalGil == HousingCosts.Apartment ? null : HousingCosts.SizeForPrice(budget.GoalGil);

        FormLabel("Buying", labelWidth);
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        var kindLabel = budget.Size is { } currentSize ? $"{currentSize} plot" : budget.GoalGil == HousingCosts.Apartment ? "Apartment" : "Something else";
        if (ImGui.BeginCombo($"##bsize-{budget.Id}", kindLabel))
        {
            foreach (var size in Enum.GetValues<PlotSize>())
            {
                if (ImGui.Selectable($"{size} plot", budget.Size == size))
                {
                    budget.Size = size;
                    budget.GoalGil = HousingCosts.PlotTiers(size)[0];
                    SetPermit(budget, size);
                    changed = true;
                }
            }

            if (ImGui.Selectable("Apartment", budget.Size is null && budget.GoalGil == HousingCosts.Apartment))
            {
                budget.Size = null;
                budget.GoalGil = HousingCosts.Apartment;
                budget.Lines.RemoveAll(IsPermit);
                changed = true;
            }

            ImGui.EndCombo();
        }

        FormLabel(budget.Size is null ? "Price" : "Plot price", labelWidth);
        if (budget.Size is { } plotSize)
        {
            // Plots are only ever listed at one of five prices, so pick one rather than type it.
            ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
            if (ImGui.BeginCombo($"##bgoal-{budget.Id}", Gil.Full(budget.GoalGil)))
            {
                foreach (var tier in HousingCosts.PlotTiers(plotSize))
                {
                    if (ImGui.Selectable(Gil.Full(tier), budget.GoalGil == tier))
                    {
                        budget.GoalGil = tier;
                        changed = true;
                    }
                }

                ImGui.EndCombo();
            }

            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, "plots drop 5% at a time from the top price");
        }
        else
        {
            var goal = budget.GoalGil;
            if (Widgets.GilInput($"gil##bgoal-{budget.Id}", ref goal, 160 * ImGuiHelpers.GlobalScale))
            {
                budget.GoalGil = goal;
                changed = true;
            }
        }

        FormLabel("Whose gil", labelWidth);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo($"##bscope-{budget.Id}", ScopeLabel(budget)))
        {
            if (ImGui.Selectable("All characters", budget.Scope == BudgetScope.Everyone))
            {
                budget.Scope = BudgetScope.Everyone;
                changed = true;
            }

            foreach (var tag in plugin.Store.Characters.All.Select(c => c.AccountTag).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (ImGui.Selectable($"Account \"{tag}\"", budget.Scope == BudgetScope.Account && budget.AccountTag == tag))
                {
                    budget.Scope = BudgetScope.Account;
                    budget.AccountTag = tag;
                    changed = true;
                }
            }

            foreach (var c in plugin.Store.Characters.All)
            {
                if (ImGui.Selectable($"{c.Name}##bc-{c.ContentId}", budget.Scope == BudgetScope.Character && budget.CharacterId == c.ContentId))
                {
                    budget.Scope = BudgetScope.Character;
                    budget.CharacterId = c.ContentId;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        var retainers = budget.IncludeRetainers;
        if (ImGui.Checkbox($"Count retainer gil##br-{budget.Id}", ref retainers))
        {
            budget.IncludeRetainers = retainers;
            changed = true;
        }

        ImGui.SameLine();
        var wishlist = budget.IncludeWishlist;
        if (ImGui.Checkbox($"Include the furnishing wishlist##bw-{budget.Id}", ref wishlist))
        {
            budget.IncludeWishlist = wishlist;
            changed = true;
        }

        BudgetLine? removeLine = null;
        foreach (var line in budget.Lines)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, line.Title);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, Gil.Full(line.Amount));
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##rmline-{line.Id}", FontAwesomeIcon.Times))
            {
                removeLine = line;
            }

            ImGui.PopStyleColor();
        }

        if (removeLine is not null)
        {
            budget.Lines.Remove(removeLine);
            changed = true;
        }

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.45f);
        ImGui.InputTextWithHint($"##lt-{budget.Id}", "Other cost, e.g. exterior walls", ref lineTitle, 50);
        ImGui.SameLine();
        Widgets.GilInput($"gil##la-{budget.Id}", ref lineAmount, 120 * ImGuiHelpers.GlobalScale);
        ImGui.SameLine();
        if (ImGui.SmallButton($"Add cost##ladd-{budget.Id}") && lineTitle.Trim().Length > 0 && lineAmount > 0)
        {
            budget.Lines.Add(new BudgetLine { Title = lineTitle.Trim(), Amount = lineAmount });
            lineTitle = string.Empty;
            lineAmount = 0;
            changed = true;
        }

        if (changed)
        {
            plugin.Store.Save();
        }
    }

    private void DrawWishlist(DateTimeOffset now)
    {
        var wishlist = plugin.Store.Data.Wishlist;
        var remaining = wishlist.Sum(w => w.RemainingCost);
        Widgets.Eyebrow($"Furnishing wishlist · {wishlist.Count} items · {Gil.Short(remaining)} to buy");

        var pickerWidth = (150 * ImGuiHelpers.GlobalScale) + ImGui.CalcTextSize("Fetching prices…").X + (ImGui.GetStyle().FramePadding.X * 2) + (ImGui.GetStyle().ItemSpacing.X * 3) + ImGui.GetFontSize() * 1.2f;
        ImGui.SetNextItemWidth(Math.Max(160 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X - pickerWidth));
        ImGui.InputTextWithHint("##furniture-search", "Search furnishings, e.g. \"oak table\"", ref furnitureSearch, 60);

        var priceWorld = PriceWorld();
        ImGui.SameLine();
        DrawPriceWorldPicker(priceWorld);
        ImGui.SameLine();
        using (ImRaii.Disabled(plugin.Prices.IsFetching || wishlist.Count == 0 || priceWorld.Length == 0))
        {
            if (ImGui.Button(plugin.Prices.IsFetching ? "Fetching prices…" : "Fetch prices"))
            {
                plugin.Prices.Refresh(priceWorld, plugin.Worlds.RegionOf(priceWorld));
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip($"Looks up the lowest market board price on {priceWorld} for each item, and the cheapest on another world in the same region, from Universalis. Only when you click.");
        }

        ImGui.SameLine();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Faint, FontAwesomeIcon.InfoCircle.ToIconString());
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "Prices come from Universalis, which only knows what players running it have seen on market boards.\n" +
                "Listings that nobody has confirmed in the last 3 days are ignored, because they have often sold already.\n" +
                "Click the link icon after the prices to see every listing on Universalis.");
        }

        if (plugin.Prices.Status is { } priceStatus)
        {
            ImGui.TextColored(Theme.Faint, priceStatus);
        }

        if (furnitureSearch.Trim().Length >= 2)
        {
            DrawFurnitureResults();
        }

        ImGuiHelpers.ScaledDummy(4f);
        if (wishlist.Count == 0)
        {
            Widgets.Hint("Search above to add furnishings. Prices can be typed in or fetched from the market board.");
            return;
        }

        var estates = plugin.Store.Estates.All;
        WishlistItem? remove = null;
        foreach (var group in wishlist.OrderBy(w => w.Priority).ThenBy(w => w.Name).GroupBy(w => w.EstateId))
        {
            var target = group.Key is { } id ? estates.FirstOrDefault(e => e.Id == id)?.Label ?? "Removed estate" : "My next house";
            var indoor = group.Where(w => !w.Outdoor).Sum(w => w.Quantity);
            var outdoor = group.Where(w => w.Outdoor).Sum(w => w.Quantity);
            ImGui.TextColored(Theme.Muted, $"{target} · {indoor} indoor, {outdoor} outdoor");
            DrawWishlistColumnTitles(estates);
            foreach (var item in group)
            {
                if (DrawWishlistItem(item, estates))
                {
                    remove = item;
                }
            }

            ImGuiHelpers.ScaledDummy(4f);
        }

        if (remove is not null)
        {
            wishlist.Remove(remove);
            plugin.Store.Save();
        }
    }

    private void DrawFurnitureResults()
    {
        var results = plugin.Furniture.Search(furnitureSearch);
        if (results.Count == 0)
        {
            Widgets.Hint("No furnishings match.");
            return;
        }

        var height = Math.Min(results.Count, 6) * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y) + ImGui.GetStyle().WindowPadding.Y;
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Surface);
        using var list = ImRaii.Child("##furniture-results", new Vector2(-1, height), false);
        ImGui.PopStyleColor();
        if (!list)
        {
            return;
        }

        foreach (var f in results)
        {
            // The whole row is the button: click anywhere on it to add the item.
            var existing = plugin.Store.Data.Wishlist.FirstOrDefault(w => w.ItemId == f.ItemId && w.EstateId is null);
            var start = ImGui.GetCursorScreenPos();
            ImGui.PushStyleColor(ImGuiCol.HeaderHovered, Theme.Surface3);
            ImGui.PushStyleColor(ImGuiCol.HeaderActive, Theme.Surface3);
            var clicked = ImGui.Selectable($"##add-{f.ItemId}", false, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetFrameHeight()));
            ImGui.PopStyleColor(2);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(existing is null ? "Click to add to your wishlist" : "Click to want one more");
            }

            var end = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(start);
            DrawItemIcon(f.Icon);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, f.Name);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, f.Outdoor ? "outdoor" : "indoor");
            if (!f.Marketable)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Results, "can't be bought on the market board");
            }

            if (existing is not null)
            {
                var note = $"on your wishlist × {existing.Quantity}";
                Widgets.SameLineRight(ImGui.CalcTextSize(note).X + (8 * ImGuiHelpers.GlobalScale));
                ImGui.TextColored(Theme.Entry, note);
            }

            ImGui.SetCursorScreenPos(end);

            if (clicked)
            {
                if (existing is not null)
                {
                    existing.Quantity++;
                }
                else
                {
                    plugin.Store.Data.Wishlist.Add(new WishlistItem { ItemId = f.ItemId, Name = f.Name, Outdoor = f.Outdoor });
                }

                plugin.Store.Save();
            }
        }
    }

    /// <summary>Draws a wishlist row. Returns true when its remove button was clicked.</summary>
    private bool DrawWishlistItem(WishlistItem item, IReadOnlyList<Estate> estates)
    {
        var changed = false;
        var icon = plugin.Furniture.Find(item.ItemId)?.Icon ?? 0;
        DrawItemIcon(icon);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(item.Remaining == 0 ? Theme.Faint : Theme.Text, item.Name);
        ImGui.TextColored(Theme.Faint, item.Remaining == 0 ? "All bought" : $"{item.Remaining} to buy");
        var url = $"https://universalis.app/market/{item.ItemId}";
        var elsewhere = item.Elsewhere ?? [];
        var marketable = plugin.Furniture.IsMarketable(item.ItemId);
        var hasHome = item.PriceWorld is not null && item.EstimatedPrice > 0;
        var homeDataCenter = plugin.Worlds.DataCenterOf(item.PriceWorld ?? item.CheckedWorld ?? string.Empty);
        if (!marketable)
        {
            PriceText("can't be bought on the market board", Theme.Faint);
        }
        else if (hasHome)
        {
            PriceText($"{item.PriceWorld} {Gil.Full(item.EstimatedPrice)}", Theme.Text);
        }
        else if (item.CheckedWorld is { } checkedWorld)
        {
            PriceText($"none on {checkedWorld}", Theme.Faint);
            if (elsewhere.Count == 0)
            {
                var region = plugin.Worlds.RegionOf(checkedWorld)?.Replace('-', ' ') ?? "the region";
                PriceText($"none in {region} either", Theme.Faint);
            }
        }

        // With a home price, show the one best alternative; without one, the two cheapest in the region.
        foreach (var other in marketable ? elsewhere.Take(hasHome ? 1 : 2) : [])
        {
            var dataCenter = plugin.Worlds.DataCenterOf(other.World);
            var name = dataCenter.Length > 0 && !dataCenter.Equals(homeDataCenter, StringComparison.OrdinalIgnoreCase) ? $"{other.World} ({dataCenter})" : other.World;
            PriceText($"{name} {Gil.Full(other.Price)}", !hasHome || other.Price < item.EstimatedPrice ? Theme.Entry : Theme.Faint);
        }

        if (marketable && item.ItemId != 0 && (item.PriceWorld is not null || item.CheckedWorld is not null || elsewhere.Count > 0))
        {
            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Accent, FontAwesomeIcon.ExternalLinkAlt.ToIconString());
            }

            LinkBehaviour(url);
        }

        ImGui.EndGroup();

        var (small, priceWidth, forWidth) = WishlistColumns(estates);
        Widgets.SameLineRight(WishlistControlsWidth(estates));

        ImGui.SetNextItemWidth(small);
        var acquired = item.Acquired;
        if (ImGui.InputInt($"##have-{item.Id}", ref acquired, 0))
        {
            item.Acquired = Math.Clamp(acquired, 0, item.Quantity);
            changed = true;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("How many you have");
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(small);
        var quantity = item.Quantity;
        if (ImGui.InputInt($"##want-{item.Id}", ref quantity, 0))
        {
            item.Quantity = Math.Clamp(quantity, 1, 400);
            item.Acquired = Math.Min(item.Acquired, item.Quantity);
            changed = true;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("How many you want");
        }

        ImGui.SameLine();
        var price = item.EstimatedPrice;
        if (Widgets.GilInput($"##price-{item.Id}", ref price, priceWidth))
        {
            item.EstimatedPrice = price;
            item.PriceFetchedAt = null;
            item.PriceWorld = null;
            item.CheckedWorld = null;
            changed = true;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Price each, in gil");
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(forWidth);
        var label = EstateChoice(item.EstateId, estates);
        if (ImGui.BeginCombo($"##for-{item.Id}", label))
        {
            if (ImGui.Selectable("My next house", item.EstateId is null))
            {
                item.EstateId = null;
                changed = true;
            }

            foreach (var estate in estates)
            {
                if (ImGui.Selectable($"{estate.Label}##for-{item.Id}-{estate.Id}", item.EstateId == estate.Id))
                {
                    item.EstateId = estate.Id;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        var priorityIcon = item.Priority switch { WishPriority.High => FontAwesomeIcon.Star, WishPriority.Medium => FontAwesomeIcon.StarHalfAlt, _ => FontAwesomeIcon.Circle };
        if (Widgets.IconButton($"##prio-{item.Id}", priorityIcon))
        {
            item.Priority = (WishPriority)(((int)item.Priority + 1) % 3);
            changed = true;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"Priority: {item.Priority} (click to change)");
        }

        ImGui.SameLine();
        var removed = Widgets.IconButton($"##rm-wish-{item.Id}", FontAwesomeIcon.TrashAlt);
        ImGui.PopStyleColor();

        if (changed)
        {
            plugin.Store.Save();
        }

        ImGuiHelpers.ScaledDummy(2f);
        return removed;
    }

    /// <summary>The chosen price world, or the logged-in character's home world, or the first watched world.</summary>
    private string PriceWorld()
    {
        if (plugin.Configuration.PriceWorld is { Length: > 0 } chosen)
        {
            return chosen;
        }

        var current = Plugin.PlayerState.IsLoaded ? plugin.Store.Characters.Find(Plugin.PlayerState.ContentId) : null;
        return current?.HomeWorldName is { Length: > 0 } home ? home : plugin.Configuration.WatchedWorlds.FirstOrDefault() ?? string.Empty;
    }

    private void DrawPriceWorldPicker(string selected)
    {
        ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
        using var combo = ImRaii.Combo("##price-world", selected.Length > 0 ? selected : "Pick a world", ImGuiComboFlags.HeightLarge);
        if (!combo)
        {
            return;
        }

        // Type to filter by world, data center or region; Enter picks the first match.
        if (ImGui.IsWindowAppearing())
        {
            worldSearch = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        var enter = ImGui.InputTextWithHint("##world-search", "Search worlds", ref worldSearch, 30, ImGuiInputTextFlags.EnterReturnsTrue);
        var search = worldSearch.Trim();

        var current = Plugin.PlayerState.IsLoaded ? plugin.Store.Characters.Find(Plugin.PlayerState.ContentId)?.HomeWorldName : null;
        if (search.Length == 0 && current is { Length: > 0 } && ImGui.Selectable($"Home world ({current})", plugin.Configuration.PriceWorld is null))
        {
            plugin.Configuration.PriceWorld = null;
            plugin.SaveConfiguration();
        }

        // Grouped like the game's world list: region, then data center.
        var groups = plugin.Worlds.Worlds
            .Select(w => (World: w, Region: plugin.Worlds.RegionOf(w.Name)?.Replace('-', ' ') ?? string.Empty))
            .Where(w => search.Length == 0
                || w.World.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || w.World.DataCenter.Contains(search, StringComparison.OrdinalIgnoreCase)
                || w.Region.Contains(search, StringComparison.OrdinalIgnoreCase))
            .GroupBy(w => w.World.DataCenter)
            .OrderBy(g => RegionOrder(plugin.Worlds.RegionOf(g.First().World.Name)))
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No worlds match.");
            return;
        }

        if (enter)
        {
            Pick(groups[0].First().World.Name);
            ImGui.CloseCurrentPopup();
            return;
        }

        foreach (var dataCenter in groups)
        {
            var region = dataCenter.First().Region;
            ImGui.TextColored(Theme.Faint, region.Length == 0 ? dataCenter.Key : $"{dataCenter.Key} ({region})");
            foreach (var (world, _) in dataCenter)
            {
                if (ImGui.Selectable($"   {world.Name}", world.Name == selected && plugin.Configuration.PriceWorld is not null))
                {
                    Pick(world.Name);
                }
            }
        }

        void Pick(string world)
        {
            plugin.Configuration.PriceWorld = world;
            plugin.SaveConfiguration();
        }
    }

    /// <summary>Draws " · text" on the current line.</summary>
    private static void PriceText(string text, Vector4 color)
    {
        ImGui.SameLine(0, 0);
        ImGui.TextColored(Theme.Faint, " · ");
        ImGui.SameLine(0, 0);
        ImGui.TextColored(color, text);
    }

    /// <summary>Makes the last item act like a link: hand cursor, underline, tooltip, opens the page on click.</summary>
    private static void LinkBehaviour(string url)
    {
        if (!ImGui.IsItemHovered())
        {
            return;
        }

        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddLine(new Vector2(min.X, max.Y), max, ImGui.GetColorU32(ImGuiCol.Text));
        ImGui.SetTooltip("Open on Universalis");
        if (ImGui.IsItemClicked())
        {
            Dalamud.Utility.Util.OpenLink(url);
        }
    }

    private static int RegionOrder(string? region) => region switch
    {
        "North-America" => 0,
        "Europe" => 1,
        "Oceania" => 2,
        "Japan" => 3,
        _ => 4,
    };

    private static string EstateChoice(Guid? id, IReadOnlyList<Estate> estates) =>
        id is { } value ? estates.FirstOrDefault(e => e.Id == value)?.Label ?? "Removed" : "Next house";

    /// <summary>Widths of the have, want, price and "for" columns; the last fits its longest choice.</summary>
    private static (float Small, float Price, float For) WishlistColumns(IReadOnlyList<Estate> estates)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var longest = estates.Select(e => e.Label).Append("Next house").Max(l => ImGui.CalcTextSize(l).X);
        var forWidth = Math.Min(longest, 220 * scale) + ImGui.GetFrameHeight() + (ImGui.GetStyle().FramePadding.X * 2) + (4 * scale);
        return (60 * scale, 110 * scale, forWidth);
    }

    private static float WishlistControlsWidth(IReadOnlyList<Estate> estates)
    {
        var (small, price, forWidth) = WishlistColumns(estates);
        return (small * 2) + price + forWidth + (ImGui.GetFrameHeight() * 2) + (ImGui.GetStyle().ItemSpacing.X * 5);
    }

    private static void DrawWishlistColumnTitles(IReadOnlyList<Estate> estates)
    {
        var (small, price, forWidth) = WishlistColumns(estates);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var x = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - WishlistControlsWidth(estates);
        foreach (var (title, width) in new[] { ("Have", small), ("Want", small), ("Price each", price), ("For", forWidth) })
        {
            ImGui.SameLine(x);
            ImGui.TextColored(Theme.Faint, title);
            x += width + spacing;
        }
    }

    private static void DrawItemIcon(uint icon)
    {
        var size = new Vector2(ImGui.GetFrameHeight());
        if (icon == 0)
        {
            ImGui.Dummy(size);
            return;
        }

        var wrap = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty();
        ImGui.Image(wrap.Handle, size);
    }
}
