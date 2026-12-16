# Website source

The site at https://renomaly.github.io/EstateKeeper/ is built from this folder by `build.py` and published by the **Website** workflow (`.github/workflows/pages.yml`) on every change to `main`, and daily.

- `pages/`: one HTML fragment per page, with a `<!--meta {...} -->` header (title, description, nav; guides also have group, short, order, summary).
- `faq.json`: every FAQ answer, used by the FAQ page, the home page and Google's FAQ data.
- `assets/`: styles, script and images. Colours follow the plugin's `Theme.cs`.
- `screenshots/`: in-game captures named as the `{{shot:name|...}}` tokens use (for example `overview.png`). A page leaves a screenshot out until its file exists. Blur character, retainer, FC and friend names first.

Kept current automatically: the changelog and "What's new" come from `src/EstateKeeper.Core/Updates/Changelog.cs`, and the stable version from Renomaly-Plugins' `pluginmaster.json` at build time.

Preview locally: `python docs-src/build.py --out _site/EstateKeeper --preview`, then `python -m http.server -d _site` and open http://localhost:8000/EstateKeeper/.
