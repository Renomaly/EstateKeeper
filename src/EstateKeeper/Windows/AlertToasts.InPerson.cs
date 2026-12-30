using System.Numerics;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Reminders that Caretaker brings itself, in place of their cards, when the player has switched that on. It brings one after
/// the other. One that would have to wait long, or comes while Caretaker is busy, is a card as always.
/// </summary>
internal sealed partial class AlertToasts
{
    // How long the next one waits for Caretaker before it shows as a card.
    private const float WaitsFor = 20;

    // What Caretaker is here with now, and how that read when it said it.
    private Live? brought;
    private string broughtAs = string.Empty;

    private void BringInPerson(float delta)
    {
        var caretaker = plugin.Caretaker;
        if (brought is { } now)
        {
            if (!shown.Contains(now))
            {
                (brought, broughtAs) = (null, string.Empty);
                if (caretaker.Brings && shown.Find(Waits) is { } next)
                {
                    Give(next);
                }
                else
                {
                    caretaker.BroughtIt();
                }
            }
            else if (!caretaker.Brings)
            {
                // The player asked it something else or sent it away.
                Close(now);
                (brought, broughtAs) = (null, string.Empty);
            }
            else if (WordsOf(now.Toast) is var words && words != broughtAs)
            {
                // What it's about has changed by now, such as how long is left.
                broughtAs = words;
                caretaker.Reword(InWords(now));
            }
            else if (now.Toast.Duration is { } duration)
            {
                now.Elapsed += caretaker.Heard ? delta : 0;
                if (now.Elapsed > duration.TotalSeconds)
                {
                    Close(now);
                }
            }
        }

        foreach (var live in shown.Where(l => !l.AsCard && l != brought))
        {
            if (brought is null && Waits(live) && caretaker.MayCome)
            {
                Give(live);
                continue;
            }

            live.Waited += delta;
            live.AsCard = !Waits(live) || brought is null || live.Waited > WaitsFor;
        }
    }

    // One with a picture or the whole summary has no room in a bubble.
    private static bool Waits(Live live) => live is { AsCard: false, Toast: { InPerson: true, Summary: null, Image: null } };

    private void Give(Live live)
    {
        (brought, broughtAs) = (live, WordsOf(live.Toast));
        plugin.Caretaker.Bring(InWords(live), live.Toast.Kind);
    }

    private static string WordsOf(AlertToast toast) => $"{toast.Title}\n{toast.Body}\n{toast.Status?.Words}";

    // The card in Caretaker's own words: its title and text, what's on it as lines, and its buttons.
    private CaretakerReply InWords(Live live)
    {
        var toast = live.Toast;
        CaretakerButton Of(AlertButton button) => new(button.Label, IconOf(button.Label), () =>
        {
            button.Run();
            if (button.Closes)
            {
                Close(live);
            }
        },
        $"reminder.{button.Label}");

        var main = toast.Buttons.FirstOrDefault(b => b.Primary);
        var no = toast.Buttons.FirstOrDefault(b => b.Label == "Not now");
        var rest = toast.Buttons.Where(b => b != main && b != no).ToList();
        List<CaretakerButton> chips = [.. rest.Skip(1).Select(Of)];
        if (toast.Snooze && SnoozeLength(toast.Due, DateTimeOffset.UtcNow) is { } length)
        {
            chips.Add(new(length >= TimeSpan.FromHours(1) ? "Remind me in an hour" : $"Remind me in {(int)length.TotalMinutes} minutes", FontAwesomeIcon.Bell, () =>
            {
                snoozed.Add((toast, DateTimeOffset.UtcNow + length));
                Close(live);
            },
            "reminder.snooze"));
        }

        chips.Add(no is not null ? Of(no) : new("Thank you", FontAwesomeIcon.Check, () => Close(live), "reminder.thanks"));
        List<CaretakerRow> rows =
        [
            .. toast.Plot is { } plot ? [RowOf(plot)] : Array.Empty<CaretakerRow>(),
            .. toast.Items.Select(i => new CaretakerRow(i.Title, FontAwesomeIcon.ShoppingBasket) { Picture = i.Icon == 0 ? null : i.Icon, Note = i.Detail, Value = i.Value, Tone = Tone.Good }),
        ];
        var title = Speech.Plain(toast.Title);
        return new($"*{title}*{(title.Length > 0 && char.IsPunctuation(title[^1]) ? string.Empty : ".")}{(toast.Body.Length > 0 ? $" {Speech.Plain(toast.Body)}" : string.Empty)}")
        {
            Looks = false,
            Glad = toast.Tone is AlertTone.Ready or AlertTone.Opportunity,
            Rows = rows,
            Main = main is not null ? Of(main) : toast.Buttons.Count == 0 ? new("Show me", FontAwesomeIcon.ArrowRight, () => plugin.OpenAt(toast.Target), "reminder.open") : null,
            Other = rest.Count > 0 ? Of(rest[0]) : null,
            Chips = chips,
            Note = toast.ItemsMore ?? toast.Status?.Words,
        };
    }

    private static CaretakerRow RowOf(AlertPlot plot) => new(HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Plot), FontAwesomeIcon.MapMarkerAlt)
    {
        Note = string.Join(", ", new[] { plot.Detail, plot.Price, plot.Entries is { } entries ? Core.Hunt.PlotCard.EntriesOf(entries) : null }.OfType<string>().Where(s => s.Length > 0)),
        Value = plot.Value,
    };

    private static FontAwesomeIcon IconOf(string label) => label switch
    {
        "Travel" => FontAwesomeIcon.MapMarkerAlt,
        "Map" => FontAwesomeIcon.Map,
        "Watch it" => FontAwesomeIcon.Star,
        _ when label.StartsWith("Open", StringComparison.Ordinal) || label.StartsWith("Show", StringComparison.Ordinal) => FontAwesomeIcon.ArrowRight,
        _ => FontAwesomeIcon.Check,
    };

    // The cards stay clear of Caretaker, which can stand in their corner.
    private float Clear(float y, bool bottom, float left, float width)
    {
        if (plugin.Caretaker.Covers is not var (from, to) || to.X < left || from.X > left + width)
        {
            return y;
        }

        var gap = 10 * ImGuiHelpers.GlobalScale;
        return bottom ? y > from.Y ? Math.Min(y, from.Y - gap) : y : y < to.Y ? Math.Max(y, to.Y + gap) : y;
    }
}
