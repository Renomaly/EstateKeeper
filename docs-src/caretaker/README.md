# Caretaker on a plugin's website

One Caretaker for all of Renomaly's plugins, so this folder comes in two halves:

- **The same everywhere:** `shared.json` (who he is, what he can do in any plugin, his outfits, small talk), `caretaker.css`, `caretaker.js` and `art/`. Copy these as they are.
- **The plugin's own:** `talks.json`, with the questions he answers there. Each has the words he really uses in the plugin.

`site.json` says what the site may show. `caretaker` turns on his page, his band on the front page and his place in the menu; `gardening` turns on everything about gardens. Both follow the stable release: turn one on in the pull request that announces the release. `python docs-src/build.py --out _site --with caretaker,gardening` shows them before that.

In a page, `{{if:caretaker}}…{{end:caretaker}}` keeps a part for later, `{{if:!gardening}}…{{end:!gardening}}` one for as long as gardening is off, and `"needs": "caretaker"` in a page's header keeps the whole page.
