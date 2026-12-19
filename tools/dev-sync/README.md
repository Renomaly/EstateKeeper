# EstateKeeper Dev channel

Three channels, kept apart:

| Channel | Internal name | Who gets it | How it is made |
| --- | --- | --- | --- |
| Dev | `EstateKeeperDev` | Only the developer's PC | Every push builds a private CI artifact; this tool installs it as a Dalamud dev plugin |
| Testing | `EstateKeeper` | Players who opted in to testing | Every push to main (after all checks pass), or a manual run of Build from main, release "testing" |
| Stable | `EstateKeeper` | Everyone | Manual run from main, release "stable", plus an approval on the stable-release environment |

The QA build (`EstateKeeperQA`) is separate again and is never built into any of these.

## How it works

- CI's **Dev build** job builds `-c Dev` on every PR push (and push to main) and uploads it as the `EstateKeeperDev` artifact (kept 7 days).
  It is never published, and the release checks refuse any package that isn't the production `EstateKeeper`.
- `Sync-DevBuild.ps1` runs hidden in the background on your PC. Once a minute it looks for a newer Dev build of the
  branch you follow, checks it is an EstateKeeper Dev build (name, file list, DLL hash), and copies it into your dev
  plugin folder. Dalamud sees the new DLL and reloads EstateKeeper Dev by itself.
- EstateKeeper Dev has its own settings and data (`pluginConfigs/EstateKeeperDev`), its own command `/estatedev`,
  and `[DEV]` on every window. `/estatedev copy-real-data` copies your installed EstateKeeper's data into Dev's folders
  (read only on the installed copy's files; Dev's previous data is moved aside, not deleted).
- Only one copy runs at a time. While EstateKeeper Dev (or the QA build) is loaded, the installed EstateKeeper pauses
  and starts again when Dev is turned off. An installed EstateKeeper from before this change can't pause itself, so
  until a release with it is installed, EstateKeeper Dev waits (and says so) until you turn the installed one off.

## Set up (once)

In PowerShell (no admin needed), from this folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\Install-DevSync.ps1               # follow every branch
powershell -ExecutionPolicy Bypass -File .\Install-DevSync.ps1 -Branch my-pr # or one branch
```

It asks for a fine-grained GitHub token limited to Renomaly/EstateKeeper with **Actions: Read-only** and nothing else,
checks it, and stores it encrypted for your Windows user. Then add the printed DLL path in Dalamud
(`/xlsettings` → Experimental → Dev Plugin Locations), enable EstateKeeper Dev in `/xlplugins` → Dev Tools, and turn on
automatic reloading.

Switch branch any time by running `Install-DevSync.ps1 -Branch <name>` again. `Uninstall-DevSync.ps1` removes the task
and the stored token. The log is `%LOCALAPPDATA%\EstateKeeperDevSync\sync.log`.

## Security notes

- The token can read EstateKeeper's build artifacts and logs; it cannot push, publish or read anything else. It is
  stored with Windows DPAPI, so only your Windows user on this PC can decrypt it. Give it an expiry.
- The task runs as you, only while you are logged in, and only writes to the dev plugin folder and
  `%LOCALAPPDATA%\EstateKeeperDevSync`.
- A Dev build is unreviewed work in progress with full plugin abilities (the same as a PR testing build used to be).
  Keep Dev on its own data unless you deliberately copy your real data in.
