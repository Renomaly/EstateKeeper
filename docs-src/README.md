# Website source

The site at https://renomaly.github.io/EstateKeeper/ is built from this folder by `build.py` and published by the **Website** workflow (`.github/workflows/pages.yml`) on every change to `main`, and daily.

- `pages/`: one HTML fragment per page, with a `<!--meta {...} -->` header (title, description, nav). A `heading` and a `lead` there make the band of sky at the top. Guides have a group, a short name, an order and a summary instead. The list of guides and the links between them follow from those.
- `faq.json`: every question with its answer, for the FAQ page, the front page and Google's FAQ data. A question's address comes from its words, so changing a question changes its link.
- `screenshots/`: the pictures, named as in the `{{shot:name|alt text|caption|kind}}` tokens. The kind is `wide`, `slim` or empty for a column. `<name>-narrow.webp`, where there is one, is the same page in a small window, for phones. `<name>-moving.webp` is the same picture as it moves, for the pop-up cards; visitors who asked for less motion see the still one. A page leaves a picture out until its file is there.
- `assets/`: the styles, the script, the fonts and the painted landscapes. Colours follow the plugin's `Palette.cs` and `Sky.cs`, with a palette for each district.
- `sky.js`: day while lottery entries are open and night while results are out, worked out in the browser from the lottery's real days.

The pictures show made-up characters, homes, lists and prices, never a player's own. Keep it that way in new ones, with the home world shown as Gilgamesh.

Kept current automatically: the changelog, the recent releases and the lottery's days come from the plugin's source in `src/EstateKeeper.Core`, and the stable version from Renomaly-Plugins' `pluginmaster.json` at build time.

Preview locally: `python docs-src/build.py --out _site/EstateKeeper --preview`, then `python -m http.server -d _site` and open http://localhost:8000/EstateKeeper/.
