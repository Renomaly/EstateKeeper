# EstateKeeper

A Dalamud plugin for Final Fantasy XIV that manages the housing ownership and lottery experience: plot watchlist, lottery deadlines, multi-character bid tracking, win odds, claim and demolition reminders, budgets, furnishing wishlists, estate maintenance and relocation planning.

Plot availability comes from [PaissaDB](https://github.com/zhudotexe/FFXIV_PaissaDB), the service behind PaissaHouse. EstateKeeper reads it; it does not duplicate PaissaHouse's crowdsourcing.

Status: in development (milestone 1: foundation).

## What works now

- `/estate` opens the dashboard. The lottery countdown sits at the top, with three tiles below it: active entries, gil deposited and items that need attention. Four tabs follow:
  - **Overview**: what needs doing now (check results, claim a win, collect a refund), this cycle's entries, the next phase and your characters.
  - **Entries**: record an entry after placing it at a placard, then mark it won or lost, claimed or missed, and refunded. EstateKeeper enforces one entry per character per cycle and tracks the claim deadline and the 90-day refund window.
  - **Estates**: placeholder for the ownership update (demolition timers).
  - **Schedule**: each lottery cycle shows its entry and results periods side by side, with a copy-deadline button. The number of cycles shown is configurable.
- `/estate config` or the cog button opens settings: alerts, worlds, account labels and the schedule.
- Characters are remembered when you log in with them.

## Layout

| Path | What it is |
| --- | --- |
| `src/EstateKeeper.Core` | Game-independent logic (lottery clock, deadline alerts, character registry, storage). Builds and tests on any OS. |
| `src/EstateKeeper` | The Dalamud plugin: windows, commands, notifications. Needs a Dalamud install to build. |
| `tests/EstateKeeper.Core.Tests` | Unit tests for the core library. |

## Building

```sh
dotnet test tests/EstateKeeper.Core.Tests
dotnet build src/EstateKeeper/EstateKeeper.csproj -c Release
```

The plugin build uses [Dalamud.NET.Sdk](https://github.com/goatcorp/Dalamud.NET.Sdk) 15 and .NET 10. It finds Dalamud through XIVLauncher's dev hooks folder, or through the `DALAMUD_HOME` environment variable.

## Data and privacy

Settings and tracked data stay on your computer, in Dalamud's plugin config folder (`estate-data.json`). Builds are deterministic and map source paths to `/_/`, so compiled files carry no local folder names.

## Lottery schedule

Cycles are 9 days: 5 days of entry, then 4 days of results, switching at 14:59 UTC. The clock counts from a known entry period (21 Aug 2026) and can be corrected from live data if the schedule ever shifts.

## Licence

[MIT](LICENSE).
