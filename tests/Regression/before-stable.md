# Before a stable release: in-game checks

The testing and stable builds ship the same features, except automatic gardening: it's released on its own, later than the rest of Gardening (`Features.AutomaticGardening`). `TestingFeatures` in `build.yml` tells the two apart. Nothing else is held back from stable by itself, so go through this list before publishing stable.

A QA or Dev build made with `-p:AsStable=true` leaves out all of Gardening (`Features.Gardening`), as stable did until it had been tested, so it can be held back again if it has to be.

This file is test documentation only. It doesn't ship.

## 1. Read from the game's own text (English client)
A game patch can change this wording, so check these again after every major patch.

| # | Check | Expected | Last seen working |
|---|---|---|---|
| 1.1 | Open a lottery plot's placard | The plot card shows the game's participant count and "just now" | 2026-12-23 (PR 91) |
| 1.2 | Enter a lottery | The entry is recorded by itself, with its lottery number | 2026-12-28 (Release 18) |
| 1.3 | Enter on a plot open to both personal and Free Company buyers | The entry is recorded for the buyer that was picked | 2026-12-28 (Release 18) |
| 1.4 | Open the placard after a loss and collect the deposit | The entry says "Not won", then "Collected", with the amount that came back. Gil from anything else, before or after, changes no entry | |
| 1.5 | Open the placard after a win and claim the plot | The entry becomes Won, then Claimed | |

## 2. Never confirmed in game
| # | Check | Expected | Notes |
|---|---|---|---|
| 2.1 | Demolition timer | `/estate timers` prints the same days as the game's Timers window | Needs a house with a demolition date, which may only appear from about 30 days. 2026-12-23: with nothing scheduled, both show none. |
| 2.2 | "Live data paused" after a real connection loss | The line appears on This cycle, and goes away by itself once PaissaDB is connected again | Passed 2026-12-23 on a build that really drops the connection (PR 100). |
| 2.3 | "Some features only work with the game in English" | Shows on This cycle of a French, German or Japanese client until Got it is pressed, and never on an English one | Passed 2026-12-23 in French, and never shown in English (PR 100). |
| 2.4 | An exterior already installed on the house | Stand on the plot for 15 seconds. The exterior counts as owned, and the log has a "Furnishings: installed outside:" line | Passed 2026-12-23 on a Dev build of the release code (PR 100). Needs a house with a bought exterior. |
| 2.5 | Travel to a bell, on a project's To retrieve | From a zone without a bell it teleports, walks to the bell and stops there. It never rings it. Stop ends the trip | New in Release 17 (PR 126). Costs a teleport fee. The QA build has no such trip. |
| 2.6 | "You're here" on Open the layout | The blue dot is where the character stands, in a small, medium and large house and on every floor | New in Release 17 (PR 126). |
| 2.7 | A home's own picture from a real GPose screenshot | It fills the header, and is still there after a restart | New in Release 17 (PR 126). |
| 2.8 | The win screen after a real win | It shows once, with the right plot and claim day, and never again after a reload | New in Release 17 (PR 123). Results are out until 25 December 14:59 UTC, then again from 30 December 14:59 UTC. The QA build's `lottery` and `placard` commands passed. |
| 2.9 | Click through, on the main window and the shopping run's window (Settings › Appearance) and on the mini window (Let clicks through it) | A click in the middle of a page reaches the game behind it. Settings still takes clicks, so it can be turned off again | New in Release 17. Before, only a window's edges let clicks through. Needs the real mouse: the QA build's commands press buttons without it. |
| 2.10 | The mini window in a real duty | Hidden there, and back in its place after it. With Show it in duties it stays | New in Release 17. Any duty will do. |
| 2.11 | A shopping run whose walk gets stuck | It goes round what's in the way within about 10 seconds, or takes another shard or bell. Stop still ends the walk at once | New in Release 17 (PR 129). The QA build has the scenarios `merchant-way-round`, `merchant-way-round-ended`, `merchant-way-round-held`, `merchant-way-blocked`, `merchant-goblet-way-round` and `market-way-round`. |
| 2.12 | A house's name from its placard | Open the placard of a house without a name: the home and its Address Book entry are called that. A name you typed or cleared stays | New in Release 17 (PR 129). |
| 2.13 | The deadline at the top right, on Homes and Shopping | It's there only for a deadline of your own within a week, and a click opens what it's about: House Hunt's This cycle, or the home to visit. The names House Hunt, Homes and Shopping never move | New in Release 17. The QA build's `lottery` command shows it at any day. |
| 2.14 | House pictures on This cycle behind Change, and in Best chances now, while entries are open | Each plot has its district's house, rows are equally tall and nothing is cut off | New in Release 17 (PR 129). From 26 December, 1:59 AM Sydney. |
| 2.15 | Several characters on This cycle and in "Who enters here" | Each has a row of their own, with their own chance and trip | New in Release 17. The QA character is alone, so this needs a second one. |
| 2.16 | Loading EstateKeeper | The first load after an update of the game reads the map files and may freeze once. Every load after it says "in the file from an earlier load" in the log, with the same number of merchants, and doesn't freeze | New in Release 17 (PR 131). |
| 2.17 | Visiting another data centre for 8 minutes | The company house keeps its visit line and its members, there and back home | New in Release 17. |
| 2.18 | A question and the Lottery history while the game's chat and another plugin's window are open | Both can be clicked and typed in, and the question stays open. The page behind it doesn't answer until the question is closed | New in Release 17. |
| 2.19 | Visiting a home and its yard for a minute each without opening the furnishing list | "Placed" stays the same for both, also with walls on partitions. After opening the list, a piece that's picked up goes from "Placed" within 10 seconds | New in Release 17 (PR 135). The game only fills these lists once the furnishing list or the layout mode is opened. |
| 2.20 | Closing EstateKeeper after the mini window was open | Open the mini window, open the whole one from it, and close that with the X, with Escape and with `/estate`. Nothing is left on the screen. With Settings › Appearance › Show mini window when closing on, the mini window comes back each time | New after Release 17. Escape needs a real key press. |
| 2.21 | Chores that tick themselves (Homes, the Chores list) | With the suggested chores added: tending a crop, training a chocobo, cleaning a stable and opening the retainers each tick theirs within a second or two, at any of your homes. A chore set to one home only ticks there. Opening the retainers during a shopping run ticks nothing. "Check the mail" isn't offered, and one added in testing still ticks. "Daily roulettes" and "Tribal quests" show the same numbers as the Duty Finder and the quest allowances, tick when all are finished, follow the character you log in with, and start over after the daily reset | New after Release 18. The QA build's `placard chore` pretends the work. A chore of your own that sounds like what you did asks "Was that it?" and stays yours to tick. The real messages, windows and counts still need one real try each. |
| 2.22 | A list item paid with hunt seals, one with Bicolor gemstones and one with an allied society's currency | The review names the currency and what you hold. The run opens the trader's shop (window ShopExchangeCurrency), spends exactly the planned amount and no gil. An item behind a quest you haven't done says which quest, and isn't bought | New after Release 18. The run tests have `exchange-seals-and-gemstones`. Passed 2026-12-30 in one real run with Sacks of Nuts, Fae Fancies and Bicolor Gemstones. Allied and Centurio Seals, and an item behind a quest, haven't had a real try. |
| 2.23 | Updating from a version that kept chores with each home | Every chore is in the one list on Homes, with its last time and its bell. The same one from several homes is there once. A chore of your own still names its home when you have more than one | New after Release 18. Take the saved data of Release 18 with chores at two homes. |
| 2.24 | PaissaDB's daily close | After more than 24 hours with the game open and EstateKeeper's window closed, the log has "PaissaDB closed the connection, as it does once a day", then "PaissaDB connected again" within a minute, and one "Loading ... again" line for each watched world | New after Release 19. The reconnect passed 2027-01-02 with a Dev build's `/estatedev dailyclose` (PR 229). Still unseen: the real close, which needs the game left open for a day, and the "Loading ... again" line, which comes once 30 minutes have passed since that world's last load. |

Say so in the release notes if a check in this section is still open.

## 3. Always
| # | Check | Expected |
|---|---|---|
| 3.1 | Update from the current stable build | Entries, estates, projects and settings are all still there. What's new opens once. From Release 18 to 19, every home's chores are in the one list on Homes |
| 3.2 | One small shopping run (under 2,000 gil) | It buys what the review showed, and the report matches |
| 3.3 | Dalamud log after 10 minutes of play | No `update failed` lines and no exceptions from EstateKeeper |
| 3.4 | Gardening, while it's held back: open every place, Settings and its search, and stand in a yard with a garden patch | Three places: House Hunt, Homes and Shopping. No garden button, no garden line under a home, no reminder and nothing in the login summary. Back in a testing build, gardens, plans and their lists are as they were |

Also go through any rows still open in `open-live-checks.md`.
