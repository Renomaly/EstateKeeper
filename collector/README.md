# EstateKeeper collector

One always-on PaissaDB websocket connection that records every lottery entry count PaissaDB sends, with PaissaDB's own
scan time, so EstateKeeper can later ship real growth curves. PaissaDB's maintainer approved this single client as long
as it respects rate limits (it waits out any 429, backs off on failures, and reconnects after PaissaDB's daily close).

- `src/EstateKeeper.Collector`: the program. Writes `counts-YYYY-MM-DD.csv` (UTC day) to its data folder.
- `push-data.sh`: run daily at about 00:20 UTC; gzips finished days into `counts/YYYY/` in the private data repo.
- `setup.sh`: installs everything on a fresh Ubuntu 24.04 or Oracle Linux 9 server. Run it again any time to update.

Nothing is published: counts go only to the private `Renomaly/EstateKeeper-Data` repo.

## Setting it up

1. **Server.** Create the smallest Ubuntu 24.04 or Oracle Linux 9 server your provider offers (1 CPU and 1 GB of memory is plenty). Sign in as `ubuntu` on Ubuntu, `opc` on Oracle Linux.
2. **Data repo.** On GitHub, create a new **private** repository `Renomaly/EstateKeeper-Data`. It can be empty.
3. **Two tokens.** GitHub > Settings > Developer settings > Fine-grained tokens > Generate new token, twice.
   Resource owner Renomaly, "Only select repositories", expiry up to a year:
   - `EstateKeeper collector read`: repository `EstateKeeper`, permission Contents: **Read-only**.
   - `EstateKeeper collector data`: repository `EstateKeeper-Data`, permission Contents: **Read and write**.

   The server can read the plugin source but can never change it, and can only write to the data repo.
4. **Run the setup.** Sign in to the server over SSH. Paste this line on its own, press Enter, then paste the
   read-only token (it stays hidden) and press Enter:

   ```bash
   read -rsp "Read-only token: " T; echo
   ```

   Then paste the rest:

   ```bash
   curl -fsSL -H "Authorization: Bearer $T" -H "Accept: application/vnd.github.raw+json" \
     https://api.github.com/repos/Renomaly/EstateKeeper/contents/collector/setup.sh -o setup.sh
   unset T
   sudo bash setup.sh
   ```

   It asks for both tokens (typing is hidden), installs .NET 10, builds the collector and starts it.

## Day to day

| What | Command |
| --- | --- |
| Watch it live | `sudo journalctl -u estatekeeper-collector -f` |
| Health at a glance | `cat /var/lib/estatekeeper/data/status.json` |
| Is it running? | `systemctl status estatekeeper-collector` |
| Upload finished days now | `sudo systemctl start estatekeeper-push` |
| Update to the latest code | `sudo bash setup.sh` |
| New tokens (after expiry) | `sudo bash setup.sh --tokens` |

## File format

`received_at,scanned_at,world_id,world,district_id,ward,plot,size,purchase_system,price,lotto_phase,lotto_phase_until,lotto_entries`

Times are UNIX seconds. Ward and plot are 0-indexed, exactly as PaissaDB sends them. Only lottery plots with an entry
count are recorded.

## Health

The collector writes `status.json` every five minutes: when it last heard PaissaDB, when it last saved a count, and
per UTC day the counts saved, connections and minutes connected. The daily upload carries it to the data repo, whose
"Collector health" workflow fails (GitHub emails you) when there's been no upload for 36 hours, the collector wasn't
hearing PaissaDB, it was connected for under 20 hours on the last full day, or it saved no counts that day.

Security updates install automatically every day (Ubuntu's unattended upgrades). If one needs a restart, the server
restarts at 16:30 UTC and the collector starts again by itself.

It reconnects on its own once a day at 16:00 UTC (or within 23.5 hours of connecting), so PaissaDB's 24-hour close
never cuts the connection in the last minutes of an entry period.
