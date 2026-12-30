namespace EstateKeeper.Core.Updates;

/// <summary>One published update and what it brought.</summary>
/// <param name="Release">Increases by one with every stable update; what the "what's new" window compares.</param>
/// <param name="Date">When it was published.</param>
/// <param name="Title">A short name for the update.</param>
/// <param name="Features">New features and improvements, in plain words for players. Shown with a New label.</param>
/// <param name="Fixes">Bug fixes, one per line and without a "Fixes:" prefix. Shown with a Fixed label.</param>
public sealed record ChangelogEntry(int Release, DateOnly Date, string Title, IReadOnlyList<string> Features, IReadOnlyList<string> Fixes)
{
    public ChangelogEntry(int release, DateOnly date, string title, IReadOnlyList<string> features)
        : this(release, date, title, features, [])
    {
    }

    /// <summary>Gets every change: features first, then fixes.</summary>
    public IEnumerable<string> Changes => Features.Concat(Fixes);
}

/// <summary>
/// The history of stable updates, newest first. Add an entry (with the next <see cref="ChangelogEntry.Release"/>)
/// whenever a stable update is published, so players see it when they next open EstateKeeper.
/// The first list is new features and improvements, the optional second list is bug fixes.
/// docs-src/build.py reads this file as text for the website, so keep every entry in the same shape.
/// </summary>
public static class Changelog
{
    public static IReadOnlyList<ChangelogEntry> Entries { get; } =
    [
        new(19, new DateOnly(2026, 12, 30), "Caretaker, Gardening and chores that tick themselves",
        [
            "Meet Caretaker, who lives in EstateKeeper and answers questions about everything in it. Click his face at the top of the window and ask away: \"What should I do now?\", \"Show me plots with fewer than 3 entries\", \"Where did I put my lamp?\".",
            "Caretaker is the help too. Ask \"How do I import a layout?\", and he opens each page and lights up the button to press. Drag him onto a plot, a crop or a button, and he explains it.",
            "Caretaker works on your computer alone and sends your questions nowhere. He never buys, enters or travels without a click from you. Type three letters, such as \"whm\", and he changes your job, with a remark about it. Settings › Appearance has his size, his seasonal outfits and the switch that turns him off.",
            "Gardening is a place of its own. Stand near your garden patches or flowerpots, and EstateKeeper sees what grows in each bed, notes when you plant, water and harvest, and reminds you in time.",
            "Growing plans: say which seeds or crops you want, and EstateKeeper works out the crosses, the soil, the likely cost and the days it takes. It puts what's missing on a shopping list, within the limit you set. Research shows the known crosses, and the Guide says what to do next with your own gardens. You do the gardening yourself.",
            "One list of chores for all your homes, at the top of Homes. Garden work, chocobos, the stable, retainers, daily roulettes and tribal quests tick themselves once EstateKeeper sees them done. Your own chores stay yours to tick.",
            "Shopping also finds and plans items paid with Allied Seals, Centurio Seals, Sacks of Nuts, Bicolor Gemstones and allied society currencies, and says when you're short of one.",
            "Notifications have a small moving scene for each kind of news. Your front door opens on the visitor who came, and a flower stands up again once it's watered.",
            "What you've placed is counted when you visit, inside and in the yard, usually without opening the game's furnishing list.",
            "Travel to your own house, your Free Company's or one shared with you lands right outside it.",
            "Walking works with MappingTheRealm as well as vnavmesh, which it's replacing.",
            "Plots have a new filter, \"Fewer than N entries\".",
            "Setup offers the doorbell for visitors to players with a home.",
            "After you add a goal, Plan shows its entry plans right away. Plan and Settings use plainer words.",
            "Balanced and Fastest no longer send you to another world to save a few gil because the prices nearby are a day old. A list with its own limit for old prices keeps to it.",
            "Plots start with the fewest entries, and Sort by has only the choices that help you pick one. The preset for small houses is gone, because the size filter does the same.",
        ],
        [
            "Only the deposit itself marks a lottery refund as collected. Before, any gil you picked up could do it.",
            "The Shopping page no longer closes EstateKeeper's window with an error when no exchange for a currency can be reached.",
            "This cycle's best plot is the one with the best chance on the page.",
            "Fewest entries now sorts by the number shown, also when a count is old.",
            "Automatic shopping (beta) never buys a piece twice when a purchase arrives very late. It stops and asks instead.",
            "Each character keeps its own unfinished shopping run. Before, a run on another character replaced it.",
            "A run's report counts a purchase that arrives just as the run stops.",
            "Continue and Retry show the review in front, not the plan.",
            "Shopping on one world or data centre finds what's listed there, even when many cheaper listings exist elsewhere.",
            "Shopping says when prices were checked, apart from how old they are, and shows the same price in a row and its details.",
            "Trips that start in a yard use the game's Move to Front Gate, and a walk that gets stuck stops sooner.",
            "A wrong final count no longer stays in the lottery history, or hides a good one.",
            "Saving waits when another program has the file open for a moment, and changes survive when EstateKeeper closes while it's locked.",
            "Shorter hitches after loading EstateKeeper and when live plots first arrive.",
            "Updating or reloading EstateKeeper no longer leaves its old data in memory.",
        ]),
        new(18, new DateOnly(2026, 12, 26), "Closing EstateKeeper closes it",
        [
            "A switch for players who want the mini window up all the time: \"Bring it back\" in Settings › Appearance opens it again whenever you close EstateKeeper's window.",
        ],
        [
            "Closing EstateKeeper's window closes EstateKeeper. Once you had opened the mini window, it came back every time instead.",
        ]),
        new(17, new DateOnly(2026, 12, 26), "A painted new look, with House Hunt, Homes and Shopping",
        [
            "A new look and a new logo: a painted landscape for every district, and a sky that follows the lottery, day while entries are open and night once results are out. The picture button at the top switches between Immersive, Compact and Minimal.",
            "Three places in one window: House Hunt, Homes and Shopping. A deadline of yours shows at the top right in its last week, such as \"2d 4h to enter\", and a click opens what it's about. \"What moved\" shows where every page is now, and Settings › Appearance sets where the window opens.",
            "Minimise shrinks the window smoothly to a small bar with the logo and the name. A double-click on the header does the same. A shopping run's window has it too, and opens again by itself when it has a question.",
            "A mini window for while you play: only what's next in each place, beside the game. The button beside Minimise opens it, and so does /estate mini. Make it see-through, lock its place or let clicks through it. A click on a furnishing's name copies it.",
            "This cycle takes the place of the Overview and the Lottery tab. Each goal shows who enters for it, their plots, the chance that one of them wins and the next thing to do. Once results are out, it's a to-do list by character.",
            "A win gets a screen of its own, with fireworks over your new district, the day to claim it by and what comes next.",
            "Plots: this cycle, next cycle and the plots you watch are one switch, and a plot's details start with Travel. \"Who enters here\", there and on every plot's card, shows the chance for each character and for all of them together.",
            "Lists show the house of each home's district, and plot cards stand under its banner. A card says where its plot stands: taking entries, expected to, unconfirmed or open next cycle. Badges mark goal matches and favourites, and an uncertain plot sends you to check its placard.",
            "Plan is one page: what you're saving for, the gil you can spend, and the ways to use a lottery's entries. \"Use this\" keeps one, and This cycle shows who goes where.",
            "Lottery history, in a plot's details, also shows how the same plot did in other wards, or on your data centre's other worlds when your own has none. Lotteries whose final count nobody saw are listed as \"At least 12\".",
            "Every home and every project has a page of its own, and the pencil beside a project's name renames it. A project doesn't need a home, so you can prepare one before you have a house. Houses where you're a tenant have a page too.",
            "Decorating has five steps you can open in any order: Needs review, To acquire, To retrieve, Ready to place and Placed. Furnishings have a search, filters, columns that sort, an estimated total and larger pictures when you point at them.",
            "Reserve pieces for a project, so no other project uses them. Where two want the same piece, or one can't be counted for sure, Needs review asks you, and Shopping leaves it out until you choose. Nothing is bought twice.",
            "Browse furnishings shows every furnishing in the game with its price. Everything you own shows where each piece is, which project keeps it and when it was last seen.",
            "Open the layout: a plan of each floor of a Re:MakePlace design, with where every piece goes and where you're standing.",
            "Give a home a picture: its district's landscape or a screenshot of your own, by day, by night or at Eorzea time. Shopping and your storeroom have their nights too. A house gets its name from its placard once you open it, unless you've named it yourself.",
            "Travel is on every to-do, home and reminder, all the way to the door. When a retainer has your pieces, Travel to a bell goes to a summoning bell.",
            "Shopping has your projects and lists at the side of what to buy, the plan and past runs. Past runs shows the runs of every list, with Continue on one that was cut short.",
            "Click an amount in Shopping to change it: fewer for this trip only, or more for the project. The foot of the page says what the ticked pieces cost, and what's left to buy in all.",
            "Buy any item: a search above your lists in Shopping puts one item on a list for you. \"Shop for\" on a project goes straight to its trip plan.",
            "Importing a layout lists your newest Re:MakePlace files, and one you saved again updates its project with a click.",
            "Recording an entry yourself fills in the plot's size and deposit.",
            "Automatic shopping (beta) shows the teleport fees before a run, and counts them in its report. When a run gets stuck, it looks for another way round.",
            "A colour means the same on every page: green is open or done, light blue is still to come, lilac is an estimate, orange needs a look, and gold is your next step.",
            "First-time setup also asks whether you're decorating and where the window should open, and then opens it. Settings › Help and about runs it again.",
        ],
        [
            "Loading EstateKeeper no longer freezes the game for a few seconds. It still does once after an update of the game.",
            "What you've placed in a home is no longer forgotten when you visit it. If yours was, open the game's furnishing list once in that home, and once outside for the yard, and it's counted again.",
            "The game's chat and other plugins can be used while EstateKeeper asks something or shows a plot's lottery history. Before, that took every click.",
            "Shopping no longer plans a merchant who won't sell to your character yet. It names the quest or achievement that's needed.",
            "A trip for several lists no longer buys too many of a piece they share.",
            "After a run, the next plan no longer counts on listings the run has already bought.",
            "A new list with only merchant items gets its market prices by itself.",
            "Shopping runs walk sooner when the aethernet can't be used. Before, they stood still for 20 seconds.",
            "Travel no longer gets stuck in the Lavender Beds. It walks round what's in the way, or takes another shard.",
            "Stop calls off a teleport that's still being cast. Before, it went through and cost its fee.",
            "A Free Company house you're no longer part of doesn't ask for a visit each time the game starts.",
            "Visiting another data centre no longer makes EstateKeeper think you've left your Free Company, or that your house is gone.",
            "Demolition warnings come on by themselves with your first house. If setup had left them off, they stayed off.",
            "Totals say when they leave out pieces without a price.",
            "Updating a project from its layout file keeps the pieces you added yourself.",
            "Click through works on the whole window. Before, the lists and pages in it still took your clicks.",
            "Words and buttons are no longer cut off in small windows or at larger text sizes.",
            "The Address Book's floating button no longer covers the game with a tooltip.",
            "What's new no longer cuts off its last line in a narrow window.",
            "\"Last seen\" no longer says \"ago\" twice, and a single recipe reads \"1 recipe\".",
        ]),
        new(16, new DateOnly(2026, 12, 23), "Clearer Overview, Lottery and Planner, and smarter Decorate projects",
        [
            "Overview: a tidier strip with \"All caught up\" when nothing needs you, one row per lottery entry, watched plots ordered by what matters today, goals that say when you're ready to buy, and a best opportunity that explains why it's picked.",
            "Lottery: a To do card lists what's due, such as plots to claim, refunds to collect and results to check. This cycle is now a table with the count, chance and status of each entry, and History shows the result and the refund separately.",
            "Planner: each goal shows its budget, spendable gil, what's left after buying and a suggested next step. Goal paths are costed in order, relocation steps include the refund for your old plot and skip the second permit, and goals that share the same gil are judged together.",
            "Lottery wins record themselves when you open the placard, with the claim deadline, and buying the plot marks the win claimed. A won plot that's already one of your homes is marked claimed too.",
            "Decorate: update a Re:MakePlace project from its file, with a preview of what changes first. Your choices, home and goal are kept.",
            "Decorate: import a layout's interior and exterior together, as two projects, or just one of them, and split an existing project the same way. Exterior fixtures are optional, and room walls, floors and ceiling lights are left out.",
            "Decorate: choose which home a project is for, so pieces already placed there count as owned. A note warns you when a design has more pieces than that home can hold.",
            "More of what you own is counted: pieces in your yard, apartment or private chambers, walls on partitions, and pieces already dyed the right colour, which no longer ask for dye. An exterior installed on your house counts too.",
            "Items that nothing in the game sells now say \"Not sold\", and Grand Company seal and company credit shops show their cost.",
            "Shopping Planner: Balanced and Fastest weigh merchants against travel, so they no longer change data centre to save a few gil.",
            "Automatic shopping (beta) remembers what each market board really had, so trying again skips worlds that were too dear. In housing districts it rides to the nearest shard, and it uses the summoning bell in your own house or apartment.",
            "Travel to a plot in the district you're already in stays there: it walks, takes a shard, or changes ward at the ferry skipper in the Lavender Beds and Shirogane. This needs Lifestream and vnavmesh.",
            "The Overview says when live plot data is paused, with a Reconnect button, and tells you if your game's language limits some features.",
            "Your data is safer: if the save file is damaged or missing, EstateKeeper loads its latest copy and tells you which one it used.",
            "Release notes label each line New or Fixed.",
        ],
        [
            "Shopping runs no longer get stuck below the Goblet's housing merchant or walk right round the ward.",
            "Shopping runs no longer stop after teleporting to a city when the merchant is in its other half, such as Ul'dah - Steps of Thal.",
            "Shopping runs search again when the market board doesn't answer, instead of reporting no listings.",
            "A run that only visits merchants stays on the world you're visiting, as its review says.",
            "Balanced never costs more than Fastest for the same travel.",
            "Pasting a long list into Shopping no longer causes a short freeze.",
            "The Shopping tab is smoother with a long list open.",
            "The shopping run window no longer cuts off its text or buttons when it's narrow.",
            "Shopping lists say when prices couldn't be fetched, instead of \"No listings yet\".",
            "Furnishings placed in an apartment or private chambers are remembered after you close the game.",
            "Collecting a refund marks the entry refunded even if EstateKeeper missed the result.",
            "Expired refunds no longer count as gil held in lottery deposits.",
            "Finding your apartment or private chambers no longer mentions a demolition timer, since they don't have one.",
            "The Address Book pop-up closes when you click anywhere outside it.",
            "The Travel button keeps its place when it turns into Stop.",
            "One unreadable message from PaissaDB no longer interrupts live plot updates.",
            "Long release titles no longer cut off their date.",
            "Values in Settings no longer break in the middle at larger text sizes.",
        ]),
        new(15, new DateOnly(2026, 12, 20), "Shopping for any item, saved search alerts and quiet hours",
        [
            "Shopping tab: make shopping lists for any item, not just furnishings. Paste or search items, pick NQ, HQ or either, and EstateKeeper finds the cheapest way to get them from the market board, NPC merchants or exchanges paid with Poetics and crafters' or gatherers' scrips. Your Decorate projects sit beside your lists, and you can plan several of them as one trip.",
            "Decorate now tells you what you need and Shopping helps you get it. Each project has Furnishings (owned, missing and where your pieces are) and a new Retrieval view that lists what to collect from each retainer and storeroom. Planning, strategies, routes and past runs live in the Shopping tab.",
            "Automatic shopping (beta) can now buy any item on your lists, including from NPC merchants and scrip exchanges. It is still off until you turn it on in Settings > Shopping and accept the one-time warning. A run takes the aethernet across town when that's quicker, keeps trying a merchant until the shop opens, and buys NQ and HQ pieces separately as your lists ask.",
            "Saved search alerts: ring the bell on a saved Plots preset and EstateKeeper tells you when a new plot that matches it comes up for sale.",
            "Wishlist price drop alerts: get told when an item you still need gets cheaper on the market board, checked against live listings. Set how much cheaper and where to look in Settings > Notifications, or type /estate pricedrops to check now.",
            "Quiet hours: no alert sounds or pop-ups during the hours you set, with a catch-up card when they end. Choose the days and what still gets through in Settings > Notifications.",
            "Lottery strategy planner (Planner > Strategy): compare entering one plot, spreading your characters across several, or the best mix, with estimated chances for each.",
            "Plots: This cycle and every count and alert now agree on which plots take entries, plots waiting for confirmation show in This cycle with one clear name, every plot has Details, plots won in an earlier draw stay out, and the preset you picked stays active after a reload.",
            "Lottery entries record the buyer you pick in the deposit prompt, personal or Free Company.",
            "Settings has separate Decorate and Shopping pages.",
        ],
        [
            "Smoother: less stutter when opening Plots, Decorate and Shopping for the first time, and no more once-a-second hitch while a shopping plan is open.",
            "The Save button on the \"Edit how many\" popup works.",
            "The shopping planner no longer gets stuck on \"working out the route\".",
            "Purchases that land just after a run ends are counted.",
            "Gear in the Armoury Chest now counts as owned.",
            "Placard entry counts show on plots still listed as unavailable.",
            "Text on plot cards is no longer cut off.",
        ]),
        new(14, new DateOnly(2026, 12, 17), "Login summary and a tidier Plots tab",
        [
            "Login summary: when you log in, one card lists what needs you, such as lottery deadlines, watched plots, homes that need a visit, shopping and alerts you missed. Choose what it covers in Settings > Notifications, or turn it off.",
            "Plots: a cleaner toolbar, with the cycle switch and view icons on top, dropdowns without labels, and chips that show which filters are on. A small \"N of M\" beside the search tells you when a filter hides plots.",
            "Plot tags (Dream plot, Matches your goal and the rest) are now icons on Browse cards and Watchlist rows, with a short key above that names them, so nothing gets cut off.",
            "Watchlist rows have their own Travel button and a star to stop watching, beside your rating. Visited plots show footprints by the name, and every row is the same height.",
            "Settings opens in front of every other window, and its sidebar icons line up in one column.",
        ],
        [
            "The help tooltip beside \"Expected at close\" shows its words instead of boxes.",
            "The typical competition line is no longer cut off.",
            "Empty Overview cards no longer cut their text off.",
            "The personal and FC buyer icons no longer sit too close together.",
        ]),
        new(13, new DateOnly(2026, 12, 16), "Decorate and automatic shopping (beta)",
        [
            "Decorate: plan each room or house as a project. Import a Re:MakePlace layout (dyes and paintings included) or add pieces yourself, and EstateKeeper counts what you already own in your bags, retainers, storerooms and houses.",
            "Every piece shows the cheapest way to get it: a merchant, the market board or crafting. \"Cheapest in\" checks prices across your whole region on Universalis, and they stay current while a project is open.",
            "Each project has two views. Furnishings is a checklist: how many pieces each item requires, how many you own and how many are missing, with filters, a Requires Retrieval toggle, optional columns and details that open under each item (where your pieces are, the ways to get the rest, and how the Shopping Planner gets them). Plan Shopping takes you to the Shopping Planner, which shows what a run buys and costs at a glance, why that differs from the project's estimate, what you need to get yourself, what each strategy trades in worlds, transfers and gil, and the numbered shopping stops in the order the run takes them.",
            "Shopping Planner: compare Maximum Savings, Balanced and Fastest side by side, see every stop by data centre and world, and shop by hand with map flags and the Export list.",
            "Automatic shopping (beta): a run can travel, buy from merchants and market boards, and use your retainers for you. It's off until you turn it on in Settings > Decorate and accept a one-time warning about the risks. It needs Lifestream and vnavmesh.",
            "Every run has a spending limit you confirm, keeps the gil you choose, saves each purchase as it happens, and can be paused, stopped, continued after an interruption or retried. Past runs keep their reports, and \"Copy details for a bug report\" helps us fix problems.",
            "A new look: underlined tabs everywhere, one-line settings rows with short notes, and a small EstateKeeper logo in the title bar.",
            "Settings has seven pages instead of twelve, in two groups: Housing, Notifications, Decorate, Appearance and Integrations, then Data & Privacy and Help & About. A search box finds any setting and takes you straight to it, and on a narrow window the sidebar shrinks to icons.",
            "The Lottery tab has a timer strip, a compact record card, this cycle's entries and a table of earlier cycles.",
            "The Overview's countdown follows your situation, and its cards are tighter, with goal pace and a one-line best opportunity.",
            "Plots: This cycle counts plots the way xiv-housing.com does during results, and the Size filter takes several sizes.",
            "Opening a plot's placard updates its entry count in EstateKeeper straight away, on Plots, the Watchlist, its card and its history. The count stays on your computer: EstateKeeper still never updates PaissaDB.",
            "Your data is safer: switching between stable and testing versions keeps everything, each new version backs up your files first, and a damaged settings file no longer stops EstateKeeper from loading.",
            "Dates and times follow a time zone change made while the game is running, and number boxes show thousands separators.",
        ]),
        new(12, new DateOnly(2026, 12, 12), "Notes, photos, Address Book and sounds",
        [
            "Plot notes: give each watched plot a rating, a note, a viewing checklist and the date you last visited it. Edit the checklist to suit you, start from a set (Decorating, Free Company, Venue) and mark must-haves. The Watchlist shows each plot's checklist as a score with dots, and Compare puts the checklists side by side.",
            "Plot photos: take a screenshot after opening a watched plot's placard and EstateKeeper offers to attach it to that plot. You can also add photos yourself from plot details.",
            "Your notes, checklist, visits and photos stay saved when you stop watching a plot, and come back if you watch the same address again.",
            "Address Book: save friends' houses from the Friend List right-click menu (their own house and their FC house are separate choices), bookmark houses from their placard, and see your own FC house listed. Travel to the door, copy the address, add a note or pin a house to the top. A floating button opens it from anywhere and hides in duties, combat and cutscenes.",
            "Home notes: write free-form notes on each of your homes.",
            "Visitor alerts: hear a doorbell when someone arrives at your home and a soft chime when they leave, and optionally see who it was. Turn them on in Settings > Notifications > Property Management.",
            "EstateKeeper has its own alert sounds, one for each kind of alert, and you'll hear them even with the game muted.",
            "Lottery entries record themselves: when the game confirms your entry, EstateKeeper saves it with your lottery number. After the draw, opening the placard marks a losing entry as lost, and collecting your deposit marks it refunded with the amount you got back.",
            "Browse has All, This cycle and Next cycle chips, each with its count.",
            "Plot details are folded into short sections (Fit for you, How sure, Your notes, Photos), each with a one-line summary.",
            "Settings > Worlds has region tabs and a card for each data centre, and each world now shows its own data centre.",
            "Notification settings use simple chips: choose when lottery alerts arrive and at 30, 40 or 44 days without a visit.",
            "Remind me on an alert never offers a time after entries close, better-match alerts come once per pair of plots each lottery, and they stop once you've entered.",
            "The Settings button brings Settings to the front, and closes it if it's already there.",
        ],
        [
            "Narrow windows: the Browse table and the Watchlist drop less important columns instead of overlapping.",
            "A world whose plot data fails to download is tried again instead of waiting forever.",
        ]),
        new(11, new DateOnly(2026, 12, 12), "Your home world first",
        [
            "A new install starts by showing open plots on your character's home world, instead of always starting on Adamantoise.",
        ],
        [
            "If you removed Adamantoise from your watched worlds, it no longer comes back after a restart.",
        ]),
        new(10, new DateOnly(2026, 12, 12), "Who can buy, at a glance",
        [
            "Every plot shows who can buy it with small icons after its size and price: one person for personal buyers, two for free companies. Hover them for the words.",
            "Copy a placard's address by clicking its address line. Copy address has left the right-click menus, since clicking a plot's address copies it everywhere.",
            "In the Cards view only the Details button opens a plot's details, and on alert cards only the buttons act, so a stray click does nothing.",
        ],
        [
            "Open plot on an alert now opens the plot's card every time.",
        ]),
        new(9, new DateOnly(2026, 12, 12), "Map and Travel within reach",
        [
            "Plot details show Simulate entries, Map, Travel and Record my entry right under the plot's name, so they're there without scrolling. The plot's tag sits beside its address.",
        ],
        [
            "Show on map from a right-click menu opens the map again, without also opening the plot card.",
            "Open plot on an alert opens the plot card for plots on your watchlist too.",
        ]),
        new(8, new DateOnly(2026, 12, 12), "Cleaner plot details, watchlist and entries",
        [
            "Plot details lead with the two answers that matter: your estimated chance with its likely range, and the competition with its scan age and expected count at close. Fit for you and How sure sit side by side, and Simulate, Map, Travel and Record my entry have icons.",
            "The Watchlist is one row per plot: entries and scan age, expected at close, chance, your rating and a menu with Compare.",
            "Active lottery entries on the Overview show what's at stake, when entries close and when results arrive, then one row per entry with who entered, entries and chance.",
            "Alert cards show the entry count in its own column, so it's easy to read.",
            "Favourable opportunity alerts now only arrive on the last day of entries, when counts mean something.",
        ]),
        new(7, new DateOnly(2026, 12, 11), "Alerts in EstateKeeper's own style",
        [
            "Alerts are now EstateKeeper cards in a corner of the screen: a colour for each kind, the plot with its chance and entries, and buttons such as Open plot, Map, Travel and Remind me in 1h. Click a card to open what it's about. Choose the corner in Settings > Alerts.",
            "Demolition warnings, unclaimed wins and save problems stay on screen until you deal with them.",
            "Opening a For Sale placard offers to watch the plot on a card, with the entry count read straight from the placard.",
            "Compare shows each plot as its own card: estimated chance, competition, fit for you and how sure the estimate is, with Best marking the highest chance, fewest entries and lowest price.",
            "The Overview watchlist shows each plot like the Plots tab: entries, scan age and chance at a glance. Click a plot's address to copy it.",
            "In the table, click the ward and plot to copy the address.",
            "The Schedule is now the calendar button beside Settings instead of a tab.",
        ]),
        new(6, new DateOnly(2026, 12, 11), "Copy plot addresses in one click",
        [
            "Click the address on a For Sale placard to copy it, such as \"Lavender Beds · W9 P33\". A small notice confirms it was copied.",
            "Click a plot's name on its card or at the top of its details to copy its address the same way. Right-click any plot for Copy address too.",
            "EstateKeeper's icon now shows in Dalamud's list of installed plugins.",
        ]),
        new(5, new DateOnly(2026, 12, 11), "A faster way to browse plots",
        [
            "Browse plots your way: Table (one line per plot), Cards (bigger cards that fit as many per row as your window allows) or Split (a plot list with the chosen plot's details beside it). EstateKeeper remembers your last pick. The Browse plots page is now just Browse.",
            "A new filter bar: Districts, Size, Ownership and Sort by dropdowns, a search box for a ward or plot (such as \"11 26\" or \"Goblet 11\"), a Filters button for max price and plots accepting entries, and Reset filters.",
            "Presets: one click for Affordable small houses, Large FC houses or Best winning odds, one for each of your housing goals, and your own saved filters.",
            "Click a column heading in the Table view to sort by plot, price, entries or chance.",
            "Redesigned plot cards: the plot, its estimated chance with a likely range bar, the entries and how long ago they were scanned, how the competition compares with the plot's usual final count, and Details, Simulate, Map and Travel buttons.",
            "Each card says what its chance assumes: one entry until you enter, then your submitted or planned entries.",
            "Competition is only compared final count to final count: while entries are open, the expected count at the close is compared with the plot's usual final count, never today's partial count.",
            "Each plot gets at most one tag, in order of importance: Entry submitted, Dream plot, Matches your goal, Low competition, High demand or Outdated report.",
            "Map button: opens the game's map of the district with a flag on the plot. Click it again to close the map. Also in plot details and the right-click menu.",
            "Every plot shows its entry count, and scan times read \"25m ago\" with a history icon, in amber when they may be out of date and red after a day.",
            "The Overview watchlist shows each plot's entries and how long ago they were scanned.",
            "When a list shows one district, the district becomes a heading instead of repeating on every row.",
            "Rough estimates are marked with a quiet \"~\" instead of a warning sign. Warnings are kept for counts that are out of date.",
            "\"Highly sought-after\" is now \"High demand\".",
            "The main window no longer repeats the EstateKeeper title inside the window.",
            "vnavmesh is no longer listed under Recommended plugins: Lifestream travels to plots on its own.",
        ]),
        new(4, new DateOnly(2026, 12, 11), "Live plot data and a new Plots tab",
        [
            "Live plot data now stays connected to PaissaDB and receives changes as they happen, the way the PaissaHouse website does, instead of asking for whole worlds every few minutes. It's always on: Settings > Live data shows the connection and has a Reconnect button.",
            "A new Plots tab with three pages: Browse plots, your Watchlist and Compare. Browse plots shows whether you're connected, and has a tab for each watched world when you watch more than one.",
            "Browse plots is a compact list: plot, size, price, entries, chance and when the count was scanned, one short row each. Pick a plot and its details open in a panel beside the list, so nothing else moves. Prefer bigger cards? Switch to Cards for two plot cards per row.",
            "Plots are ranked as housing opportunities: best estimated chance first, a plain reason for each (such as lower competition than comparable plots), quick filters, and new sorts including lowest competition, best chance within budget and relocation opportunities. Plots your characters can't buy are hidden.",
            "Compare puts up to three watched plots side by side: price, entries, expected entries, estimated chance, confidence, popularity, whether you can enter and whether it fits your budget.",
            "Every plot shows its entry count and when it was scanned, such as \"140 entries\" with a clock and \"scanned 2 hours ago\", in amber when it may be out of date.",
            "Plot details show a graph of entries over the entry period, with this lottery's count, past lotteries for the same plot and the expected total at the close.",
            "Smarter expected entries: EstateKeeper learns how entries build up through each lottery (including plots that usually get a late rush), trusts the count more as the close nears, and allows for counts that are a few hours old. Expected entries are a total and never lower than the current count.",
            "Your estimated winning chance comes first, as a likely figure with its range, plus your chance if entries closed now, how confident the estimate is and what it's based on.",
            "Simulate entries opens inside the plot's details: try more entries, a late rush, or spreading your entries over several plots, then go back to the plot. Travel to plot sends you there with Lifestream when it's installed.",
            "Add your own entries to a plot's odds: several characters or your Free Company, entries you still plan to make, and whether the count already includes them, so nothing is counted twice.",
            "Mark watched plots as Favourite, Would like or Backup, and the entry planner weighs that against the chance.",
            "Optional watchlist alerts: when a watched plot opens, its competition changes a lot, it becomes a favourable opportunity, or another plot fits the same goal with a clearly better chance. All off until you turn them on, and limited so they never spam you.",
            "Settings > Notifications is split into Lottery and Property Management tabs.",
            "The Lottery tab keeps your record: successful and unsuccessful entries, your win rate, and a breakdown per character.",
            "Right-click any plot and choose Lottery history to see every past lottery EstateKeeper knows for it, with dates and final entry counts.",
            "Type /estate backtest to check EstateKeeper's estimates against your own finished lotteries. Settings > Advanced shows what it has learned and how accurate it has been, and can export a report or the history as CSV.",
            "Settings > Predictions explains in plain words how expected entries and chances are worked out.",
            "A clearer Overview that answers three questions at a glance: what needs your attention, how close you are to your housing goals, and the best opportunity for you right now. Click anything to go straight to it.",
            "Housing goals work like projects: one primary goal and any number of others, which you can pause, complete or archive, linked into a path such as a small FC house now and a large one later.",
            "More honest demolition timers: a house's timer says \"not confirmed\" until EstateKeeper sees a visit, every date is the earliest the game could demolish it, and Free Company houses only count visits by characters in the owning company.",
            "EstateKeeper reads the demolition notice from the game's Timers window. Once the game has scheduled a demolition, its exact date replaces EstateKeeper's estimate. You can also record a Square Enix auto-demolition suspension so the timer pauses.",
            "Chances never round up to 100%: very likely wins show \">99%\", and a plot nobody else has entered shows \"Currently uncontested\" while entries are open.",
            "A quick setup when you first use EstateKeeper: say whether you're looking for a house, own one, manage a Free Company house or want to relocate, and the Overview and alerts are set up to match. Run it again any time from Settings.",
            "If EstateKeeper can't save (a full disk, or the file open in another program), you get a warning straight away and a Try again button, and it keeps retrying.",
            "Faster and lighter: predictions are worked out in the background so opening EstateKeeper never pauses the game, and the lottery history is kept in its own compact file.",
            "The What's new window only shows changes you haven't seen yet.",
        ]),
        new(3, new DateOnly(2026, 12, 9), "Housing goals, smarter odds and a new dashboard",
        [
            "A new Overview dashboard: what needs attention, your entries with deposit, participants and current and closing odds, your watchlist, housing goals, estates and the best plots for your goals.",
            "The Overview puts what matters to you first: your houses and demolition timers if you own one, entries, plots and odds if you're house hunting. Use Customize to hide or reorder sections.",
            "More room for each tab: the big countdown and summary tiles now only show on the Overview. Other tabs show the time left in the period pill at the top, and the header and tabs stay put while you scroll.",
            "Simpler tabs: Entries is now Lottery (entries, results, refunds and history), and Budget and Plan are joined in one Housing Planner tab.",
            "Housing goals: set a goal such as a personal medium house or a small FC house, and EstateKeeper works towards it with a Budget, Furnishings, Strategy and Relocation section. Have as many goals as you like.",
            "A goal's size, ownership, districts and world are used everywhere: its recommended entries, its furnishings, and the Plots tab's \"Show plots for\" buttons, so you only enter them once.",
            "Gil held in lottery deposits is now kept apart from gil you can spend. Budgets show Fully funded, Funded if lottery refunded or Insufficient funds, and how much is committed in lotteries.",
            "Smarter projected odds: EstateKeeper now learns from the plot itself, the same spot in other wards, similar plots, your world and your data centre, trusting each more as evidence builds up. Recent lotteries count for more, and one unusual lottery can't skew a plot.",
            "Plots are tagged Highly sought, Popular, Quiet or Very quiet from their own history, compared only with plots of the same size and buyers.",
            "More trustworthy odds: entry counts are checked before they're kept. Counts from an earlier period, with no time, that go down, or off the lottery schedule are left out, and only final counts seen after entries close are learned from. Settings > Live data shows what the history holds.",
            "New Plots tab: your watchlist and the open plot browser now have their own tab, sorted by best odds, cheapest, newest or location, with projected odds at the close on every lottery plot.",
            "Right-click any plot to travel there in one click with Lifestream (which uses vnavmesh), or to copy its address.",
            "New Privacy page in Settings: what EstateKeeper stores, what it reads from the game, and what it fetches from the internet.",
            "Notification settings split by lottery entry, lottery results and property, with alerts when a period begins, a sound option, and \"only notify me about relevant lottery activity\".",
            "Alerts you missed while logged out are shown when you next log in, once per deadline.",
            "Entry strategy (in the Planner tab): the entry planner suggests which plot each of your characters should enter for the best chance that at least one wins, within the gil you want to deposit.",
            "The planner warns when one service account would try for more than one private house on the same world, or already owns one there. Free Company houses are counted separately, and moving a house is planned as a relocation.",
            "Projected odds: entry counts are estimated for when entries close. They get more accurate with every entry period, learning how busy each plot and each kind of plot (district, size and buyers) gets, and plots that draw a crowd or stay quiet are marked Popular or Quiet.",
            "Relocation planner: what moving a house costs after the refund, and which furnishings wouldn't come along.",
            "Goals & budgets (in the Planner tab): see the gil on each character and their retainers, read automatically. Open a summoning bell to include retainers.",
            "Set savings goals for a plot or an apartment. Pick the plot size and one of its five prices, and the construction permit is added for you.",
            "Lottery deposits you'll get back, extra costs and your furnishing wishlist all count towards a budget.",
            "Furnishing wishlist: search any furnishing, click it to add it, and track how many you want and have.",
            "Market board prices from Universalis for the world you pick (your home world by default), with the cheapest price elsewhere in your region.",
            "Gil amounts are typed and shown in full, with commas added as you type.",
            "Times show in your own local time, without a time zone label.",
            "Tidier buttons in Recommended plugins, and icon buttons no longer get cut off.",
        ]),
        new(2, new DateOnly(2026, 12, 9), "Your estates",
        [
            "Tracks the houses, apartments and chambers your characters own, and when each was last visited.",
            "Warnings at 30, 40 and 44 days without a visit, before a house can be demolished at 45.",
            "Upkeep chores such as watering the garden, with reminders.",
            "Recommended plugins in Settings, with buttons to install them.",
        ]),
        new(1, new DateOnly(2026, 12, 9), "First release",
        [
            "Lottery countdown with alerts before entries and results close.",
            "Record lottery entries for all your characters, and see the full lottery schedule.",
            "Reads For Sale placards: add a plot to your watchlist or record your entry in one click.",
            "Reminders when results are in, before a won plot must be claimed, and before a refund expires.",
        ]),
    ];

    /// <summary>The key of Release 15's single "Fixes:" line, before it was split into one line per fix.</summary>
    private const string Release15FixesKey = "5521BA4113E8";

    /// <summary>Gets the newest release number.</summary>
    public static int Latest => Entries.Max(e => e.Release);

    /// <summary>Gets a short, stable key for one change line, so a line added to an update can be told apart from ones already seen.</summary>
    public static string Key(string change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(change));
        return Convert.ToHexString(hash, 0, 6);
    }

    /// <summary>Gets the keys of every change in the newest update.</summary>
    public static IReadOnlyList<string> LatestKeys() => Entries.First(e => e.Release == Latest).Changes.Select(Key).ToList();

    /// <summary>Gets the updates after <paramref name="lastSeen"/>, newest first.</summary>
    public static IReadOnlyList<ChangelogEntry> Since(int lastSeen) =>
        Entries.Where(e => e.Release > lastSeen).OrderByDescending(e => e.Release).ToList();

    /// <summary>
    /// Gets only what the player hasn't seen, newest first: whole updates after <paramref name="seenRelease"/>, and in
    /// the newest update only lines whose keys aren't in <paramref name="seenKeys"/> (lines added since it was last
    /// shown). Updates with nothing new are left out, so this is empty when everything has been seen.
    /// </summary>
    public static IReadOnlyList<ChangelogEntry> Unseen(int? seenRelease, IReadOnlyCollection<string>? seenKeys)
    {
        var seen = seenRelease ?? 0;
        var keys = seenKeys ?? [];
        if (keys.Contains(Release15FixesKey))
        {
            // They read these fixes as one line, so the split lines aren't new to them.
            keys = [.. keys, .. Entries.First(e => e.Release == 15).Fixes.Select(Key)];
        }

        return Entries
            .Where(e => e.Release >= seen)
            .Select(e => e.Release > seen ? e : e with { Features = Unread(e, e.Features), Fixes = Unread(e, e.Fixes) })
            .Where(e => e.Changes.Any())
            .OrderByDescending(e => e.Release)
            .ToList();

        List<string> Unread(ChangelogEntry entry, IReadOnlyList<string> lines) =>
            entry.Release == Latest ? lines.Where(c => !keys.Contains(Key(c))).ToList() : [];
    }
}
