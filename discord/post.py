"""Caretaker posts one message the developer approved in a text channel, as an embed.

Run by hand through the "Discord post" workflow:
- #announcements: the stable release post, written from the changelog (crossposted to followers).
The testers' #testing-updates channel and its daily digest were removed on 2026-12-30.
"""

import os
import sys

import kit
from bugs import GUILD, DTOKEN, discord

ALLOWED = {"announcements"}
VIEW, SEND, HISTORY = 1 << 10, 1 << 11, 1 << 16
EMBED, ATTACH = 1 << 14, 1 << 15
# Brand colour: periwinkle.
COLOUR = {"announcements": 0x8E9BFF}
# Update announcements show the EstateKeeper icon (owner 2027-01-01), the same one the plugin list uses.
# It sits small beside the name above the title; a thumbnail would narrow the text below it.
ICON = "https://raw.githubusercontent.com/Renomaly/Renomaly-Plugins/main/icons/estatekeeper.png"
AUTHOR = {"name": "EstateKeeper", "icon_url": ICON}


def embed(name, message):
    """The first line (bold or a heading) becomes the embed's title, the rest its text."""
    first, _, rest = message.partition("\n")
    title = first.strip().lstrip("#").strip()
    if title.startswith("**") and title.endswith("**") and len(title) > 4:
        title = title[2:-2].strip()
    if not rest.strip() or len(title) > 256:
        title, rest = "", message
    e = {"description": rest.strip(), "color": COLOUR[name], "author": AUTHOR}
    if title:
        e["title"] = title
    return e


def convert(chans):
    """Turn Caretaker's earlier plain-text posts into embeds (same text)."""
    me = discord("GET", "/users/@me")["id"]
    for name in sorted(ALLOWED):
        ch = next((c for c in chans if c["type"] in (0, 5) and c["name"] == name), None)
        if not ch:
            continue
        done = 0
        for m in discord("GET", f"/channels/{ch['id']}/messages?limit=100"):
            if m["author"]["id"] != me or m.get("embeds") or not m.get("content"):
                continue
            discord("PATCH", f"/channels/{ch['id']}/messages/{m['id']}",
                    {"content": "", "embeds": [embed(name, m["content"])],
                     "allowed_mentions": {"parse": []}})
            done += 1
        print(f"#{name}: {done} earlier post(s) turned into embeds.")
    return 0


def icon_last(chans):
    """Add the icon to the newest update announcement Caretaker posted, keeping everything else."""
    me = discord("GET", "/users/@me")["id"]
    ch = next(c for c in chans if c["type"] in (0, 5) and c["name"] == "announcements")
    for m in discord("GET", f"/channels/{ch['id']}/messages?limit=50"):
        if m["author"]["id"] != me or not m.get("embeds"):
            continue
        e = m["embeds"][0]
        if e.get("title", "").startswith("The Renomaly Plugins Discord"):
            continue
        keep = {k: e[k] for k in ("title", "description", "color", "url", "footer", "fields") if k in e}
        keep["author"] = AUTHOR
        discord("PATCH", f"/channels/{ch['id']}/messages/{m['id']}",
                {"embeds": [keep], "allowed_mentions": {"parse": []}})
        print(f"Added the icon to \"{e.get('title', '')[:60]}\".")
        return 0
    print("::error::No update announcement from Caretaker found.")
    return 1


def main():
    if not DTOKEN:
        print("::error::The DISCORD_BOT_TOKEN secret is missing.")
        return 1
    if os.environ.get("ICON_LAST", "").lower() == "true":
        try:
            return icon_last(discord("GET", f"/guilds/{GUILD}/channels"))
        except RuntimeError as e:
            print(f"::error::{e}")
            return 1
    if os.environ.get("CONVERT", "").lower() == "true":
        try:
            return convert(discord("GET", f"/guilds/{GUILD}/channels"))
        except RuntimeError as e:
            print(f"::error::{e}")
            return 1
    name = os.environ.get("CHANNEL", "").strip().lstrip("#")
    message = os.environ.get("MESSAGE", "").replace("\\n", "\n").strip()
    if name not in ALLOWED or not message:
        print(f"::error::Give a channel ({', '.join(sorted(ALLOWED))}) and a message.")
        return 1
    if len(message) > 2000:
        print(f"::error::The message is {len(message)} characters; Discord allows 2000.")
        return 1
    chans = discord("GET", f"/guilds/{GUILD}/channels")
    try:
        ch = next(c for c in chans if c["type"] in (0, 5) and c["name"] == name)
        # #channel names become links.
        for c in sorted(chans, key=lambda c: -len(c["name"])):
            if c["type"] in (0, 5, 15):
                message = message.replace(f"#{c['name']}", f"<#{c['id']}>")
        msg = discord("POST", f"/channels/{ch['id']}/messages",
                      {"embeds": [embed(name, message)], "allowed_mentions": {"parse": []}})
        print(f"Posted in #{name} as an embed ({len(message)} characters).")
        if ch["type"] == 5:
            discord("POST", f"/channels/{ch['id']}/messages/{msg['id']}/crosspost", ok=(400, 403))
    except RuntimeError as e:
        print(f"::error::{e}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
