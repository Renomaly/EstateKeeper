using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Needs review: pieces another project keeps, and pieces that can't be counted for sure (Renomaly approved the Homes
/// mock-ups, 2026-12-23). Two buttons settle each. Until then nothing counts or buys them, so nothing is bought twice.
/// </summary>
internal sealed partial class MainWindow
{
    private void DrawReview(DecorProject? project, List<WishlistItem> items)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pieces = PiecesOf(project, items);
        KeepOpenOnly(pieces.Questions.SelectMany(g => g.Rows).Select(r => (r.ItemId, QuestionAt(r))), pieces);
        DrawScroll("##review-rows", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            var width = ImGui.GetContentRegionAvail().X / scale;
            foreach (var group in pieces.Questions)
            {
                DrawReviewHeading(project, group, width, first: group == pieces.Questions[0]);
                foreach (var question in group.Rows)
                {
                    if (pieces.Of(question.ItemId) is { } row)
                    {
                        DrawQuestion(project, question, row, width);
                    }
                }
            }

            if (!SmallPage && pieces.Questions.Sum(g => g.Pieces) is > 0 and var open)
            {
                Widgets.Rule(ImGui.GetCursorScreenPos(), width * scale);
                ImGui.Dummy(new Vector2(0, 9 * scale));
                Widgets.Note($"Shopping leaves {(open == 1 ? "this one" : $"these {Figure(open)}")} out until you choose, so nothing is bought twice.");
            }

            ImGui.Dummy(new Vector2(0, 12 * scale));
        });
    }

    private static string QuestionAt(ReviewRow question) =>
        question.Reason == ReviewReason.Reserved ? $"{question.Holder}" : question.Places.Count > 0 ? question.Places[0].Location.Stock.Key : "run";

    /// <summary>Closes the open row when the step doesn't have it anymore.</summary>
    /// <param name="rows">The step's rows.</param>
    /// <param name="pieces">The project's furnishings.</param>
    private void KeepOpenOnly(IEnumerable<(uint ItemId, string At)> rows, ProjectPieces pieces)
    {
        if (decorOpenRow is { } open && !rows.Any(r => r.At == decorOpenAt && pieces.Of(r.ItemId)?.Item.Id == open))
        {
            decorOpenRow = null;
        }
    }

    /// <summary>What a group of questions is about, how many pieces, and one answer for all of them where there are several.</summary>
    private void DrawReviewHeading(DecorProject? project, ReviewGroup group, float width, bool first)
    {
        const float Tall = 22.5f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var above = first ? 0 : small ? 9 : 12;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start + new Vector2(0, above * scale));
        var end = width;
        if (group.Rows.Count > 2)
        {
            var all = group.Holder is null ? "I have them all" : "Use them all here";
            end -= Widgets.LinkWidth(all) / scale;
            ImGui.SetCursorScreenPos(pen.At(end, 1));
            var clicked = Widgets.LinkText($"{all}##{group.Holder}");
#if TEST_COMMANDS
            Qa.TestHook.Press(group.Holder is null ? "review.have-all" : "review.use-all", ref clicked);
#endif
            if (clicked)
            {
                Settle(project, group.Rows, yes: true);
            }

            end -= 16;
        }

        var name = group.Holder is { } holder ? $"Reserved for {NameOf(holder)}" : "Can't be counted for sure";
        var why = group.Holder is null ? "Tell EstateKeeper, or open the place they were seen." : "You own these, and that project has them first.";
        var count = Figure(group.Pieces);
        var foot = pen.Foot(fonts.Stat, Tall);
        var shown = pen.Fit(fonts.Stat, name, end - 9 - pen.Width(fonts.Stat, count));
        var to = pen.Stand(fonts.Stat, pen.Stand(fonts.Stat, 0, foot, Theme.Pale, shown) + 9, foot, Theme.Attention, count);
        var told = !small && to + 9 + pen.Width(fonts.Note, why) <= end;
        if (told)
        {
            pen.Stand(fonts.Note, to + 9, foot, Theme.Muted, why);
        }

        Tell(pen, 0, to, Tall, told && shown == name ? null : shown == name ? why : $"{name}. {why}");
        ImGui.SetCursorScreenPos(start + new Vector2(0, (above + Tall + 7) * scale));

        string NameOf(Guid id) => id == UnsortedProject ? "your unsorted wishlist" : plugin.Store.Data.DecorProjects.Find(p => p.Id == id)?.Name ?? "another project";
    }

    /// <summary>One question with its two answers: beside it, or under it in the smallest windows.</summary>
    private void DrawQuestion(DecorProject? project, ReviewRow question, FurnishingRow row, float width)
    {
        const float Picture = 36, Text = 39.9f;
        var small = SmallPage;
        var tiny = small && width < 484;
        var button = small ? 28f : 33f;
        var tall = tiny ? 7 + Text + 6 + button + 8 : 50;
        var one = question.Pieces == 1;
        var kept = question.Reason == ReviewReason.Reserved;
        var (yes, no) = kept ? (one ? "Use it here" : "Use them here", $"Get {Figure(question.Kept)} more") : (one ? "I have it" : "I have them", "I don't");
        DrawPieceRow(project, row, new PieceShape(width, tall, Picture, small), "review.row", QuestionAt(question), (pen, look) =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            var fonts = plugin.Fonts;
            var name = Picture + (tiny ? 11 : 12);
            float right;
            using (new Widgets.Buttons(tall: button))
            {
                var between = tiny ? 8 : 12;
                var (first, second) = (Widgets.ButtonWidth(yes) / scale, Widgets.ButtonWidth(no) / scale);
                right = tiny ? width : width - first - between - second;
                var (x, y) = tiny ? (name, 7 + Text + 6) : (right, (tall - button) / 2);
                if (Answer(yes, x, y, kept ? "use" : "have", main: true))
                {
                    Settle(project, [question], yes: true);
                }

                if (Answer(no, x + first + between, y, kept ? "get" : "dont", main: false))
                {
                    Settle(project, [question], yes: false);
                }
            }

            Widgets.PiecePicture(row.Icon, pen.At(0, tiny ? 7 + ((Text - Picture) / 2) : (tall - Picture) / 2), Picture * scale);
            var top = tiny ? 7 : (tall - Text) / 2;
            var amount = $"×{Figure(question.Pieces)}";
            var room = right - (tiny ? 0 : 12) - name;
            var end = pen.Write(fonts.Strong, name, top, 21, Theme.Text, pen.Fit(fonts.Strong, row.Item.Name, room - 8 - pen.Width(fonts.Body, amount)));
            end = pen.Write(fonts.Body, end + 8, top, 21, Theme.Muted, amount);

            // Where they are, in fewer words where it has to be.
            var now = DateTimeOffset.UtcNow;
            var where = question.Where(now);
            var shown = pen.Width(fonts.Note, where) <= room ? where : pen.Fit(fonts.Note, question.Where(now, brief: true), room);
            var to = pen.Write(fonts.Note, name, top + 21, 18.9f, Theme.Muted, shown);
            if (look.Tips && shown != where && OnRow(pen.At(name, top + 21), pen.At(to, top + Text)))
            {
                Widgets.Tooltip(where);
            }

            return Math.Min(end, right);

            bool Answer(string words, float x, float y, string mark, bool main)
            {
                ImGui.SetCursorScreenPos(pen.At(x, y));
                bool clicked;
                using (Theme.OnButton(main))
                {
                    clicked = Widgets.Button(words);
                }

#if TEST_COMMANDS
                Qa.TestHook.Press($"review.{mark}.{row.Item.Name}", ref clicked);
#endif
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(AboutAnswer(project, question, main));
                }

                return clicked;
            }
        });
    }

    private string AboutAnswer(DecorProject? project, ReviewRow question, bool yes)
    {
        var (here, one) = (project?.Name ?? "your wishlist", question.Pieces == 1);
        return (question.Reason, yes) switch
        {
            (ReviewReason.Reserved, true) => $"Reserves {(one ? "it" : "them")} for {here}. The other project lists {(one ? "it" : "them")} as missing again.",
            (ReviewReason.Reserved, _) => $"Leaves {(one ? "it" : "them")} there, and adds {Figure(question.Kept)} to what {here} has to acquire.",
            (ReviewReason.NotSeenLately, true) => $"Counts {(one ? "it" : "them")}, until you open that retainer again and EstateKeeper sees for itself.",
            (ReviewReason.NotSeenLately, _) => $"Stops counting {(one ? "it" : "them")}, and adds {(one ? "it" : "them")} to what there is to acquire.",
            (_, true) => "Counts the purchase in the run's report. What's in your bags is counted from there.",
            _ => "Takes the purchase off the run's report.",
        };
    }

    /// <summary>Settles questions with one answer, which can be taken back for a few seconds.</summary>
    /// <param name="project">The project they're about, or null for the furnishings that aren't in one.</param>
    /// <param name="questions">The questions.</param>
    /// <param name="yes">Whether the project uses the pieces, or the player has them.</param>
    private void Settle(DecorProject? project, IReadOnlyList<ReviewRow> questions, bool yes)
    {
        List<Action> back = [];
        foreach (var question in questions)
        {
            switch (question.Reason)
            {
                case ReviewReason.Reserved:
                    back.Add(SettleReserved(project, question, yes));
                    break;
                case ReviewReason.NotSeenLately:
                    var stock = question.Places[0].Location.Stock;
                    back.Add(yes ? FurnishingInventory.Vouch(stock, question.ItemId) : FurnishingInventory.Forget(stock, question.ItemId));
                    break;
                default:
                    SettlePurchase(question.ItemId, yes);
                    break;
            }
        }

        SaveListChange();

        // What a run bought is in its report from now on, and stays there.
        if (questions.Any(q => q.Reason == ReviewReason.Unconfirmed))
        {
            return;
        }

        var (pieces, first) = (questions.Sum(q => q.Pieces), questions[0]);
        var what = questions.Count == 1 ? $"{first.Name} ×{Figure(pieces)}" : $"{Figure(pieces)} pieces";
        var are = questions.Count == 1 ? "is" : "are";
        OfferUndo(
            (first.Reason, yes) switch
            {
                (ReviewReason.Reserved, true) => $"{what} {are} reserved for {project?.Name ?? "your unsorted wishlist"} now.",
                (ReviewReason.Reserved, _) => $"{first.Name} ×{Figure(first.Kept)} is in To acquire now.",
                (_, true) => $"{what} {(questions.Count == 1 ? "counts" : "count")} now.",
                _ => $"{what} {are} in To acquire now.",
            },
            () => back.ForEach(b => b()));
    }

    /// <summary>Moves pieces another project keeps to this one, or leaves them there and gets others.</summary>
    /// <returns>What takes that back.</returns>
    private Action SettleReserved(DecorProject? project, ReviewRow question, bool here)
    {
        var (plans, item) = (plugin.Plans, question.ItemId);
        var holder = plugin.Store.Data.DecorProjects.Find(p => p.Id == question.Holder);
        var kept = ReservedNow(item);
        List<Action> choices = [Choice(project), Choice(holder)];
        if (here)
        {
            plans.Move(item, question.Holder, project, question.Pieces, NeedOf(project?.Id, item));
        }
        else
        {
            plans.Choose(project, item, c => c.GetsOwn = true);
        }

        return () =>
        {
            kept();
            choices.ForEach(c => c());
        };

        Action Choice(DecorProject? of)
        {
            var own = ItemChoices.Of(plans.ChoicesOf(of), item) is { GetsOwn: true };
            return () => plans.Choose(of, item, c => c.GetsOwn = own);
        }
    }

    /// <summary>Tells the shopping run whether it bought something it couldn't confirm itself, for every project it was for.</summary>
    private void SettlePurchase(uint itemId, bool bought)
    {
        var data = plugin.Store.Data;
        var ledger = plugin.Shopping.Ledger;
        var lines = data.Wishlist.Where(w => w.ItemId == itemId)
            .DistinctBy(w => w.ProjectId)
            .Select(w => (Line: w, Pieces: ledger?.InDoubt(data.DecorProjects.Find(p => p.Id == w.ProjectId)?.Id, itemId) ?? 0))
            .Where(l => l.Pieces > 0)
            .ToList();
        foreach (var entry in plugin.Shopping.Unresolved.Where(e => e.ItemId == itemId).ToList())
        {
            plugin.Shopping.Resolve(entry, bought);
        }

        // Normally EstateKeeper sees them in the bags. When it knows of none anywhere, it takes the player's word.
        if (bought && FurnishingInventory.Owned(data.Furnishings, itemId) == 0)
        {
            foreach (var (line, pieces) in lines)
            {
                line.Acquired = Math.Min(line.Quantity, line.Acquired + pieces);
            }
        }
    }
}
