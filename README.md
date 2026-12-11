# EstateKeeper

**Never miss a housing opportunity. Never forget a lottery entry. Never accidentally lose your home.**

A Dalamud plugin for Final Fantasy XIV that manages the housing ownership and lottery experience: plot browsing and comparison, lottery deadlines, entries across all your characters, winning chances, claim and demolition reminders, budgets, furnishing wishlists, estate upkeep and relocation planning.

Plot availability comes from [PaissaDB](https://github.com/zhudotexe/FFXIV_PaissaDB), the service behind PaissaHouse. EstateKeeper reads it; it does not duplicate PaissaHouse's crowdsourcing.

Status: in development. Stable is Release 6. Anything marked *(testing)* is in the Dalamud testing channel only.

## Install

EstateKeeper is in a custom plugin repository, not Dalamud's official list.

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, tick **Enabled** and click the **+** button:
   ```
   https://raw.githubusercontent.com/Renomaly/Renomaly-Plugins/main/pluginmaster.json
   ```
3. Click **Save and Close**, then type `/xlplugins`, search for **EstateKeeper** and install it.
4. Type `/estate` to open it.

To try features before they reach stable, turn on **Get plugin testing builds** in the same Experimental tab, then pick the testing version of EstateKeeper in the plugin installer.

## Features

### Dashboard and navigation
- `/estate` opens the main window: Overview, Lottery, Plots, Estates, Housing Planner and Schedule tabs. `/estate config` opens settings.
- Overview dashboard that answers three questions at a glance: what needs your attention (with deadlines), progress towards your housing goals, and the best opportunity for you. Owners also see their estates. More sections can be added and reordered with Customize. Everything on it clicks through to the entry, estate, goal or plot it's about.
- First-time setup: say whether you're looking, own a house, manage an FC house or want to relocate, and the Overview and alerts are set up to match.
- What's new window after an update (only changes you haven't seen), and a full changelog in Settings.

### Lottery
- Lottery countdown and full schedule (9-day cycles: 5 days entry, 4 days results), with alerts before entries and results close.
- Record entries for every character, then results, claims and refunds, with reminders for the claim deadline and the refund window.
- Reads For Sale placards: watch a plot or record your entry in one click. `/estate capture` records placard and chat data to help automate entry recording.
- Lottery record: successful and unsuccessful entries, win rate and a breakdown per character.

### Plots
- Live plot data from PaissaDB over its websocket, the way the PaissaHouse website does it, with the connection status shown on the Plots tab.
- Plots tab with three pages:
  - **Browse**: housing opportunities ranked by estimated chance, one tab per watched world. Three views: **Table** (one line per plot; click a heading to sort), **Cards** (as many plot cards per row as fit) and **Split** (plot list with the selected plot's details beside it). A filter bar with Districts, Size, Ownership and Sort by, a ward or plot search, extra filters, and presets (built-in, one per housing goal, and your own). Each plot gets at most one tag, such as Dream plot, Matches your goal, Low competition or High demand. Plots your characters can't buy are hidden.
  - **Watchlist**: plots you're keeping an eye on, open or not, marked Favourite, Would like or Backup.
  - **Compare**: up to three watched plots side by side.
- Every plot shows its entries and when they were scanned ("140 entries", "25m ago"), in amber when the count may be out of date and red after a day. Rough estimates carry a quiet "~".
- Plot cards show the estimated chance with a likely range bar, the entries it assumes (one until you enter), and how competition compares with the plot's usual final count.
- Plot details: estimated winning chance with its range, chance if entries closed now, expected entries, confidence, eligibility, budget, a key insight and a graph of entries over the entry period. Simulate entries (what-ifs for your entries, a late rush, stacking or spreading) opens in place.
- See a plot on the game's map, travel there with Lifestream, copy its address or see its lottery history.
- Optional watchlist alerts: a watched plot opens, its competition changes, or a better plot fits the same goal.

### Predictions
- Expected final entries and winning chances for every lottery plot, learned from the plot itself, the same spot in other wards, similar plots, your world and your data centre, with recent lotteries counting more. Expected entries are totals and never below the current count.
- Popularity (High demand to Very quiet) and entry trends (Accelerating, Slower than expected, Late surge expected).
- Add your own entries (several characters, an FC, planned entries) without double counting.
- Housing supply: how many comparable plots are open this period, and unusual periods flagged.
- `/estate backtest` replays your finished lotteries and reports how the estimates compared with real counts. Settings > Predictions explains the method in plain words; Settings > Advanced shows collected data and accuracy, and exports diagnostics or history as CSV.

### Estates
- Tracks houses, apartments and private chambers your characters own, and when each was last visited.
- Demolition warnings at 30, 40 and 44 days without a visit, read alongside the game's own Timers notice once it schedules a demolition. Record a Square Enix auto-demolition suspension to pause the timer.
- Visitor alerts: a sound when someone arrives at or leaves your home while you're inside *(testing)*.

### Housing Planner
- Housing goals as projects (primary and secondary, pause, complete, archive, linked paths) with Budget, Furnishings, Strategy and Relocation sections. Goal preferences are reused across the plugin.
- Gil per character and retainer, read automatically. Lottery deposits are kept apart from spendable gil.
- Furnishing wishlist with Universalis market prices on request.
- Entry strategy: which plot each character should enter for the best chance at least one wins, within your deposit budget, with ownership-limit warnings per service account and world.
- Relocation planner: cost after the refund, and furnishings that won't come along.

### Settings and privacy
- Notifications in two tabs, Lottery and Property Management, sent by chat, pop-up or sound; missed alerts are shown at next login.
- Privacy page listing what EstateKeeper stores, reads, ships and fetches. Recommended plugins with install buttons.

## Planned features

Ideas on the way. Nothing here is promised or scheduled yet.

**Lottery and plots**
- Lottery strategy planner: compare putting all your entries on one plot with spreading them over several.
- Nearby amenities for each plot: marketboards, summoning bells and aethernet shards.
- Your own plot notes, ratings and a list of plots you've visited in person.
- Neighbourhood details: the sizes of nearby plots and which ones become free.
- Dream plots: follow a plot even while someone owns it, and get told when it opens up.
- Which districts and plot sizes usually have the least competition on your world.
- Recently viewed plots, a link to each plot's online listing, and a small lottery countdown overlay.

**Your home**
- One health card per home: demolition protection, garden, stable and furnishing space at a glance.
- Visit history, a relocation checklist and how many furnishings are placed and stored.
- Guest access and permission settings, a journal of renovations, and a directory of friends' and FC houses.
- Your own recurring chores with reminders, and reminders for apartments and private chambers.
- A checklist for new homeowners and quiet hours for notifications.

**Garden and extras**
- Gardening tracker with watering and harvest reminders, seed suggestions and a crossbreeding planner.
- Optional automatic planting, watering and harvesting (off unless you turn it on).
- Chocobo stable, aquarium, housing NPC and seasonal decoration reminders.

**Decorating**
- Furnishing inventory: everything you own, placed, stored or in your bags and retainers.
- Import a Re:MakePlace design to see what you own, what to craft, what to buy and the total cost.
- Decorating projects by room, with items collected and cost left.
- Where each furnishing comes from, crafting materials, Artisan crafting lists and duplicate warnings.
- Price drop alerts for your wishlist, and a backup of your furniture layout.

**Free Companies** (optional sharing, never required)
- FC housing fund, a shared plot shortlist and a shared furnishing wishlist.
- Coordinate members' lottery entries, shared chores and who contributed what.
- Workshop projects and submarine and airship reminders.
- Housing alerts in Discord.

**Everywhere**
- One housing summary when you log in instead of separate alerts.
- Full backup and restore when you move to a new computer.
- French, German and Japanese game clients.
- The Schedule as a calendar button beside Settings.

## Data and privacy

Settings and tracked data stay on your computer, in Dalamud's plugin config folder (`estate-data.json`, with lottery history in `lottery-history.json`).

## Credits

- Live plot availability and lottery entry counts come from [PaissaDB](https://zhu.codes/paissa), run by zhu.exe.
- The game Timers window offsets are based on [LlamaLibrary](https://github.com/nt153133/__LlamaLibrary)'s AgentContentsInfo (MIT licence, Copyright (c) 2022 nt153133).

## Licence

Copyright (C) 2026 Renomaly. Licensed under the [GNU AGPL v3](LICENSE) (AGPL-3.0-only), including the original district icons. Code based on LlamaLibrary keeps its MIT notice.
