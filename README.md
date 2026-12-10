# EstateKeeper

**Never miss a housing opportunity. Never forget a lottery entry. Never accidentally lose your home.**

A Dalamud plugin for Final Fantasy XIV that manages the housing ownership and lottery experience: plot watchlist, lottery deadlines, multi-character bid tracking, win odds, claim and demolition reminders, budgets, furnishing wishlists, estate maintenance and relocation planning.

Plot availability comes from [PaissaDB](https://github.com/zhudotexe/FFXIV_PaissaDB), the service behind PaissaHouse. EstateKeeper reads it; it does not duplicate PaissaHouse's crowdsourcing.

Status: in development. Stable is Release 3; everything below marked *(testing)* is in the Dalamud testing channel only.

## Features

### Dashboard and navigation
- `/estate` opens the main window: Overview, Lottery, Plots, Estates, Housing Planner and Schedule tabs. `/estate config` opens settings.
- Overview dashboard that answers three questions at a glance: what needs your attention (with deadlines), progress towards your housing goals, and the best opportunity for you *(testing)*. Owners also see their estates. Entries, watchlist, best plots and characters can be added with Customize, which also reorders sections. Everything on it clicks through to the entry, estate, goal or plot it's about *(testing)*.
- What's new window after an update, and a full changelog in Settings.

### Lottery
- Lottery countdown and full schedule (9-day cycles: 5 days entry, 4 days results), with alerts before entries and results close.
- Record entries for every character, then results, claims and refunds, with reminders for the claim deadline and the refund window.
- Reads For Sale placards: watch a plot or record your entry in one click. `/estate capture` records placard and chat data to help automate entry recording.
- Lottery record: wins, losses, win rate and a breakdown per character *(testing)*.

### Plots and live data
- Live plot data from PaissaDB over its websocket, the way PaissaHouse does it *(testing)*.
- Plots tab: watchlist and open-plot browser, ranked as housing opportunities with one plain reason per plot, and sorts such as best odds, lowest competition, best odds within budget and relocation opportunities *(ranking in testing)*. Plots your characters can't buy are hidden.
- Right-click a plot to travel there with Lifestream, copy its address or see its lottery history *(history in testing)*.
- Optional watchlist alerts: a watched plot opens, its competition changes, or a better plot fits the same goal *(testing)*.

### Predictions and odds
- Projected final entries and odds at the close for every lottery plot, learned from the plot itself, the same spot in other wards, similar plots, your world and your data centre, with recent lotteries counting more.
- Popularity bands (Highly sought-after to Very quiet) and bidding trends (Accelerating, Slower than expected, Late surge expected) *(trends in testing)*.
- Plot details card: last reported entries, projected range, current and projected odds, confidence and a key insight. Add your own entries (several characters, an FC, planned entries) without double counting *(testing)*.
- Housing supply: how many comparable plots are open this period, and unusual periods flagged. Supply only adjusts projections once finished lotteries show it helps *(testing)*.
- `/estate backtest` replays your finished lotteries and reports how projections compared with real counts and simple baselines *(testing)*.
- Settings > Predictions explains the method in plain words. Settings > Advanced shows collected data and prediction accuracy, exports diagnostics or history as CSV, and can rebuild or clear the history *(testing)*.

### Estates
- Tracks houses, apartments and private chambers your characters own, and when each was last visited.
- Demolition warnings at 30, 40 and 44 days without a visit, and upkeep chores such as watering, with reminders.

### Housing Planner
- Housing goals (for example a personal medium house or a small FC house) with Budget, Furnishings, Strategy and Relocation sections. Goal preferences are reused across the plugin.
- Gil per character and retainer, read automatically. Lottery deposits are kept apart from spendable gil (Fully funded, Funded if lottery refunded, Insufficient funds).
- Furnishing wishlist with Universalis market prices on request.
- Entry strategy: which plot each character should enter for the best chance at least one wins, within your deposit budget, with ownership-limit warnings per service account and world.
- Relocation planner: cost after the refund, and furnishings that won't come along.

### Settings and privacy
- Alerts by lottery entry, results and property, with sounds; missed alerts are shown at next login.
- Privacy page listing what EstateKeeper stores, reads and fetches. Recommended plugins with install buttons.

### Planned
Gardening (planting tracker, watering and harvest reminders, seed suggestions, optional auto-gardening, crossbreeding planner), FC airship and submarine voyages, chocobo stable reminders, furnishing layout backup, aquarium tracker, and housing NPCs and seasonal decor.

## Layout

| Path | What it is |
| --- | --- |
| `src/EstateKeeper.Core` | Game-independent logic (lottery clock, alerts, predictions, planning, evaluation, storage). Builds and tests on any OS. |
| `src/EstateKeeper` | The Dalamud plugin: windows, commands, notifications. Needs a Dalamud install to build. |
| `tests/EstateKeeper.Core.Tests` | Unit tests for the core library. |

## Building

```sh
dotnet test tests/EstateKeeper.Core.Tests
dotnet build src/EstateKeeper/EstateKeeper.csproj -c Release
```

The plugin build uses [Dalamud.NET.Sdk](https://github.com/goatcorp/Dalamud.NET.Sdk) 15 and .NET 10. It finds Dalamud through XIVLauncher's dev hooks folder, or through the `DALAMUD_HOME` environment variable.

## Data and privacy

Settings and tracked data stay on your computer, in Dalamud's plugin config folder (`estate-data.json`, with lottery history in `lottery-history.json`). Builds are deterministic and map source paths to `/_/`, so compiled files carry no local folder names.

## Lottery schedule

Cycles are 9 days: 5 days of entry, then 4 days of results, switching at 14:59 UTC. The clock counts from a known entry period (21 Aug 2026) and can be corrected from live data if the schedule ever shifts.

## Credits

- Live plot availability and lottery entry counts come from [PaissaDB](https://zhu.codes/paissa), run by zhu.exe.
- The game Timers window offsets are based on [LlamaLibrary](https://github.com/nt153133/__LlamaLibrary)'s AgentContentsInfo (MIT licence, Copyright (c) 2022 nt153133).
- Built on [Dalamud](https://github.com/goatcorp/Dalamud) and [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs).
- Optional travel to plots uses [Lifestream](https://github.com/NightmareXIV/Lifestream) when it's installed.

## Licence

Copyright (C) 2026 Renomaly

EstateKeeper is free software: you can redistribute it and/or modify it under the terms of the [GNU Affero General Public License version 3](LICENSE) (AGPL-3.0-only) as published by the Free Software Foundation.

EstateKeeper is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the [licence](LICENSE) for details.

The district icons are original artwork made for EstateKeeper (sources in `art/districts`) and are covered by the same licence. Code based on LlamaLibrary keeps its MIT notice, which the AGPL allows.

FINAL FANTASY XIV © SQUARE ENIX CO., LTD. All rights reserved. EstateKeeper is an unofficial fan-made tool and is not affiliated with or endorsed by Square Enix.
