# EstateKeeper

**Find your home. Make it yours.**

EstateKeeper is a free Dalamud plugin for Final Fantasy XIV that keeps everything about housing in one window: the plots for sale with live entry counts and your estimated chances, the lottery entries of every character, your homes and the days left before demolition, decorating projects, and smart shopping for all of it.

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

- **House Hunt**: every plot for sale on your worlds, with entry counts from PaissaDB, your estimated chance, saved search alerts, a watchlist and Compare. Entries, results and refunds record themselves on every character, with reminders in good time. Plan works out what a house costs and how to use your entries.
- **Homes**: a page for every house, apartment and private chamber, with demolition reminders, chores and notes. Decorate in five steps, from a Re:MakePlace layout or from every furnishing in the game, with or without a house. The Address Book takes you to friends' houses.
- **Shopping**: what your projects still need, and lists for any item, planned as one trip over market boards, NPC merchants and exchanges for Poetics or scrips. Automatic shopping is an optional beta with [real risks](https://renomaly.github.io/EstateKeeper/guides/automatic-shopping/).
- **While you play**: a mini window beside the game with only what's next, and reminders in good time.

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
