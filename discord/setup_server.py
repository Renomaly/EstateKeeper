"""Creates the Renomaly Plugins Discord layout (roles, channels, pinned posts).

Run by the "Discord server setup" workflow. Safe to run again: anything that
already exists is left alone. Needs DISCORD_BOT_TOKEN in the environment; the
token is only sent to discord.com and never printed.
"""

import json
import os
import re
import sys
import time
import urllib.error
import urllib.request

import kit

# After moving Caretaker to a new bot: the old bot's user ID, whose kit posts are removed.
OLD_BOT = os.environ.get("OLD_BOT", "").strip()

API = "https://discord.com/api/v10"
TOKEN = os.environ.get("DISCORD_BOT_TOKEN", "").strip()
GUILD = os.environ.get("GUILD_ID", "").strip() or kit.GUILD_ID

P = {
    "ADD_REACTIONS": 1 << 6, "ADMINISTRATOR": 1 << 3, "VIEW_CHANNEL": 1 << 10,
    "SEND_MESSAGES": 1 << 11, "MANAGE_MESSAGES": 1 << 13, "EMBED_LINKS": 1 << 14,
    "ATTACH_FILES": 1 << 15, "READ_MESSAGE_HISTORY": 1 << 16, "MENTION_EVERYONE": 1 << 17,
    "MANAGE_CHANNELS": 1 << 4, "MANAGE_ROLES": 1 << 28, "USE_APPLICATION_COMMANDS": 1 << 31,
    "MANAGE_THREADS": 1 << 34, "USE_EXTERNAL_EMOJIS": 1 << 18, "CREATE_PUBLIC_THREADS": 1 << 35,
    "CREATE_PRIVATE_THREADS": 1 << 36, "SEND_MESSAGES_IN_THREADS": 1 << 38,
    "PIN_MESSAGES": 1 << 51,
}
TYPES = {"text": 0, "category": 4, "announcement": 5, "forum": 15}

log = []        # lines for the run summary
todo = []       # things left to do by hand


def say(line):
    print(line, flush=True)
    log.append(line)


def call(method, path, body=None, ok404=False):
    data = json.dumps(body).encode() if body is not None else None
    for _ in range(6):
        req = urllib.request.Request(API + path, data=data, method=method, headers={
            "Authorization": "Bot " + TOKEN,
            "User-Agent": "DiscordBot (https://github.com/Renomaly/EstateKeeper, 1.0)",
            "Content-Type": "application/json",
        })
        try:
            with urllib.request.urlopen(req, timeout=30) as r:
                raw = r.read()
                return json.loads(raw) if raw else None
        except urllib.error.HTTPError as e:
            text = e.read().decode(errors="replace")
            if e.code == 429:
                time.sleep(float(json.loads(text).get("retry_after", 2)) + 0.5)
                continue
            if ok404 and e.code == 404:
                return None
            raise RuntimeError(f"{method} {path} -> {e.code}: {text[:300]}") from None
    raise RuntimeError(f"{method} {path}: still rate limited")


def bits(names):
    v = 0
    for n in names:
        v |= P[n]
    return v


def names_of(v):
    return [n for n, b in P.items() if v & b]


def emoji_for(channel, tag):
    if channel == "suggestions" and tag in kit.TAG_EMOJI_SUGGESTIONS:
        return kit.TAG_EMOJI_SUGGESTIONS[tag]
    return kit.TAG_EMOJI.get(tag)


def tag_spec(channel, name, existing):
    """A forum tag as Discord wants it: status tags are moderated so only staff and Caretaker set them."""
    tag = dict(existing) if existing else {"name": name}
    tag["moderated"] = name in kit.STATUS_TAGS
    if not tag.get("emoji_name") and not tag.get("emoji_id"):
        tag["emoji_name"], tag["emoji_id"] = emoji_for(channel, name), None
    return tag


def main():
    if not TOKEN:
        print("::error::The DISCORD_BOT_TOKEN secret is missing. Add it under Settings > "
              "Secrets and variables > Actions, then run this again.")
        return 1

    me = call("GET", "/users/@me")
    try:
        guild = call("GET", f"/guilds/{GUILD}")
    except RuntimeError as e:
        print(f"::error::The bot can't see server {GUILD}. Invite Caretaker to the server first. ({e})")
        return 1
    say(f"Server: {guild['name']} (bot: {me['username']})")
    community = "COMMUNITY" in guild.get("features", [])
    if not community:
        todo.append("Turn on Community (Server Settings > Enable Community), then run this "
                    "workflow again to add the forums and make #announcements an announcement channel.")

    roles = call("GET", f"/guilds/{GUILD}/roles")
    member = call("GET", f"/guilds/{GUILD}/members/{me['id']}")
    everyone = next(r for r in roles if r["id"] == GUILD)
    bot_perms = int(everyone["permissions"])
    for r in roles:
        if r["id"] in member["roles"]:
            bot_perms |= int(r["permissions"])
    if bot_perms & P["ADMINISTRATOR"]:
        bot_perms = (1 << 53) - 1
    if not bot_perms & P["MANAGE_THREADS"]:
        todo.append("Give Caretaker's role Manage Threads (Server Settings > Roles > Caretaker) so it "
                    "can change bug report tags to Fixed.")
    missing = [n for n in ("MANAGE_CHANNELS", "MANAGE_ROLES", "VIEW_CHANNEL", "SEND_MESSAGES")
               if not bot_perms & P[n]]
    if missing:
        print(f"::error::Caretaker is missing these permissions: {', '.join(missing)}. "
              "Re-invite it with them and run again.")
        return 1

    # Roles
    role_ids = {}
    by_name = {r["name"].lower(): r for r in roles}
    for spec in kit.ROLES:
        want = bits(spec["perms"])
        grant = want & bot_perms
        r = by_name.get(spec["name"].lower())
        if r:
            add = grant & ~int(r["permissions"])
            if add:
                r = call("PATCH", f"/guilds/{GUILD}/roles/{r['id']}",
                         {"permissions": str(int(r["permissions"]) | add)})
                say(f"Role {spec['name']}: added {', '.join(names_of(add))}")
            else:
                say(f"Role {spec['name']}: already there")
        else:
            r = call("POST", f"/guilds/{GUILD}/roles", {
                "name": spec["name"], "color": spec["color"], "hoist": spec["hoist"],
                "permissions": str(grant), "mentionable": False})
            say(f"Role {spec['name']}: created")
        role_ids[spec["name"]] = r["id"]
        have = int(r["permissions"])
        lacking = want & ~have
        if lacking:
            todo.append(f"Role {spec['name']}: turn on {', '.join(names_of(lacking))} by hand "
                        "(Server Settings > Roles).")

    # Order the three roles: Developer above Tester above Member.
    try:
        call("PATCH", f"/guilds/{GUILD}/roles", [
            {"id": role_ids["Member"], "position": 1},
            {"id": role_ids["EstateKeeper Tester"], "position": 2},
            {"id": role_ids["Developer"], "position": 3}])
    except RuntimeError as e:
        todo.append("Drag the roles into order: Developer, EstateKeeper Tester, Member.")
        print(f"Role order not changed: {e}")

    owner = guild["owner_id"]
    try:
        owner_member = call("GET", f"/guilds/{GUILD}/members/{owner}")
        if role_ids["Developer"] not in owner_member["roles"]:
            call("PUT", f"/guilds/{GUILD}/members/{owner}/roles/{role_ids['Developer']}")
            say("Gave the server owner the Developer role")
    except RuntimeError as e:
        todo.append("Give yourself the Developer role.")
        print(f"Developer role not given: {e}")

    # @everyone loses posting once Member can post.
    member_role = next((x for x in call("GET", f"/guilds/{GUILD}/roles")
                        if x["id"] == role_ids["Member"]), None)
    if member_role and int(member_role["permissions"]) & P["SEND_MESSAGES"]:
        cur = int(everyone["permissions"])
        new = cur & ~bits(kit.EVERYONE_REMOVE)
        if new != cur:
            try:
                call("PATCH", f"/guilds/{GUILD}/roles/{GUILD}", {"permissions": str(new)})
                say("@everyone: posting turned off (Member posts once onboarding gives it)")
            except RuntimeError as e:
                todo.append("@everyone: turn off " + ", ".join(kit.EVERYONE_REMOVE) + ".")
                print(f"@everyone not changed: {e}")

    # Channels
    view, send = P["VIEW_CHANNEL"], P["SEND_MESSAGES"] | P["SEND_MESSAGES_IN_THREADS"]
    bot_ow = {"id": me["id"], "type": 1,
              "allow": str(view | P["SEND_MESSAGES"] | P["READ_MESSAGE_HISTORY"]
                           | ((P["MANAGE_MESSAGES"] | P["PIN_MESSAGES"] | P["MANAGE_THREADS"]) & bot_perms)),
              "deny": "0"}

    def overwrites(access):
        if access == "readonly":
            return [{"id": GUILD, "type": 0, "allow": "0", "deny": str(send)},
                    {"id": role_ids["Member"], "type": 0, "allow": "0", "deny": str(send)}, bot_ow]
        if access == "testers":
            return [{"id": GUILD, "type": 0, "allow": "0", "deny": str(view)},
                    {"id": role_ids["EstateKeeper Tester"], "type": 0,
                     "allow": str(view | P["SEND_MESSAGES"] | P["READ_MESSAGE_HISTORY"]), "deny": "0"},
                    {"id": role_ids["Developer"], "type": 0, "allow": str(view), "deny": "0"}, bot_ow]
        if access == "testers-readonly":
            return [{"id": GUILD, "type": 0, "allow": "0", "deny": str(view)},
                    {"id": role_ids["EstateKeeper Tester"], "type": 0,
                     "allow": str(view | P["READ_MESSAGE_HISTORY"]), "deny": str(send)},
                    {"id": role_ids["Developer"], "type": 0, "allow": str(view), "deny": "0"}, bot_ow]
        if access == "staff":
            return [{"id": GUILD, "type": 0, "allow": "0", "deny": str(view)},
                    {"id": role_ids["Developer"], "type": 0, "allow": str(view), "deny": "0"}, bot_ow]
        return []

    chans = call("GET", f"/guilds/{GUILD}/channels")
    ids = {}   # (category, name) -> channel
    for cat in kit.CATEGORIES:
        c = next((x for x in chans if x["type"] == 4 and x["name"].lower() == cat["name"].lower()), None)
        if c:
            say(f"Category {cat['name']}: already there")
            if cat["access"] != "public" and not c.get("permission_overwrites"):
                c = call("PATCH", f"/channels/{c['id']}",
                         {"permission_overwrites": overwrites(cat["access"])})
                say(f"Category {cat['name']}: limited to {cat['access']}")
        else:
            c = call("POST", f"/guilds/{GUILD}/channels", {
                "name": cat["name"], "type": 4, "permission_overwrites": overwrites(cat["access"])})
            say(f"Category {cat['name']}: created")
        for spec in cat["channels"]:
            want_type = TYPES[spec["type"]]
            if not community and want_type == 5:
                want_type = 0
            existing = next((x for x in chans if x.get("parent_id") == c["id"]
                             and x["name"] == spec["name"]), None)
            if existing is None:
                # A channel that lives in another category is moved here, keeping its own permissions.
                elsewhere = next((x for x in chans if x["type"] != 4 and x["name"] == spec["name"]
                                  and x.get("parent_id") != c["id"]), None)
                if elsewhere:
                    existing = call("PATCH", f"/channels/{elsewhere['id']}",
                                    {"parent_id": c["id"], "lock_permissions": False})
                    say(f"#{spec['name']}: moved to {cat['name']}")
            if existing:
                if existing["type"] == 0 and want_type == 5:
                    existing = call("PATCH", f"/channels/{existing['id']}", {"type": 5})
                    say(f"#{spec['name']}: made an announcement channel")
                else:
                    say(f"#{spec['name']}: already there")
                if (existing.get("topic") or "") != spec["topic"]:
                    try:
                        existing = call("PATCH", f"/channels/{existing['id']}", {"topic": spec["topic"]})
                        say(f"#{spec['name']}: topic updated")
                    except RuntimeError as e:
                        print(f"Topic not updated: {e}")
                if existing["type"] == 15:
                    keys = ("id", "name", "moderated", "emoji_id", "emoji_name")
                    tags = [{k: tg[k] for k in keys if k in tg} for tg in existing.get("available_tags", [])]
                    new_tags = [tag_spec(spec["name"], t, next((tg for tg in tags if tg["name"] == t), None))
                                for t in spec.get("tags", [])]
                    if any(tg["name"] in kit.CATEGORY_RENAMES for tg in tags):
                        # Setting them here would take the old tags off the posts.
                        todo.append(f"#{spec['name']}: run Discord bugs with the action tags first, then this again.")
                        new_tags = tags
                    if new_tags != tags:
                        try:
                            existing = call("PATCH", f"/channels/{existing['id']}",
                                            {"available_tags": new_tags})
                            say(f"#{spec['name']}: tags now {', '.join(spec.get('tags', []))}")
                        except RuntimeError as e:
                            todo.append(f"#{spec['name']}: set the tags by hand, or give Caretaker "
                                        "Manage Channels and run again.")
                            print(f"Tags not set: {e}")
                ids[(cat["name"], spec["name"])] = existing
                continue
            if want_type == 15 and not community:
                say(f"#{spec['name']}: skipped (forums need Community)")
                continue
            body = {"name": spec["name"], "type": want_type, "parent_id": c["id"],
                    "topic": spec["topic"], "permission_overwrites": overwrites(spec["access"])}
            if want_type == 15:
                body.update({"available_tags": [tag_spec(spec["name"], t, None)
                                                for t in spec.get("tags", [])],
                             "default_sort_order": 0, "default_forum_layout": 1,
                             "default_auto_archive_duration": 10080})
            ch = call("POST", f"/guilds/{GUILD}/channels", body)
            if want_type == 15:
                try:
                    call("PATCH", f"/channels/{ch['id']}", {"flags": 1 << 4})  # require a tag
                except RuntimeError:
                    todo.append(f"#{spec['name']}: turn on Require people to select tags.")
            say(f"#{spec['name']}: created")
            ids[(cat["name"], spec["name"])] = ch

    # Posts
    link_map = {}
    for (catname, name), ch in ids.items():
        if catname == "STAFF":
            continue
        link_map.setdefault(name, f"<#{ch['id']}>")
    # Channels other plugins' setups made (e.g. #chromalink-faq) can be linked too. They aren't in
    # the kit, so this script never changes them.
    staff = {c["id"] for c in chans if c["type"] == 4 and c["name"].upper() == "STAFF"}
    for c in call("GET", f"/guilds/{GUILD}/channels") or []:
        if c["type"] in (0, 5, 15) and c.get("parent_id") not in staff:
            link_map.setdefault(c["name"], f"<#{c['id']}>")

    def linked(text):
        return re.sub(r"#([a-z][a-z-]*[a-z])",
                      lambda m: link_map.get(m.group(1), m.group(0)), text)

    # Kit posts are embeds: the first line is the title, the rest the text.
    def title_of(line):
        return line.strip().lstrip("#").strip().removeprefix("**").removesuffix("**").strip()

    def embed_for(name, content):
        first, _, rest = content.partition("\n")
        colour = 0x3DDC97 if name.startswith("testing") else 0x8E9BFF
        if not rest.strip():
            return {"description": content.strip(), "color": colour}
        return {"title": title_of(first)[:256], "description": rest.strip(), "color": colour}

    def key_of(m):
        """A post's title, whether it's plain text (older posts) or an embed."""
        if m.get("embeds"):
            e = m["embeds"][0]
            return e.get("title") or title_of(e.get("description", "").split("\n")[0])
        return title_of(m.get("content", "").split("\n")[0]) if m.get("content") else ""

    def same(m, e):
        if m.get("content") or not m.get("embeds"):
            return False
        have = m["embeds"][0]
        return (have.get("title", "") == e.get("title", "")
                and have.get("description", "") == e["description"] and have.get("color") == e["color"])

    # In channels whose posts all come from the kit, Caretaker's old posts that are no longer in
    # the kit are removed (e.g. a roadmap section that was dropped). Never #announcements.
    for catname, name in {(c, n) for c, n, _ in kit.POSTS if n in kit.KIT_ONLY_CHANNELS}:
        ch = ids.get((catname, name))
        if not ch:
            continue
        keys = {title_of(linked(t).splitlines()[0]) for c, n, t in kit.POSTS if n == name}
        for m in call("GET", f"/channels/{ch['id']}/messages?limit=50") or []:
            if m["author"]["id"] == me["id"] and key_of(m) and key_of(m) not in keys:
                call("DELETE", f"/channels/{ch['id']}/messages/{m['id']}")
                say(f"Post in #{name} ({key_of(m)[:40]}): removed (no longer in the kit)")

    for catname, name, text in kit.POSTS:
        ch = ids.get((catname, name))
        if not ch:
            say(f"Post for #{name}: skipped (channel not there yet)")
            continue
        missing = sorted({n for n in re.findall(r"#([a-z][a-z-]*[a-z])", text) if n not in link_map})
        if missing:
            say(f"Post for #{name}: left as it is until " + ", ".join("#" + n for n in missing)
                + " exists")
            continue
        content = linked(text)
        first = content.splitlines()[0]
        key = title_of(first)
        e = embed_for(name, content)
        history = call("GET", f"/channels/{ch['id']}/messages?limit=50") or []
        msg = next((m for m in history if m["author"]["id"] == me["id"] and key_of(m) == key), None)
        if msg and not same(msg, e):
            msg = call("PATCH", f"/channels/{ch['id']}/messages/{msg['id']}",
                       {"content": "", "embeds": [e], "allowed_mentions": {"parse": []}})
            say(f"Post in #{name} ({key[:40]}): updated")
        elif msg:
            say(f"Post in #{name} ({key[:40]}): already there")
        else:
            msg = call("POST", f"/channels/{ch['id']}/messages",
                       {"embeds": [e], "allowed_mentions": {"parse": []}})
            say(f"Post in #{name} ({key[:40]}): posted")
            if ch["type"] == 5:
                try:
                    call("POST", f"/channels/{ch['id']}/messages/{msg['id']}/crosspost")
                except RuntimeError:
                    pass
        # After moving to a new bot: remove the old bot's copy of this post.
        if OLD_BOT:
            for m in history:
                if m["author"]["id"] == OLD_BOT and key_of(m) == key:
                    try:
                        call("DELETE", f"/channels/{ch['id']}/messages/{m['id']}")
                        say(f"Post in #{name} ({key[:40]}): old bot's copy removed")
                    except RuntimeError as ex:
                        todo.append(f"Delete the old Caretaker's copy of \"{key[:40]}\" in #{name} by hand ({ex}).")
        if msg.get("pinned"):
            continue
        err = None
        for path in (f"/channels/{ch['id']}/messages/pins/{msg['id']}",
                     f"/channels/{ch['id']}/pins/{msg['id']}"):
            try:
                call("PUT", path)
                err = None
                say(f"Pinned the post in #{name}")
                break
            except RuntimeError as e:
                err = e
        if err:
            print(f"Pin failed: {err}")
            todo.append(f"Pin the post in #{name}, or give Caretaker Pin Messages and run again.")

    # Who can see each channel (from @everyone and the kit roles' overwrites).
    say("")
    say("Who can see what (V = can view, P = can post):")
    roles_now = {r["id"]: r for r in call("GET", f"/guilds/{GUILD}/roles")}
    check = [("@everyone", [GUILD]), ("Member", [GUILD, role_ids["Member"]]),
             ("EK Tester", [GUILD, role_ids["Member"], role_ids["EstateKeeper Tester"]])]
    allchans = {c["id"]: c for c in call("GET", f"/guilds/{GUILD}/channels")}
    for (catname, name), ch in ids.items():
        ch = allchans.get(ch["id"], ch)
        row = []
        for label, rids in check:
            perm = 0
            for rid in rids:
                perm |= int(roles_now[rid]["permissions"]) if rid in roles_now else 0
            ows = {o["id"]: o for o in ch.get("permission_overwrites", []) if o["type"] == 0}
            if GUILD in ows:
                perm = (perm & ~int(ows[GUILD]["deny"])) | int(ows[GUILD]["allow"])
            a = d = 0
            for rid in rids:
                if rid != GUILD and rid in ows:
                    a |= int(ows[rid]["allow"]); d |= int(ows[rid]["deny"])
            perm = (perm & ~d) | a
            v = "V" if perm & P["VIEW_CHANNEL"] else "-"
            w = "P" if perm & P["VIEW_CHANNEL"] and perm & P["SEND_MESSAGES"] else "-"
            row.append(f"{label} {v}{w}")
        say(f"- {catname} #{name}: " + ", ".join(row))

    say("")
    say("Channel IDs:")
    for (catname, name), ch in ids.items():
        say(f"- {catname} #{name}: {ch['id']}")
    if todo:
        say("")
        say("Still to do by hand:")
        for t in todo:
            say(f"- {t}")

    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as f:
            f.write("## Discord server setup\n\n```\n" + "\n".join(log) + "\n```\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
