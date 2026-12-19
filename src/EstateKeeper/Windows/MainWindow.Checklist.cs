using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// A project's Furnishings view as an inventory checklist: what the project requires, what counts as owned, what is
/// still missing (Renomaly approved estatekeeper/decorate-split-concept.png with refinements, 2026-12-16). Prices and
/// shopping choices live in the Shopping Planner; here an item's details say how its missing pieces would be got.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] ChecklistGroupNames = ["Category", "Status", "None"];
    private static readonly string[] ChecklistSortNames = ["Most missing", "Name", "Required"];
    private static readonly string[] ChecklistFilterNames = ["All", "Incomplete", "Partially Owned", "Complete"];
    private static readonly (ChecklistColumn Column, string Name, string Header)[] OptionalColumns =
    [
        (ChecklistColumn.Sources, "Acquisition sources", "Where to get it"),
        (ChecklistColumn.UnitPrice, "Estimated unit price", "Price each"),
        (ChecklistColumn.CostToFinish, "Estimated cost to finish", "Cost to finish"),
        (ChecklistColumn.BestSource, "Recommended source or world", "Best source"),
    ];

    // Per session: which filter is on, the retrieval toggle and which items are open.
    private int checklistFilter;
    private bool checklistRetrieval;
    private bool checklistCheaper;
    private readonly HashSet<Guid> checklistOpen = [];
    private readonly Dictionary<Guid, float> checklistDetailHeight = [];

    /// <summary>The Furnishings checklist's optional columns, saved in <see cref="Configuration.DecorColumns"/>.</summary>
    [Flags]
    private enum ChecklistColumn
    {
        None = 0,
        Sources = 1,
        UnitPrice = 2,
        CostToFinish = 4,
        BestSource = 8,
    }

    /// <summary>Gets the list's breakdown standing alone: what the rail, goals and the checklist count.</summary>
    private ProjectBreakdown ChecklistBreakdown(DecorProject? project, List<WishlistItem> items)
    {
        var skipped = plugin.Planner.OverridesOf(project)?.SkippedItems;
        return ProjectBreakdown.Of(items.Select(i => (plugin.Plans.LineAlone(i), skipped?.Contains(i.ItemId) == true && i.ItemId != 0)));
    }

    /// <summary>"Plan Shopping", the Furnishings view's primary action in the pinned header.</summary>
    private void DrawPlanShoppingButton(DecorProject? project, float right, float y)
    {
        const string Label = "Plan Shopping ›";
        var style = ImGui.GetStyle();
        var width = ImGui.CalcTextSize(Label).X + (style.FramePadding.X * 2) + (8 * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorScreenPos(new Vector2(right - width, y));
        var green = new Vector4(0.19f, 0.60f, 0.40f, 1f);
        ImGui.PushStyleColor(ImGuiCol.Button, green);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, green * new Vector4(1.12f, 1.12f, 1.12f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, green * new Vector4(0.92f, 0.92f, 0.92f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 1f, 1f, 1f));
        if (ImGui.Button($"{Label}##plan-shopping", new Vector2(width, 0)))
        {
            OpenShoppingPlanner(project?.Id);
        }

        ImGui.PopStyleColor(4);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Opens the Shopping Planner: how to get the missing pieces, which of them a run can buy, and where.");
        }
    }

    /// <summary>
    /// "346 missing · 283 owned (42 to retrieve) · 629 required", the estimate with its warnings, and the progress bar.
    /// </summary>
    private void DrawChecklistSummary(ProjectBreakdown b, long estimate, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 16 * scale;

        // Each part carries on along the line while it fits, else starts a new one.
        void Next(string text)
        {
            ImGui.SameLine(0, gap);
            if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(text).X)
            {
                ImGui.NewLine();
            }
        }

        if (b.Missing == 0 && b.InFlight == 0)
        {
            ImGui.TextColored(Theme.Entry, "Everything's in");
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, $"all {b.Required:N0} required pieces are owned");
        }
        else
        {
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(Theme.Text, $"{b.Missing:N0}");
            }

            var baseline = ImGui.GetItemRectMax().Y - ImGui.GetTextLineHeight() - (2 * scale);
            ImGui.SameLine(0, 5 * scale);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, baseline));
            ImGui.TextColored(Theme.Muted, "missing");
            var owned = b.ToRetrieve.Pieces > 0 ? $"{b.Owned:N0} owned ({b.ToRetrieve.Pieces:N0} to retrieve)" : $"{b.Owned:N0} owned";
            Next(owned);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, Math.Max(ImGui.GetCursorScreenPos().Y, baseline)));
            ImGui.TextColored(Theme.Text, owned);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Pieces that count towards this project. Pieces with a retainer or in a storeroom count too, but need fetching before you place them.");
            }

            var required = $"{b.Required:N0} required";
            Next(required);
            ImGui.TextColored(Theme.Text, required);
            if (b.InFlight > 0)
            {
                var flight = $"{b.InFlight:N0} being bought";
                Next(flight);
                ImGui.TextColored(Theme.Entry, flight);
            }
        }

        // The estimate, with what makes it incomplete or old. The Refresh control lives in the Shopping Planner.
        if (b.Missing > 0)
        {
            // The project's own figure, the same as its card in the list (Renomaly, 2026-12-16).
            var estimateText = estimate > 0 ? $"About {Gil.Short(estimate)} gil to finish" : "No gil estimate yet";
            var warnings = new List<string>();
            if (b.Unpriced > 0)
            {
                warnings.Add($"{b.Unpriced} unpriced");
            }

            if (view.PricesFrom is { } from && DateTimeOffset.UtcNow - from > TimeSpan.FromDays(1))
            {
                warnings.Add("prices over a day old");
            }

            var warning = warnings.Count > 0 ? " · " + string.Join(" · ", warnings) : string.Empty;
            var width = ImGui.CalcTextSize(estimateText + warning).X;
            ImGui.SameLine();
            var room = ImGui.GetContentRegionAvail().X;
            if (room < width)
            {
                ImGui.NewLine();
            }
            else
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + room - width);
            }

            ImGui.TextColored(Theme.Muted, estimateText);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Every missing piece that has a gil price, at the cheapest price EstateKeeper knows, tax included. Pieces you craft or buy with special currency aren't in it. The Shopping Planner shows what a run would cost. Refresh prices there.");
            }

            if (warning.Length > 0)
            {
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Caution, warning);
            }
        }

        var fraction = b.Required > 0 ? (float)b.Owned / b.Required : 1f;
        var percent = $"{Math.Floor(fraction * 100):0}%";
        var barWidth = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(percent).X - (8 * scale);
        var at = ImGui.GetCursorScreenPos() + new Vector2(0, (ImGui.GetTextLineHeight() / 2) - (2.5f * scale));
        var draw = ImGui.GetWindowDrawList();
        var thick = 5 * scale;
        draw.AddRectFilled(at, at + new Vector2(barWidth, thick), ImGui.GetColorU32(Theme.Surface3), thick / 2);
        if (fraction > 0)
        {
            draw.AddRectFilled(at, at + new Vector2(barWidth * Math.Clamp(fraction, 0, 1), thick), ImGui.GetColorU32(Theme.Entry), thick / 2);
        }

        ImGui.Dummy(new Vector2(barWidth, ImGui.GetTextLineHeight()));
        ImGui.SameLine(0, 8 * scale);
        ImGui.TextColored(Theme.Entry, percent);
        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>A filter chip with its item-type count. Returns true when clicked.</summary>
    private static bool FilterChip(string id, string label, int count, bool on, Vector4? colour = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var number = count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        var padX = 10 * scale;
        var gap = 5 * scale;
        var high = ImGui.GetFrameHeight();
        var wide = ImGui.CalcTextSize(label).X + gap + ImGui.CalcTextSize(number).X + (padX * 2);
        ImGui.SameLine(0, 6 * scale);
        if (ImGui.GetContentRegionAvail().X < wide)
        {
            ImGui.NewLine();
        }

        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(wide, high));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var tint = colour ?? Theme.Accent;
        var fill = on ? Theme.WithAlpha(tint, 0.18f) : hovered ? Theme.Surface3 : Theme.Surface2;
        draw.AddRectFilled(at, at + new Vector2(wide, high), ImGui.GetColorU32(fill), high / 2);
        if (on)
        {
            draw.AddRect(at, at + new Vector2(wide, high), ImGui.GetColorU32(tint), high / 2);
        }

        var y = at.Y + ((high - ImGui.GetTextLineHeight()) / 2);
        draw.AddText(new Vector2(at.X + padX, y), ImGui.GetColorU32(on ? Theme.Text : Theme.Muted), label);
        draw.AddText(new Vector2(at.X + padX + ImGui.CalcTextSize(label).X + gap, y), ImGui.GetColorU32(Theme.Faint), number);
        return clicked;
    }

    private static bool PassesFilter(int filter, ItemAvailability a) => filter switch
    {
        1 => a.Missing > 0,
        2 => ProjectBreakdown.StatusOf(a) == ChecklistStatus.PartiallyOwned,
        3 => ProjectBreakdown.StatusOf(a) == ChecklistStatus.Complete,
        _ => true,
    };

    private static (string Text, Vector4 Colour) StatusText(ItemAvailability a) => ProjectBreakdown.StatusOf(a) switch
    {
        ChecklistStatus.Complete => ("Complete", Theme.Entry),
        ChecklistStatus.PartiallyOwned => ("Partially owned", Theme.Accent),
        _ => ("Missing", Theme.Muted),
    };

    /// <summary>The filters, toolbar, table and item details.</summary>
    private void DrawChecklist(DecorProject? project, List<WishlistItem> items, Dictionary<uint, int> owned, ProjectBreakdown b)
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var skipped = plugin.Planner.OverridesOf(project)?.SkippedItems.ToHashSet() ?? [];

        // Filters: item types, not pieces (Renomaly, 2026-12-16). Requires retrieval is a separate toggle, as it overlaps the others.
        var counts = new[]
        {
            b.Items,
            b.Statuses[ChecklistStatus.Missing] + b.Statuses[ChecklistStatus.PartiallyOwned],
            b.Statuses[ChecklistStatus.PartiallyOwned],
            b.Statuses[ChecklistStatus.Complete],
        };
        ImGui.Dummy(Vector2.Zero);
        for (var i = 0; i < ChecklistFilterNames.Length; i++)
        {
            if (FilterChip($"##checklist-filter-{i}", ChecklistFilterNames[i], counts[i], checklistFilter == i))
            {
                checklistFilter = i;
            }
        }

        if (b.ToRetrieve.Items > 0 || checklistRetrieval)
        {
            if (FilterChip("##checklist-retrieval", "Requires Retrieval", b.ToRetrieve.Items, checklistRetrieval, Theme.Caution))
            {
                checklistRetrieval = !checklistRetrieval;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Show only items with pieces that count as owned but sit with a retainer or in a storeroom. Works with the other filters.");
            }
        }

        // Price drop alerts' "Show them" lands here (Renomaly, 2026-12-18). Like Requires Retrieval, it works with the others.
        var cheaper = items.Count(IsCheaperNow);
        if (cheaper > 0 || checklistCheaper)
        {
            if (FilterChip("##checklist-cheaper", "Cheaper now", cheaper, checklistCheaper, Theme.Good))
            {
                checklistCheaper = !checklistCheaper;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Show only items that are cheaper on the market board than the price in your list.");
            }
        }

        // Search, Group by, Sort by and Columns on one line, wrapping when narrow.
        ImGuiHelpers.ScaledDummy(1f);
        ImGui.SetNextItemWidth(Math.Clamp(ImGui.GetContentRegionAvail().X * 0.3f, 110 * scale, 220 * scale));
        ImGui.InputTextWithHint("##decor-item-search", "Search items", ref decorItemSearch, 60);
        void Combo(string label, string id, string[] names, int value, Action<int> set, float width)
        {
            var needed = ImGui.CalcTextSize(label).X + width + (20 * scale);
            ImGui.SameLine(0, 14 * scale);
            if (ImGui.GetContentRegionAvail().X < needed)
            {
                ImGui.NewLine();
            }

            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Faint, label);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(width);
            using var combo = ImRaii.Combo(id, names[value]);
            if (!combo)
            {
                return;
            }

            for (var i = 0; i < names.Length; i++)
            {
                if (ImGui.Selectable(names[i], i == value))
                {
                    set(i);
                    plugin.SaveConfiguration();
                }
            }
        }

        var groupBy = Math.Clamp(config.DecorGrouping, 0, ChecklistGroupNames.Length - 1);
        var sortBy = Math.Clamp(config.DecorChecklistSort, 0, ChecklistSortNames.Length - 1);
        Combo("Group by", "##decor-group", ChecklistGroupNames, groupBy, v => config.DecorGrouping = v, 110 * scale);
        Combo("Sort by", "##decor-sort", ChecklistSortNames, sortBy, v => config.DecorChecklistSort = v, 120 * scale);

        var columns = (ChecklistColumn)config.DecorColumns;
        var columnsLabel = columns == ChecklistColumn.None ? "Columns" : $"Columns · {OptionalColumns.Count(c => columns.HasFlag(c.Column))}";
        var buttonWidth = ImGui.CalcTextSize(columnsLabel).X + (ImGui.GetStyle().FramePadding.X * 2);
        Widgets.SameLineRight(buttonWidth);
        if (ImGui.Button($"{columnsLabel}###checklist-columns"))
        {
            ImGui.OpenPopup("##checklist-columns-popup");
        }

        using (var popup = ImRaii.Popup("##checklist-columns-popup"))
        {
            if (popup)
            {
                ImGui.TextColored(Theme.Faint, "Extra columns");
                foreach (var (column, name, _) in OptionalColumns)
                {
                    var on = columns.HasFlag(column);
                    if (ImGui.Checkbox(name, ref on))
                    {
                        columns = on ? columns | column : columns & ~column;
                        config.DecorColumns = (int)columns;
                        plugin.SaveConfiguration();
                    }
                }
            }
        }

        // The rows: filtered, searched, grouped, sorted. Lines come from the shared plan cache, so nothing here re-plans.
        var query = decorItemSearch.Trim();
        var rows = items
            .Select(i => (Item: i, Line: plugin.Plans.LineAlone(i)))
            .Where(r => PassesFilter(checklistFilter, r.Line.Availability)
                && (!checklistRetrieval || r.Line.Availability.ToRetrieve > 0)
                && (!checklistCheaper || IsCheaperNow(r.Item))
                && (query.Length == 0 || r.Item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (rows.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Hint(query.Length > 0 ? $"No items match \"{query}\"." : "No items match these filters.");
            return;
        }

        (string Key, string Title, int Order) GroupOf(WishlistItem item, ItemAvailability a) => groupBy switch
        {
            0 => plugin.Furniture.Find(item.ItemId)?.Category is { Length: > 0 } c
                ? ($"c:{c}", c, c == FurnitureCatalog.DyeCategory ? 1 : 0)
                : item.Outdoor ? ("c:out", "Outdoor furnishings", 0) : ("c:in", "Indoor furnishings", 0),
            1 => ProjectBreakdown.StatusOf(a) switch
            {
                ChecklistStatus.Missing => ("s:0", "Missing", 0),
                ChecklistStatus.PartiallyOwned => ("s:1", "Partially owned", 1),
                _ => ("s:2", "Complete", 2),
            },
            _ => ("all", string.Empty, 0),
        };

        var groups = rows
            .GroupBy(r => GroupOf(r.Item, r.Line.Availability))
            .Select(g => (g.Key.Title, g.Key.Order, Missing: g.Sum(r => r.Line.Availability.Missing), Rows: g.ToList()))
            .OrderBy(g => g.Order)
            .ThenByDescending(g => groupBy == 0 ? g.Missing : 0)
            .ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Narrow windows drop the Status column for a coloured dot before the name.
        var narrow = ImGui.GetContentRegionAvail().X < 560 * scale;
        var extra = OptionalColumns.Where(c => columns.HasFlag(c.Column)).ToList();
        var font = ImGui.GetFontSize();
        var columnCount = 4 + (narrow ? 0 : 1) + extra.Count + 1;
        const ImGuiTableFlags Flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoSavedSettings;
        var segment = 0;
        bool Begin(bool headers)
        {
            if (!ImGui.BeginTable($"##checklist-{segment++}", columnCount, Flags))
            {
                return false;
            }

            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1f);
            ImGui.TableSetupColumn("Required", ImGuiTableColumnFlags.WidthFixed, font * 4.6f);
            ImGui.TableSetupColumn("Owned", ImGuiTableColumnFlags.WidthFixed, font * 3.8f);
            ImGui.TableSetupColumn("Missing", ImGuiTableColumnFlags.WidthFixed, font * 4f);
            if (!narrow)
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, font * 10.5f);
            }

            foreach (var (column, _, header) in extra)
            {
                ImGui.TableSetupColumn(header, column == ChecklistColumn.Sources ? ImGuiTableColumnFlags.WidthStretch : ImGuiTableColumnFlags.WidthFixed, column switch
                {
                    ChecklistColumn.Sources => 0.9f,
                    ChecklistColumn.BestSource => font * 7f,
                    _ => font * 5.6f,
                });
            }

            ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
            if (headers)
            {
                ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
                var titles = new List<(string Text, bool Right)> { ("Item", false), ("Required", true), ("Owned", true), ("Missing", true) };
                if (!narrow)
                {
                    titles.Add(("Status", false));
                }

                titles.AddRange(extra.Select(e => (e.Header, e.Column is ChecklistColumn.UnitPrice or ChecklistColumn.CostToFinish)));
                titles.Add((string.Empty, false));
                foreach (var (text, right) in titles)
                {
                    ImGui.TableNextColumn();
                    if (right)
                    {
                        RightAlign(text, Theme.Faint);
                    }
                    else
                    {
                        if (text == "Status")
                        {
                            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (10 * ImGuiHelpers.GlobalScale));
                        }

                        ImGui.TextColored(Theme.Faint, text);
                    }
                }
            }

            return true;
        }

        WishlistItem? remove = null;
        var open = Begin(true);
        foreach (var group in groups)
        {
            if (open && group.Title.Length > 0)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGuiHelpers.ScaledDummy(1f);
                var title = $"{group.Title.ToUpperInvariant()} · {group.Rows.Count} ITEM{(group.Rows.Count == 1 ? string.Empty : "S")}";
                if (group.Missing > 0)
                {
                    title += $" · {group.Missing:N0} MISSING";
                }

                // The header may run past the Item column; it's drawn on the row, not clipped to the cell.
                ImGui.GetWindowDrawList().AddText(ImGui.GetCursorScreenPos(), ImGui.GetColorU32(Theme.Faint), title);
                ImGui.Dummy(new Vector2(1, ImGui.GetTextLineHeight()));
            }

            IEnumerable<(WishlistItem Item, AcquisitionLine Line)> sorted = sortBy switch
            {
                1 => group.Rows.OrderBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase),
                2 => group.Rows.OrderByDescending(r => r.Item.Quantity).ThenBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase),
                _ => group.Rows.OrderByDescending(r => r.Line.Availability.Missing).ThenBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase),
            };
            foreach (var (item, line) in sorted)
            {
                if (!open)
                {
                    break;
                }

                if (DrawChecklistRow(item, line, owned, narrow, extra.Select(e => e.Column).ToList()))
                {
                    remove = item;
                }

                if (checklistOpen.Contains(item.Id))
                {
                    // Details span the table's width: the table pauses for them and carries on below.
                    ImGui.EndTable();
                    DrawChecklistDetails(item, line, skipped.Contains(item.ItemId));
                    open = Begin(false);
                }
            }
        }

        if (open)
        {
            ImGui.EndTable();
        }

        ImGui.TextColored(Theme.Faint, "Owned counts what EstateKeeper has seen in your houses, storerooms, inventory and retainers, or what you typed in.");
        if (remove is not null)
        {
            plugin.Store.Data.Wishlist.Remove(remove);
            plugin.Store.Save();
        }
    }

    /// <summary>Draws one checklist row; a click on it opens or closes its details. Returns true when the player removed it.</summary>
    private bool DrawChecklistRow(WishlistItem item, AcquisitionLine line, Dictionary<uint, int> owned, bool narrow, List<ChecklistColumn> extra)
    {
        var a = line.Availability;
        var scale = ImGuiHelpers.GlobalScale;
        var isOpen = checklistOpen.Contains(item.Id);
        var (status, statusColour) = StatusText(a);
        ImGui.TableNextRow(ImGuiTableRowFlags.None, ImGui.GetFrameHeight());
        if (isOpen)
        {
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(Theme.Surface2));
        }

        ImGui.TableNextColumn();
        var rowStart = ImGui.GetCursorPos();
        if (ImGui.Selectable($"##checklist-row-{item.Id}", false, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, ImGui.GetFrameHeight())))
        {
            if (!checklistOpen.Remove(item.Id))
            {
                checklistOpen.Add(item.Id);
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(isOpen ? "Click to close the details." : "Click for where your pieces are and how to get the rest.");
        }

        ImGui.SetCursorPos(rowStart);
        DrawItemIcon(plugin.Furniture.Find(item.ItemId)?.Icon ?? 0);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        if (narrow)
        {
            Widgets.Dot(statusColour);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(a.ToRetrieve > 0 ? $"{status} · {a.ToRetrieve} to retrieve" : status);
            }

            ImGui.SameLine(0, 4 * scale);
        }

        ImGui.TextColored(a.Missing == 0 ? Theme.Muted : Theme.Text, item.Name);

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        RightAlign($"{item.Quantity:N0}", Theme.Text);
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        RightAlign($"{a.Counted:N0}", a.Counted == 0 ? Theme.Faint : a.Missing == 0 ? Theme.Entry : Theme.Text);
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        RightAlign(a.Missing == 0 ? "–" : $"{a.Missing:N0}", a.Missing == 0 ? Theme.Faint : Theme.Text);

        if (!narrow)
        {
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            // A little room after the Missing figure.
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (10 * scale));
            ImGui.TextColored(statusColour, status);
            if (a.ToRetrieve > 0)
            {
                ImGui.SameLine(0, 6 * scale);
                ImGui.TextColored(Theme.Caution, $"{a.ToRetrieve} to retrieve");
            }
            else if (DecorProjects.Surplus(item, owned) is > 0 and var spare)
            {
                ImGui.SameLine(0, 6 * scale);
                ImGui.TextColored(Theme.Faint, $"{spare} spare");
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip($"You own {spare} more than this project needs.");
                }
            }

            DrawCheaperTag(item);
        }

        foreach (var column in extra)
        {
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            var left = a.Missing;
            switch (column)
            {
                case ChecklistColumn.Sources:
                    DrawSources(item, a.Counted, left, []);
                    break;
                case ChecklistColumn.UnitPrice when IsCheaperNow(item) && item.PriceDrop is { } drop:
                    // The confirmed cheaper price, matching the row's tag; the hover has the list price.
                    RightAlign($"{MarketRun.WithTax(drop.Price):N0}", Theme.Good);
                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(UnitPrice(item) is { } listed ? $"Cheaper now{(drop.World is { } w ? $" on {w}" : string.Empty)}. The price in your list is {listed:N0}." : "Cheaper now.");
                    }

                    break;
                case ChecklistColumn.UnitPrice:
                    var each = UnitPrice(item);
                    RightAlign(each is { } gil ? $"{gil:N0}" : "–", each is null ? Theme.Faint : Theme.Text);
                    if (each is not null && item.PriceWorld is not null)
                    {
                        UniversalisLink(item);
                    }

                    break;
                case ChecklistColumn.CostToFinish:
                    var cost = left > 0 && line.Lines.Any(l => l.Kind is SourceKind.Merchant or SourceKind.Market) ? line.Cost : (long?)null;
                    RightAlign(left == 0 ? "Done" : cost is { } c ? $"{c:N0}" : "No gil price", left == 0 ? Theme.Entry : cost is null ? Theme.Faint : Theme.Text);
                    break;
                case ChecklistColumn.BestSource:
                    ImGui.TextColored(Theme.Muted, BestSource(line));
                    break;
            }
        }

        ImGui.TableNextColumn();
        var removed = false;
        if (Widgets.IconButton($"##item-menu-{item.Id}", FontAwesomeIcon.EllipsisH))
        {
            ImGui.OpenPopup($"##item-menu-popup-{item.Id}");
        }

        using (var menu = ImRaii.Popup($"##item-menu-popup-{item.Id}"))
        {
            if (menu)
            {
                removed = DrawItemMenu(item);
            }
        }

        return removed;
    }

    /// <summary>The price of one piece: the known market price with tax, else the merchant's price.</summary>
    private long? UnitPrice(WishlistItem item)
    {
        if (item.EstimatedPrice > 0)
        {
            return item.PriceWorld is not null ? MarketRun.WithTax(item.EstimatedPrice) : item.EstimatedPrice;
        }

        return item.ItemId != 0 ? plugin.Sources.GilPrice(item.ItemId) : null;
    }

    /// <summary>Where the plan gets most of the missing pieces: a world, a merchant, or how else.</summary>
    private static string BestSource(AcquisitionLine line)
    {
        if (line.Availability.Missing == 0)
        {
            return "–";
        }

        var top = line.Lines.Where(l => l.Kind is not (SourceKind.Owned or SourceKind.Retrieve)).OrderByDescending(l => l.Quantity).FirstOrDefault();
        return top?.Kind switch
        {
            SourceKind.Market => top.Where.Length > 0 ? top.Where : "Market board",
            SourceKind.Merchant => top.Where.Length > 0 ? top.Where : "Merchant",
            SourceKind.Craft => "Craft",
            SourceKind.SpecialCurrency => "Special currency",
            SourceKind.Manual => "By hand",
            _ => line.Unresolved is not null ? "Unresolved" : "–",
        };
    }

    /// <summary>
    /// An open item's details in three sections, side by side when there's room and stacked when narrow:
    /// Ownership Locations, Acquisition Options and Shopping Plan.
    /// </summary>
    private void DrawChecklistDetails(WishlistItem item, AcquisitionLine line, bool excluded)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(12, 9) * scale;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();

        // The panel's background is drawn first, at the height it had last frame.
        var height = checklistDetailHeight.GetValueOrDefault(item.Id, 120 * scale);
        draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(Theme.Surface2), 6 * scale);

        var stacked = width < 640 * scale;
        var gap = 18 * scale;
        var columnWidth = stacked ? width - (pad.X * 2) : (width - (pad.X * 2) - (gap * 2)) / 3;
        var y = start.Y + pad.Y;
        var bottom = y;
        Action[] sections = [() => DrawOwnershipLocations(item, line, columnWidth), () => DrawAcquisitionOptions(item, line, columnWidth), () => DrawShoppingPlanSection(item, line, excluded, columnWidth)];
        for (var i = 0; i < sections.Length; i++)
        {
            var x = start.X + pad.X + (stacked ? 0 : i * (columnWidth + gap));
            ImGui.SetCursorScreenPos(new Vector2(x, stacked ? bottom + (i == 0 ? 0 : 6 * scale) : y));
            using (ImRaii.Group())
            {
                sections[i]();
            }

            bottom = Math.Max(bottom, ImGui.GetItemRectMax().Y);
        }

        var total = bottom - start.Y + pad.Y;
        checklistDetailHeight[item.Id] = total;
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, total));
        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>A detail line: wrapping text on the left, an optional figure right-aligned in the section.</summary>
    private static void DetailLine(string text, string? right, Vector4 colour, float width, Vector4? rightColour = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var x = ImGui.GetCursorScreenPos().X;
        var y = ImGui.GetCursorScreenPos().Y;
        var rightWidth = right is null ? 0 : ImGui.CalcTextSize(right).X + (8 * scale);
        ImGui.PushTextWrapPos(x + width - rightWidth - ImGui.GetWindowPos().X + ImGui.GetScrollX());
        ImGui.TextColored(colour, text);
        ImGui.PopTextWrapPos();
        if (right is not null)
        {
            ImGui.GetWindowDrawList().AddText(new Vector2(x + width - ImGui.CalcTextSize(right).X, y), ImGui.GetColorU32(rightColour ?? colour), right);
        }
    }

    private void DrawOwnershipLocations(WishlistItem item, AcquisitionLine line, float width)
    {
        var a = line.Availability;
        Widgets.Eyebrow("Ownership Locations");
        var options = plugin.Plans.CountingOf(item);
        if (a.Places.Count == 0 && item.Acquired <= 0)
        {
            DetailLine("None seen yet. EstateKeeper counts what it sees in your houses, storerooms, inventory and retainers.", null, Theme.Faint, width);
            return;
        }

        foreach (var (location, state) in a.Places.OrderBy(p => p.State))
        {
            var counts = Availability.Counts(state, options);
            var label = location.Stock.Label.Length > 0 ? location.Stock.Label : "Somewhere";
            var (text, note) = state switch
            {
                OwnershipState.PlacedHere => ($"Placed in {label}", "counts"),
                OwnershipState.AvailableNow => ($"In {label}'s inventory", "counts"),
                OwnershipState.NeedsRetrieval => (location.Stock.Place == Core.Decorating.StockPlace.Storeroom ? $"{label}'s storeroom" : $"Retainer {label}", counts ? "counts · retrieve first" : "not counted"),
                OwnershipState.PlacedElsewhere => ($"Placed in {label}, another house", counts ? "counts" : "not counted"),
                OwnershipState.OtherCharacter => ($"{label}, another character", counts ? "counts" : "not counted"),
                _ => (label, string.Empty),
            };
            var colour = !counts ? Theme.Faint : state == OwnershipState.NeedsRetrieval ? Theme.Caution : Theme.Text;
            DetailLine($"{text} · {note}", $"{location.Count:N0}", colour, width, counts ? Theme.Text : Theme.Faint);
        }

        if (a.Counts.GetValueOrDefault(OwnershipState.Reserved) is > 0 and var reserved)
        {
            DetailLine("Reserved for other projects · not counted", $"{reserved:N0}", Theme.Faint, width);
        }

        var seen = a.Places.Where(p => Availability.Counts(p.State, options)).Sum(p => p.Location.Count);
        if (item.Acquired > 0 && item.Acquired > Math.Min(seen, item.Quantity))
        {
            DetailLine("Marked as owned by you", $"{item.Acquired:N0}", Theme.Text, width);
        }

        ImGuiHelpers.ScaledDummy(1f);
        DetailLine($"{a.Counted:N0} of {a.Required:N0} count towards this project", null, Theme.Muted, width);
    }

    private void DrawAcquisitionOptions(WishlistItem item, AcquisitionLine line, float width)
    {
        var missing = line.Availability.Missing;
        Widgets.Eyebrow(missing > 0 ? $"Acquisition Options · {missing:N0} to get" : "Acquisition Options");
        if (missing == 0)
        {
            DetailLine("Nothing left to get.", null, Theme.Faint, width);
            return;
        }

        if (item.ItemId == 0)
        {
            DetailLine("Added by name, so EstateKeeper doesn't know where it comes from.", null, Theme.Faint, width);
            return;
        }

        var sources = plugin.Sources;
        var any = false;
        if (plugin.Furniture.IsMarketable(item.ItemId))
        {
            any = true;
            if (item.EstimatedPrice > 0 && item.PriceWorld is { Length: > 0 } world)
            {
                DetailLine($"Market board · cheapest on {world}", $"{MarketRun.WithTax(item.EstimatedPrice):N0} each", Theme.Text, width);
                UniversalisLink(item);
            }
            else
            {
                DetailLine("Market board · no price yet", null, Theme.Muted, width);
            }

            DrawCheaperNowLine(item);
        }

        if (sources.GilPrice(item.ItemId) is { } gil)
        {
            any = true;
            var vendors = sources.GilVendors(item.ItemId);
            DetailLine(vendors.Count > 0 ? $"Merchant · {vendors[0].Label}" : "Merchant", $"{gil:N0} each", Theme.Text, width);
            VendorTooltip(vendors, $"detail{item.ItemId}gil");
        }

        if (sources.SpecialCost(item.ItemId) is { } special)
        {
            any = true;
            var vendors = sources.SpecialVendors(item.ItemId);
            DetailLine(vendors.Count > 0 ? $"{special} · {vendors[0].Label}" : special, null, Theme.Text, width);
            VendorTooltip(vendors, $"detail{item.ItemId}special");
        }

        if (sources.Recipe(item.ItemId) is { } recipe)
        {
            any = true;
            DetailLine($"Crafted · {recipe.Job} {recipe.Level} · {recipe.Ingredients.Count} materials", null, Theme.Text, width);
            using (ImRaii.PushId($"craft-{item.Id}"))
            {
                if (Widgets.LinkText("Crafting details ›"))
                {
                    craftItem = item.Id;
                }
            }
        }

        if (!any)
        {
            DetailLine("No known source.", null, Theme.Faint, width);
        }

        var cost = line.Lines.Any(l => l.Kind is SourceKind.Merchant or SourceKind.Market) ? line.Cost : (long?)null;
        ImGuiHelpers.ScaledDummy(1f);
        DetailLine("Estimated cost to finish", cost is { } c ? $"{c:N0} gil" : "no gil price", Theme.Muted, width, cost is null ? Theme.Faint : Theme.Text);
        DrawPriceAlertTarget(item, width);
    }

    private void DrawShoppingPlanSection(WishlistItem item, AcquisitionLine line, bool excluded, float width)
    {
        var a = line.Availability;
        Widgets.Eyebrow("Shopping Plan");
        if (a.ToRetrieve > 0)
        {
            DetailLine($"Retrieve {a.ToRetrieve:N0} before shopping (Shopping Planner, Retrieve before shopping).", null, Theme.Caution, width);
        }

        if (a.InFlight > 0)
        {
            DetailLine($"{a.InFlight:N0} bought or being bought by the current run.", null, Theme.Entry, width);
        }

        if (a.Missing == 0)
        {
            if (a.ToRetrieve == 0 && a.InFlight == 0)
            {
                DetailLine("Nothing to shop for.", null, Theme.Faint, width);
            }

            return;
        }

        if (excluded)
        {
            DetailLine($"Excluded: {a.Missing:N0} left out of shopping. Tick it again in the Shopping Planner to include it.", null, Theme.Muted, width);
            return;
        }

        foreach (var part in line.Lines.Where(l => l.Kind is not (SourceKind.Owned or SourceKind.Retrieve)))
        {
            var (text, colour) = part.Kind switch
            {
                SourceKind.Market => ($"In the run: {part.Quantity:N0} on {(part.Where.Length > 0 ? part.Where : "the market board")}", Theme.Text),
                SourceKind.Merchant => ($"In the run: {part.Quantity:N0} from {(part.Where.Length > 0 ? part.Where : "a merchant")}", Theme.Text),
                SourceKind.Craft => ($"Not in the run: craft {part.Quantity:N0} yourself", Theme.Muted),
                SourceKind.SpecialCurrency => ($"Not in the run: {part.Quantity:N0} for special currency, by hand", Theme.Muted),
                _ => ($"Not in the run: {part.Quantity:N0} you'll get yourself", Theme.Muted),
            };
            DetailLine(text, part.Cost is { } gil && part.Kind is SourceKind.Market or SourceKind.Merchant ? $"{gil:N0}" : null, colour, width);
        }

        if (line.Unresolved is { } gap)
        {
            DetailLine(gap.Reason switch
            {
                UnresolvedReason.Unpriced => $"Unresolved: {gap.Quantity:N0} with no price yet",
                UnresolvedReason.OnlyLargerStacks => $"Unresolved: {gap.Quantity:N0}, only larger stacks are listed",
                UnresolvedReason.NotEnoughListings => $"Unresolved: {gap.Quantity:N0}, not enough listings",
                UnresolvedReason.Excluded => $"Excluded: {gap.Quantity:N0} left out of shopping",
                _ => $"Unresolved: {gap.Quantity:N0} with no known source",
            }, null, Theme.Caution, width);
        }

        ImGuiHelpers.ScaledDummy(1f);
        DetailLine("The Shopping Planner picks the final route. Edit, move or remove the item from its ••• menu.", null, Theme.Faint, width);
    }
}
