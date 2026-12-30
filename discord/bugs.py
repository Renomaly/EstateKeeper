"""Caretaker's bug-report helper for Discord. No GitHub issues are made (owner's choice, 2026-12-13).

Run by hand through the "Discord bugs" workflow:

- list:   prints every post in the bug forums with its tags and messages, so the
          developer's triage can read them. Players' names are never printed.
- reply:  posts an approved message in one post as Caretaker, and can set its tag.
- tag:    only sets a post's status tag (Reported, Confirmed, Resolved, ...).
- tags:   sets the forums' tags, topics and "require a tag" from kit.py, renaming old tags so
          posts keep them (needs Manage Channels).

Every run also gives posts with no status tag their forum's default status
(Reported or Submitted), since Discord has no default tags.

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
    names = set(kit.FORUM_STATUS.get(forum["name"], [])) | set(kit.TAG_RENAMES)
    status_ids = {forum["tags"][n] for n in names if n in forum["tags"]}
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


def was_called(old_name, forum):
    """What a forum's old tag is called now, or None when it wasn't renamed."""
    if old_name in kit.CATEGORY_RENAMES:
        return kit.CATEGORY_RENAMES[old_name]
    if old_name in kit.TAG_RENAMES:
        return kit.TAG_RENAMES[old_name] or kit.DEFAULT_STATUS.get(forum)
    return None


def move_posts(fid, moves):
    """Gives posts the tag that takes another's place, before the other is removed: Discord takes it off them then."""
    moved = 0
    for t in threads_in({fid: None}, archived_limit=100).values() if moves else []:
        applied = list(dict.fromkeys(moves.get(x, x) for x in t.get("applied_tags", [])))
        if applied == t.get("applied_tags", []):
            continue
        archived = t.get("thread_metadata", {}).get("archived")
        discord("PATCH", f"/channels/{t['id']}", {"applied_tags": applied, **({"archived": False} if archived else {})})
        if archived:
            discord("PATCH", f"/channels/{t['id']}", {"archived": True})
        moved += 1
    return moved


def do_tags():
    specs = {c["name"]: c for cat in kit.CATEGORIES for c in cat["channels"]}
    keys = ("id", "name", "moderated", "emoji_id", "emoji_name")
    for fid, f in forums(set(kit.FORUM_STATUS) | {"help"}).items():
        spec = specs[f["name"]]
        ch = discord("GET", f"/channels/{fid}")
        old = [{k: t[k] for k in keys if k in t} for t in ch.get("available_tags", [])]
        used, tags = set(), []
        for name in spec["tags"]:
            match = next((t for t in old if t["name"] == name and t["id"] not in used), None)
            if match is None:
                match = next((t for t in old if t["id"] not in used and was_called(t["name"], f["name"]) == name),
                             None)
            tag = {"id": match["id"]} if match else {}
            if match:
                used.add(match["id"])
            tag.update({"name": name, "moderated": name in kit.STATUS_TAGS,
                        "emoji_name": kit.TAG_EMOJI.get(name), "emoji_id": None})
            tags.append(tag)
        now = {t["name"]: t["id"] for t in tags if "id" in t}
        moves = {t["id"]: now[new] for t in old
                 if t["id"] not in used and (new := was_called(t["name"], f["name"])) in now}
        moved = move_posts(fid, moves)
        body = {"available_tags": tags, "flags": (ch.get("flags") or 0) | (1 << 4)}
        if (ch.get("topic") or "") != spec["topic"]:
            body["topic"] = spec["topic"]
        discord("PATCH", f"/channels/{fid}", body)
        dropped = [t["name"] for t in old if t["id"] not in used]
        print(f"#{f['name']}: {len(tags)} tags ({', '.join(spec['tags'])})"
              + (f"; removed {', '.join(dropped)}" if dropped else "")
              + (f"; {moved} posts got the tag that took its place" if moved else ""))


def testers_category():
    """Moves the testing channels into their own category without touching permissions.

    The category itself has no overwrites (that would need Manage Roles); each channel keeps its
    testers-only permissions, so people who can't see any of them don't see the category either.
    """
    name = "ESTATEKEEPER TESTING"
    chans = discord("GET", f"/guilds/{GUILD}/channels")
    cat = next((c for c in chans if c["type"] == 4 and c["name"].upper() == name), None)
    if cat is None:
        old = next(c for c in chans if c["type"] == 4 and c["name"].upper() == "ESTATEKEEPER")
        cat = discord("POST", f"/guilds/{GUILD}/channels",
                      {"name": name, "type": 4, "position": old["position"] + 1})
        print(f"Created the {name} category.")
    spec = next(c for c in kit.CATEGORIES if c["name"] == name)
    for i, ch_spec in enumerate(spec["channels"]):
        ch = next((c for c in chans if c["type"] != 4 and c["name"] == ch_spec["name"]), None)
        if ch is None:
            print(f"::warning::#{ch_spec['name']} doesn't exist")
            continue
        if ch.get("parent_id") != cat["id"]:
            discord("PATCH", f"/channels/{ch['id']}",
                    {"parent_id": cat["id"], "lock_permissions": False, "position": i})
            print(f"Moved #{ch_spec['name']} into {name}.")


def apply_defaults():
    """Puts the forum's default status (Reported / Submitted) on posts that have no status yet."""
    fs = forums(set(kit.FORUM_STATUS))
    tagged = 0
    for t in threads_in(fs).values():
        f = fs[t["parent_id"]]
        status_ids = {f["tags"][n] for n in kit.FORUM_STATUS[f["name"]] if n in f["tags"]}
        if status_ids & set(t.get("applied_tags", [])):
            continue
        default = kit.DEFAULT_STATUS[f["name"]]
        try:
            set_status(t, f, default)
            tagged += 1
        except RuntimeError as e:
            print(f"::warning::Couldn't tag post {t['id']} {default}: {e}")
    if tagged:
        print(f"Gave {tagged} post(s) their default status tag.")


def grant_bot(bot):
    """Give another bot (a new Caretaker) the same channel access this bot has: every
    channel and category where this bot has its own permission overwrite gets the same one
    for the other bot. Run with the old bot's token, after the new bot has joined."""
    me = discord("GET", "/users/@me")["id"]
    if bot == me:
        raise RuntimeError("That's this bot's own ID.")
    member = discord("GET", f"/guilds/{GUILD}/members/{bot}", ok=(404,))
    if not member:
        raise RuntimeError(f"Bot {bot} isn't in the server yet.")
    print(f"Old bot: {me}. New bot: {member['user']['username']} ({bot})")
    copied = same = 0
    for ch in discord("GET", f"/guilds/{GUILD}/channels"):
        mine = next((o for o in ch.get("permission_overwrites", []) if o["id"] == me), None)
        if not mine:
            continue
        theirs = next((o for o in ch.get("permission_overwrites", []) if o["id"] == bot), None)
        label = ("category " if ch["type"] == 4 else "#") + ch["name"]
        if theirs and theirs["allow"] == mine["allow"] and theirs["deny"] == mine["deny"]:
            same += 1
            print(f"{label}: already the same")
            continue
        discord("PUT", f"/channels/{ch['id']}/permissions/{bot}",
                {"type": 1, "allow": mine["allow"], "deny": mine["deny"]})
        copied += 1
        print(f"{label}: access copied")
    print(f"Copied access on {copied} channel(s); {same} already the same.")


def retire_testing(delete):
    """The testers' channels: count posts by people (not bots), and with delete, remove the
    channels and their category, but only if nobody but bots ever posted there."""
    chans = discord("GET", f"/guilds/{GUILD}/channels")
    cat = next((c for c in chans if c["type"] == 4 and c["name"].upper() == "ESTATEKEEPER TESTING"), None)
    names = ("testing-updates", "testing-bug-reports", "testing-feedback")
    found = [c for c in chans if c["type"] != 4 and c["name"] in names]
    people_total = 0
    for c in found:
        if c["type"] == 15:
            threads = threads_in({c["id"]: c}, archived_limit=100)
            msgs = [m for t in threads for m in messages(t)]
            extra = f", {len(threads)} post(s)"
        else:
            msgs, before = [], None
            while True:
                q = f"?limit=100" + (f"&before={before}" if before else "")
                batch = discord("GET", f"/channels/{c['id']}/messages{q}") or []
                msgs += batch
                if len(batch) < 100:
                    break
                before = batch[-1]["id"]
            extra = ""
        people = sum(1 for m in msgs if not m["author"].get("bot"))
        people_total += people
        print(f"#{c['name']}: {len(msgs)} message(s){extra}, {people} by people")
    if not delete:
        return
    if people_total:
        raise RuntimeError("People have posted in these channels; nothing deleted.")
    for c in found:
        discord("DELETE", f"/channels/{c['id']}")
        print(f"Deleted #{c['name']}")
    if cat:
        left = [c for c in discord("GET", f"/guilds/{GUILD}/channels") if c.get("parent_id") == cat["id"]]
        if left:
            print(f"Kept the category: {len(left)} other channel(s) in it")
        else:
            discord("DELETE", f"/channels/{cat['id']}")
            print("Deleted the ESTATEKEEPER TESTING category")


def audit():
    """Read-only: who can see the testers' and staff channels. Prints IDs and counts, no names."""
    guild = discord("GET", f"/guilds/{GUILD}")
    roles = {r["id"]: r for r in discord("GET", f"/guilds/{GUILD}/roles")}
    rname = lambda i: "@everyone" if i == GUILD else roles.get(i, {}).get("name", f"member {i}")
    print(f"Server owner account: {guild['owner_id']}")
    owner = discord("GET", f"/guilds/{GUILD}/members/{guild['owner_id']}", ok=(404,))
    print("Owner's roles: " + (", ".join(rname(r) for r in owner["roles"]) or "none") if owner else "Owner not a member?")
    for r in sorted(roles.values(), key=lambda r: -r["position"]):
        print(f"Role {r['name']}: position {r['position']}, admin {bool(int(r['permissions']) & 8)}")
    members, after = [], "0"
    while True:
        page = discord("GET", f"/guilds/{GUILD}/members?limit=1000&after={after}", ok=(403,)) or []
        members += page
        if len(page) < 1000:
            break
        after = page[-1]["user"]["id"]
    for name in ("Developer", "EstateKeeper Tester"):
        rid = next((i for i, r in roles.items() if r["name"] == name), None)
        ids = [m["user"]["id"] for m in members if rid in m["roles"] and not m["user"].get("bot")]
        print(f"People with {name}: {len(ids)} ({', '.join(ids)})")
    chans = discord("GET", f"/guilds/{GUILD}/channels")
    by_id = {c["id"]: c for c in chans}
    for c in sorted(chans, key=lambda c: (c.get("parent_id") or c["id"], c["position"])):
        parent = by_id.get(c.get("parent_id"), {}).get("name", "-")
        if c["type"] != 4 and "TESTING" not in parent.upper() and parent != "STAFF":
            continue
        ows = "; ".join(f"{rname(o['id'])} allow {o['allow']} deny {o['deny']}"
                        for o in c.get("permission_overwrites", []))
        last = c.get("last_message_id") or "none"
        print(f"{'category' if c['type'] == 4 else '#' + c['name']} (in {parent}, type {c['type']}, "
              f"id {c['id']}, last message {last}): {ows}")


def main():
    if not DTOKEN:
        print("::error::The DISCORD_BOT_TOKEN secret is missing.")
        return 1
    action = os.environ.get("ACTION", "list").strip()
    thread = os.environ.get("THREAD", "").strip()
    message = os.environ.get("MESSAGE", "").replace("\\n", "\n").strip()
    tag = os.environ.get("TAG", "").strip()
    try:
        if action == "tags":
            do_tags()
        if action == "testers-category":
            testers_category()
        if action == "retire-testing":
            retire_testing(message == "delete")
            return 0
        if action == "audit":
            audit()
            return 0
        if action == "grant-bot":
            if not thread.isdigit():
                raise RuntimeError("Give the new bot's user ID in the thread box.")
            grant_bot(thread)
            return 0
        apply_defaults()
        if action == "list":
            do_list()
        elif action in ("reply", "tag"):
            if not thread.isdigit():
                raise RuntimeError("Give the post's ID.")
            do_reply(thread, message if action == "reply" else "", tag)
        elif action not in ("tags", "testers-category", "grant-bot", "audit", "retire-testing"):
            raise RuntimeError(f"Unknown action {action!r}")
    except RuntimeError as e:
        print(f"::error::{e}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
