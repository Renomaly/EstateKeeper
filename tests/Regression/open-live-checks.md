# Open live checks (as of main 43341fb, 2026-12-19)

These are in-game checks that are still open: built, merged and tested offline, but never run live.

Run them on the Testing build from main. Report on PR #48 with one row per check: PASS, FAIL or NOT RUN, with evidence. For each finding, say whether the change caused it or it was there before.

This file is test documentation only. It doesn't ship.

**Names since Release 17:** Decorate is a project's or home's page in Homes, Retrieval is To retrieve, Furnishings you own is Everything you own, the Shopping Planner is Shopping › Plan, and the Watchlist is Plots › Watching.

**Budget:** keep live runs under ~2,000 gil. Use the scrip and Poetics checks only if the character has tokens.

## 1. Decorate and Shopping restructure (left over from `decorate-shopping-restructure.md`)
| # | Check | Where | Notes |
|---|---|---|---|
| 1.1 | Retrieval cards on real retainer and storeroom data | Main character, Decorate › a project › Retrieval, and Retrieval · all projects | PR 43. These need a large set of retrieval data. Check group by place and by item, "+ N more", "still needed here" and "already in this house". |
| 1.2 | "N to retrieve" Status column at its default width | Furnishings table on the main character | PR 45/46 follow-up. Shows "Partly owned" plus "N to retrieve", or the retrieve note with the status on hover. |
| 1.3 | Run report header with a long project name | Past runs › a report | Long names end in "…", and "owned before" is dropped when there's no room. |
| 1.4 | B4: switching list or tab during a run | Start a run, then switch Shopping lists and Decorate tabs | The run window keeps its own run, and nothing replaces it. |
| 1.5 | B5: delete a list that's part of a combined selection | Shopping › tick two lists › delete one | The plan drops it, with no ERR line. |
| 1.6 | D6: things that must still work | Decorate | Re:MakePlace import (it opens on Furnishings), the crafting materials fold, Artisan export, the goal budget link, and Furnishings you own. |
| 1.7 | E1: Retry with an Unresolved row | A retry of a run that missed something | Open **Review items** on Unresolved. It should list only real gaps, and no item that is outside the retry. |
| 1.8 | E2: Continue on an interrupted run | Interrupt a run (for example /xlplugins reload mid-run), then Continue | It reopens the run's sources. If its first list was deleted, it opens on the next list. |
| 1.9 | G3: empty and logged-out states | Shopping and Decorate | Check each of these: <br>• no projects <br>• no lists <br>• a project with nothing missing <br>• a list with every item left out <br>• logged out, which shows "Log in to fetch prices" |
| 1.10 | H2: merchant purchase | A list with one merchant-only item | The run walks to the merchant, buys the item and returns. |
| 1.11 | H3: Collect from retainers first | A project with a piece in a retainer | The run collects only the pieces the plan needs. |
| 1.12 | H4: hand-off when bags are full | Only if it's practical | Purchases go to the chosen retainers, and the run carries on. |
| 1.13 | Restore toast after a downgrade | Optional | Only if there's a safe way to trigger it. Expect "EstateKeeper restored your decorating data". Since Release 15 isn't out, the scrip run's currency label will still be lost: the owner accepted that. |

## 2. Scrip and Poetics exchange runs
| # | Check | Notes |
|---|---|---|
| 2.1 | Red Maggots, or another scrip exchange item, with the run started **outside Limsa** | PR 41. After the teleport, the run should take the aethernet shard if it's within 30 yalms of the aetheryte and saves more than 40 yalms, instead of walking. |
| 2.2 | The run window status "Arriving at the shard" | It shows during that hop, then clears once the zone settles. It never sticks. |
| 2.3 | A scrip exchange that isn't an InclusionShop (a ShopExchangeCurrency page) | Unverified live: the buy callback and dialog button node 17. Record the ledger lines. |
| 2.4 | The planner's exchange fallback for big stacks | PR 30 QA steps 7–8. An item listed only in stacks of 25–99 plans the exchange, says why, and names the nearest exchange. |

## 3. Notification quiet hours (PR 28)
| # | Check | Notes |
|---|---|---|
| 3.1 | An alert held during quiet hours | Set quiet hours to cover the next few minutes, then trigger a lottery or estate alert. There should be no sound or pop-up, but the chat line still prints. |
| 3.2 | The catch-up card when quiet hours end | It lists the held alerts. Turning off "Catch-up card when it ends" stops it. |
| 3.3 | Let through | "Home at risk" and "Visitors" still sound during quiet hours when they're ticked, and stay silent when they're not. |
| 3.4 | Login summary during quiet hours | It still shows; quiet hours don't affect it. |
| 3.5 | "Not tonight" link | It ends tonight's quiet hours only. |

## 4. Plot availability (PR 44, during the entry period until 21 Dec 15:00 UTC)
| # | Check | Notes |
|---|---|---|
| 4.1 | Browse counts on Adamantoise | This cycle / Next cycle / All. All should match the old All count. |
| 4.2 | An "Awaiting confirmation" plot | Hover the status line for the explanation. Opening its placard switches it to Taking entries, with a count and a chance. |
| 4.3 | An "Expected to take entries" plot | Its placard confirms it the same way. |
| 4.4 | More filters › Include unconfirmed plots | The "Incl. unconfirmed" chip appears, and × removes it. |
| 4.5 | Details window and Split panel for an unconfirmed plot | They show the status, the explanation and the last-seen line, not "Working out predictions". |
| 4.6 | Watchlist | A watched plot that isn't confirmed shows "Expected" or "Unconfirmed" with its last sighting. |
| 4.7 | Results period (from 21 Dec 15:00 UTC) | This cycle shows only the draw. Next cycle shows the "opens when entries reopen" plots. |
| 4.8 | PR 42: the placard of a plot shown as "Not taking entries right now" | For example Empyreum W23 P55. It fills in the count, "just now" and a chance. |
