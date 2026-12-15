# Saved-data compatibility fixtures

Files written by the real stable 0.1.0.349 build (tag `v0.1.0.349`, Release 12), used by `StableCompatibilityTests`.
Every property in them is set to a distinct value by `ModelFiller`, so any value lost or changed shows up.

- `stable-0.1.0.349/estate-data.json` and `lottery-history.json`: data as stable 0.1.0.349 saves it (the upgrade test).
- `downgrade/testing.json`: data as this build saves it, with every Decorate and shopping field filled.
- `downgrade/after-stable-0.1.0.349.json`: `testing.json` loaded and saved again by stable 0.1.0.349, which drops
  every property it doesn't know (the downgrade test).

To make them again: build `src/EstateKeeper.Core` at `v0.1.0.349` and at the current commit, then load each build's
`EstateKeeper.Core.dll` in its own `AssemblyLoadContext`, fill `EstateData` (leaving `SchemaVersion`, `EntryHistory` and
`LotteryHistory` as they are) and `LotteryHistoryData` with `ModelFiller`, and save them with that build's
`JsonFileStore`. For the downgrade file, load `testing.json` with the 0.1.0.349 store and save it again.
Regenerate only when a new stable is published; older fixtures stay valid.
