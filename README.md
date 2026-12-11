# EstateKeeper

**Never miss a housing opportunity. Never forget a lottery entry. Never accidentally lose your home.**

A Dalamud plugin for Final Fantasy XIV that manages the housing ownership and lottery experience: plot browsing and comparison, lottery deadlines, entries across all your characters, winning chances, claim and demolition reminders, budgets, furnishing wishlists, estate upkeep and relocation planning.

Plot availability comes from [PaissaDB](https://github.com/zhudotexe/FFXIV_PaissaDB), the service behind PaissaHouse. EstateKeeper reads it; it does not duplicate PaissaHouse's crowdsourcing.

Status: in development. Stable is Release 4 (0.1.0.197). Anything marked *(testing)* is in the Dalamud testing channel only.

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
  - **Browse plots**: housing opportunities ranked by estimated chance, with one plain reason per plot, quick filters and sorts (lowest competition, best chance within budget, relocation opportunities and more). One tab per watched world. **List** view is a compact list with the selected plot's details in a side panel; **Cards** view shows two plot cards per row. Plots your characters can't buy are hidden.
  - **Watchlist**: plots you're keeping an eye on, open or not, marked Favourite, Would like or Backup.
  - **Compare**: up to three watched plots side by side.
- Every count shows when it was scanned ("140 entries", "scanned 2 hours ago"), in amber when it may be out of date.
- Plot details: estimated winning chance with its range, chance if entries closed now, expected entries, confidence, eligibility, budget, a key insight and a graph of entries over the entry period. Simulate entries (what-ifs for your entries, a late rush, stacking or spreading) opens in place.
- Travel to a plot with Lifestream (button or right-click), copy its address or see its lottery history.
- Optional watchlist alerts: a watched plot opens, its competition changes, or a better plot fits the same goal.

### Predictions
- Expected final entries and winning chances for every lottery plot, learned from the plot itself, the same spot in other wards, similar plots, your world and your data centre, with recent lotteries counting more. Expected entries are totals and never below the current count.
- Popularity (Highly sought-after to Very quiet) and entry trends (Accelerating, Slower than expected, Late surge expected).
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

### Planned
Gardening (planting tracker, watering and harvest reminders, seed suggestions, optional auto-gardening, crossbreeding planner), FC airship and submarine voyages, chocobo stable reminders, furnishing layout backup, aquarium tracker, dream plot tracking, and housing NPCs and seasonal decor.

## Collector

`src/EstateKeeper.Collector` is a small always-on PaissaDB client, run on a server with PaissaDB's maintainer's permission. It records lottery entry counts as they change, uploads them daily to a private data repository, and the plugin build bundles the past 120 days of counts (and up to 3 years of final results) into each release, so predictions and entry graphs don't start from nothing. Setup steps are in [`collector/README.md`](collector/README.md).

## Layout

| Path | What it is |
| --- | --- |
| `src/EstateKeeper.Core` | Game-independent logic (lottery clock, alerts, predictions, planning, evaluation, storage). Builds and tests on any OS. |
| `src/EstateKeeper` | The Dalamud plugin: windows, commands, notifications. Needs a Dalamud install to build. |
| `src/EstateKeeper.Collector` | The PaissaDB collector and the `bundle` command the build uses. |
| `collector` | Server setup and daily upload scripts for the collector. |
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
