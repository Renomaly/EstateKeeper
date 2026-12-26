using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using static EstateKeeper.Core.Dashboard.HeaderWords;

namespace EstateKeeper.Windows;

/// <summary>
/// Patches in the outdoor storeroom: how the player puts one there, what waits in it, and what a plan says about it ("Storing a
/// patch", specification approved by Renomaly, 2026-12-26). The player moves them, and says here when it's done.
/// </summary>
internal sealed partial class MainWindow
{
    private const string StoreAsk = "garden-store", StoredGone = "garden-stored-gone";

    // The patch that's to be stored, and the stored one that won't come back.
    private (Guid Home, Planter Planter)? storing, leaving;

    private void AskStore(Estate home, Planter planter)
    {
        storing = (home.Id, planter);
        Question.Open(StoreAsk);
    }

    /// <summary>What waits in the storeroom, with what the player can say about each patch.</summary>
    private void DrawStoredPatches(Estate home, GardenPage page, float width)
    {
        foreach (var planter in page.Garden.Stored.OrderBy(p => p.Number).ToList())
        {
            var (title, text) = StoreNote.Of(home, planter, page.Clock);
            DrawPlanNote(FontAwesomeIcon.BoxOpen, title, text, width,
            [
                ("It's back", $"garden.back.{planter.Number}", false, () =>
                {
                    plugin.CrossPlans.PutBack(home, planter);
                    Corrected();
                }),
                ("It won't come back", $"garden.gone.{planter.Number}", true, () =>
                {
                    leaving = (home.Id, planter);
                    Question.Open(StoredGone);
                }),
            ]);
            Space(8);
        }
    }

    private void DrawStoreQuestions(Estate home, GardenPage page)
    {
        DrawStoreQuestion(home, page);
        if (leaving is not { } gone || gone.Home != home.Id || !page.Garden.Stored.Contains(gone.Planter))
        {
            return;
        }

        var open = true;
        using var question = Question.Ask(StoredGone, $"Remove {StoreNote.Called(home, gone.Planter)} from this garden?", 420, ref open);
        if (!question)
        {
            return;
        }

        Question.Explain("EstateKeeper forgets it and its crops. A plan that needs them is worked out again.");
        if (Question.Answers(("Remove patch", Answer.Stop)) is null)
        {
            return;
        }

        plugin.CrossPlans.Forget(home, gone.Planter);
        leaving = null;
        Corrected();
        Question.Close();
    }

    /// <summary>The steps to store a patch in the game, and the answer that it's done.</summary>
    private void DrawStoreQuestion(Estate home, GardenPage page)
    {
        if (storing is not { } asked || asked.Home != home.Id || !page.Garden.Planters.Contains(asked.Planter))
        {
            return;
        }

        var open = true;
        using var question = Question.Ask(StoreAsk, "Store a patch", 440, ref open);
        if (!question)
        {
            return;
        }

        Question.Explain("In the outdoor storeroom its crops don't grow and need no water.");
        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).ToList();
        foreach (var planter in patches.Count > 1 ? patches : [])
        {
            var (first, then) = page.MiddleOf(planter);
            if (DrawPlanChoice($"store.{planter.Number}", $"Patch {planter.Number}", then.Length > 0 ? $"{first.Words}, {then}" : first.Words, planter == asked.Planter))
            {
                storing = (home.Id, planter);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        Question.Tell("1. In the yard, open Housing and then Outdoor Furnishings.");
        Question.Tell("2. Select the patch and choose Store.");
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Attention, "Don't choose Remove. It puts the patch into your inventory and destroys its crops.");
        ImGui.PopTextWrapPos();
        if (GardensNow().Keeps(home, asked.Planter) is { } plan)
        {
            Question.Explain($"The dates of {CrossPage.TitleOf(plan, plugin.Crops.Names)} move along until it's back.");
        }

        if (Question.Answers(("I've stored it", Answer.Next)) is null)
        {
            return;
        }

        var stored = asked.Planter;
        plugin.CrossPlans.Store(home, stored);
        storing = null;
        Corrected();
        OfferUndo($"{Capital(StoreNote.Called(home, stored))} is stored.", () =>
        {
            plugin.CrossPlans.PutBack(home, stored);
            Corrected();
        });
        Question.Close();
    }

    /// <summary>What a plan says about the storeroom: a patch of it is there, or it helps to store one.</summary>
    private void DrawPlanStored(CrossUse use, CrossProgress progress, GardenClock clock, float width)
    {
        foreach (var note in StoreNote.For(use, progress, clock, HasAnotherPatch))
        {
            Space(14);
            DrawPlanNote(FontAwesomeIcon.BoxOpen, note.Title, note.Text, width,
            [
                note.Planter is { } planter
                    ? ("Store a patch", "plan.store", false, () =>
                    {
                        OpenGarden(note.Home);
                        AskStore(note.Home, planter);
                    })
                    : ("Open garden", "plan.stored", false, () => OpenGarden(note.Home)),
            ]);
        }
    }

    // How long the crops of a plan can do without the player who pauses it, and what helps for longer.
    private void DrawPauseStores(CrossUse use, CrossProgress progress, DateTimeOffset now)
    {
        if (StoreNote.DryAt(progress, now) is { } dry)
        {
            Question.Explain($"Its crops need water by {new GardenClock(now, TimeZoneInfo.Local).Date(dry.At)}. For a longer break you can store its patches.");
        }
    }

    // Whether a garden patch lies in the player's bags or a storeroom, so that it could take another one's place.
    private bool HasAnotherPatch => new[] { GrowPage.RoundPatch, GrowPage.OblongPatch, GrowPage.DeluxePatch }.Any(item => plugin.CrossPlans.Owned(item) > 0);
}
