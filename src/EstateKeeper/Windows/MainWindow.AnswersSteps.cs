using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Caretaker explains how something is done, one step at a time: it opens the page, shines its lantern on the button that's
/// meant, and waits (Renomaly, 2026-12-29: "Caretaker should also double as an interactive help system, eliminating the need
/// for players to read lengthy documentation"). The player presses the buttons, so they know next time where they are.
/// </summary>
internal sealed partial class MainWindow
{
    // The buttons that a step is about, by what the page calls them. Caretaker explains the same when it's dropped on one.
    private static readonly Dictionary<string, string> ActGuides = new()
    {
        ["import-layout"] = HelpGuide.Layout,
        ["new-project"] = HelpGuide.Project,
        ["new-goal"] = HelpGuide.Goal,
        ["new-list"] = HelpGuide.List,
        ["paste-list"] = HelpGuide.Paste,
        ["list-search"] = HelpGuide.AddItem,
        ["shopping-more"] = HelpGuide.EditList,
        ["copy-list"] = HelpGuide.CopyList,
        ["copy-artisan"] = HelpGuide.Artisan,
        ["stop"] = HelpGuide.Stop,
        ["plan-shop-in"] = HelpGuide.Stay,
        ["plan-more"] = HelpGuide.Skip,
        ["plan-refresh"] = HelpGuide.Refresh,
        ["plan-keep"] = HelpGuide.Limit,
        ["plan-tolerance"] = HelpGuide.Limit,
        ["add-chore"] = HelpGuide.Chore,
        ["plan-trip"] = HelpGuide.Shopping,
        ["review"] = HelpGuide.Shopping,
        ["mini"] = HelpGuide.Mini,
        ["new-plan"] = HelpGuide.Plan,
    };

    /// <summary>A step: what Caretaker says, and what it opens first.</summary>
    /// <param name="Says">Its words.</param>
    /// <param name="Opens">What opens, or null.</param>
    private sealed record HelpStep(string Says, Action? Opens = null)
    {
        /// <summary>Gets something else to do at this step, or null.</summary>
        public CaretakerButton? Also { get; init; }
    }

    // "Next" may be typed as well as pressed.
    [GeneratedRegex(@"^\s*(ok(ay)?|yes|done|got it|and)?[\s,.!]*(next|go on|continue|carry on|then|and then|now what|what now|what next|done|ok(ay)?|got it|yes)( (step|please))?[\s.!?]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Onward();

    [GeneratedRegex(@"^\s*(go )?(back|previous)( (a |one )?step| please)?[\s.!?]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Backward();

    private static string ActKey(string act) => $"act:{act}";

    // Lets the lantern shine on the button that was drawn last.
    private void LightAct(string act)
    {
        if (Lantern.Any)
        {
            LightAct(act, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        }
    }

    private void LightAct(string act, Vector2 from, Vector2 to)
    {
        if (Lantern.Any && ActGuides.ContainsKey(act))
        {
            Lantern.Spot(ActKey(act), from, to);
        }
    }

    private CaretakerReply StepsAnswer(Asked asked) =>
        asked.Guide is { } guide && (Features.Gardening || guide is not (HelpGuide.Plan or HelpGuide.PlanLimit)) ? StepAnswer(guide) : new("I'd explain that, but I'm not sure what you mean. Try \"How do I import a layout?\"") { Unsure = true, Looks = false };

    private CaretakerReply StepAnswer(string guide, int at = 0)
    {
        var (steps, then) = StepsOf(guide);
        var step = steps[at];
        var last = at == steps.Count - 1;
        return new(step.Says)
        {
            Looks = false,
            Glad = last && steps.Count > 1,
            Opens = step.Opens,
            Main = last ? null : new("Next", FontAwesomeIcon.ArrowRight, () => plugin.Caretaker.Tell(StepAnswer(guide, at + 1)), "step.next"),
            Other = at == 0 ? null : new("Back", FontAwesomeIcon.ArrowLeft, () => plugin.Caretaker.Tell(StepAnswer(guide, at - 1)), "step.back"),
            Chips = [.. step.Also is { } also ? [also] : Array.Empty<CaretakerButton>(), .. last ? then.Select(t => Ask(t)) : []],
            Note = steps.Count == 1 ? null : $"Step {at + 1} of {steps.Count}",
            Hears = words => Onward().IsMatch(words) && !last ? StepAnswer(guide, at + 1) : Backward().IsMatch(words) && at > 0 ? StepAnswer(guide, at - 1) : null,
        };
    }

    // What there is to do, in the order it's done, and what the player may ask next.
    private (List<HelpStep> Steps, string[] Then) StepsOf(string guide)
    {
        static string Act(string words, string act) => Speech.Name(words, ActKey(act));
        Action Page(MainTab tab) => () => ShowTour(tab);
        return ShopStepsOf(guide) ?? guide switch
        {
            HelpGuide.Layout => (
            [
                new("Gladly! You'll need the design as a file. In Re:MakePlace, save the layout. That gives you a *.json* file, and I can read those."),
                new($"Now press {Act("Import a layout", "import-layout")}, and pick that file.", Page(MainTab.Estates)),
                new("It becomes a project with everything in it. I'll tell you what you have, what's missing and what it costs."),
            ], ["How are my projects going?", "What do I still need to buy?"]),
            HelpGuide.Shopping => (ShoppingSteps(), ["What do I still need to buy?", "Is it worth changing data centres?"]),
            HelpGuide.Project => (
            [
                new($"A pleasure! Press {Act("New project", "new-project")}, and give it a name. It can wait here for the home you're dreaming of.", Page(MainTab.Estates)),
                new($"Then fill it. Under {Speech.Name(Places.Name(MainTab.Browse), TabKey(MainTab.Browse))}, find what you like and add it to your project.", Page(MainTab.Browse)),
                new("That's all. I'll keep count of what you have, what's missing and what it costs."),
            ], ["How do I import a housing layout?", "How are my projects going?"]),
            HelpGuide.List => (
            [
                new($"Press {Act("New list", "new-list")}, and give it a name.", Page(MainTab.Shopping)),
                new("Then search for what you need, anything the market board has. Or simply tell me, such as *\"Add 5 Maple Lumber to my shopping list\"*."),
            ], ["What do I still need to buy?", "How do I set up automatic shopping?"]),
            HelpGuide.Paste => (
            [
                new($"Copy your list, then press {Act("Paste a list", "paste-list")}. One item a line, such as *3x Hi-Cordial*, the way crafting planners copy them.", Page(MainTab.Shopping)),
                new("Paste it in the box, and press *Add to list*. It goes into the shopping list you have open, or into a new one. The page tells you if nobody sells something on it."),
            ], ["What do I still need to buy?", "How do I set up automatic shopping?"]),
            HelpGuide.Limit => (
            [
                new($"There's no box for a total, but two things hold me back when I shop for you. The first is under a plan's routes: {Act("Keep", "plan-keep")} is the gil that always stays in your bags.", ShoppingAt(1)),
                new($"The second is {Act("Pay up to", "plan-tolerance")}, beside it: how far over the planned price I may go, for one listing and for the whole run. If you don't see them, they're under *More*."),
                new("Before I buy anything, *Review the run* shows the most I may spend. Only teleport fees come on top. To change both limits for every trip, go to *Settings*, under *Shopping*.")
                {
                    Also = new("Open the setting", FontAwesomeIcon.Cog, plugin.OpenShoppingSettings, "step.setting"),
                },
            ], ["How do I set up automatic shopping?", "What do I still need to buy?"]),
            HelpGuide.Friend => (
            [
                new("With a friend, it's two clicks. Open the game's Friend List, right-click their name, and choose *Add house to Address Book*."),
                new("With any other house, open its placard. There's a small *bookmark* beside the address. Click it, and the house is saved."),
                new($"You'll find them all in the {Speech.Name(Places.Name(MainTab.AddressBook), TabKey(MainTab.AddressBook))}. From then on, just say *\"Take me to Rin's house\"*.", Page(MainTab.AddressBook)),
            ], []),
            HelpGuide.Goal => (
            [
                new($"Very sensible. Press {Act("New goal", "new-goal")}, and choose what you're saving for, such as a medium house.", Page(MainTab.Planner)),
                new("I'll add up your gil from all your characters, and tell you how much is still missing."),
            ], ["How much gil do I have?", "Can I afford a medium plot?"]),
            HelpGuide.Chore => (
            [
                new($"Press {Act("Add a chore", "add-chore")}. I suggest a few that tick themselves, or you can write your own.", () => Navigate(NavTarget.Chores)),
                new("When one is due, I'll tell you. Once it's ticked, it comes round again by itself."),
            ], ["Which chores can you track automatically?", "What chores do I have left?"]),
            HelpGuide.Watch => (
            [
                new("Click the *star* beside a plot, and I'll keep an eye on it. I tell you when it opens for entries, and before they close.", Page(MainTab.Plots)),
            ], ["What am I watching?", "Which plot has the best odds?"]),
            HelpGuide.Mini => (
            [
                new($"With {Act("this button", "mini")} up there. The mini window shows only what's due, so you can leave it open while you play. *{Plugin.Command} mini* does the same."),
            ], []),
            HelpGuide.Plan => (
            [
                // Dropped on the button to this page, Caretaker explains it first and opens the page with the second step
                // (DalamudQA, 2026-12-30: the player was still on the page before, without that button).
                new("Choose what you'd like to grow, and how many. I'll compare the ways there: the cheapest, the fastest, and the one I recommend.", Page(MainTab.GrowNew)),
                new("Set the most gil it may cost, and press *Start plan*. From then on, I tell you what to plant, where and when.", Page(MainTab.GrowNew)),
                new("Next time, just tell me: *\"I want 10 Thavnairian Onions\"*."),
            ], ["What should I grow?", "What can I grow with the seeds I already have?"]),
            HelpGuide.Home => (
            [
                new("Nothing to fill in! Log in with the character who owns it, and it shows up here. Go inside once, and I'll know your furnishings too.", Page(MainTab.Estates)),
            ], ["What homes do I have?"]),
            _ => (
            [
                new("There's nothing to do! Enter at the placard as you always would, and I'll write it down by myself."),
                new("Did I miss one? Then press *Record an entry* at the foot of this page, and add it yourself.", Page(MainTab.Overview)),
            ], ["What are my chances?", "When does the lottery end?"]),
        };
    }

    // Automatic shopping, from the switch to the first run. What's done already is left out.
    private List<HelpStep> ShoppingSteps()
    {
        List<HelpStep> steps = [];
        if (!Features.AutomaticShopping)
        {
            steps.Add(new("Automatic shopping is a beta, so it's off until you want it. Switch it on in *Settings*, under *Shopping*.")
            {
                Also = new("Open the setting", FontAwesomeIcon.Cog, plugin.OpenShoppingSettings, "step.setting"),
            });
        }

        // To travel and to walk, it needs two other plugins.
        var missing = GoalWords.Listed([.. LifestreamTravel.IsAvailable ? Array.Empty<string>() : ["*Lifestream* to travel"], .. NavmeshWalker.IsAvailable ? Array.Empty<string>() : ["*vnavmesh* to walk"]]);
        if (missing.Length > 0)
        {
            steps.Add(new($"I can't do it alone: I need {missing}. {(missing.Contains(" and ", StringComparison.Ordinal) ? "Both are plugins" : "That's a plugin")} you can add in Dalamud's plugin installer."));
        }

        steps.Add(new($"Pick a project or a list here, and press {Speech.Name("Plan the trip", ActKey("plan-trip"))}. I'll work out where everything is cheapest.", ShoppingAt(0)));
        steps.Add(new($"Look the plan over, then press {Speech.Name("Review the run", ActKey("review"))}. It shows the most I may spend.", ShoppingAt(1)));
        steps.Add(new("Tick the box and press *Start shopping*. I travel, buy and come back, and you can stop me at any time. Do put the kettle on."));
        return steps;
    }
}
