<h1 align="center"><img src="docs-src/assets/img/readme-banner.png" width="440" alt="EstateKeeper"></h1>

**Find your home. Make it yours.**

EstateKeeper is a free Dalamud plugin for Final Fantasy XIV that keeps everything about housing in one window: the plots for sale with live entry counts and your estimated chances, the lottery entries of every character, your homes and the days left before demolition, your gardens, decorating projects, and smart shopping for all of it. It even [rings a doorbell when someone visits you](#visitor-notifications).

**Website, guides and changelog: [renomaly.github.io/EstateKeeper](https://renomaly.github.io/EstateKeeper/)**

> **EstateKeeper never updates PaissaDB.** It reads placards and wards for you only, and never uploads anything. It just downloads the public plot list. Entry counts come from players using the separate PaissaHouse plugin, so install that if you want to help keep them up to date.

## Install

EstateKeeper is in a custom plugin repository, not Dalamud's official list.

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this address into the empty line at the end of the list. If it's your first custom repository, Dalamud asks you to read a warning before that.
   ```
   https://raw.githubusercontent.com/Renomaly/Renomaly-Plugins/main/pluginmaster.json
   ```
3. Press the **+** that appears beside it, then **Save** at the foot of the window.
4. Type `/xlplugins`, search for **EstateKeeper** and install it.
5. Type `/estate` to open it. The setup asks what you're doing with housing.

Stable is recommended. To try features early, turn on **Get plugin testing builds** in the Experimental tab, then right-click EstateKeeper in the plugin installer and choose **Receive plugin testing versions**. More in the [install guide](https://renomaly.github.io/EstateKeeper/install/).

## What it does

### House Hunt

Every plot for sale on your worlds, with entry counts from PaissaDB, your estimated chance, saved search alerts, a watchlist and Compare. Entries, results and refunds record themselves on every character, with reminders in good time. Plan works out what a house costs and how to use your entries.

<a href="docs-src/screenshots/plots-cards.webp"><img src="docs-src/screenshots/plots-cards.webp" width="100%" alt="House Hunt: open plots as cards, each with its status, its estimated chance and likely range, its entries, and buttons for its details, the map and travel"></a>

### Homes

A page for every house, apartment and private chamber, with demolition reminders and notes, and one list of chores for all of them. Garden work, retainers and daily roulettes tick themselves. Decorate in five steps, from a Re:MakePlace layout or from every furnishing in the game, with or without a house. The Address Book takes you to friends' houses.

<a href="docs-src/screenshots/homes.webp"><img src="docs-src/screenshots/homes.webp" width="49%" alt="Your homes: four homes you own and one shared with you, each with its painting, its project and when it needs a visit"></a>
<a href="docs-src/screenshots/home.webp"><img src="docs-src/screenshots/home.webp" width="49%" alt="Amberdome, a small Free Company house in the Goblet, with its decorating in five steps and the furnishings to acquire"></a>

### Visitor notifications

Know when someone drops by. While you're inside one of your homes, a doorbell rings when another player arrives, and a soft chime plays when they leave. EstateKeeper can also tell you who it was, in your chat log and on a card where your front door opens on them. Only you see it.

<a href="docs-src/screenshots/card-visitor-moving.webp"><img src="docs-src/screenshots/card-visitor-moving.webp" width="440" alt="The front door of a home opens, and Mira Example stands there and waves: Mira Example has just arrived"></a>

They're off until you turn them on, in **Settings › Notifications › Homes**, under **Visitors**:

<a href="docs-src/screenshots/settings-visitors.webp"><img src="docs-src/screenshots/settings-visitors.webp" width="600" alt="Settings, Notifications, Homes: under Visitors, the sounds for someone arriving and someone leaving, and the switch Name visitors, all turned on"></a>

### Gardening

What grows in every patch and flowerpot, with reminders to water and harvest. Say which seeds you want, and a growing plan works out the crosses, the soil, the cost and the days it takes.

<a href="docs-src/screenshots/gardening-today.webp"><img src="docs-src/screenshots/gardening-today.webp" width="100%" alt="Gardening: four gardens with what grows in each bed, today's tasks and the week ahead"></a>

### Shopping

What your projects still need, and lists for any item, planned as one trip over market boards, NPC merchants and exchanges for Poetics, scrips, hunt seals, Bicolor Gemstones or society currencies. Automatic shopping is an optional beta with [real risks](https://renomaly.github.io/EstateKeeper/guides/automatic-shopping/).

<a href="docs-src/screenshots/shopping-plan.webp"><img src="docs-src/screenshots/shopping-plan.webp" width="100%" alt="The shopping plan: three strategies with their prices, and the stops of the trip in order"></a>

### Caretaker

An assistant who lives in EstateKeeper. Ask him "What should I do now?" or "Show me plots with fewer than 3 entries", or how something is done, and he shows you step by step. He works on your computer alone.

### While you play

A mini window beside the game with only what's next, and reminders in good time. Each kind of news has a card with a scene of its own:

<a href="docs-src/screenshots/card-entries-moving.webp"><img src="docs-src/screenshots/card-entries-moving.webp" width="380" alt="A card: lottery entries closing in one day, with an hourglass running out"></a>
<a href="docs-src/screenshots/card-water-moving.webp"><img src="docs-src/screenshots/card-water-moving.webp" width="380" alt="A card: Water 3 crops today at Amberdome, with a watering can over a drooping flower"></a>

The mini window:

<a href="docs-src/screenshots/mini.webp"><img src="docs-src/screenshots/mini.webp" width="300" alt="The mini window: three characters and what each still has to do, a home that needs a visit, and the next stop of a shopping trip"></a>

The homes, characters and prices in these pictures are made up.

See [Features](https://renomaly.github.io/EstateKeeper/features/) and the [Guides](https://renomaly.github.io/EstateKeeper/guides/).

## Upcoming features

- **Garden care**: planting, watering and harvesting for you, optional and off by default

See the [roadmap](https://renomaly.github.io/EstateKeeper/roadmap/).

## Help and privacy

Ask in #help, report bugs in #bug-reports and share ideas in #suggestions on the [Renomaly Plugins Discord](https://discord.gg/eW2m95krF). Your data stays on your computer: see [Privacy](https://renomaly.github.io/EstateKeeper/privacy/).

## Credits

- Live plot availability and lottery entry counts come from [PaissaDB](https://zhu.codes/paissa), run by zhu.exe.
- The game Timers window offsets are based on [LlamaLibrary](https://github.com/nt153133/__LlamaLibrary)'s AgentContentsInfo (MIT licence, Copyright (c) 2022 nt153133).
- The gardening planner's seed pairs and growing times come from [FFXIV Gardening](https://www.ffxivgardening.com), used with their permission.
- Titles are set in [Jost](https://github.com/indestructible-type/Jost) and everything else in [Noto Sans](https://github.com/notofonts/latin-greek-cyrillic), both under the [SIL Open Font License](src/EstateKeeper/fonts/OFL.txt).

## Licence

Copyright (C) 2026 Renomaly. Licensed under the [GNU AGPL v3](LICENSE) (AGPL-3.0-only), including the original district icons and paintings. Code based on LlamaLibrary keeps its MIT notice. The seed pairs are FFXIV Gardening's work.
