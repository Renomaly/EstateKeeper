"""Caretaker's bug-report bridge between Discord and GitHub Issues.

Run on a schedule by the "Discord bug bridge" workflow.

- A new post in the #bug-reports forum becomes a GitHub issue (labels: bug,
  discord). Caretaker replies in the post with the issue link.
- Later replies in that post are added to the issue as comments.
- Comments the developer writes on the issue are posted back in the Discord
  post by Caretaker, and closing the issue is announced there.

Players' Discord names are never copied to GitHub. Progress is kept in a
hidden marker in each issue's body, so the bridge needs no other storage.
"""

import json
import os
import re
import sys
import time
import urllib.error
import urllib.request

import kit

DISCORD = "https://discord.com/api/v10"
GITHUB = "https://api.github.com"
DTOKEN = os.environ.get("DISCORD_BOT_TOKEN", "").strip()
GTOKEN = os.environ.get("GITHUB_TOKEN", "").strip()
REPO = os.environ.get("GITHUB_REPOSITORY", "Renomaly/EstateKeeper")
DEVELOPER = os.environ.get("DEVELOPER_LOGIN", REPO.split("/")[0])
GUILD = kit.GUILD_ID
FORUM = kit.BUG_FORUM_ID
MARK = re.compile(r"<!-- caretaker (\{.*?\}) -->")
LABELS = {"bug": "d73a4a", "discord": "5865f2"}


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
            path = url.split("?")[0].replace(DISCORD, "").replace(GITHUB, "")
            raise RuntimeError(f"{method} {path} -> {e.code}: {text[:300]}") from None
    raise RuntimeError(f"{method} {url}: still rate limited")


def discord(method, path, body=None, ok=()):
    return http(method, DISCORD + path, {
        "Authorization": "Bot " + DTOKEN,
        "User-Agent": "DiscordBot (https://github.com/Renomaly/EstateKeeper, 1.0)",
        "Content-Type": "application/json"}, body, ok)


def github(method, path, body=None, ok=()):
    return http(method, GITHUB + path, {
        "Authorization": "Bearer " + GTOKEN, "Accept": "application/vnd.github+json",
        "X-GitHub-Api-Version": "2022-11-28", "User-Agent": "caretaker-bridge",
        "Content-Type": "application/json"}, body, ok)


def for_github(text):
    """Discord text made safe for a public issue: no pings, no Discord ids."""
    text = re.sub(r"<@[!&]?\d+>", "@someone", text)
    text = re.sub(r"<#\d+>", "#channel", text)
    text = re.sub(r"<a?:(\w+):\d+>", r":\1:", text)
    return text.replace("@", "@​")


def for_discord(text, limit=1800):
    text = text.strip()
    return text if len(text) <= limit else text[:limit].rstrip() + "…"


def message_block(m):
    parts = [for_github(m.get("content") or "").strip()]
    for a in m.get("attachments", []):
        parts.append(f"[{a.get('filename', 'attachment')}]({a['url'].split('?')[0]})")
    return "\n\n".join(p for p in parts if p) or "_(empty message)_"


def read_state(issue):
    m = MARK.search(issue.get("body") or "")
    return json.loads(m.group(1)) if m else None


def write_state(issue, state):
    body = MARK.sub(lambda _: "<!-- caretaker " + json.dumps(state, separators=(",", ":")) + " -->",
                    issue["body"])
    github("PATCH", f"/repos/{REPO}/issues/{issue['number']}", {"body": body})
    issue["body"] = body


def ensure_labels():
    for name, color in LABELS.items():
        if github("GET", f"/repos/{REPO}/labels/{name}", ok=(404,)) is None:
            github("POST", f"/repos/{REPO}/labels", {"name": name, "color": color})


def linked_issues():
    out, page = {}, 1
    while True:
        batch = github("GET", f"/repos/{REPO}/issues?labels=discord&state=all&per_page=100&page={page}")
        for issue in batch:
            st = read_state(issue)
            if st and "pull_request" not in issue:
                out[st["thread"]] = issue
        if len(batch) < 100:
            return out
        page += 1


def forum_threads():
    threads = {}
    active = discord("GET", f"/guilds/{GUILD}/threads/active")
    for t in active.get("threads", []):
        if t.get("parent_id") == FORUM:
            threads[t["id"]] = t
    archived = discord("GET", f"/channels/{FORUM}/threads/archived/public?limit=50", ok=(403,))
    for t in (archived or {}).get("threads", []):
        threads.setdefault(t["id"], t)
    return threads


def messages_after(thread_id, after):
    out = []
    while True:
        batch = discord("GET", f"/channels/{thread_id}/messages?limit=100&after={after}") or []
        if not batch:
            return sorted(out, key=lambda m: int(m["id"]))
        out.extend(batch)
        after = max(batch, key=lambda m: int(m["id"]))["id"]


def post(thread_id, content):
    return discord("POST", f"/channels/{thread_id}/messages",
                   {"content": content, "allowed_mentions": {"parse": []}})


def main():
    if not DTOKEN:
        print("::error::The DISCORD_BOT_TOKEN secret is missing.")
        return 1
    me = discord("GET", "/users/@me")
    ensure_labels()
    issues = linked_issues()
    threads = forum_threads()
    tags = {t["id"]: t["name"] for t in
            (discord("GET", f"/channels/{FORUM}") or {}).get("available_tags", [])}
    created = relayed_in = relayed_out = 0
    content_warned = False

    # 1. New Discord posts -> new issues
    for tid, t in sorted(threads.items(), key=lambda kv: int(kv[0])):
        if tid in issues:
            continue
        msgs = messages_after(tid, str(int(tid) - 1))
        if any(m["author"]["id"] == me["id"] for m in msgs):
            continue  # already handled (e.g. issue deleted on purpose)
        starter = next((m for m in msgs if m["id"] == tid), msgs[0] if msgs else None)
        if starter is None:
            continue
        if not starter.get("content") and not starter.get("attachments") and not content_warned:
            print("::warning::Message text is empty. Turn on Message Content Intent for Caretaker "
                  "in the Discord Developer Portal (Bot page).")
            content_warned = True
        tag_names = [tags.get(x, "") for x in t.get("applied_tags", [])]
        tag_line = f"**Discord tags:** {', '.join(n for n in tag_names if n)}\n\n" if tag_names else ""
        replies = [m for m in msgs if m["id"] != tid and not m["author"].get("bot")]
        state = {"thread": tid, "last_discord": (replies[-1]["id"] if replies else tid),
                 "last_comment": 0, "closed": False}
        body = (f"_Reported on the Renomaly Plugins Discord in #bug-reports "
                f"([open the post](https://discord.com/channels/{GUILD}/{tid}))._\n\n"
                f"{tag_line}{message_block(starter)}\n\n"
                + "".join(f"---\n**Reply on Discord:**\n\n{message_block(m)}\n\n" for m in replies)
                + "<!-- caretaker " + json.dumps(state, separators=(",", ":")) + " -->")
        title = for_github(t.get("name") or "Bug report from Discord")[:200]
        issue = github("POST", f"/repos/{REPO}/issues",
                       {"title": title, "body": body, "labels": ["bug", "discord"]})
        issues[tid] = issue
        post(tid, f"Thanks for the report! It's now tracked as GitHub issue "
                  f"[#{issue['number']}](<{issue['html_url']}>). Replies from the developer "
                  f"will appear here.")
        created += 1
        print(f"Created issue #{issue['number']} for Discord post {tid}")

    # 2. Existing links: Discord replies -> issue comments, developer comments -> Discord
    for tid, issue in issues.items():
        state = read_state(issue)
        changed = False
        if tid in threads:
            new = [m for m in messages_after(tid, state["last_discord"])
                   if not m["author"].get("bot")]
            for m in new:
                github("POST", f"/repos/{REPO}/issues/{issue['number']}/comments",
                       {"body": f"**Reply on Discord:**\n\n{message_block(m)}"})
                state["last_discord"] = m["id"]
                changed = True
                relayed_in += 1

        comments = github("GET", f"/repos/{REPO}/issues/{issue['number']}/comments"
                                 "?per_page=100") or []
        for c in sorted(comments, key=lambda c: c["id"]):
            if c["id"] <= state["last_comment"]:
                continue
            state["last_comment"] = c["id"]
            changed = True
            if c["user"]["login"].lower() != DEVELOPER.lower():
                continue
            post(tid, "**Renomaly (developer):**\n" + for_discord(c["body"]))
            relayed_out += 1

        if issue["state"] == "closed" and not state.get("closed"):
            reason = issue.get("state_reason")
            text = ("This has been fixed. The fix reaches you in the next EstateKeeper update."
                    if reason == "completed" else "This report has been closed.")
            post(tid, f"{text} ([#{issue['number']}](<{issue['html_url']}>))")
            state["closed"] = True
            changed = True
        elif issue["state"] == "open" and state.get("closed"):
            post(tid, f"This report has been reopened ([#{issue['number']}](<{issue['html_url']}>)).")
            state["closed"] = False
            changed = True

        if changed:
            write_state(issue, state)

    print(f"New issues: {created}. Discord replies copied: {relayed_in}. "
          f"Developer replies posted: {relayed_out}.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
