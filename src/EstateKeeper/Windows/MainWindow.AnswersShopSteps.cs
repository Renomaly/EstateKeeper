using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>
/// The steps that Caretaker explains about shopping: runs, lists, prices and what a trip may do (Renomaly, 2026-12-31: "Add
/// all of them", about the questions he couldn't answer yet).
/// </summary>
internal sealed partial class MainWindow
{
    // Opens the Shopping page on what to buy (0), the plan (1) or the past runs (2).
    private Action ShoppingAt(int view) => () =>
    {
        ShowShoppingView(view);
        ShowPage(MainTab.Shopping);
    };

    private (List<HelpStep> Steps, string[] Then)? ShopStepsOf(string guide)
    {
        static string Act(string words, string act) => Speech.Name(words, ActKey(act));
        CaretakerButton Setting(int tab, string row) => new("Open the setting", FontAwesomeIcon.Cog, () => plugin.OpenShoppingSetting(tab, row), "step.setting");
        var run = plugin.Shopping;
        return guide switch
        {
            HelpGuide.Stop => (
            [
                new($"While I'm out shopping, press {Act("Stop the run", "stop")} here, or *Stop* in the run's own window. What I've bought stays bought. If you only need a moment, *Pause* in that window makes me wait until you press *Resume*.", ShoppingAt(0))
                {
                    Also = run.Running ? new("Show the run", FontAwesomeIcon.ShoppingCart, plugin.ShowShoppingWindow, "step.run") : null,
                },
            ], ["How do I continue a shopping run?"]),
            HelpGuide.Continue => run is { Running: true, Paused: true }
                ? ([new("I'm only waiting for you. Press *Resume* in the run's window, and I'll carry on with the same piece.") { Also = new("Show the run", FontAwesomeIcon.ShoppingCart, plugin.ShowShoppingWindow, "step.run") }], [])
                : (
                [
                    new("Look under *Past runs*. If the last one was interrupted, by a crash or a lost connection, press *Continue* on its card.", ShoppingAt(2)),
                    new("If you stopped it, or it missed something, open its *Report* and press *Retry*. Either way you see the review first, with fresh prices and only what's left."),
                ], ["What do I still need to buy?"]),
            HelpGuide.Past => (
            [
                new("They're under *Past runs*. Click one for its report: what I bought, what it cost, and what I couldn't get.", ShoppingAt(2)),
            ], ["How did the last shopping run go?", "How do I continue a shopping run?"]),
            HelpGuide.Skip => (
            [
                new($"Under the plan's routes, press {Act("More", "plan-more")}. At the end there's *Worlds to skip*. Choose a world, and these trips never go there.", ShoppingAt(1)),
                new("To skip it on every trip, add it in *Settings*, under *Shopping* and *Travel*.") { Also = Setting(1, "Excluded worlds") },
            ], ["How do I shop only on my home world?"]),
            HelpGuide.Stay => (
            [
                new($"Under the plan's routes, the {Act("first choice", "plan-shop-in")} says where I may shop: your home world only, your data centre, or the whole region.", ShoppingAt(1)),
                new("To start every trip that way, set *Where to shop* in *Settings*, under *Shopping* and *Travel*.") { Also = Setting(1, "Where to shop") },
            ], ["How do I skip a world?", "Is it worth changing data centres?"]),
            HelpGuide.Several => (
            [
                new("Tick the box beside each list or project you want. They become one trip, and what you already own counts only once.", ShoppingAt(0)),
                new($"Then press {Act("Plan the trip", "plan-trip")} as always. Fewer journeys, less shoe leather."),
            ], ["What do I still need to buy?"]),
            HelpGuide.Quality => (
            [
                new("Open a list of your own and click the item. Beside *Quality*, choose *HQ only*. You'll only see that for things that come in high quality.", ShoppingAt(0)),
            ], ["How do I add an item to my shopping list?"]),
            HelpGuide.PayWith => (
            [
                new("Open a list of your own and click the item. If an exchange has it too, *Pay with* lets you choose Poetics, Mathematics, scrips or whatever it takes there, in place of gil.", ShoppingAt(0)),
                new("What only an exchange sells is always paid that way. If you haven't enough for one, I leave it out."),
            ], ["What do I still need to buy?"]),
            HelpGuide.AddItem => (
            [
                new($"Open a list of your own, and type the name in {Act("the search", "list-search")}. Click what it finds, and it's on the list. Or tell me, such as *\"Add 5 Maple Lumber to my shopping list\"*.", ShoppingAt(0)),
                new("Click the item to change how many you want."),
            ], ["How do I paste a shopping list?", "How do I remove an item from my list?"]),
            HelpGuide.RemoveItem => (
            [
                new("On a list of your own, right-click the item and choose *Remove*. To skip it just this once, untick it instead. What a project needs is changed in *Homes*.", ShoppingAt(0)),
            ], ["How do I delete a shopping list?"]),
            HelpGuide.Bought => (
            [
                new("No need, I keep count! Once I've seen it in your bags, it counts as yours, and it moves to *Done* when you have them all. To leave something out of this trip, untick it.", ShoppingAt(0)),
            ], ["How do I remove an item from my list?", "What do I still need to buy?"]),
            HelpGuide.EditList => (
            [
                new($"Open the list, and press {Act("the three dots", "shopping-more")} beside its name. You can rename it there, or choose *Delete list*. A right-click on it at the side does the same.", ShoppingAt(0)),
            ], ["How do I make a shopping list?"]),
            HelpGuide.Artisan => (
            [
                new($"I can hand over what a project crafts. Open the project in *Homes*, and set its pieces to *Craft*. {(ArtisanLoaded() ? $"Then press {Act("Copy for Artisan", "copy-artisan")}." : "With *Artisan* installed, a *Copy for Artisan* button shows up there.")}", () => ShowTour(MainTab.Estates)),
                new("In Artisan, open *Crafting Lists* and choose *Teamcraft Import*. Copy the final items and the precrafts one after the other, and paste each into its own box."),
            ], ["How do I copy my shopping list?"]),
            HelpGuide.CopyList => (
            [
                new($"Press {Act("Copy list", "copy-list")} at the foot of the page. You can take it as text or save it as a spreadsheet, with where to buy each item and what it costs.", ShoppingAt(0)),
            ], ["How do I send my list to Artisan?", "How do I paste a shopping list?"]),
            HelpGuide.Refresh => (
            [
                new($"I look them up by myself. If you can't wait, press {Act("Refresh", "plan-refresh")} under the plan's routes, and I'll check every item again.", ShoppingAt(1)),
            ], ["How do I get price drop alerts?"]),
            HelpGuide.Drops => (
            [
                new("That's *Wishlist price drops* in *Settings*, under *Notifications* and *Homes*. While you play, I look every 3 hours, and tell you when something you still need is clearly cheaper.")
                {
                    Also = new("Open the setting", FontAwesomeIcon.Cog, () => plugin.OpenNotificationSettings(1), "step.setting"),
                },
                new("Is there a price you're waiting for? On a list of your own, click the item and type it beside *Alert at*.", ShoppingAt(0)),
            ], ["What do I still need to buy?"]),
            HelpGuide.Retainers => (
            [
                new("In *Settings*, under *Shopping* and *Retainers*, switch on *Hand purchases to retainers and carry on*. When your bags are full, I go home, give your retainers what I bought, and carry on. With it off, the run stops there.")
                {
                    Also = Setting(2, "Hand purchases to retainers and carry on"),
                },
            ], ["Which retainer has my furniture?", "How do I set up automatic shopping?"]),
            HelpGuide.PlanLimit => (
            [
                new("On a new plan, there's a box for its *Spending limit*, before you press *Start plan*.", () => ShowTour(MainTab.GrowNew)),
                new("If it's already growing, open the plan, press the *three dots* and choose *Plan limits*. I ask you before the plan goes beyond them.", () => ShowTour(MainTab.GardenPlans)),
            ], ["How are my plans going?"]),
            _ => null,
        };
    }
}
