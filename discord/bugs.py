"""Caretaker's bug-report helper for Discord. No GitHub issues are made (owner's choice, 2026-12-13).

Run by hand through the "Discord bugs" workflow:

- list:   prints every post in the bug forums with its tags and messages, so the
          developer's triage can read them. Players' names are never printed.
- reply:  posts an approved message in one post as Caretaker, and can set its tag.
- tag:    only sets a post's status tag (Awaiting review, Confirmed, Fixed, ...).
- tags:   renames forum tags listed in kit.TAG_RENAMES (posts keep them; needs Manage Channels).
- stable: after a stable release, moves every "Fixed in testing" post in
          #bug-reports to "Fixed in stable".

Caretaker never posts anything else.
"""

import json
import os
import sys
import time
import urllib.error
import urllib.request

import kit

DISCORD = "https://discord.com/api/v10"
DTOKEN = os.environ.get("DISCORD_BOT_TOKEN", "").strip()
GUILD = kit.GUILD_ID
REPLY_FORUMS = set(kit.BUG_FORUMS) | {"help", "suggestions"}


def http(method, url, headers, body=None, ok=()):
    data = json.dumps(body).encode() if body is not None else None
    for _ in range(6):
        req = urllib.request.Request(url, data=data, method=method, headers=headers)
        try:
            with urllib.request.urlopen(req, timeout=30) as r:
                raw = r.read()
                return json.loads(raw) if raw else None
        except urllib.error.HTTPError as e:
            text = e.read().decode(errors="replace")
            if e.code == 429:
                try:
                    wait = float(json.loads(text).get("retry_after", 2))
                except ValueError:
                    wait = 5
                time.sleep(wait + 0.5)
                continue
            if e.code in ok:
                return None
            path = url.split("?")[0].replace(DISCORD, "")
            raise RuntimeError(f"{method} {path} -> {e.code}: {text[:300]}") from None
    raise RuntimeError(f"{method} {url}: still rate limited")


def discord(method, path, body=None, ok=()):
    return http(method, DISCORD + path, {
        "Authorization": "Bot " + DTOKEN,
        "User-Agent": "DiscordBot (https://github.com/Renomaly/EstateKeeper, 1.0)",
        "Content-Type": "application/json"}, body, ok)


def discord(method, path, body=None, ok=()):
    return http(method, DISCORD + path, {
        "Authorization": "Bot " + DTOKEN,
        "User-Agent": "DiscordBot (https://github.com/Renomaly/EstateKeeper, 1.0)",
        "Content-Type": "application/json"}, body, ok)


def forums(names):
    """Forum channels by ID: name and tags (name -> id)."""
    out = {}
    for ch in discord("GET", f"/guilds/{GUILD}/channels") or []:
        if ch.get("type") == 15 and ch.get("name") in names:
            out[ch["id"]] = {"name": ch["name"],
                             "tags": {t["name"]: t["id"] for t in ch.get("available_tags", [])}}
    return out


def threads_in(fs, archived_limit=50):
    threads = {}
    for t in (discord("GET", f"/guilds/{GUILD}/threads/active") or {}).get("threads", []):
        if t.get("parent_id") in fs:
            threads[t["id"]] = t
    for f in fs:
        old = discord("GET", f"/channels/{f}/threads/archived/public?limit={archived_limit}", ok=(403,))
        for t in (old or {}).get("threads", []):
            threads.setdefault(t["id"], t)
    return threads


def messages(thread_id):
    out, after = [], str(int(thread_id) - 1)
    while True:
        batch = discord("GET", f"/channels/{thread_id}/messages?limit=100&after={after}") or []
        if not batch:
            return sorted(out, key=lambda m: int(m["id"]))
        out.extend(batch)
        after = max(batch, key=lambda m: int(m["id"]))["id"]


def set_status(thread, forum, status):
    """Swaps the post's status tag for another, keeping any other tags."""
    if status not in forum["tags"]:
        raise RuntimeError(f"#{forum['name']} has no tag {status!r}; it has {', '.join(forum['tags'])}")
    status_ids = {forum["tags"][n] for n in [kit.OPEN_TAG, *kit.STATUS_TAGS] if n in forum["tags"]}
    applied = [x for x in thread.get("applied_tags", []) if x not in status_ids] + [forum["tags"][status]]
    if sorted(applied) == sorted(thread.get("applied_tags", [])):
        return
    archived = thread.get("thread_metadata", {}).get("archived")
    body = {"applied_tags": applied[:5], **({"archived": False} if archived else {})}
    discord("PATCH", f"/channels/{thread['id']}", body)
    if archived:
        discord("PATCH", f"/channels/{thread['id']}", {"archived": True})
    thread["applied_tags"] = applied[:5]


def thread_and_forum(thread_id):
    fs = forums(REPLY_FORUMS)
    thread = discord("GET", f"/channels/{thread_id}", ok=(403, 404))
    if not thread or thread.get("parent_id") not in fs:
        raise RuntimeError(f"{thread_id} isn't a post in {', '.join(sorted(REPLY_FORUMS))}")
    return thread, fs[thread["parent_id"]]


def check_permissions(me):
    """Warns when Caretaker's roles lack what replies and tags need."""
    member = discord("GET", f"/guilds/{GUILD}/members/{me}")
    roles = {r["id"]: int(r["permissions"]) for r in discord("GET", f"/guilds/{GUILD}/roles")}
    perms = roles.get(GUILD, 0)
    for r in member.get("roles", []):
        perms |= roles.get(r, 0)
    if perms & (1 << 3):  # Administrator
        print("Caretaker permissions: Administrator")
        return
    need = {"View Channels": 1 << 10, "Read Message History": 1 << 16, "Send Messages in Threads": 1 << 38,
            "Manage Threads (tags)": 1 << 34}
    missing = [n for n, b in need.items() if not perms & b]
    print("Caretaker permissions: " + ("all needed ones" if not missing else "MISSING " + ", ".join(missing)))
    if missing:
        print(f"::warning::Caretaker is missing {', '.join(missing)}")


def do_list():
    fs = forums(set(kit.BUG_FORUMS))
    me = discord("GET", "/users/@me")["id"]
    check_permissions(me)
    threads = sorted(threads_in(fs).values(), key=lambda t: int(t["id"]))
    lines = []
    for t in threads:
        f = fs[t["parent_id"]]
        names = {v: k for k, v in f["tags"].items()}
        msgs = messages(t["id"])
        people = {}
        waiting = bool(msgs) and msgs[-1]["author"]["id"] != me
        tags = ", ".join(names.get(x, "?") for x in t.get("applied_tags", [])) or "no tag"
        lines.append(f"=== #{f['name']} | post {t['id']} | {t.get('name')!r} | tags: {tags}"
                     f"{' | WAITING FOR A REPLY' if waiting else ''}"
                     f"{' | archived' if t.get('thread_metadata', {}).get('archived') else ''}")
        for m in msgs:
            a = m["author"]["id"]
            who = "Caretaker" if a == me else people.setdefault(a, f"Player {len(people) + 1}")
            lines.append(f"--- {who} at {m['timestamp'][:16].replace('T', ' ')} UTC (message {m['id']})")
            text = (m.get("content") or "").strip()
            if text:
                lines.append(text)
            for att in m.get("attachments", []):
                lines.append(f"[attachment: {att.get('filename', 'file')}]")
        lines.append("")
    print("\n".join(lines) if lines else "No posts in the bug forums.")
    print(f"Posts: {len(threads)}. Waiting for a reply: "
          f"{sum(1 for l in lines if 'WAITING FOR A REPLY' in l)}.")


def do_reply(thread_id, message, tag):
    thread, forum = thread_and_forum(thread_id)
    if message:
        discord("POST", f"/channels/{thread_id}/messages",
                {"content": message[:2000], "allowed_mentions": {"parse": []}})
        print(f"Posted the reply in #{forum['name']} post {thread_id}.")
    if tag:
        set_status(thread, forum, tag)
        print(f"Tagged it {tag}.")


def do_stable():
    fs = forums({"bug-reports"})
    moved = 0
    for t in threads_in(fs, 100).values():
        f = fs[t["parent_id"]]
        if f["tags"].get("Fixed in testing") in t.get("applied_tags", []):
            set_status(t, f, "Fixed in stable")
            moved += 1
    print(f"Moved {moved} post(s) to Fixed in stable.")


def do_tags():
    renamed = 0
    for fid, f in forums(set(kit.BUG_FORUMS) | {"suggestions"}).items():
        ch = discord("GET", f"/channels/{fid}")
        keys = ("id", "name", "moderated", "emoji_id", "emoji_name")
        tags = [{k: t[k] for k in keys if k in t} for t in ch.get("available_tags", [])]
        changed = False
        for t in tags:
            new = kit.TAG_RENAMES.get(t["name"])
            if new:
                t["name"] = new
                emoji = (kit.TAG_EMOJI_SUGGESTIONS if f["name"] == "suggestions" else {}).get(new) \
                    or kit.TAG_EMOJI.get(new)
                if emoji:
                    t["emoji_name"], t["emoji_id"] = emoji, None
                changed = True
        spec = next((c for cat in kit.CATEGORIES for c in cat["channels"] if c["name"] == f["name"]), {})
        body = {"available_tags": tags} if changed else {}
        if spec.get("topic") and (ch.get("topic") or "") != spec["topic"]:
            body["topic"] = spec["topic"]
        if body:
            discord("PATCH", f"/channels/{fid}", body)
            renamed += 1
            print(f"#{f['name']}: tags now {', '.join(t['name'] for t in tags)}")
    print(f"Forums changed: {renamed}.")


def main():
    if not DTOKEN:
        print("::error::The DISCORD_BOT_TOKEN secret is missing.")
        return 1
    action = os.environ.get("ACTION", "list").strip()
    thread = os.environ.get("THREAD", "").strip()
    message = os.environ.get("MESSAGE", "").replace("\\n", "\n").strip()
    tag = os.environ.get("TAG", "").strip()
    try:
        if action == "list":
            do_list()
        elif action in ("reply", "tag"):
            if not thread.isdigit():
                raise RuntimeError("Give the post's ID.")
            do_reply(thread, message if action == "reply" else "", tag)
        elif action == "tags":
            do_tags()
        elif action == "stable":
            do_stable()
        else:
            raise RuntimeError(f"Unknown action {action!r}")
    except RuntimeError as e:
        print(f"::error::{e}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
