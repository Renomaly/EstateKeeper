# EstateKeeper

**Find your home. Make it yours.**

EstateKeeper is a free Dalamud plugin for Final Fantasy XIV that covers the whole housing journey: finding a plot with live entry counts and estimated chances, tracking lottery entries on every character, keeping your home safe from demolition, planning budgets and relocations, and planning decoration projects with smart shopping.

**Website, guides and changelog: [renomaly.github.io/EstateKeeper](https://renomaly.github.io/EstateKeeper/)**

> **EstateKeeper never updates PaissaDB.** It reads placards and wards for you only, and never uploads anything. It just downloads the public plot list. Entry counts come from players using the separate PaissaHouse plugin, so install that if you want to help keep them up to date.

## Install

EstateKeeper is in a custom plugin repository, not Dalamud's official list.

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, tick **Enabled** and click the **+** button:
   ```
   https://raw.githubusercontent.com/Renomaly/Renomaly-Plugins/main/pluginmaster.json
   ```
3. Click **Save and Close**, then type `/xlplugins`, search for **EstateKeeper** and install it.
4. Type `/estate` to open it.

Stable is recommended. To try features early, turn on **Get plugin testing builds** in the same tab. More in the [install guide](https://renomaly.github.io/EstateKeeper/install/).

## What it does

- **Find a plot**: open plots on your worlds with entry counts from PaissaDB, estimated chances, filters, saved search alerts, a watchlist and Compare.
- **Enter the lottery**: entries record themselves on every character, with reminders for deadlines, claims and refunds, a To do list, a login summary of what needs you, and a strategy planner for one plot or several.
- **Keep your home**: demolition reminders for every house, apartment and private chambers.
- **Plan**: housing goals with a suggested next step, savings, goal paths, entry strategy and relocation costs.
- **Decorate and shop**: Re:MakePlace imports you can update from the file, owned, missing and stored furnishings, shopping lists for any item (market board, NPC merchants and scrip exchanges) and a Shopping Planner with three strategies. Automatic shopping is an optional beta with [real risks](https://renomaly.github.io/EstateKeeper/guides/automatic-shopping/).

See [Features](https://renomaly.github.io/EstateKeeper/features/) and the [Guides](https://renomaly.github.io/EstateKeeper/guides/).

## Upcoming features

1. **Gardening tracker**: what's planted where, with watering and harvest reminders

See the [roadmap](https://renomaly.github.io/EstateKeeper/roadmap/).

## Help and privacy

Ask in #help, report bugs in #bug-reports and share ideas in #suggestions on the [Renomaly Plugins Discord](https://discord.gg/eW2m95krF). Your data stays on your computer: see [Privacy](https://renomaly.github.io/EstateKeeper/privacy/).

## Credits

- Live plot availability and lottery entry counts come from [PaissaDB](https://zhu.codes/paissa), run by zhu.exe.
- The game Timers window offsets are based on [LlamaLibrary](https://github.com/nt153133/__LlamaLibrary)'s AgentContentsInfo (MIT licence, Copyright (c) 2022 nt153133).
- Titles are set in [Jost](https://github.com/indestructible-type/Jost) and everything else in [Noto Sans](https://github.com/notofonts/latin-greek-cyrillic), both under the [SIL Open Font License](src/EstateKeeper/fonts/OFL.txt).

## Licence

Copyright (C) 2026 Renomaly. Licensed under the [GNU AGPL v3](LICENSE) (AGPL-3.0-only), including the original district icons and paintings. Code based on LlamaLibrary keeps its MIT notice.
