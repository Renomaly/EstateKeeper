#!/usr/bin/env python3
"""Builds the EstateKeeper website from docs-src/ into a folder GitHub Pages serves.

Needs Python 3.11 or newer and Pillow (`pip install pillow`). Usage:

    python docs-src/build.py --out _site            # what the Pages workflow runs
    python docs-src/build.py --out _site --preview  # also shows boxes where screenshots are still missing

Release information comes from the plugin itself, so nothing is kept twice:
- src/EstateKeeper.Core/Updates/Changelog.cs gives the changelog and "What's new".
- src/EstateKeeper.Core/Lottery gives the days of the housing lottery, for the sky at the top of each page.
- Renomaly-Plugins' pluginmaster.json gives the stable version (read at build time, never in the browser).
"""

from __future__ import annotations

import argparse
import datetime as dt
import hashlib
import html
import json
import re
import shutil
import sys
import urllib.request
from pathlib import Path

SRC = Path(__file__).resolve().parent
REPO = SRC.parent
SITE_URL = "https://renomaly.github.io/EstateKeeper/"
BASE = "/EstateKeeper/"
REPO_URL = "https://raw.githubusercontent.com/Renomaly/Renomaly-Plugins/main/pluginmaster.json"
GITHUB = "https://github.com/Renomaly/EstateKeeper"
DISCORD = "https://discord.gg/eW2m95krF"
SEARCH_CONSOLE = "Aw44gr8KCATRowmZ6jPGvoa1oatY7ihUMeQi4YjX40o"

# Discord and others keep a link preview's picture by its address, so the address changes whenever the picture does.
SHARE_SOURCE = "img/social.png"
SHARE_IMAGE = f"img/social-{hashlib.sha256((SRC / 'assets' / SHARE_SOURCE).read_bytes()).hexdigest()[:8]}.png"

NAV = [("Features", "features/"), ("Guides", "guides/"), ("FAQ", "faq/"), ("Changelog", "changelog/")]


# ---------------------------------------------------------------- release data

def read_changelog() -> list[dict]:
    """Reads the stable releases from Changelog.cs, newest first: new features, then an optional second list of fixes."""
    text = (REPO / "src/EstateKeeper.Core/Updates/Changelog.cs").read_text(encoding="utf-8")
    quoted = r'"((?:[^"\\]|\\.)*)"'
    lines = r'\[((?:\s*"(?:[^"\\]|\\.)*"\s*,?)*)\s*\]'
    entry = re.compile(rf"new\((\d+),\s*new DateOnly\((\d+),\s*(\d+),\s*(\d+)\),\s*{quoted},\s*{lines}(?:,\s*{lines})?\),")
    unescape = lambda s: s.encode("utf-8").decode("unicode_escape").encode("latin-1").decode("utf-8")
    releases = []
    for m in entry.finditer(text):
        releases.append({
            "release": int(m.group(1)),
            "date": dt.date(int(m.group(2)), int(m.group(3)), int(m.group(4))),
            "title": unescape(m.group(5)),
            "new": [unescape(s) for s in re.findall(quoted, m.group(6))],
            "fixed": [unescape(s) for s in re.findall(quoted, m.group(7) or "")],
        })
    if not releases:
        sys.exit("No releases found in Changelog.cs; has its format changed?")
    return releases


def read_stable_version() -> str | None:
    """The stable version Dalamud offers, or None when the plugin repository can't be reached."""
    try:
        with urllib.request.urlopen(REPO_URL, timeout=20) as r:
            for plugin in json.load(r):
                if plugin.get("InternalName") == "EstateKeeper":
                    return plugin.get("AssemblyVersion")
    except Exception as e:  # The site still builds; it just leaves the version number out.
        print(f"warning: couldn't read the stable version ({e})", file=sys.stderr)
    return None


def read_lottery() -> tuple[int, int, int]:
    """When a known entry period opened (in milliseconds, UTC), and how many days entries and results last."""
    folder = REPO / "src/EstateKeeper.Core/Lottery"
    opened = re.search(r"DefaultAnchor = new\((\d+), (\d+), (\d+), (\d+), (\d+), (\d+), TimeSpan\.Zero\)", (folder / "LotteryClock.cs").read_text(encoding="utf-8"))
    days = re.search(r"Default \{ get; \} = new\(TimeSpan\.FromDays\((\d+)\), TimeSpan\.FromDays\((\d+)\)\)", (folder / "LotteryRules.cs").read_text(encoding="utf-8"))
    if not opened or not days:
        sys.exit("The lottery's days weren't found in LotteryClock.cs and LotteryRules.cs; has their format changed?")
    at = dt.datetime(*(int(x) for x in opened.groups()), tzinfo=dt.timezone.utc)
    return int(at.timestamp() * 1000), int(days.group(1)), int(days.group(2))


def date_text(d: dt.date) -> str:
    return f"{d.day} {d:%B %Y}"


# ---------------------------------------------------------------- screenshots

# How far a picture's own round corners reach, by its width: the page rounds them, so no edge of the game shows.
CORNERS = {1800: 20, 1376: 21, 1216: 21, 1008: 24, 920: 26, 882: 30, 762: 30, 624: 26}

# How wide a picture is shown on a computer, so the browser can choose the smaller file.
SHOWN = {"wide": 1160, "": 680, "slim": 440}


class Shots:
    """Screenshots live in docs-src/screenshots/<name>.webp (or .png). Missing ones are left out of the live site."""

    def __init__(self, out: Path, preview: bool):
        self.dir = SRC / "screenshots"
        self.out = out / "img" / "shots"
        self.preview = preview
        self.missing: set[str] = set()

    def figure(self, name: str, alt: str, caption: str = "", kind: str = "") -> str:
        """One picture that opens larger. `kind` is wide, slim or nothing (a column)."""
        src = next((f for f in (self.dir / f"{name}.webp", self.dir / f"{name}.png") if f.exists()), None)
        cap = f"<figcaption>{caption}</figcaption>" if caption else ""
        classes = f"shot {kind}".strip()
        if src is None:
            self.missing.add(name)
            if not self.preview:
                return ""
            return (f'<figure class="{classes}"><div class="ph"><div><b>Picture needed: {html.escape(name)}</b>{html.escape(alt)}</div></div>{cap}</figure>')
        width, height, seen_through, small = self._convert(src, name)
        if seen_through:
            classes += " plain"
        round_ = lambda w, h: "0" if seen_through else f"{CORNERS.get(w, 12) / w:.2%}/{CORNERS.get(w, 12) / h:.2%}"
        style = f"--round:{round_(width, height)}"
        file = f"{BASE}img/shots/{name}.webp"
        choice = f' srcset="{BASE}img/shots/{small} 960w, {file} {width}w" sizes="(max-width: 900px) 94vw, {SHOWN[kind]}px"' if small else ""
        img = f'<img src="{file}"{choice} alt="{html.escape(alt)}" width="{width}" height="{height}" loading="lazy" decoding="async">'
        # Phones get the same page in a narrow window, where there is one: its words stay readable.
        narrow = self.dir / f"{name}-narrow.webp"
        if narrow.exists():
            w, h, _, _ = self._convert(narrow, narrow.stem)
            classes, style = classes + " two", f"{style};--round-narrow:{round_(w, h)}"
            img = f'<picture><source media="(max-width: 620px)" srcset="{BASE}img/shots/{narrow.name}" width="{w}" height="{h}">{img}</picture>'
        # A card that moves in the plugin moves here too, unless the visitor asked for less motion.
        moving = self.dir / f"{name}-moving.webp"
        if moving.exists():
            shutil.copy(moving, self.out / moving.name)
            img = f'<picture><source media="(prefers-reduced-motion: no-preference)" srcset="{BASE}img/shots/{moving.name}">{img}</picture>'
        return f'<figure class="{classes}" style="{style}"><a class="zoom-link" href="{file}">{img}</a>{cap}</figure>'

    def _convert(self, src: Path, name: str) -> tuple[int, int, bool, str]:
        """Copies a picture, with a smaller one for phones. Says its size, whether it's see-through, and the smaller file."""
        from PIL import Image

        self.out.mkdir(parents=True, exist_ok=True)
        with Image.open(src) as im:
            seen_through = im.mode == "RGBA" and im.getextrema()[3][0] == 0
            im = im.convert("RGBA" if seen_through else "RGB")
            if src.suffix == ".webp":
                shutil.copy(src, self.out / f"{name}.webp")
            else:
                im.save(self.out / f"{name}.webp", "WEBP", quality=86, method=4)
            small = ""
            if im.width > 1100:
                small = f"{name}-960.webp"
                im.resize((960, round(im.height * 960 / im.width)), Image.LANCZOS).save(self.out / small, "WEBP", quality=82, method=4)
            return im.width, im.height, seen_through, small


# ---------------------------------------------------------------- Caretaker

class Caretaker:
    """His part of the site, from docs-src/caretaker/: one half is the same for every plugin, the other is this plugin's own."""

    def __init__(self, shows: set[str]):
        folder = SRC / "caretaker"
        self.shared = json.loads((folder / "shared.json").read_text(encoding="utf-8"))
        own = json.loads((folder / "talks.json").read_text(encoding="utf-8"))
        self.kinds = [k for k in own if k.get("needs", "caretaker") in shows]

    @staticmethod
    def _marked(words: str) -> str:
        return re.sub(r"\*(.+?)\*", r"<b>\1</b>", html.escape(words, quote=False))

    def _say(self, talk: dict, key: str, shown: bool) -> str:
        """What he says to one question. An explanation in steps is one bubble for each step."""
        steps = talk.get("steps") or [talk["a"]]
        out = []
        for i, words in enumerate(steps):
            after = ""
            if rows := talk.get("rows"):
                after = '<ul class="ct-rows">' + "".join(f"<li><b>{html.escape(a)}</b>{f'<span>{html.escape(b)}</span>' if b else ''}<i>{html.escape(c)}</i></li>" for a, b, c in rows) + "</ul>"
            if button := talk.get("button"):
                after += f'<span class="fake">{html.escape(button)}</span>'
            if len(steps) > 1:
                to, name = (i + 1, "Next") if i + 1 < len(steps) else (0, "Start again")
                after += f'<button type="button" class="btn next sm" data-say="{key}-{to}">{name}</button><p class="step">Step {i + 1} of {len(steps)}</p>'
            end = f' data-end="{talk["end"]}"' if "end" in talk else ""
            out.append(f'<div class="ct-say" id="{key}-{i}"{end}{"" if shown and i == 0 else " hidden"}><p class="asked">{html.escape(talk["q"])}</p>'
                       f'<p class="ct-words">{self._marked(words)}</p>{f"""<div class="ct-after">{after}</div>""" if after else ""}</div>')
        return "".join(out)

    def talks(self, front: bool) -> str:
        """Him, his bubble, and the questions to pick from: a few on the front page, all of them on his own."""
        kinds = [{"name": "", "talks": [t for k in self.kinds for t in k["talks"] if t.get("front")]}] if front else [*self.kinds, {"name": "Small talk", "talks": self.shared["chat"]}]
        says, asks, tabs = "", "", ""
        for k, kind in enumerate(kinds):
            buttons = ""
            for t, talk in enumerate(kind["talks"]):
                key, first = f"say-{k}-{t}", k == t == 0
                says += self._say(talk, key, first)
                buttons += f'<button type="button" data-say="{key}-0" aria-pressed="{str(first).lower()}">{html.escape(talk["q"])}</button>'
            asks += f'<div class="ct-asks" id="ask-{k}"{"" if k == 0 else " hidden"}>{buttons}</div>'
            tabs += f'<button type="button" data-kind="ask-{k}" aria-pressed="{str(k == 0).lower()}">{kind["name"]}</button>'
        return (f'<div class="ct{" ct-front" if front else ""}"><div class="ct-him" data-first="arrive"><img src="{BASE}img/caretaker/rest.webp" alt="Caretaker: a small wooden house with a blue roof, a friendly face, a green scarf and a lit lantern" width="760" height="760"></div>'
                f'<div class="ct-talk">{"" if front else f"""<div class="ct-kinds" role="group" aria-label="What to ask about">{tabs}</div>"""}{asks}<div class="ct-bubble" aria-live="polite">{says}</div></div></div>')

    def tokens(self) -> dict[str, str]:
        art = f"{BASE}img/caretaker/"
        return {
            "caretaker_talks": self.talks(front=False),
            "caretaker_front": self.talks(front=True),
            "caretaker_talents": "".join(f"<div><h3>{html.escape(name, quote=False)}</h3><p>{html.escape(what, quote=False)}</p></div>" for name, what in self.shared["talents"]),
            "caretaker_outfits": '<ul class="ct-wardrobe">' + "".join(f'<li><img src="{art}outfit-{file}.webp" alt="" width="440" height="488" loading="lazy">{html.escape(name, quote=False)}</li>' for file, name in self.shared["outfits"]) + "</ul>",
            "caretaker_size": f'<div class="ct-size"><div class="him"><img src="{art}rest.webp" alt="" width="760" height="760"></div><label><output>A perfect fit, if I may say so.</output><span class="vh">His size</span><input type="range" min="60" max="160" value="100" step="5"></label></div>',
        }


def leave_out(body: str, shows: set[str]) -> str:
    """Keeps {{if:x}}…{{end:x}} only where x is shown, and {{if:!x}}…{{end:!x}} only where it isn't."""
    return re.sub(r"\{\{if:(!?)(\w+)\}\}(.*?)\{\{end:\1\2\}\}\n?", lambda m: m.group(3) if (m.group(2) in shows) != bool(m.group(1)) else "", body, flags=re.S)


# ---------------------------------------------------------------- pages

class Page:
    def __init__(self, path: Path):
        text = path.read_text(encoding="utf-8")
        m = re.match(r"\s*<!--meta\s*(\{.*?\})\s*-->", text, re.S)
        if not m:
            sys.exit(f"{path}: missing <!--meta {{...}} --> header")
        self.meta = json.loads(m.group(1))
        self.body = text[m.end():]
        rel = path.relative_to(SRC / "pages").with_suffix("")
        parts = list(rel.parts)
        if parts[-1] == "index":
            parts = parts[:-1]
        self.url = "/".join(parts) + ("/" if parts else "")
        self.source = path


ISLES = "".join(f'<i class="isle i-{d}"></i>' for d in ("mist", "lavender", "goblet", "shirogane", "empyreum"))


def header(current: str) -> str:
    cur = ' aria-current="page"'
    tabs = "".join(f'<a href="{BASE}{href}"{cur if name == current else ""}>{name}</a>' for name, href in NAV)
    return f'''<a class="skip" href="#main">Skip to content</a>
<header class="top"><div class="wrap">
<a class="brand" href="{BASE}"><img src="{BASE}img/logo-64.png" alt="" width="34" height="34">EstateKeeper</a>
<nav class="tabs" aria-label="Main">{tabs}</nav>
<div class="right"><a href="{DISCORD}">Discord</a><a href="{GITHUB}">GitHub</a><a class="btn next sm" href="{BASE}install/"><span class="long">Get EstateKeeper</span><span class="short">Install</span></a>
<button class="btn sm menu-btn" type="button" aria-expanded="false" aria-controls="mobile-nav">Menu</button></div>
</div><nav class="mobile-nav" id="mobile-nav" aria-label="Main">{tabs}<a href="{BASE}install/">Install</a><a href="{DISCORD}">Discord</a><a href="{GITHUB}">GitHub</a></nav></header>'''


def page_head(title: str, lead: str = "", crumbs: str = "") -> str:
    """The low band of sky and sea that every page but the front one starts with."""
    above = f'<p class="crumbs">{crumbs}</p>' if crumbs else ""
    below = f'<p class="lead">{lead}</p>' if lead else ""
    return (f'<div class="sky head"><div class="sea"></div><div class="isles" aria-hidden="true">{ISLES}</div>'
            f'<div class="wrap">{above}<h1>{title}</h1>{below}</div></div>')


def footer() -> str:
    year = dt.date.today().year
    return f'''<footer><i class="isle"></i><div class="wrap"><div class="fcols">
<div><a class="brand" href="{BASE}"><img src="{BASE}img/logo-64.png" alt="" width="34" height="34">EstateKeeper</a><p>A free FFXIV housing companion for Dalamud.</p></div>
<div><h2>Plugin</h2><ul><li><a href="{BASE}features/">Features</a></li><li><a href="{BASE}install/">Install</a></li><li><a href="{BASE}changelog/">Changelog</a></li><li><a href="{BASE}roadmap/">Roadmap</a></li></ul></div>
<div><h2>Help</h2><ul><li><a href="{BASE}guides/">Guides</a></li><li><a href="{BASE}faq/">FAQ</a></li><li><a href="{BASE}guides/troubleshooting/">Troubleshooting</a></li><li><a href="{BASE}guides/troubleshooting/#bugs">Report a bug</a></li><li><a href="{DISCORD}">Suggest a feature</a></li></ul></div>
<div><h2>About</h2><ul><li><a href="{BASE}privacy/">Privacy</a></li><li><a href="{BASE}privacy/#services">Services and credits</a></li><li><a href="{DISCORD}">Discord</a></li><li><a href="{GITHUB}">GitHub</a></li><li><a href="{GITHUB}/blob/main/LICENSE">Licence (AGPL-3.0)</a></li></ul></div>
</div><p class="legal">Copyright © {year} Renomaly. EstateKeeper is free software under the <a href="{GITHUB}/blob/main/LICENSE">GNU AGPL v3</a>.</p></div></footer>
<dialog class="zoom" aria-label="Picture"><img alt=""><button class="btn sm next" type="button">Close</button></dialog>'''


def head(page: Page, ctx: dict) -> str:
    m = page.meta
    title = m["title"]
    desc = m["description"]
    url = SITE_URL + page.url
    extra = m.get("head", "")
    ld = ""
    if page.url == "":
        ld = '<script type="application/ld+json">' + json.dumps({
            "@context": "https://schema.org", "@type": "SoftwareApplication", "name": "EstateKeeper",
            "alternateName": ["FFXIV housing tracker", "FF14 housing tracker", "FFXIV housing lottery tracker", "Final Fantasy XIV housing tracker"],
            "applicationCategory": "GameApplication", "applicationSubCategory": "Dalamud plugin", "operatingSystem": "Windows",
            "description": "A free Dalamud plugin for Final Fantasy XIV housing: find plots with live entry counts and estimated chances, track lottery entries on every character, avoid demolition, plan budgets, and decorate homes and projects with smart shopping.",
            "url": SITE_URL, "codeRepository": GITHUB, "license": "https://www.gnu.org/licenses/agpl-3.0.html",
            "softwareVersion": ctx["version"] or None, "author": {"@type": "Person", "name": "Renomaly", "url": "https://github.com/Renomaly"},
            "offers": {"@type": "Offer", "price": "0", "priceCurrency": "USD"}, "image": SITE_URL + SHARE_IMAGE,
        }) + "</script>"
    if "faq" in ctx and page.url in ("", "faq/"):
        ld += '<script type="application/ld+json">' + json.dumps({
            "@context": "https://schema.org", "@type": "FAQPage",
            "mainEntity": [{"@type": "Question", "name": q, "acceptedAnswer": {"@type": "Answer", "text": re.sub("<[^>]+>", "", a)}} for q, a in ctx["faq"]],
        }) + "</script>"
    verify = f'<meta name="google-site-verification" content="{SEARCH_CONSOLE}">' if page.url == "" else ""
    return f'''<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{html.escape(title)}</title>
<meta name="description" content="{html.escape(desc)}">
<link rel="canonical" href="{url}">
{verify}
<meta property="og:type" content="website">
<meta property="og:site_name" content="EstateKeeper">
<meta property="og:title" content="{html.escape(m.get('og_title', title))}">
<meta property="og:description" content="{html.escape(desc)}">
<meta property="og:url" content="{url}">
<meta property="og:image" content="{SITE_URL}{SHARE_IMAGE}">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
<meta name="twitter:card" content="summary_large_image">
<meta name="theme-color" content="#5fa8d0">
<script>{ctx['sky']}</script>
<link rel="preload" href="{BASE}fonts/jost-600.woff2" as="font" type="font/woff2" crossorigin>
<link rel="preload" href="{BASE}fonts/noto-sans-400.woff2" as="font" type="font/woff2" crossorigin>
<link rel="icon" type="image/png" sizes="32x32" href="{BASE}img/favicon-32.png">
<link rel="apple-touch-icon" href="{BASE}img/apple-touch-icon.png">
<link rel="stylesheet" href="{BASE}site.css?v={ctx['stamp']}">
{ld}{extra}
</head>'''


def typographic(body: str) -> str:
    """Curly apostrophes and quotation marks, and no line that starts with "›". Tags, code and addresses stay as they are."""
    out, code = [], 0
    for part in re.split(r"(<[^>]+>)", body):
        if part.startswith("<"):
            if re.match(r"<(code|script|style|span class=\"url\")", part):
                code += 1
            elif code and re.match(r"</(code|script|style|span)>", part):
                code -= 1
        elif not code:
            part = re.sub(r"(?<=\w)'(?=\w)|(?<=\w)'(?=\s|$)", "\u2019", part)
            part = re.sub(r'"([^"]*)"', "\u201c\\1\u201d", part)
            part = part.replace(" \u203a ", "\u00a0\u203a ")
        out.append(part)
    return "".join(out)


def render_tokens(body: str, ctx: dict, shots: Shots) -> str:
    def shot(m):
        parts = [p.strip() for p in m.group(1).split("|")]
        return shots.figure(*parts)
    body = re.sub(r"\{\{shot:(.*?)\}\}", shot, body)
    for key, value in ctx["tokens"].items():
        body = body.replace("{{" + key + "}}", value)
    left = re.findall(r"\{\{[^}]*\}\}", body)
    if left:
        sys.exit(f"Unknown tokens: {left}")
    return body


def guide_nav(guides: list[Page], current: Page) -> str:
    out, group = [], None
    for g in guides:
        if g.meta["group"] != group:
            group = g.meta["group"]
            out.append(f"<h4>{group}</h4>")
        cur = ' aria-current="page"' if g is current else ""
        out.append(f'<a href="{BASE}{g.url}"{cur}>{g.meta["short"]}</a>')
    return "".join(out)


def guide_page(page: Page, guides: list[Page], body: str) -> str:
    toc = "".join(f'<a href="#{i}">{re.sub("<[^>]+>", "", t)}</a>' for i, t in re.findall(r'<h2 id="([^"]+)">(.*?)</h2>', body))
    i = guides.index(page)
    prev = f'<a href="{BASE}{guides[i - 1].url}">Back to {guides[i - 1].meta["short"]}</a>' if i > 0 else "<span></span>"
    nxt = f'<a href="{BASE}{guides[i + 1].url}">Next: {guides[i + 1].meta["short"]}</a>' if i + 1 < len(guides) else "<span></span>"
    toc_html = f'<nav class="toc" aria-label="On this page"><p>On this page</p>{toc}</nav>' if toc else "<div></div>"
    return (page_head(page.meta["short"], page.meta["summary"], f'<a href="{BASE}guides/">Guides</a>, {page.meta["group"]}')
            + f'<div class="wrap docs"><nav class="side-nav" aria-label="Guides">{guide_nav(guides, page)}</nav>'
            f'<article class="article">{body}<div class="pager">{prev}{nxt}</div></article>{toc_html}</div>')


def changelog_html(releases: list[dict]) -> str:
    out = []
    for i, r in enumerate(releases):
        parts = [(name, r[key]) for name, key in (("New", "new"), ("Fixed", "fixed")) if r[key]]
        lists = "".join((f"<h3>{name}</h3>" if len(parts) > 1 else "") + "<ul>" + "".join(f"<li>{html.escape(c, quote=False)}</li>" for c in changes) + "</ul>" for name, changes in parts)
        out.append(f'<details id="release-{r["release"]}"{" open" if i == 0 else ""}><summary><span>Release {r["release"]}: {html.escape(r["title"], quote=False)}'
                   f'<span class="date">{date_text(r["date"])}</span></span></summary>{lists}</details>')
    return "".join(out)


def build(out: Path, preview: bool, extra: set[str]) -> None:
    shows = extra | {name for name, on in json.loads((SRC / "caretaker/site.json").read_text(encoding="utf-8")).items() if on}
    if "caretaker" in shows and "Caretaker" not in dict(NAV):
        NAV.insert(1, ("Caretaker", "caretaker/"))
    releases = read_changelog()
    latest = releases[0]
    version = read_stable_version()
    stamp = dt.datetime.now(dt.timezone.utc).strftime("%Y%m%d%H%M")
    faq = json.loads((SRC / "faq.json").read_text(encoding="utf-8"))
    install_copy = (f'<div class="copy"><span class="url" id="repo-url-{{n}}">{REPO_URL}</span>'
                    f'<button type="button" data-copy="repo-url-{{n}}">Copy</button></div>')
    counter = iter(range(1, 100))
    version_line = f"Release {latest['release']}, {version}" if version else f"Release {latest['release']}"
    tokens = {
        "repo_url": REPO_URL,
        "discord": DISCORD,
        "github": GITHUB,
        "base": BASE,
        "stable_release": str(latest["release"]),
        "stable_title": html.escape(latest["title"], quote=False),
        "stable_date": date_text(latest["date"]),
        "stable_line": version_line,
        "isles": ISLES,
        "changelog": changelog_html(releases),
        "released": "".join(f'<li><a href="{BASE}changelog/#release-{r["release"]}">Release {r["release"]}: {html.escape(r["title"], quote=False)}</a>, {date_text(r["date"])}</li>' for r in releases[:6]),
        "faq_all": "".join(f"<details id=\"{re.sub('[^a-z0-9]+', '-', q.lower()).strip('-')}\"><summary>{html.escape(q)}</summary><p>{a}</p></details>" for q, a in faq),
        "faq_home": "".join(f"<details{' open' if i == 0 else ''}><summary>{html.escape(q)}</summary><p>{a}</p></details>" for i, (q, a) in enumerate(faq) if i in (0, 1, 2, 3, 5)),
    }
    if "caretaker" in shows:
        tokens |= Caretaker(shows).tokens()
    sky = "\n".join(line for line in (SRC / "sky.js").read_text(encoding="utf-8").splitlines() if not line.startswith("//"))
    for name, value in zip(("OPENED", "ENTRIES", "RESULTS"), read_lottery()):
        sky = sky.replace(name, str(value))
    ctx = {"tokens": tokens, "version": version, "stamp": stamp, "faq": faq, "sky": sky}

    if out.exists():
        shutil.rmtree(out)
    shutil.copytree(SRC / "assets", out)
    shutil.copy(out / SHARE_SOURCE, out / SHARE_IMAGE)  # the plain name stays too, for links shared before
    (out / "img").mkdir(exist_ok=True)
    if "caretaker" in shows:
        shutil.copytree(SRC / "caretaker/art", out / "img/caretaker")
        for file, onto in (("caretaker.css", "site.css"), ("caretaker.js", "site.js")):
            with (out / onto).open("a", encoding="utf-8") as f:
                f.write("\n" + (SRC / "caretaker" / file).read_text(encoding="utf-8"))
    (out / ".nojekyll").write_text("")
    shots = Shots(out, preview)

    pages = sorted((Page(p) for p in (SRC / "pages").rglob("*.html")), key=lambda p: p.url)
    pages = [p for p in pages if p.meta.get("needs") is None or p.meta["needs"] in shows]
    guides = sorted((p for p in pages if p.url.startswith("guides/") and p.url != "guides/"), key=lambda p: p.meta["order"])
    groups: dict[str, str] = {}
    for g in guides:
        groups[g.meta["group"]] = groups.get(g.meta["group"], "") + f'<a href="{BASE}{g.url}">{g.meta["short"]}<span>{g.meta["summary"]}</span></a>'
    tokens["guide_list"] = "".join(f'<h2>{name}</h2><div class="guide-list">{links}</div>' for name, links in groups.items())

    urls = []
    for page in pages:
        body = leave_out(page.body, shows)
        while "{{copy}}" in body:
            body = body.replace("{{copy}}", install_copy.replace("{n}", str(next(counter))), 1)
        if "heading" in page.meta:
            body = page_head(page.meta["heading"], page.meta.get("lead", "")) + body
        body = render_tokens(body, ctx, shots)
        if page in guides:
            body = guide_page(page, guides, body)
        doc = f'{head(page, ctx)}<body>{header(page.meta.get("nav", ""))}<main id="main">{typographic(body)}</main>{footer()}<script src="{BASE}site.js?v={stamp}" defer></script></body></html>\n'
        target = out / page.url / "index.html" if page.url else out / "index.html"
        if page.url == "404/":
            target = out / "404.html"
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(doc, encoding="utf-8")
        if page.url != "404/":
            urls.append(SITE_URL + page.url)

    today = dt.date.today().isoformat()
    (out / "sitemap.xml").write_text('<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n'
                                     + "".join(f"  <url><loc>{u}</loc><lastmod>{today}</lastmod></url>\n" for u in urls) + "</urlset>\n")
    print(f"Built {len(urls)} pages into {out} (latest Release {latest['release']}, stable {version or 'unknown'})")
    if shots.missing:
        print(f"Screenshots still missing ({len(shots.missing)}): {', '.join(sorted(shots.missing))}")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default="_site", type=Path)
    ap.add_argument("--preview", action="store_true", help="show boxes where screenshots are missing")
    ap.add_argument("--with", dest="extra", default="", help="parts to show before their release, such as caretaker,gardening")
    a = ap.parse_args()
    build(a.out.resolve(), a.preview, set(filter(None, a.extra.split(","))))
