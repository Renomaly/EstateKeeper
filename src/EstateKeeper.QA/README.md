# EstateKeeper QA build

A separate test build of EstateKeeper for the DalamudQA framework. It is **never published**.

```
dotnet build src/EstateKeeper/EstateKeeper.csproj -c QA     # -> src/EstateKeeper/bin/QA/EstateKeeperQA.dll + EstateKeeperQA.json
```

## What makes it safe

| Requirement | How |
| --- | --- |
| Compile-time separation | `Configuration=QA` defines `QA_BUILD` and compiles in `src/EstateKeeper.QA` and `src/EstateKeeper/Qa`. Release builds remove `Qa/**` and never see this project. Built without debug info, the Release DLL of this branch is byte-identical to `main`'s. |
| Distinct identity, isolated storage | Assembly and internal name `EstateKeeperQA`, so Dalamud gives it `pluginConfigs/EstateKeeperQA.json` and `pluginConfigs/EstateKeeperQA/`. Command `/estateqa`. |
| Never touches real data | `IsolationGuard` runs first in the constructor, before any settings or data are read. It refuses to load unless the folder and settings file are the `EstateKeeperQA` ones, don't overlap the real ones, aren't inside a folder named `EstateKeeper`, and nothing on the path is a link or junction. Every write in the plugin goes under the config folder Dalamud gives it. |
| Fail closed | Any isolation doubt throws, so Dalamud does not load the plugin at all. |
| Never beside the real plugin | Refuses to load if `EstateKeeper` is loaded, and halts (closes its windows, stops its updates) if it is loaded later. |
| QA MODE indicator | Every window title starts with `[QA MODE]`; a banner sits at the top of the game window (it takes no input). |
| No live network, no fallback | Every HTTP client uses `SimulatedHttpHandler`, which has no inner handler: unscripted requests get a simulated 503. Live feeds (PaissaDB, Universalis websockets) throw before connecting. Scripted answers come from `pluginConfigs/EstateKeeperQA/simulation/*.http.json`. |
| No game actions | Automatic shopping is compiled to `false` (every purchase, shopping teleport, walk, NPC talk and retainer step asks it first); other-plugin integrations (Lifestream travel, vnavmesh walking, Artisan) report "not loaded"; the estate teleport list is refused. |
| Test commands stay inside | DalamudQA can press and fill in this build's named controls over in-process IPC (`Qa/QaCommands.cs`), only after switching background mode on. A command does nothing a click in this build can't, acts once, and is refused for a greyed-out, hidden or covered control. The names (`Qa/TestHook.cs`) are compiled out of every published build; the Dev build takes a few of them, within the limits in `Dev/RealRunLimit.cs`. |
| The test pointer stays inside | In background mode a pointer of the build's own (`Qa/QaPointer.cs`) can click, right-click, hover, drag and scroll on any page. It exists only while this plugin's windows draw (`Qa/QaStage.cs`) and only acts on them: a click where another window is in front, or where nothing would take a player's click, is refused. So is a right-click that opens no menu, and a click behind an open menu: like a player's, it only closes the menu. The real mouse, the interface scale and the style are put back before anything else draws. Reading a page (`Qa/QaPageReader.cs`) looks only at this plugin's own windows. |
| Proven by tests | `tests/EstateKeeper.QA.Tests` checks the guards, proves an unscripted request opens no connection, and reads the plugin's source as the QA build compiles it to fail on any new live call site. |
| Never released | CI's QA safeguard tests block publishing; the package check fails a release containing any QA marker; the QA build job uploads nothing. |

## Caretaker's outfits

Caretaker wears an outfit only while one of the game's yearly events runs. In background mode `{"op":"outfit","id":"Starlight"}` has it wear one at any time of the year, seen the next time it's drawn: `Starlight`, `Heavensturn`, `Valentiones`, `LittleLadies`, `Hatching`, `Moonfire`, `Rising`, `AllSaints`, or `None` for its own scarf. Without an `id` it goes by the game again. The switch "Seasonal outfits" in Settings counts as always.

## Made-up gardens

The command `garden` puts made-up gardens on the QA store's homes, and sets the homes' own ones aside until background mode ends. `mixed` has beds in every state, `large` three deluxe patches, `none` no garden at all. Three show what EstateKeeper says before every crop was clicked: in `fresh` nobody has seen the garden, in `unclicked` the game has shown that crops grow in all beds of the patch (and which ones, but for two), and in `partly` half of them were clicked. `stand`, `hinder` and `remind` say where the player is, what goes wrong, and that it's time for a reminder.

## A pretend world for Gardening

Crops take days and growing plans take weeks, so the QA build can start a pretend world (`GardenWorld.cs`) with homes, patches, bags, gil, shops and a clock of its own. EstateKeeper's real planner, gardener and shopping run work in it. The world knows nothing of EstateKeeper: its growing rules (`GardenRules.cs`) are written a second time, and a test fails if either side uses the other's.

DalamudQA sends the command `{"op":"world","id":"…","text":"…"}` in background mode:

| id | text | What it does |
| --- | --- | --- |
| `start` | `round 50000 \| oblong \| deluxe deluxe flowerpot` | A world with these patches, homes apart by a bar. Flowerpots stand in the house and are counted after the patches. The number is the player's gil. It stands in for the first homes the QA store knows. |
| `move` | `24h`, `3d`, `2w`, `next` | Moves Gardening's clock on, or to the next change of a crop. Nothing else in EstateKeeper goes by that clock. |
| `luck` | `average`, `none`, `poor 1`, `rolled 1`, `without 7750 1` | How crosses turn out. The same number always gives the same luck, so two plans can be compared. |
| `give`, `fetch` | `7731 4`, `7731 4 retainer` | Puts items into the bags or with the retainer, or fetches what the retainer has. |
| `use` | `8166 4` | The player uses up what's in their bags, such as onions. |
| `price` | `8183 95000`, `8183 none` | What one costs on the market board from now on, or that nobody sells it. |
| `shop` | | Loads the world's shops into the simulated shopping run again, after a scenario or `off` was loaded instead. `start` does it too, and from then on the shops, bags and gil follow the world by themselves. Automatic shopping counts as on while they're loaded. |
| `player`, `neighbour` | `water 1.1.3`, `harvest 1.1.3`, `remove 1.1.3`, `plant 1.1.3 8182` | Someone does something EstateKeeper doesn't see, at a home, patch and bed. |
| `hand` | nothing, or `1` | The player does all of today's tasks their supplies are there for, bed by bed as the plans' pages and planting guides say, and EstateKeeper sees it. With a number only at that home. For playing a plan with automatic gardening off. |
| `gather` | | The player gathers what the plans' next stages leave to them, or trades seals for it: the seeds of a plan with "I'll gather", and those of the seven crops that only come for Allied Seals. |
| `gatherer` | `works`, `busy`, `gone`, `gives up 5`, `gone 5`, `silent`, `player stops` | How the pretend Gather & Chill behaves: it gathers, takes no job, or isn't there; it gives up or disappears after five more things; it never brings anything; or somebody presses its own Stop button. |
| `gathernow`, `gatherstop` | | The player presses "Gather now" for the plans with "Gather for me", or stops that. |
| `correct` | `1.1.3 water`, `1.1.3 empty`, `1.1.3 soil 7767`, `1.1.3 crop 8182 2d`, `1.1.3 harvest 7 7750 1d`, `1.1.3 received 7 none` | The player sets a bed right on its page: what's there, or what came out. After the days of `crop` its soil can follow, and after those of `harvest` the seed that stands there now. The snapshot lists the player's records. |
| `undo` | nothing, or `3` | Takes the player's last record back, or the third. What the game has shown since stays. |
| `cross` | `1.1 7728 7750 7766`, `1.1 7728 7750 7766 once` | The player chooses a cross for the empty beds of a patch without a plan: which seed goes in, the seed it's for, and the soil. The crops beside them are planted again too, unless it's `once`. |
| `early` | `1.1 replant`, `1.1 keep`, `1.1 harvest` | What happens to the crops there that are ready before their partners. |
| `check` | `1` | The player wants that home's garden checked again: nothing is bought or planted for it until every bed has been seen. |
| `store`, `back` | `1.1`, `1.1 unseen` | The player puts a patch into the outdoor storeroom, where its crops' time stands still, or places it again. EstateKeeper sees it, unless it's `unseen`. |
| `forget` | `1.1` | The player says that a stored patch won't come back. |
| `swap` | `1.1` | The player stores a patch as it is, places the Deluxe Garden Patch from their bags in its stead (`give 7130 1` first), and says so on the garden's page. A patch with crops is counted after the others from then on. |
| `character` | `2`, `2 50000`, `0` | The player logs in with another character, who has their own bags, retainer and gil (the second number, the first time). `0` logs out. |
| `hinder` | `moved`, `fight`, `left`, `silent`, `unseen` or nothing | Breaks the work off, stops the game answering, or loses the connection right after the next step was done. |
| `room` | `0` | How many more kinds of items fit into the bags. |
| `stand`, `look` | `1`, `1 inside` | Puts the player at a home, in its yard or `inside`, or has EstateKeeper see all its beds. In a round they go in and out by themselves. |
| `restart` | | EstateKeeper starts afresh, with only what it saved. |
| `end` | | The world goes away, and the store's own gardens, plans and harvests come back. That also happens when background mode ends. |

The snapshot's `garden.world` holds the clock, the bags, every bed as it is beside what EstateKeeper thinks it is, the plans, the last lines of the world's books, and `wrong`: what those books find wrong. It has to stay empty. `tests/EstateKeeper.Run.Tests/GardenMistakeTests.cs` makes mistakes on purpose and checks that each is named there.

While the page `Research` is open, the snapshot's `garden.research` holds what it shows: the crops of its list with where their seeds come from and today's prices, or every cross that was found, as `36+46: 50 44.5%, 37 44.5%, Assumed`. With `research.ask.1.empty` to `research.ask.3.empty` pressed that's all 2,795, to compare with `src/EstateKeeper.Core/Gardening/Crosses.txt` pair by pair. `research.ask.1` opens the list of seeds, and `research.pick.46` chooses one by its number there.

While the page `Guide` is open, the snapshot's `garden.guide` holds what it shows: the open part, topic and choice, every suggestion (`kind`, `home`, `title`, `why`, `gain`, and `does`, what its button says), how many are hidden, and how much of the time something grew in each home's beds. To test one: a world with two gardens, a plan that may only use the first one (Plan limits, "Grow in"), then `move 3d`. `guide.does.beds.<home>` adds the other garden to the plan, `guide.not.beds.<home>` hides the suggestion, and `guide.hidden` brings it back. `guide.part.gardens`, `guide.part.topics` and `guide.part.choices` open the three parts, `guide.topic.<name>` and `guide.choice.<name>` what's in them, and `guide.ask.supplies` a question mark on Create growing plan.

A growing plan with "Buy them for me" writes its own shopping list, and trips for it run through Shopping's real review and the simulated shopping run. Each plan in the snapshot has `list` (what its next stage needs, and how many of it have to be bought), `trips`, `spent` and `left`, and `garden.round` says where a round is: `Shops` while it waits for a trip. To test one: start a world, create a plan with "Buy them for me", start the round, tick the review and start shopping. The round goes on by itself afterwards. `price` between the review and the start makes a price rise, `restart` during a trip breaks it off, and two plans at once share their soil. The same five cases run offline as `plan-*.shopping.json` and `plans-share-soil.shopping.json` in `tests/EstateKeeper.Run.Tests/Scenarios`.

A plan that keeps growing has no end (`wants` begins with "always more"). In the snapshot its `keeps` holds how many a week it's likely to give (`weekly`), how many it has given (`grown`), when it pauses by itself (`enough`, and `full` while it does), whether the player is finishing it (`ends`), until when its week is planned (`until`), and the month whose spending counts. `limit` is a limit for one month then. To test one: a world with `deluxe flowerpot`, "Keep growing" on Create growing plan, then rounds with `move 20h` between them, and `use` for the onions it paused with.

A plan fertilises each crop as often as the player chose under its figures on Create growing plan ("Fertilise each crop"), or later in Plan limits. `cross.fed.0` to `cross.fed.24` are the bars there by how many times a day (0, 1, 2, 3, 4, 6, 8, 12 or 24), and `cross.fed.100` is the first ten hours. In the snapshot each plan has `fertilizes` (the choice), `meals` (what's still to come) and `fertilized` (how many it has given), and each bed has `knownFertilized`. To test one: press `cross.fed.0` and then others, and the estimated completion and cost follow at once, with nothing else about the way changed. Start it with `cross.fed.2` and do a round every 12 hours of the world's clock (`move 12h`): every crop with more than a day left gets one Fish Meal in each round.

A growing plan with "Gather for me" hands the pretend Gather & Chill (`QaWorldGatherer.cs`) what its next stage needs. One thing comes in every 20 seconds of the world's clock, and at most eight in each visit of a spot that only appears for a few hours of the game's day; how many the real one gets there isn't known. In the snapshot `garden.world.gathering` has `missing` (which plugin isn't there), `works` (whether it's at work for EstateKeeper), `refused` (why nothing began) and `order` (what it's for, `got`, `wanted`, and why it ended). Each plan has `gathers` (nobody, the player, or Gather & Chill) and `gathersNow` (what's still to be gathered). A round that waits for it is in the phase `Gathers`. The real Gather & Chill is never asked in this build.

## A pretend home for what reads the game

`{"op":"home","id":"…","text":"…"}` puts a pretend home in the game's stead for everything that reads the homes, the furnishings, the garden, the gil and the day. It answers the questions in `src/EstateKeeper/Reading` (`IPlaceGame`, `IBelongingsGame`, `IGardenGame`, `IDayGame`) with the game's own numbers, and the classes that decide something about them are the published ones. Until `start`, and after `end`, the game is asked as in every build. DalamudQA only sends it while the game is closed.

| `id` | `text` | What it does |
| --- | --- | --- |
| `start`, `end` | | Nobody has a home and the bags are empty, or the game is asked again |
| `login` | | The list of homes is read at the next look, as after a login |
| `own` | `personal Mist 3 3`, `company …`, `shared …`, `shared2 …`, `apartment Mist 3 5`, `chamber Mist 3 20 7`, `personal none` | What the game lists: the district, ward, plot and room |
| `stand` | `away`, `in personal`, `in Mist 3 20`, `ward Mist 3 3 at -143 -99` | Where the player is: nowhere, in a home of theirs, in somebody else's, or in a ward, on a plot, at x and z |
| `row`, `drawn` | `rooms 12 443 stain 2`, `yards 145 56 at -144 -100`, `rooms 12 none` | A piece in the game's table of the place, and the same piece as it's drawn there |
| `design` | `12 1` | The design on the drawn piece of that row, such as a wall on a partition |
| `bed` | `145 1 21 1 0 0 0` | The five numbers the game keeps for a bed of the patch in that row |
| `exterior` | numbers, or `none` | The outside parts of the house on the plot |
| `load`, `unload`, `put` | `RetainerPage1`, `Inventory1 7735 4 hq stain 3`, `Inventory1 none` | The game's containers by their names, and what's in them |
| `gil`, `retainers`, `call` | `123456`, `1000 234`, `77 Somebody` | The gil, each retainer's, and the retainer that's called |
| `notice`, `timers` | `0 4 +20`, `open` | A demolition notice in one of the game's slots, for 20 days from now or a Unix time, and the Timers window |
| `roulette`, `quests` | `1`, `3` | What was done today |
| `target`, `picks` | `bed 00000205`, `pot 12`, `16026 7735`, `closed` | What the player has as their target, by the game's mark for a bed (bed, plot and place, from 0), and what's in the planting window |
| `said`, `opens`, `words` | `4015`, `Mail`, a bed's lines | A message of the game by its number, a window that opens, and what a bed says |

The snapshot's `home` holds what came of it: the homes with their gardens, the furnishings of each place, the gil, what was seen done (`seen`) and the day. What this can't show is that the game keeps these numbers where `src/EstateKeeper/Reading` looks for them: nothing there runs without the game.

## Two kinds of testing

1. **Offline sandbox (preferred).** No game client: `EstateKeeper.Core.Tests`, `EstateKeeper.QA.Tests`, and DalamudQA's own unit tests. No account risk.
2. **Isolated profile testing inside Dalamud.** The QA build loaded as a dev plugin in the game, with its own data, simulated network and every game action off. It still runs inside the game client, so it carries the account risk of any third-party plugin; use it only for what can't be tested offline (UI, layout, real game reads).

Simulated results are reported as simulated. They never prove the live operation works.
