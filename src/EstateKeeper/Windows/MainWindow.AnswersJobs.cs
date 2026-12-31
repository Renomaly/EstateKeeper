using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The two things Caretaker does at once, because three letters or one word is all the player wants to write: putting on the
/// gear for another job, and changing its own size (Renomaly, 2026-12-29).
/// </summary>
internal sealed partial class MainWindow
{
    // What one "bigger" is, in percent.
    private const int SizeStep = 20;

    private const string WhichJobs = "Which jobs can I switch to?";

    // What it said for each job the last time.
    private readonly Dictionary<int, string> jobSaid = [];

    private static string JobName(int job) => Plugin.GearSets.Jobs.FirstOrDefault(j => j.Id == job)?.Name ?? "that job";

    private CaretakerReply JobAnswer(Asked asked)
    {
        if (asked.Job is not { } job)
        {
            return JobsToChoose();
        }

        if (!Plugin.PlayerState.IsLoaded)
        {
            return new(Plugin.GearSets.InTheWay ?? "Log in with a character first.") { Unsure = true, Looks = false };
        }

        var sets = Plugin.GearSets.For(job);
        if (sets.Count == 0)
        {
            var name = JobName(job);
            return new($"I can't find a gear set for {Article(name)} *{name}*. Save one in the game's Gear Set List, and I'll switch you in a blink.") { Unsure = true, Looks = false, Chips = [Ask(WhichJobs)] };
        }

        if (Plugin.GearSets.Playing == sets[0].Job)
        {
            var name = JobName(sets[0].Job);
            return new($"You're {Article(name)} *{name}* already, and you look the part.{(sets.Count > 1 ? " Shall I put on another set?" : string.Empty)}") { Looks = false, Rows = sets.Count > 1 ? SetRows(sets) : [] };
        }

        return PutOn(sets[0], sets);
    }

    // The game changes the gear a moment later. It says itself what's missing, so all there's to do is to look whether it did.
    private CaretakerReply PutOn(GearSets.GearSet set, IReadOnlyList<GearSets.GearSet> sets)
    {
        if (Plugin.GearSets.InTheWay is { } why)
        {
            return new(why) { Unsure = true, Looks = false };
        }

        var name = JobName(set.Job);
        if (!set.Whole)
        {
            return new($"The weapon or tool of your *{Speech.Plain(set.Name)}* set is missing. Is it with a retainer, perhaps?") { Unsure = true, Looks = false, Rows = [.. SetRows(sets.Where(s => s.Whole))] };
        }

        var refused = new CaretakerReply($"The game wouldn't let me make you {Article(name)} *{name}* just now. Do try again in a moment.") { Unsure = true };
        return Plugin.GearSets.PutOn(set) ? refused with { Patience = 3, Once = () => Plugin.GearSets.Playing == set.Job ? Changed() : null } : refused with { Looks = false };

        // A line of its own for each job (Renomaly, 2026-12-30), and what the player is now below it.
        CaretakerReply Changed() => new(jobSaid[set.Job] = JobLines.Pick(set.Job, jobSaid.GetValueOrDefault(set.Job), Random.Shared))
        {
            Looks = false,
            Mood = CaretakerAct.Job,
            Job = set.Job,

            // Its pose has a twirl of its own.
            Glad = CaretakerSkits.Seconds(CaretakerAct.Job, set.Job) is null,
            Note = $"{name}, item level {set.ItemLevel}",
            Rows = sets.Count > 1 ? SetRows(sets.Where(s => s.Id != set.Id)) : [],
        };
    }

    // The player's other gear sets for the same job.
    private List<CaretakerRow> SetRows(IEnumerable<GearSets.GearSet> sets)
    {
        var all = sets.ToList();
        return
        [
            .. all.Take(AnswerLines).Select(s => new CaretakerRow(s.Name.Length > 0 ? s.Name : JobName(s.Job), FontAwesomeIcon.Tshirt)
            {
                Note = $"Item level {s.ItemLevel}",
                Run = () => plugin.Caretaker.Tell(PutOn(s, all)),
            }),
        ];
    }

    private CaretakerReply JobsToChoose()
    {
        if (!Plugin.PlayerState.IsLoaded)
        {
            return new("Log in with a character first, and then type three letters, such as *whm*. I'll do the rest.") { Looks = false };
        }

        // By how good the gear is, so that what's played comes first.
        var jobs = Plugin.GearSets.All().Where(s => s.Job != Plugin.GearSets.Playing).GroupBy(s => s.Job).OrderByDescending(g => g.Max(s => s.ItemLevel)).Select(g => Plugin.GearSets.Jobs.FirstOrDefault(j => j.Id == g.Key)).OfType<AskJob>().ToList();
        if (jobs.Count == 0)
        {
            return new("You've no gear set for another job yet. Save one in the game's Gear Set List, and I'll switch you whenever you like.") { Looks = false, Unsure = true };
        }

        return new($"You have gear for {SpelledCount(jobs.Count, "other job")}. Just type three letters, such as *{jobs[0].Short.ToLowerInvariant()}*, and I'll switch you.")
        {
            Looks = false,
            Rows = [.. jobs.Take(AnswerLines).Select(j => new CaretakerRow(j.Name, FontAwesomeIcon.Tshirt) { Value = j.Short, Run = () => plugin.Caretaker.Ask(j.Name) })],
            Note = jobs.Count > AnswerLines ? $"And {GoalWords.Listed([.. jobs.Skip(AnswerLines).Select(j => j.Short)])}." : null,
        };
    }

    private CaretakerReply SizeAnswer(string wants)
    {
        var before = Math.Clamp(plugin.Configuration.CaretakerSize, CaretakerPlace.Smallest, CaretakerPlace.Largest);
        List<CaretakerButton> chips = [];
        if (wants == QuestionReader.HowToResize)
        {
            return new("Point at me and turn the *mouse wheel*. Or simply tell me: *bigger*, or *smaller*.") { Looks = false, Chips = [Ask("Bigger"), Ask("Smaller")] };
        }

        var to = wants switch
        {
            QuestionReader.Larger => before + SizeStep,
            QuestionReader.Smaller => before - SizeStep,
            QuestionReader.Largest => CaretakerPlace.Largest,
            QuestionReader.Smallest => CaretakerPlace.Smallest,
            _ => int.TryParse(wants, out var percent) ? percent : 100,
        };
        if (plugin.Caretaker.Resize(to))
        {
            plugin.SaveConfiguration();
        }

        var now = plugin.Configuration.CaretakerSize;
        if (now < CaretakerPlace.Largest)
        {
            chips.Add(Ask("Bigger"));
        }

        if (now > CaretakerPlace.Smallest)
        {
            chips.Add(Ask("Smaller"));
        }

        if (now != 100)
        {
            chips.Add(Ask("Your usual size"));
        }

        return new(now == before ? now == CaretakerPlace.Largest && to >= now ? "This is as large as I get. Any more, and I'd need planning permission."
                : now == CaretakerPlace.Smallest && to <= now ? "This is as small as I get. Any less, and you'd lose me in the carpet."
                : "I'm that size already. A perfect fit, if I may say so."
            : wants == QuestionReader.UsualSize ? "Back to my usual size. One can't improve on a classic."
            : now > before ? "Larger it is. Do mind the ceiling."
            : "Smaller it is. More room for the furniture.") { Looks = false, Glad = now != before, Chips = chips };
    }
}
