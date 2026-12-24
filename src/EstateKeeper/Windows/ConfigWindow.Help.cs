using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Help and about: about, getting started, how predictions work, the changelog and where to get help.
/// Prediction figures are in Data and privacy › Diagnostics.
/// </summary>
internal sealed partial class ConfigWindow
{
    private const string WebsiteUrl = "https://renomaly.github.io/EstateKeeper/";
    private const string GitHubUrl = "https://github.com/Renomaly/EstateKeeper";
    private const string DiscordUrl = "https://discord.gg/eW2m95krF";

    private void DrawHelp()
    {
        switch (Tab)
        {
            case 0: DrawAbout(); break;
            case 1: DrawGettingStarted(); break;
            case 2: DrawPredictions(); break;
            case 3: DrawChangelog(); break;
            default: DrawSupport(); break;
        }
    }

    private void DrawAbout()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var logo = 44 * scale;
        Widgets.Logo(ImGui.GetCursorScreenPos(), logo);
        ImGui.Dummy(new Vector2(logo));
        ImGui.SameLine(0, 10 * scale);
        ImGui.BeginGroup();
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, "EstateKeeper");
        }

        Widgets.Note("Your FFXIV housing companion");
        ImGui.EndGroup();
        ImGuiHelpers.ScaledDummy(4f);

        var latest = Core.Updates.Changelog.Entries.First(e => e.Release == Core.Updates.Changelog.Latest);
        var flash = FlashBegin("Version");
        ValueRow("Version", Plugin.PluginInterface.Manifest.AssemblyVersion.ToString());
        FlashEnd(flash);
        ValueRow("Channel", Features.Channel, Features.ChannelNote, Features.Channel == "Stable" ? Theme.Good : Theme.Caution);
        ValueRow("Release notes in this build", $"Release {latest.Release}, {latest.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}");
        ValueRow("Developer", "Renomaly");
        ValueRow("Licence", "AGPL-3.0");
        ImGuiHelpers.ScaledDummy(6f);
        DrawLinks();
    }

    // Off-white on the dark page and all as wide as each other, so they're seen at once (Renomaly, 2026-12-24: "Make these
    // buttons more prominent").
    private static void DrawLinks()
    {
        ReadOnlySpan<(FontAwesomeIcon Icon, string Name, string Url)> links =
        [
            (FontAwesomeIcon.Globe, "Website", WebsiteUrl),
            (FontAwesomeIcon.Code, "GitHub", GitHubUrl),
            (FontAwesomeIcon.Comments, "Discord", DiscordUrl),
        ];
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 10 * scale;
        var width = Math.Min(170 * scale, (ImGui.GetContentRegionAvail().X - (gap * (links.Length - 1))) / links.Length);
        using var shape = new Widgets.Buttons(tall: 36);
        for (var i = 0; i < links.Length; i++)
        {
            var (icon, name, url) = links[i];
            if (i > 0)
            {
                ImGui.SameLine(0, gap);
            }

            using (Theme.OnButton())
            {
                if (Widgets.IconTextButton(icon, name, new Vector2(width, 0)))
                {
                    Dalamud.Utility.Util.OpenLink(url);
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.RowTooltip(url);
            }
        }
    }

    private void DrawGettingStarted()
    {
        if (ButtonRow("Run setup again", "Answer a few questions and EstateKeeper sets up its alerts to match.", "a few questions set up the alerts", "Open setup", main: true))
        {
            plugin.Setup.Open();
        }

        Section("The basics");
        Bullet("Log in with each of your characters once, so EstateKeeper knows them.");
        Bullet("Pick the worlds whose plots you want to follow in Housing › Worlds.");
        Bullet("Open For Sale placards in game to add a plot to your watchlist or record your entry in one click.");
        Bullet("Type /estate to open EstateKeeper, /estate mini for the small window beside the game, /estate config for these settings, and /estate backtest to check past projections.");

        // The same on every page, and always with a word beside it.
        Section("What the colours mean");
        Widgets.Bullet(Theme.Good, "Green: open to you now, or done.");
        Widgets.Bullet(Theme.Shop, "Light blue: later, or somewhere else for now.");
        Widgets.Bullet(Theme.Prediction, "Lilac: an estimate, not seen yet.");
        Widgets.Bullet(Theme.Caution, "Orange: needs a look from you, or may be out of date.");
        Widgets.Bullet(Theme.Bad, "Red: lost or about to be, or not possible.");
        Widgets.Bullet(Theme.Accent, "Yellow: your next step, or your own choice.");
        Bullet("No colour: nothing to do but wait.");
    }

    private void DrawPredictions()
    {
        Note("Projected entries and odds are EstateKeeper's best guess at how many people will have entered a plot's lottery when entries close. They are estimates, not guarantees.");
        ImGuiHelpers.ScaledDummy(2f);

        if (Fold("help-uses", "What it uses"))
        {
            Bullet("The current entry count for each plot, from PaissaDB's live data.");
            Bullet("How many entries plots ended with in past lotteries: this plot, the same plot in other wards, and plots like it (same size, same buyers, same area) across your data centre.");
            Bullet("How entries usually build up over the five days, including plots that tend to get a rush near the end.");
            EndFold();
        }

        if (Fold("help-early", "Early vs late in the lottery"))
        {
            Bullet("Early on, most people haven't entered yet, so the guess leans on how plots like this usually end up. A plot with only a few entries on day one can still be projected to get busy.");
            Bullet("As the close gets nearer, the current count matters more and more, until it is nearly the whole answer.");
            Bullet("If the latest count is a few hours old, EstateKeeper allows for entries that may have come in since.");
            EndFold();
        }

        if (Fold("help-reading", "Reading the numbers", "entries, chances, confidence"))
        {
            Bullet("Entries are the count PaissaDB last had: everyone's, with any of yours it already includes. Under it stands when it was last observed. That turns orange once the count may be outdated, because the real count only goes up.");
            Bullet("At close is how many entries other players will probably have made when entries close. It never includes yours. Hover over a plot's chance for the range, such as 30 to 45. About half of lotteries finish inside it, and it is wider when less is known.");
            Bullet("Chance is your chance when entries close, worked out over every count the plot may end at. It is not a guarantee. Without entries of yours it's the chance of one entry. Once you enter for the plot, or pick it for your characters, it's the chance of all your entries there. A wave in front marks a rough estimate, with little data behind it.");
            Bullet("Click a plot to open its details. Hover over the large number there for the chance if entries closed now.");
            Bullet("How sure, in the details, says how far to trust the range. Confidence (High, Moderate, Low or Insufficient data) looks at how much relevant history there is, how recent and consistent it is, how fresh the count is, the time left and, once there are enough finished lotteries, how close past projections were. High is only shown when that evidence is there.");
            Bullet("Popularity (High demand, Popular, Average, Quiet, Very quiet) compares the plot's past lotteries with similar plots. Pace of entries (Accelerating, Steady, Slower than expected, Late surge expected) is about this lottery only.");
            Bullet("Similar plots are the ones on the same world, of the same size and open to the same buyers. When few of them are for sale, entries tend to bunch up. When many are, they spread out. EstateKeeper only lets this change its projections once finished lotteries show it helps, and only from full world data.");
            Bullet("Who enters here picks the characters who enter for the plot, and shows the odds with them. For a Free Company, add the other members who enter there too. Your entries in the count, further down, says whether the count already has yours.");
            EndFold();
        }

        if (Fold("help-opportunities", "Choosing a plot", "the order, the icons and Plan"))
        {
            Bullet("Plots starts with your best chances at the close, not with the lowest counts so far. The menu that says Best chance sorts by other things: the fewest entries now or at close, the lowest demand, the most certain predictions, the best chance within your budget, the least competition next to similar plots, or the plots that could replace a house you own. A prediction with little behind it counts with the cautious end of its range.");
            Bullet("A yellow badge says that a plot matches one of your goals, or that it's a favourite on your watchlist. The icon beside it says what else stands out, such as Low competition or High demand. Point at either to read what it means.");
            Bullet("EstateKeeper uses what you've already set up: your characters' home worlds and account labels, your houses, and your goals in Plan (size, buyer, districts, world, price, and the house to move from). If an account already owns a private house on that world, a win moves that house there, and the plot's details say so. When it can't tell, for example about Free Company membership, it says so instead of guessing.");
            Bullet("The graph in a plot's details shows this lottery's entries so far, the range expected at the close and, as faint lines, the plot's last few lotteries. Similar plots, below it, lists the ones with a better chance.");
            Bullet("Alerts about good chances on the plots you watch are off until you turn them on in Notifications › Lottery.");
            Bullet("Rate the plots you watch as Favourite, Would like or Backup. When EstateKeeper looks for plots for your goals, favourites count double and backups half.");
            Bullet("Plan compares the ways to use a lottery's entries for a goal: everyone on a plot of their own, everyone on one plot, or a mix of your own. Each says how likely it is that one of the entries wins, and what it costs if two do, because only one win can be kept. Nothing is entered for you: Use this only writes down who enters where.");
            Bullet("The Odds calculator, at the foot of Plan, works out the chance of any number of entries, on one plot or spread over plots like it. Pick a plot to start from its own count and price.");
            EndFold();
        }

        if (Fold("help-better", "It gets better over time"))
        {
            Bullet("Every finished lottery EstateKeeper sees teaches it more about each plot, so new installs and rarely seen plots start with rougher guesses that sharpen over the following lotteries. EstateKeeper also checks its own past projections against finished lotteries and adjusts how wide its ranges are.");
            Bullet("Everything is worked out on your computer. Type /estate backtest to check past projections against how your finished lotteries really ended.");
            EndFold();
        }

        LeadRow("How accurate it has been", null, null, "Diagnostics", () => Open(Page.DataPrivacy, 2, "Prediction diagnostics", "diag-predictions"));
    }

    private void DrawChangelog()
    {
        if (ButtonRow("What moved", "Shows where the Overview, Estates, Decorate and the other pages of Release 16 are now.", "where Release 16's pages are now", "Show"))
        {
            plugin.ShowWhatMoved();
        }

        // The newest release starts open; older ones fold, each with its date (Renomaly, 2026-12-16).
        var newest = Core.Updates.Changelog.Latest;
        foreach (var update in Core.Updates.Changelog.Entries)
        {
            var id = $"release-{update.Release}";
            if (update.Release == newest && openedNewest != newest)
            {
                openFolds.Add(id);
                openedNewest = newest;
            }

            var summary = update.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)
                + (update.Features.Count > 0 ? $", {update.Features.Count} new" : string.Empty)
                + (update.Fixes.Count > 0 ? $", {update.Fixes.Count} fixed" : string.Empty);
            if (Fold(id, $"Release {update.Release}: {update.Title}", summary))
            {
                WhatsNewWindow.DrawChanges(update);
                EndFold();
            }
        }
    }

    private int openedNewest = -1;

    private void DrawSupport()
    {
        Note("Questions, bug reports and ideas go to the Renomaly Plugins Discord.");
        ImGuiHelpers.ScaledDummy(2f);

        void Line(string label, FontAwesomeIcon icon, string note, string button, Action click)
        {
            if (ButtonRow(label, null, note, button, icon))
            {
                click();
            }
        }

        Line("Discord", FontAwesomeIcon.Comments, "#help, #bug-reports and #suggestions", "Open invite", () => Dalamud.Utility.Util.OpenLink(DiscordUrl));
        Line("Source code", FontAwesomeIcon.Code, "github.com/Renomaly/EstateKeeper", "Open", () => Dalamud.Utility.Util.OpenLink(GitHubUrl));
        Line("Website", FontAwesomeIcon.Globe, "features and FAQ", "Open", () => Dalamud.Utility.Util.OpenLink(WebsiteUrl));
        Line("Diagnostics", FontAwesomeIcon.Stethoscope, "export a report to attach to a bug report", "Go to Diagnostics", () => Open(Page.DataPrivacy, 2, "Troubleshooting and exports", "diag-tools"));
    }
}
