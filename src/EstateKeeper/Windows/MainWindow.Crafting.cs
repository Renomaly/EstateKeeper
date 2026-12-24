using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Windows;

/// <summary>
/// What it takes to craft a project's furnishings: the raw materials for all of them under its list, one furnishing's
/// recipe, and lists that Artisan can import.
/// </summary>
internal sealed partial class MainWindow
{
    // The furnishing whose crafting details are open.
    private Guid? craftItem;

    // The materials under a project's list, and whether to bring them into view once: they stand at its end.
    private bool materialsOpen;
    private bool materialsReveal;
    private (long At, long Plans, Guid Project, CraftPlan Plan)? crafts;

    // "Copy for Artisan" was clicked under the rows. The page opens its menu, or it would close with them.
    private bool artisanAsked;

    private static bool ArtisanLoaded() => Integrations.IsLoaded(Integrations.Artisan);

    private static unsafe int BagCount(uint itemId)
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : inventory->GetInventoryItemCount(itemId) + inventory->GetInventoryItemCount(itemId, true);
    }

    /// <summary>Gets what the furnishings take that a project gets by crafting, worked out twice a second.</summary>
    private CraftPlan CraftsOf(DecorProject? project, List<WishlistItem> items)
    {
        var (now, plans, id) = (Environment.TickCount64, plugin.Plans.Generation, project?.Id ?? UnsortedProject);
        if (crafts is not { } last || last.Project != id || last.Plans != plans || now - last.At >= StockAgainMs)
        {
            crafts = last = (now, plans, id, CraftPlanFor(items.Where(i => plugin.Plans.LineAlone(i).Way == GetBy.Craft)));
        }

        return last.Plan;
    }

    private CraftPlan CraftPlanFor(IEnumerable<WishlistItem> items)
    {
        var bags = new Dictionary<uint, int>();
        return CraftingMaterials.Plan(items.Where(i => i.ItemId != 0).Select(i => (i.ItemId, plugin.Plans.LeftAlone(i))), plugin.Sources.Recipe, id =>
        {
            if (!bags.TryGetValue(id, out var count))
            {
                bags[id] = count = plugin.MaterialHave(id, BagCount(id));
            }

            return count;
        });
    }

    /// <summary>The materials for everything that is set to Craft, folded under the furnishings.</summary>
    private void DrawCraftingFold(CraftPlan plan)
    {
        if (plan.Final.Count == 0)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(8f);
        if (materialsReveal)
        {
            ImGui.SetScrollHereY(0);
            materialsReveal = false;
        }

        var turn = Widgets.PlainMenu("##materials", "Materials to craft them", materialsOpen);
#if TEST_COMMANDS
        Qa.TestHook.Press("decor.materials", ref turn, materialsOpen ? "open" : null);
#endif
        if (turn)
        {
            materialsOpen = !materialsOpen;
        }

        ImGui.SameLine(0, 12 * ImGuiHelpers.GlobalScale);
        var about = $"{Figure(plan.Final.Count)} recipe{(plan.Final.Count == 1 ? string.Empty : "s")}";
        ImGui.AlignTextToFramePadding();
        Widgets.Note(SmallPage ? about : $"{about}, less what's in your bags");

        // A small window's foot may have no room for its button.
        const string Copy = "Copy for Artisan";
        if (SmallPage && ArtisanLoaded())
        {
            ImGui.SameLine(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - Widgets.LinkWidth(Copy));
            ImGui.AlignTextToFramePadding();
            artisanAsked |= Widgets.LinkText(Copy);
        }

        if (materialsOpen)
        {
            DrawMaterialRows(plan);
        }
    }

    /// <summary>What to craft first, then each raw material: how many it takes, how many there are and how many to get.</summary>
    private void DrawMaterialRows(CraftPlan plan)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        if (plan.Precrafts.Count > 0)
        {
            ImGuiHelpers.ScaledDummy(3f);
            using var note = fonts.Note.Push();
            Widgets.WrappedText(Theme.Muted, $"Craft first: {string.Join(", ", plan.Precrafts.Select(p => $"{ItemSources.Name(p.Recipe.ItemId)} ×{Figure(p.Crafts * p.Recipe.Yield)}"))}.");
        }

        var width = ImGui.GetContentRegionAvail().X / scale;
        var (tall, side) = Theme.Display == Core.Look.DisplayOption.Minimal ? (28f, 20f) : (34f, 24f);
        var (need, bags, get) = (width - 152, width - 72, width);
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        pen.Write(fonts.Note, side + 10, 0, 24, Theme.Muted, "Material");
        pen.Right(fonts.Note, need, 0, 24, Theme.Muted, "Takes");
        pen.Right(fonts.Note, bags, 0, 24, Theme.Muted, "In bags");
        pen.Right(fonts.Note, get, 0, 24, Theme.Muted, "To get");
        ImGui.Dummy(new Vector2(width, 24) * scale);
        foreach (var material in plan.Raw)
        {
            var start = ImGui.GetCursorScreenPos();
            pen = new Lettering(draw, start);
            Widgets.Rule(start, width * scale);
            Widgets.PiecePicture(ItemSources.Icon(material.ItemId), pen.At(0, (tall - side) / 2), side * scale);
            var name = ItemSources.Name(material.ItemId);
            var shown = pen.Fit(fonts.Medium, name, need - 50 - side - 10);
            pen.Write(fonts.Medium, side + 10, 0, tall, Theme.Text, shown);
            Tell(pen, side + 10, need - 50, tall, shown == name ? null : name);
            pen.Right(fonts.Body, need, 0, tall, Theme.Text, Figure(material.Need));
            pen.Right(fonts.Body, bags, 0, tall, Theme.Muted, Figure(material.Have));
            if (material.ToGet > 0)
            {
                pen.Right(fonts.Strong, get, 0, tall, Theme.Text, Figure(material.ToGet));
            }
            else
            {
                pen.Icon(FontAwesomeIcon.Check, get - 6, tall / 2, 12, Theme.Good);
            }

            ImGui.Dummy(new Vector2(width, tall) * scale);
        }
    }

    /// <summary>One furnishing's recipe, and the raw materials for the pieces that are still missing.</summary>
    private void DrawCraftingModal()
    {
        const string Id = "Crafting details##decor-craft";
        const float Side = 56;
        var item = craftItem is { } id ? plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == id) : null;
        if (item is null || plugin.Sources.Recipe(item.ItemId) is not { } recipe)
        {
            craftItem = null;
            return;
        }

        if (!ImGui.IsPopupOpen(Id))
        {
            ImGui.OpenPopup(Id);
        }

        var open = true;
        var scale = ImGuiHelpers.GlobalScale;
        using var question = Question.Ask(Id, "Crafting details", 460, ref open);
        if (!question)
        {
            craftItem = open ? craftItem : null;
            return;
        }

        var left = plugin.Plans.LeftAlone(item);
        var times = left == 0 ? 0 : (left + recipe.Yield - 1) / Math.Max(1, recipe.Yield);
        var at = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var room = (ImGui.GetContentRegionAvail().X / scale) - Side - 14;
        Widgets.PiecePicture(plugin.Furniture.Find(item.ItemId)?.Icon ?? 0, at, Side * scale);
        pen.Write(plugin.Fonts.Strong, Side + 14, 6, 21, Theme.Text, pen.Fit(plugin.Fonts.Strong, item.Name, room));
        pen.Write(plugin.Fonts.Note, Side + 14, 29, 18.9f, Theme.Muted, pen.Fit(plugin.Fonts.Note, $"{recipe.Job} level {recipe.Level}{(recipe.Yield > 1 ? $", makes {recipe.Yield} at a time" : string.Empty)}{(left == 0 ? ", and you have all you need" : string.Empty)}", room));
        ImGui.Dummy(new Vector2(0, (Side + 6) * scale));

        Widgets.GroupName("One craft takes");
        using (plugin.Fonts.Body.Push())
        {
            Widgets.WrappedText(Theme.Text, string.Join(", ", recipe.Ingredients.Select(i => $"{ItemSources.Name(i.ItemId)} ×{Figure(i.Amount)}")));
        }

        if (left > 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.GroupName($"Raw materials for {Figure(times)} craft{(times == 1 ? string.Empty : "s")}, less what's in your bags");
            using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            DrawMaterialRows(CraftPlanFor([item]));
        }

        if (Question.Answers(("Close", Answer.Plain)) is not null)
        {
            craftItem = null;
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>What "Copy for Artisan" opens: Artisan's Teamcraft import takes two lists, one after the other.</summary>
    private void DrawArtisanPopup(CraftPlan plan)
    {
        if (artisanAsked)
        {
            artisanAsked = false;
            ImGui.OpenPopup("##artisan");
        }

        using var popup = Widgets.Popup("##artisan");
        if (!popup)
        {
            return;
        }

        var (final, precrafts) = CraftingMaterials.ToTeamcraftText(plan, ItemSources.Name);
        var first = plan.Precrafts.Count > 0 ? $", with {Figure(plan.Precrafts.Count)} material{(plan.Precrafts.Count == 1 ? string.Empty : "s")} to craft first" : string.Empty;
        Widgets.Name($"{Figure(plan.Final.Count)} furnishing{(plan.Final.Count == 1 ? string.Empty : "s")} to craft{first}");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (330 * ImGuiHelpers.GlobalScale));
        ImGui.TextColored(Theme.Muted, "In Artisan, open Crafting Lists and choose Teamcraft Import. Then paste each list into its box.");
        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(2f);
        if (Widgets.Button("Copy final items"))
        {
            ImGui.SetClipboardText(final);
            Plugin.ChatGui.Print("Copied the final items for Artisan's Teamcraft Import.", "EstateKeeper");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(precrafts.Length == 0))
        {
            if (Widgets.Button("Copy precrafts"))
            {
                ImGui.SetClipboardText(precrafts);
                Plugin.ChatGui.Print("Copied the precrafts for Artisan's Teamcraft Import.", "EstateKeeper");
            }
        }
    }
}
