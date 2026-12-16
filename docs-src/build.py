#!/usr/bin/env python3
"""Builds the EstateKeeper website from docs-src/ into a folder GitHub Pages serves.

Standard library only (Pillow is used for screenshots when it's installed). Usage:

    python docs-src/build.py --out _site            # what the Pages workflow runs
    python docs-src/build.py --out _site --preview  # also shows boxes where screenshots are still missing

Release information comes from the plugin itself, so nothing is kept twice:
- src/EstateKeeper.Core/Updates/Changelog.cs gives the changelog and "What's new".
- Renomaly-Plugins' pluginmaster.json gives the stable version (read at build time, never in the browser).
"""

from __future__ import annotations

import argparse
import datetime as dt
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

NAV = [("Home", ""), ("Features", "features/"), ("Guides", "guides/"), ("FAQ", "faq/"), ("Changelog", "changelog/"), ("Install", "install/")]


# ---------------------------------------------------------------- release data

def read_changelog() -> list[dict]:
    """Reads the stable releases from Changelog.cs, newest first."""
    text = (REPO / "src/EstateKeeper.Core/Updates/Changelog.cs").read_text(encoding="utf-8")
    entry = re.compile(r'new\((\d+),\s*new DateOnly\((\d+),\s*(\d+),\s*(\d+)\),\s*"((?:[^"\\]|\\.)*)",\s*\[(.*?)\]\),', re.S)
    string = re.compile(r'"((?:[^"\\]|\\.)*)"')
    unescape = lambda s: s.encode("utf-8").decode("unicode_escape").encode("latin-1").decode("utf-8")
    releases = []
    for m in entry.finditer(text):
        releases.append({
            "release": int(m.group(1)),
            "date": dt.date(int(m.group(2)), int(m.group(3)), int(m.group(4))),
            "title": unescape(m.group(5)),
            "changes": [unescape(s) for s in string.findall(m.group(6))],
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


def date_text(d: dt.date) -> str:
    return f"{d.day} {d:%B %Y}"


# ---------------------------------------------------------------- screenshots

class Shots:
    """Screenshots live in docs-src/screenshots/<name>.png. Missing ones are left out of the live site."""

    def __init__(self, out: Path, preview: bool):
        self.dir = SRC / "screenshots"
        self.out = out / "img" / "shots"
        self.preview = preview
        self.missing: set[str] = set()

    def figure(self, name: str, alt: str, caption: str = "", label: str = "EstateKeeper") -> str:
        src = self.dir / f"{name}.png"
        cap = f'<figcaption class="caption">{caption}</figcaption>' if caption else ""
        if not src.exists():
            self.missing.add(name)
            if not self.preview:
                return ""
            return (f'<figure class="shot"><div class="bar"><img src="{BASE}img/logo-64.png" alt="">{label}</div>'
                    f'<div class="ph"><div><b>Screenshot needed: {html.escape(name)}</b>{html.escape(alt)}</div></div>{cap}</figure>')
        width, height, files = self._convert(src, name)
        return (f'<figure class="shot"><div class="bar"><img src="{BASE}img/logo-64.png" alt="">{label}</div>'
                f'<a class="zoom-link" href="{BASE}img/shots/{files[1]}"><picture><source type="image/webp" srcset="{BASE}img/shots/{files[0]}">'
                f'<img src="{BASE}img/shots/{files[1]}" alt="{html.escape(alt)}" width="{width}" height="{height}" loading="lazy" decoding="async"></picture></a>{cap}</figure>')

    def _convert(self, src: Path, name: str) -> tuple[int, int, tuple[str, str]]:
        self.out.mkdir(parents=True, exist_ok=True)
        try:
            from PIL import Image
        except ImportError:
            shutil.copy(src, self.out / f"{name}.png")
            return 1600, 1000, (f"{name}.png", f"{name}.png")
        with Image.open(src) as im:
            im = im.convert("RGB")
            if im.width > 2000:
                im = im.resize((2000, round(im.height * 2000 / im.width)), Image.LANCZOS)
            im.save(self.out / f"{name}.webp", "WEBP", quality=86, method=4)
            im.save(self.out / f"{name}.png", "PNG")
            return im.width, im.height, (f"{name}.webp", f"{name}.png")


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


def header(current: str) -> str:
    cur = ' aria-current="page"'
    tabs = "".join(f'<a href="{BASE}{href}"{cur if name == current else ""}>{name}</a>' for name, href in NAV)
    mobile = tabs
    return f'''<a class="skip" href="#main">Skip to content</a>
<header class="top"><div class="wrap">
<a class="brand" href="{BASE}"><img src="{BASE}img/logo-64.png" alt="" width="26" height="26">EstateKeeper</a>
<nav class="tabs" aria-label="Main">{tabs}</nav>
<div class="right"><a class="icon-link" href="{DISCORD}">Discord</a><a class="icon-link" href="{GITHUB}">GitHub</a><a class="btn primary sm" href="{BASE}install/">Get EstateKeeper</a>
<button class="btn sm menu-btn" type="button" aria-expanded="false" aria-controls="mobile-nav">Menu</button></div>
</div><nav class="mobile-nav" id="mobile-nav" aria-label="Main">{mobile}<a href="{DISCORD}">Discord</a><a href="{GITHUB}">GitHub</a></nav></header>'''


def footer() -> str:
    year = dt.date.today().year
    return f'''<footer><div class="wrap"><div class="fcols">
<div><a class="brand" href="{BASE}"><img src="{BASE}img/logo-64.png" alt="" width="26" height="26">EstateKeeper</a><p style="margin-top:10px">A free FFXIV housing companion for Dalamud.</p></div>
<div><h4>Product</h4><ul><li><a href="{BASE}features/">Features</a></li><li><a href="{BASE}install/">Install</a></li><li><a href="{BASE}changelog/">Changelog</a></li><li><a href="{BASE}roadmap/">Roadmap</a></li></ul></div>
<div><h4>Help</h4><ul><li><a href="{BASE}guides/">Guides</a></li><li><a href="{BASE}faq/">FAQ</a></li><li><a href="{BASE}guides/troubleshooting/">Troubleshooting</a></li><li><a href="{BASE}guides/troubleshooting/#bugs">Report a bug</a></li><li><a href="{DISCORD}">Suggest a feature</a></li></ul></div>
<div><h4>About</h4><ul><li><a href="{BASE}privacy/">Privacy</a></li><li><a href="{BASE}privacy/#services">Services and credits</a></li><li><a href="{DISCORD}">Discord</a></li><li><a href="{GITHUB}">GitHub</a></li><li><a href="{GITHUB}/blob/main/LICENSE">Licence (AGPL-3.0)</a></li></ul></div>
</div><p class="legal">Copyright © {year} Renomaly. EstateKeeper is free software under the <a href="{GITHUB}/blob/main/LICENSE">GNU AGPL v3</a>.</p></div></footer>
<dialog class="zoom" aria-label="Screenshot"><img alt=""><button class="btn sm" type="button">Close</button></dialog>'''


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
            "description": "A free Dalamud plugin for Final Fantasy XIV housing: find plots with live entry counts and estimated chances, track lottery entries on every character, avoid demolition, plan budgets, and plan decoration projects with smart shopping.",
            "url": SITE_URL, "codeRepository": GITHUB, "license": "https://www.gnu.org/licenses/agpl-3.0.html",
            "softwareVersion": ctx["version"] or None, "author": {"@type": "Person", "name": "Renomaly", "url": "https://github.com/Renomaly"},
            "offers": {"@type": "Offer", "price": "0", "priceCurrency": "USD"}, "image": SITE_URL + "img/social.png",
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
<meta property="og:image" content="{SITE_URL}img/social.png">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
<meta name="twitter:card" content="summary_large_image">
<meta name="theme-color" content="#111318">
<link rel="icon" type="image/png" sizes="32x32" href="{BASE}img/favicon-32.png">
<link rel="apple-touch-icon" href="{BASE}img/apple-touch-icon.png">
<link rel="stylesheet" href="{BASE}site.css?v={ctx['stamp']}">
{ld}{extra}
</head>'''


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
    prev = f'<a href="{BASE}{guides[i - 1].url}">← {guides[i - 1].meta["short"]}</a>' if i > 0 else "<span></span>"
    nxt = f'<a href="{BASE}{guides[i + 1].url}">{guides[i + 1].meta["short"]} →</a>' if i + 1 < len(guides) else "<span></span>"
    toc_html = f'<nav class="toc" aria-label="On this page"><p class="kicker">On this page</p>{toc}</nav>' if toc else "<div></div>"
    return (f'<div class="wrap docs"><nav class="side-nav" aria-label="Guides">{guide_nav(guides, page)}</nav>'
            f'<article class="article"><p class="crumbs"><a href="{BASE}guides/">Guides</a> › {page.meta["group"]}</p>'
            f'<h1>{page.meta["short"]}</h1>{body}<div class="pager">{prev}{nxt}</div></article>{toc_html}</div>')


def changelog_html(releases: list[dict]) -> str:
    out = []
    for i, r in enumerate(releases):
        items = "".join(f"<li>{html.escape(c)}</li>" for c in r["changes"])
        out.append(f'<details class="release-entry" id="release-{r["release"]}"{" open" if i == 0 else ""}><summary><span>Release {r["release"]}: {html.escape(r["title"])}'
                   f'<span class="date">{date_text(r["date"])}</span></span></summary><ul>{items}</ul></details>')
    return "".join(out)


def build(out: Path, preview: bool) -> None:
    releases = read_changelog()
    latest = releases[0]
    version = read_stable_version()
    stamp = dt.datetime.now(dt.timezone.utc).strftime("%Y%m%d%H%M")
    faq = json.loads((SRC / "faq.json").read_text(encoding="utf-8"))
    install_copy = (f'<div class="copy"><span class="url" id="repo-url-{{n}}">{REPO_URL}</span>'
                    f'<button type="button" data-copy="repo-url-{{n}}">Copy</button></div>')
    counter = iter(range(1, 100))
    version_line = f"Release {latest['release']} · {version}" if version else f"Release {latest['release']}"
    tokens = {
        "repo_url": REPO_URL,
        "discord": DISCORD,
        "github": GITHUB,
        "base": BASE,
        "stable_release": str(latest["release"]),
        "stable_title": html.escape(latest["title"]),
        "stable_date": date_text(latest["date"]),
        "stable_line": version_line,
        "changelog": changelog_html(releases),
        "released": "".join(f'<li><span class="status released">Released</span><a href="{BASE}changelog/#release-{r["release"]}">Release {r["release"]}: {html.escape(r["title"])}</a> <span class="tag">{date_text(r["date"])}</span></li>' for r in releases[:6]),
        "faq_all": "".join(f"<details id=\"{re.sub('[^a-z0-9]+', '-', q.lower()).strip('-')}\"><summary>{html.escape(q)}</summary><p>{a}</p></details>" for q, a in faq),
        "faq_home": "".join(f"<details{' open' if i == 0 else ''}><summary>{html.escape(q)}</summary><p>{a}</p></details>" for i, (q, a) in enumerate(faq) if i in (0, 1, 2, 3, 5)),
    }
    ctx = {"tokens": tokens, "version": version, "stamp": stamp, "faq": faq}

    if out.exists():
        shutil.rmtree(out)
    shutil.copytree(SRC / "assets", out)
    (out / "img").mkdir(exist_ok=True)
    (out / ".nojekyll").write_text("")
    shots = Shots(out, preview)

    pages = sorted((Page(p) for p in (SRC / "pages").rglob("*.html")), key=lambda p: p.url)
    guides = sorted((p for p in pages if p.url.startswith("guides/") and p.url != "guides/"), key=lambda p: p.meta["order"])
    tokens["guide_list"] = "".join(f'<a href="{BASE}{g.url}">{g.meta["short"]}<span>{g.meta["summary"]}</span></a>' for g in guides)

    urls = []
    for page in pages:
        body = page.body
        while "{{copy}}" in body:
            body = body.replace("{{copy}}", install_copy.replace("{n}", str(next(counter))), 1)
        body = render_tokens(body, ctx, shots)
        if page in guides:
            body = guide_page(page, guides, body)
        doc = f'{head(page, ctx)}<body>{header(page.meta.get("nav", ""))}<main id="main">{body}</main>{footer()}<script src="{BASE}site.js?v={stamp}" defer></script></body></html>\n'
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
    a = ap.parse_args()
    build(a.out.resolve(), a.preview)
