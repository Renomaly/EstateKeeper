# Before a stable release: in-game checks

The testing and stable builds ship the same features. `TestingFeatures` in `build.yml` only changes the channel name, so nothing is held back from stable by itself. Go through this list before publishing stable.

This file is test documentation only. It doesn't ship.

## 1. Read from the game's own text (English client)
A game patch can change this wording, so check these again after every major patch.

| # | Check | Expected | Last seen working |
|---|---|---|---|
| 1.1 | Open a lottery plot's placard | The plot card shows the game's participant count and "just now" | 2026-12-23 (PR 91) |
| 1.2 | Enter a lottery | The entry is recorded by itself, with its lottery number | |
| 1.3 | Enter on a plot open to both personal and Free Company buyers | The entry is recorded for the buyer that was picked | |
| 1.4 | Open the placard after a loss and collect the deposit | The entry becomes Not won, then Refunded | |
| 1.5 | Open the placard after a win and claim the plot | The entry becomes Won, then Claimed | |

## 2. Never confirmed in game
| # | Check | Expected | Notes |
|---|---|---|---|
| 2.1 | Demolition timer | `/estate timers` prints the same days as the game's Timers window | Needs a house with a demolition date, which may only appear from about 30 days. 2026-12-23: with nothing scheduled, both show none. |
| 2.2 | "Live data paused" after a real connection loss | The line appears on the Overview, and goes away by itself once PaissaDB is connected again | Passed 2026-12-23 on a build that really drops the connection (PR 100). |
| 2.3 | "Some features only work with the game in English" | Shows on the Overview of a French, German or Japanese client until Got it is pressed, and never on an English one | Passed 2026-12-23 in French, and never shown in English (PR 100). |
| 2.4 | An exterior already installed on the house | Stand on the plot for 15 seconds. The exterior counts as owned, and the log has a "Furnishings: installed outside:" line | Passed 2026-12-23 on a Dev build of the release code (PR 100). Needs a house with a bought exterior. |

Say so in the release notes if a check in this section is still open.

## 3. Always
| # | Check | Expected |
|---|---|---|
| 3.1 | Update from the current stable build | Entries, estates, projects and settings are all still there |
| 3.2 | One small shopping run (under 2,000 gil) | It buys what the review showed, and the report matches |
| 3.3 | Dalamud log after 10 minutes of play | No `update failed` lines and no exceptions from EstateKeeper |

Also go through any rows still open in `open-live-checks.md`.
