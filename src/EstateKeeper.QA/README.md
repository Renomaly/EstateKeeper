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
| The test pointer stays inside | In background mode a pointer of the build's own (`Qa/QaPointer.cs`) can click, hover, drag and scroll on any page. It exists only while this plugin's windows draw (`Qa/QaStage.cs`) and only acts on them: a click where another window is in front, or where nothing would take a player's click, is refused. The real mouse, the interface scale and the style are put back before anything else draws. Reading a page (`Qa/QaPageReader.cs`) looks only at this plugin's own windows. |
| Proven by tests | `tests/EstateKeeper.QA.Tests` checks the guards, proves an unscripted request opens no connection, and reads the plugin's source as the QA build compiles it to fail on any new live call site. |
| Never released | CI's QA safeguard tests block publishing; the package check fails a release containing any QA marker; the QA build job uploads nothing. |

## Two kinds of testing

1. **Offline sandbox (preferred).** No game client: `EstateKeeper.Core.Tests`, `EstateKeeper.QA.Tests`, and DalamudQA's own unit tests. No account risk.
2. **Isolated profile testing inside Dalamud.** The QA build loaded as a dev plugin in the game, with its own data, simulated network and every game action off. It still runs inside the game client, so it carries the account risk of any third-party plugin; use it only for what can't be tested offline (UI, layout, real game reads).

Simulated results are reported as simulated. They never prove the live operation works.
