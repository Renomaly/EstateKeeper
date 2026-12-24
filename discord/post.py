"""Caretaker posts one message the developer approved in a text channel, as an embed.

Run by hand through the "Discord post" workflow:
- #announcements: the stable release post, written from the changelog (crossposted to followers).
- #testing-updates: the daily testing digest. The channel is created (testers only,
  read-only) the first time it's needed.
"""

import os
import sys

import kit
from bugs import GUILD, DTOKEN, discord

ALLOWED = {"announcements", "testing-updates"}
VIEW, SEND, HISTORY = 1 << 10, 1 << 11, 1 << 16
EMBED, ATTACH = 1 << 14, 1 << 15
# Brand colours: periwinkle for releases, mint for testing.
COLOUR = {"announcements": 0x8E9BFF, "testing-updates": 0x3DDC97}


def embed(name, message):
    """The first line (bold or a heading) becomes the embed's title, the rest its text."""
    first, _, rest = message.partition("\n")
    title = first.strip().lstrip("#").strip()
    if title.startswith("**") and title.endswith("**") and len(title) > 4:
        title = title[2:-2].strip()
    if not rest.strip() or len(title) > 256:
        title, rest = "", message
    e = {"description": rest.strip(), "color": COLOUR[name]}
    if title:
        e["title"] = title
    return e


def testing_updates(chans):
    ch = next((c for c in chans if c["type"] in (0, 5) and c["name"] == "testing-updates"), None)
    if ch:
        return ch
    roles = {r["name"]: r["id"] for r in discord("GET", f"/guilds/{GUILD}/roles")}
    parent = next(c for c in chans if c["type"] == 4 and c["name"].lower() == "estatekeeper testing")
    me = discord("GET", "/users/@me")["id"]
    spec = next(c for cat in kit.CATEGORIES for c in cat["channels"] if c["name"] == "testing-updates")
    feedback = None
    body = {"name": "testing-updates", "type": 0, "parent_id": parent["id"], "topic": spec["topic"],
            "permission_overwrites": [
                {"id": GUILD, "type": 0, "allow": "0", "deny": str(VIEW)},
                {"id": roles["EstateKeeper Tester"], "type": 0, "allow": str(VIEW | HISTORY),
                 "deny": str(SEND)},
                {"id": roles["Developer"], "type": 0, "allow": str(VIEW), "deny": "0"},
                {"id": me, "type": 1, "allow": str(VIEW | SEND | HISTORY | EMBED | ATTACH), "deny": "0"}]}
    if feedback:
        body["position"] = feedback["position"]
    ch = discord("POST", f"/guilds/{GUILD}/channels", body)
    print(f"Created #testing-updates ({ch['id']}), testers only, read-only.")
    return ch


def main():
    if not DTOKEN:
        print("::error::The DISCORD_BOT_TOKEN secret is missing.")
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
        if name == "testing-updates":
            ch = testing_updates(chans)
        else:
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
