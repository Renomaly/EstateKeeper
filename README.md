# EstateKeeper

**Never miss a housing opportunity. Never forget a lottery entry. Never accidentally lose your home.**

A Dalamud plugin for Final Fantasy XIV that manages the housing ownership and lottery experience: plot browsing and comparison, lottery deadlines, entries across all your characters, winning chances, claim and demolition reminders, budgets, furnishing wishlists, estate upkeep and relocation planning.

Plot availability comes from [PaissaDB](https://github.com/zhudotexe/FFXIV_PaissaDB), the service behind PaissaHouse. EstateKeeper reads it; it does not duplicate PaissaHouse's crowdsourcing.

> **EstateKeeper never updates PaissaDB.** It reads placards and wards for you only, and never uploads anything. It just downloads the public plot list. Entry counts come from players using the separate PaissaHouse plugin, so install that if you want to help keep them up to date.

Status: in development. Stable is Release 13. Anything marked *(testing)* is in the Dalamud testing channel only.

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

## Help and bug reports

Join the [Renomaly Plugins Discord](https://discord.gg/eW2m95krF) to ask questions in #help, report bugs in #bug-reports and share ideas in #suggestions.

## Features

### Dashboard and navigation
- `/estate` opens the main window: Overview, Lottery, Plots, Estates and Housing Planner tabs, with the lottery schedule behind the calendar button beside Settings. `/estate config` opens settings.
- Overview dashboard that answers three questions at a glance: what needs your attention (with deadlines), progress towards your housing goals, and the best opportunity for you. Owners also see their estates. More sections can be added and reordered with Customize. Everything on it clicks through to the entry, estate, goal or plot it's about.
- First-time setup: say whether you're looking, own a house, manage an FC house or want to relocate, and the Overview and alerts are set up to match.
- What's new window after an update (only changes you haven't seen), and a full changelog in Settings.

### Lottery
- Lottery countdown and full schedule (9-day cycles: 5 days entry, 4 days results), with alerts before entries and results close.
- Record entries for every character, then results, claims and refunds, with reminders for the claim deadline and the refund window.
- Reads For Sale placards: watch a plot or record your entry in one click.
- Entries record themselves when the game confirms them, with your lottery number. After the draw, opening the placard marks a losing entry and collecting the deposit marks it refunded.
- Lottery record: successful and unsuccessful entries, win rate and a breakdown per character.

### Plots
- Live plot data from PaissaDB over its websocket, the way the PaissaHouse website does it, with the connection status shown on the Plots tab.
- Plots tab with three pages:
  - **Browse**: housing opportunities ranked by estimated chance, one tab per watched world. Three views: **Table** (one line per plot; click a heading to sort), **Cards** (as many plot cards per row as fit) and **Split** (plot list with the selected plot's details beside it). A filter bar with Districts, Size, Ownership and Sort by, a ward or plot search, extra filters, and presets (built-in, one per housing goal, and your own). Each plot gets at most one tag, such as Dream plot, Matches your goal, Low competition or High demand. Plots your characters can't buy are hidden.
  - **Watchlist**: plots you're keeping an eye on, open or not, marked Favourite, Would like or Backup.
  - **Compare**: up to three watched plots side by side as cards, with the best chance, fewest entries and lowest price marked.
- Every plot shows its entries and when they were scanned ("140 entries", "25m ago"), in amber when the count may be out of date and red after a day. Rough estimates carry a quiet "~".
- Plot cards show the estimated chance with a likely range bar, the entries it assumes (one until you enter), and how competition compares with the plot's usual final count.
- Plot details: estimated winning chance with its range, chance if entries closed now, expected entries, confidence, eligibility, budget, a key insight and a graph of entries over the entry period. Simulate entries (what-ifs for your entries, a late rush, stacking or spreading) opens in place.
- See a plot on the game's map, travel there with Lifestream, copy its address or see its lottery history.
- Plot notes: a rating, a note, your own viewing checklist with must-haves, the date you last visited and photos (screenshots taken at the plot are offered to attach). They stay saved if you stop watching the plot.
- Optional watchlist alerts: a watched plot opens, its competition changes, or a better plot fits the same goal.

### Predictions
- Expected final entries and winning chances for every lottery plot, learned from the plot itself, the same spot in other wards, similar plots, your world and your data centre, with recent lotteries counting more. Expected entries are totals and never below the current count.
- Popularity (High demand to Very quiet) and entry trends (Accelerating, Slower than expected, Late surge expected).
- Add your own entries (several characters, an FC, planned entries) without double counting.
- Housing supply: how many comparable plots are open this period, and unusual periods flagged.
- `/estate backtest` replays your finished lotteries and reports how the estimates compared with real counts. Settings › Help & About › Predictions explains the method in plain words; Settings › Data & Privacy › Diagnostics shows collected data and accuracy, and exports diagnostics or history as CSV.

### Estates
- Tracks houses, apartments and private chambers your characters own, and when each was last visited.
- Demolition warnings at 30, 40 and 44 days without a visit, read alongside the game's own Timers notice once it schedules a demolition. Record a Square Enix auto-demolition suspension to pause the timer.
- Visitor alerts: a doorbell when someone arrives at your home and a chime when they leave while you're inside, optionally naming them.
- Home notes on each of your homes.
- Address Book: friends' houses from the Friend List right-click menu, houses bookmarked from their placard and your own FC house, with Travel to the door and notes. A floating button opens it from anywhere.

### Housing Planner
- Housing goals as projects (primary and secondary, pause, complete, archive, linked paths) with Budget, Furnishings, Strategy and Relocation sections. Goal preferences are reused across the plugin.
- Gil per character and retainer, read automatically. Lottery deposits are kept apart from spendable gil.
- Furnishing wishlist with Universalis market prices on request.
- Entry strategy: which plot each character should enter for the best chance at least one wins, within your deposit budget, with ownership-limit warnings per service account and world.
- Relocation planner: cost after the refund, and furnishings that won't come along.

### Decorate
- Decoration projects (one per room or house), imported from Re:MakePlace or built by hand, with what you already own counted from your bags, retainers, storerooms and houses.
- For every piece: buy it from a merchant, the market board or craft it, with "Cheapest in" prices across your whole region from Universalis, kept current by its live feed while a project is open.
- Shopping Planner: three strategies (Maximum Savings, Balanced, Fastest) compared side by side, the stops by data centre and world, map flags for each merchant and an Export list to shop by hand.

### Automatic shopping (beta)
- Off until you turn it on in Settings > Decorate. The first time, EstateKeeper shows what a run does and the risks, and you tick that you understand.
- A run travels (with [Lifestream](https://github.com/NightmareXIV/Lifestream)), walks (with [vnavmesh](https://github.com/awgil/ffxiv_navmesh)), buys from merchants and market boards, and can take pieces from or hand them to your retainers.
- Safeguards: you confirm the most it may spend before it starts, it never goes over that or below the gil you keep, each purchase is checked against your bags and gil, and every purchase is saved as it happens. A run cut off by a crash, a reload or a disconnect is reported at the next start, with any purchase it couldn't confirm for you to settle, and can be continued.
- Stop or Pause at any time. Combat or a duty stops the run.
- If a run goes wrong, open its report in the shopping run window and press **Copy details for a bug report**, then paste it into #bug-reports.

**Risks.** Third-party tools are against Square Enix's terms of service, and tools that act in the game (moving, travelling, buying) carry more risk than ones that only show information. Use automatic shopping at your own risk and stay at your keyboard while it runs.

**Known limitations.**
- English game client only.
- Needs Lifestream for travel and vnavmesh for walking. Market boards are used in Limsa Lominsa.
- Furnishings and their crafting materials only, normal quality only. Pieces sold for scrips, tokens or other currencies are listed for you to get by hand.
- Prices come from what players upload to Universalis, so a listing may be gone when the run gets there; it then tries the next cheapest world within your limits. Teleport and travel fees aren't counted in the run's spending.
- A world that is too busy for a world or data centre visit is skipped for an hour.
- A beta can stop partway or leave pieces to buy by hand; the report says what and why.

### Settings and privacy
- Notifications in two tabs, Lottery and Property Management, sent by chat, EstateKeeper's own sounds (heard even with the game muted) or its own pop-up cards (with the plot, its chance and quick buttons); missed alerts are shown at next login.
- Privacy page listing what EstateKeeper stores, reads, ships and fetches. Recommended plugins with install buttons.

## Upcoming features

On the way next:

1. **Price drop alerts and layout backup**: alerts when a wishlist furnishing gets cheaper, and a backup of your furniture layout.
2. **Login summary**: one housing summary when you log in instead of separate alerts.
3. **More languages**: support for French, German and Japanese game clients.

## Data and privacy

EstateKeeper never updates PaissaDB. It reads placards and wards for you only, and never uploads anything. It just downloads the public plot list. Entry counts come from players using the separate PaissaHouse plugin, so install that if you want to help keep them up to date.

Settings and tracked data stay on your computer, in Dalamud's plugin config folder (`estate-data.json`, with lottery history in `lottery-history.json`).

## Credits

- Live plot availability and lottery entry counts come from [PaissaDB](https://zhu.codes/paissa), run by zhu.exe.
- The game Timers window offsets are based on [LlamaLibrary](https://github.com/nt153133/__LlamaLibrary)'s AgentContentsInfo (MIT licence, Copyright (c) 2022 nt153133).

## Licence

Copyright (C) 2026 Renomaly. Licensed under the [GNU AGPL v3](LICENSE) (AGPL-3.0-only), including the original district icons. Code based on LlamaLibrary keeps its MIT notice.
