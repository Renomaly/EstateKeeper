# Regression plan: Decorate and Shopping restructure (Phase 7)

The full in-game regression for the restructure (PRs #31, #35, #39, #43, #45, #46), run by DalamudQA on the Testing build from main.
Rule of the restructure: **Decorate tells me what I need. Shopping helps me get it.**

This file is test documentation only. It doesn't ship.

## Setup
- Use the test character with the Dev build at main, plus one Testing install for the upgrade checks in section I.
- Data needed:
  - Two Decorate projects. One should have retainer/storeroom pieces and missing pieces.
  - The Unsorted wishlist with 1–2 items.
  - Two shopping lists. Between them they need one item on both lists, and one item wanted NQ only on one list and HQ only on the other.
- Budget for live runs: keep it under ~2,000 gil. Use cheap items such as Maple Lumber, Cotton Yarn and Bronze Ingot.
- Record ERR lines from `/xllog` for every section.

## A. Shopping tab with the beta off (stable players)
1. Turn automatic shopping off. The Shopping tab still shows, with the views To buy, Plan and Past runs.
2. The rail has two groups: "From Decorate" (projects with missing pieces, read-only) and "Your lists" (editable).
3. Plan shows strategies, stops, map flags and Export list. "Review plan" opens the review, and Start is greyed with its reason shown under it.
4. "Turn it on in Settings" opens Settings › Shopping.

## B. Sources and combined plans
1. Tick two lists and a project. The header says "3 sources", and the For tags appear on each item.
2. The item that is on both lists counts its owned pieces once. The To buy count, the Plan total and the review agree.
3. Untick In trip on an item. It leaves the count, the Plan and the review, and shows "Left out of this trip".
4. Switching to another list or tab never replaces an active or interrupted run. The run window keeps its own list.
5. Delete a list that is part of the combined selection. The plan drops it and no error appears.

## C. Quality (NQ only / HQ only / Any)
1. NQ only ×2 plus HQ only ×1 of the same item: the Plan shows "Name (NQ)" and "Name (HQ)" as separate needs.
2. With no HQ listings, the HQ piece is named as short (amber), and the NQ purchase still goes ahead.
3. Owned HQ pieces count first for HQ-only lines; Any never takes a piece a stricter line needs.
4. **Live:** run a small mixed-quality plan. The ledger, the report and Past runs keep the quality per line, and the purchases are credited to the right list.

## D. Decorate
1. A project opens on Furnishings, and so does a new or imported project. The summary shows missing, owned, retrieve and the estimate.
2. The Status column reads "Partly owned", with "N to retrieve" when it fits and on hover when it doesn't.
3. Retrieval view: group by place and by item, "+ N more" per card, notes such as "still needed here" and "already in this house", and the other-characters footnote.
4. "Retrieval · all projects" counts each piece once across projects.
5. "Shop for N missing ›" opens Shopping To buy with the project. Item details › "Compare prices in Shopping ›" opens and scrolls to that item's row.
6. These still work: Re:MakePlace import, crafting materials and Artisan export, the goal budget link, and Furnishings you own.

## E. Deep links and run state
1. **Live:** start a two-list run and stop it after the first purchase.
   - The report's Retry remaining reopens both sources in Plan.
   - The breakdown shows "Not in this retry" for the pieces the run didn't miss.
2. Continue run on an interrupted run reopens its sources. If the first list was deleted, it reopens on the next one.
3. Back to planner, from the report and from the review, opens the Plan for the run's selection, even when the main window is on another tab.
4. With the review open over Decorate, edit a quantity. The review updates within a second.
5. Past runs shows one record per combined run, with each source's lines. The login summary skips runs whose lists are all deleted.

## F. Settings
1. Settings › Decorate shows only "What counts as owned" and "Open Shopping settings ›".
2. Settings › Shopping has the beta switch, then Purchasing, Travel, Retainers and Pricing. All values are kept from before the update.
3. Search for "Pay up to", "Retainers to use", "Pieces on other characters" and "Live price updates". Each lands on its row and flashes it.
4. At the narrowest Settings width, the beta switch stays on screen.

## G. Narrow windows (~450 px) and empty, loading, error and no-price states
1. Plan:
   - The buttons wrap one by one.
   - The strategy cards and tiles shorten with "…".
   - The header doesn't overlap the primary button.
   - The stops line shortens.
2. To buy: item names never disappear, and Quality, Want and Have hide in that order.
3. Empty states to check:
   - no projects
   - no lists
   - a project with nothing missing
   - a list with every item left out
   - the Retrieval view with nothing to retrieve
4. Prices:
   - Logged out: "Log in to fetch prices".
   - While fetching: "Working out the route".
   - Items never priced show "No listings yet".
   - After Refresh prices, the status names the region and says the plan uses Shop in.

## H. Purchases and travel (live, small)
1. A single-list market run on one world, with Return home on.
2. A merchant item, and one Poetics or scrip exchange item if any tokens are on hand.
3. Collect from retainers first: the run collects only the pieces the plan needs.
4. A full-bag hand-off to retainers, if practical.

## I. Saved data
A dev plugin's version comes from its manifest, not from the DLL. For a live version-change test, change `AssemblyVersion` in the dev manifest too, or no version backup is made.

1. Upgrade from stable 0.1.0.531 to Testing. Projects, lists, history, settings and in-progress ledgers are all kept.
2. Downgrade from Testing to stable and back again. The decorating data is restored and the toast shows.
3. Settings that were moved between pages keep their values. No saved key changed in Phase 6.

## Report
- Give one row per step: PASS, FAIL or NOT RUN, with evidence (screenshot names or ledger lines).
- List findings separately, marked as caused by the restructure or pre-existing.
