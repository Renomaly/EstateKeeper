"""Layout and posts for the Renomaly Plugins Discord server.

Used by setup_server.py. Channel names written as #name in posts become
channel links when posted.
"""

GUILD_ID = "1581548127507456152"
BUG_FORUM_ID = "1581567629238468669"  # #bug-reports, made by setup_server.py

# Bug forums Caretaker reads for triage.
BUG_FORUMS = {"bug-reports": {}, "testing-bug-reports": {}}

# Forum tags (owner's scheme, 2026-12-14). Status tags are moderator-only; Caretaker puts the
# default one on any post that has no status yet (Discord has no default tags of its own).
# Category tags are what players pick; "require a tag" makes them pick one.
BUG_STATUS = ["Reported", "Investigating", "More info needed", "Confirmed", "Fix in progress",
              "Resolved", "Unable to reproduce", "Duplicate", "Intended behaviour"]
IDEA_STATUS = ["Submitted", "Planned", "In development", "Implemented", "On hold", "Not planned"]
CATEGORY_TAGS = ["Overview", "Lottery", "Plots", "Estates", "Planner", "Decorate", "Address Book",
                 "Alerts", "Settings", "Other"]
FORUM_STATUS = {"bug-reports": BUG_STATUS, "testing-bug-reports": BUG_STATUS,
                "suggestions": IDEA_STATUS}
DEFAULT_STATUS = {"bug-reports": "Reported", "testing-bug-reports": "Reported",
                  "suggestions": "Submitted"}
STATUS_TAGS = sorted(set(BUG_STATUS) | set(IDEA_STATUS))
# Old tag -> new tag, so posts keep their tag when it's renamed.
TAG_RENAMES = {"New": None, "Awaiting review": None,  # -> the forum's default status
               "Can't reproduce": "Unable to reproduce", "Fixed": "Resolved",
               "Fixed in testing": "Resolved", "Fixed in stable": "Resolved", "Done": "Implemented"}

# Roles, top to bottom. "perms" lists what the role should have; anything the
# bot isn't allowed to grant is reported so it can be set by hand.
ROLES = [
    {"name": "Developer", "color": 0x8E9BFF, "hoist": True, "perms": ["ADMINISTRATOR"]},
    # Testers also get Member from onboarding; this role only opens the testing channels,
    # but carries Member's posting rights too in case it's given on its own.
    {"name": "EstateKeeper Tester", "color": 0x3DDC97, "hoist": True,
     "perms": ["VIEW_CHANNEL", "READ_MESSAGE_HISTORY", "SEND_MESSAGES", "SEND_MESSAGES_IN_THREADS",
               "CREATE_PUBLIC_THREADS", "ADD_REACTIONS", "ATTACH_FILES", "EMBED_LINKS",
               "USE_EXTERNAL_EMOJIS"]},
    {"name": "Member", "color": 0, "hoist": False,
     "perms": ["VIEW_CHANNEL", "READ_MESSAGE_HISTORY", "SEND_MESSAGES", "SEND_MESSAGES_IN_THREADS",
               "CREATE_PUBLIC_THREADS", "ADD_REACTIONS", "ATTACH_FILES", "EMBED_LINKS",
               "USE_EXTERNAL_EMOJIS"]},
]

# @everyone loses these once Member can post (people get Member from onboarding).
EVERYONE_REMOVE = ["SEND_MESSAGES", "SEND_MESSAGES_IN_THREADS", "CREATE_PUBLIC_THREADS",
                   "CREATE_PRIVATE_THREADS", "MENTION_EVERYONE", "USE_APPLICATION_COMMANDS"]

# Emoji shown on each forum tag.
TAG_EMOJI = {
    # categories (also #help)
    "Install": "\U0001F4E6", "Overview": "\U0001F4CB", "Lottery": "\U0001F39F", "Plots": "\U0001F5FA",
    "Estates": "\U0001F3E0", "Planner": "\U0001F4B0", "Decorate": "\U0001F6CB", "Address Book": "\U0001F4D2",
    "Alerts": "\U0001F514", "Settings": "\u2699", "Other": "\U0001F9E9", "Solved": "\u2705",
    # bug status
    "Reported": "\U0001F4E5", "Investigating": "\U0001F50D", "More info needed": "\u2753",
    "Confirmed": "\U0001F41B", "Fix in progress": "\U0001F6E0", "Resolved": "\u2705",
    "Unable to reproduce": "\U0001F317", "Duplicate": "\U0001F517", "Intended behaviour": "\u2139",
    # suggestion status
    "Submitted": "\U0001F4E5", "Planned": "\U0001F5D3", "In development": "\U0001F6E0",
    "Implemented": "\u2705", "On hold": "\u23F8", "Not planned": "\U0001F6AB",
}
TAG_EMOJI_SUGGESTIONS = {}

# access: "public", "readonly", "testers" or "staff"
CATEGORIES = [
    {"name": "RENOMALY PLUGINS", "access": "public", "channels": [
        {"name": "welcome", "type": "text", "access": "readonly",
         "topic": "Start here: the plugins and where to go."},
        {"name": "rules", "type": "text", "access": "readonly",
         "topic": "Server rules. Please read before posting."},
        {"name": "announcements", "type": "announcement", "access": "readonly",
         "topic": "New releases and news for all Renomaly plugins."},
        {"name": "general", "type": "text", "access": "public",
         "topic": "FFXIV and plugin chat."},
    ]},
    {"name": "ESTATEKEEPER", "access": "public", "channels": [
        {"name": "faq", "type": "text", "access": "readonly",
         "topic": "EstateKeeper install, data and privacy questions."},
        {"name": "roadmap", "type": "text", "access": "readonly",
         "topic": "What's planned for EstateKeeper. Updated as features ship."},
        {"name": "help", "type": "forum", "access": "public",
         "tags": ["Install", "Lottery", "Plots", "Estates", "Address Book", "Alerts", "Solved"],
         "topic": "One question per post. Pick a tag, tell us your EstateKeeper version and whether "
                  "you're on stable or testing, and add a screenshot if you can. When it's answered, "
                  "add the Solved tag."},
        {"name": "bug-reports", "type": "forum", "access": "public",
         "tags": BUG_STATUS + CATEGORY_TAGS,
         "topic": "Bugs in the stable version, one per post. Pick the part of EstateKeeper it's about. "
                  "Include: EstateKeeper version (from /xlplugins), what you did, what you expected, "
                  "what happened, and any red EstateKeeper lines from /xllog. The developer replies "
                  "here, and the status tag shows where it's up to."},
        {"name": "suggestions", "type": "forum", "access": "public",
         "tags": IDEA_STATUS + CATEGORY_TAGS,
         "topic": "One idea per post. Pick the part of EstateKeeper it's about, and say what you'd "
                  "like it to do and why it would help your housing. Add a reaction to ideas you like; "
                  "reactions help decide what comes next. The status tag shows where it's up to."},
        {"name": "lottery-talk", "type": "text", "access": "public",
         "topic": "Lottery cycles, results and good luck wishes."},
        {"name": "show-your-house", "type": "text", "access": "public",
         "topic": "Share your plot, your build and your new keys."},
    ]},
    {"name": "ESTATEKEEPER TESTING", "access": "testers", "channels": [
        {"name": "testing-updates", "type": "text", "access": "testers-readonly",
         "topic": "A daily summary of what's new in EstateKeeper testing builds. Caretaker posts here."},
        {"name": "testing-bug-reports", "type": "forum", "access": "testers",
         "tags": BUG_STATUS + CATEGORY_TAGS,
         "topic": "Bugs in testing builds, one per post. Pick the part of EstateKeeper it's about. "
                  "Include the testing version (from /xlplugins), what you did, what you expected, "
                  "what happened, and any red EstateKeeper lines from /xllog. The developer replies "
                  "here, and the status tag shows where it's up to."},
        {"name": "testing-feedback", "type": "text", "access": "testers",
         "topic": "Feedback on EstateKeeper testing builds before they reach stable."},
    ]},
    {"name": "STAFF", "access": "staff", "channels": [
        {"name": "mod-log", "type": "text", "access": "staff",
         "topic": "AutoMod alerts and Discord's community updates."},
    ]},
]

INSTALL_URL = "https://raw.githubusercontent.com/Renomaly/Renomaly-Plugins/main/pluginmaster.json"

# (category, channel, message). Each is posted once and pinned.
POSTS = [
    ("RENOMALY PLUGINS", "welcome", """# Welcome to Renomaly Plugins

This is the home of Renomaly's Dalamud plugins for Final Fantasy XIV: help, bug reports, ideas and chat.

**EstateKeeper**
Never miss a housing opportunity. Never forget a lottery entry. Never accidentally lose your home.
Plot browsing and comparison, lottery deadlines, entries across all your characters, winning chances, claim and demolition reminders, budgets, furnishing wishlists and relocation planning.
Website: <https://renomaly.github.io/EstateKeeper/>

**Start here**
- Read #rules
- News for every plugin is in #announcements
- New to EstateKeeper? The install guide is in #faq
- Stuck? Make a post in #help
- Found a bug? Make a post in #bug-reports
- Got an idea? Make a post in #suggestions
- Moved in? Show it off in #show-your-house"""),
    ("RENOMALY PLUGINS", "rules", """# Rules

1. **Be kind.** No harassment, hate, slurs or personal attacks. Everyone was new to housing once.
2. **No real-money trading.** No buying or selling gil, plots, houses or lottery services. Posts are removed and accounts banned.
3. **Don't share other players' personal info.** Blur character names in screenshots unless they agreed to be shown.
4. **Keep plugin talk out of the game.** Don't mention Dalamud or plugins in game chat; that's the Dalamud community's rule too.
5. **No griefing or plot sniping plans.** Talking strategy is fine; organising to block or harass other players is not.
6. **Use the right channel.** Each plugin has its own category: questions in its #help, bugs in its #bug-reports, ideas in its #suggestions. One post per topic.
7. **No spam or self-promotion** without asking first. No unsolicited DMs to members.
8. **Keep it safe for work.** No explicit or shocking images.
9. **English, please,** so everyone can follow along.

Breaking a rule gets a warning, then a timeout, then a ban, depending on how serious it is. Discord's Terms of Service and Community Guidelines also apply."""),
    ("ESTATEKEEPER", "faq", f"""# EstateKeeper FAQ

**How do I install EstateKeeper?**
EstateKeeper is in a custom plugin repository, not Dalamud's official list.
1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL, tick **Enabled** and click the **+** button:
`{INSTALL_URL}`
3. Click **Save and Close**, then type `/xlplugins`, search for **EstateKeeper** and install it.
4. Type `/estate` to open it.

**How do I try testing builds?**
Turn on **Get plugin testing builds** in the same Experimental tab, then pick the testing version of EstateKeeper in the plugin installer. Testing builds get new features first and may have rough edges. Feedback goes in #testing-feedback.

**Does EstateKeeper update PaissaDB?**
**EstateKeeper never updates PaissaDB.** It reads placards and wards for you only, and never uploads anything. It just downloads the public plot list. Entry counts come from players using the separate PaissaHouse plugin, so install that if you want to help keep them up to date.

**Why is a plot's entry count old?**
Every plot shows its entries and when they were scanned, for example "140 entries" and "25m ago". The count turns amber when it may be out of date and red after a day. It updates when a PaissaHouse user next visits that ward."""),
    ("ESTATEKEEPER", "faq", """**How accurate are the winning chances?**
They're estimates, learned from the plot itself, the same spot in other wards, similar plots, your world and your data centre. Settings > Help & About > Predictions explains the method in plain words. After a lottery, `/estate backtest` shows how the estimates compared with the real counts.

**Where is my data kept?**
Settings and tracked data stay on your computer, in Dalamud's plugin config folder. Settings > Data & Privacy lists everything EstateKeeper stores, reads and fetches.

**Why isn't EstateKeeper in Dalamud's official plugin list?**
It's distributed through its own custom repository only. Install it with the URL above.

**What should a bug report include?**
Your EstateKeeper version (shown in `/xlplugins`), whether you're on stable or testing, what you did, what you expected and what happened. A screenshot helps. If there's an error, type `/xllog` and copy the red lines about EstateKeeper.

**Something else?**
Make a post in #help."""),
    ("ESTATEKEEPER TESTING", "testing-feedback", """# EstateKeeper testing feedback

Thanks for testing! This channel is for feedback on EstateKeeper testing builds before they reach stable. Tell us your testing version (from /xlplugins), what you tried and how it went, good or bad. Proper bugs go in #testing-bug-reports so they don't get lost."""),
    ("RENOMALY PLUGINS", "announcements", """# The Renomaly Plugins Discord is open

This is the new home for help, bug reports, ideas and chat for Renomaly's plugins, starting with EstateKeeper.

**What's here**
- Each plugin has its own category with #faq, #help, #bug-reports and #suggestions
- EstateKeeper also has #lottery-talk and #show-your-house
- Testers get #testing-bug-reports and #testing-feedback (pick "EstateKeeper testing builds" when you join)

**EstateKeeper now:** Release 12, "Notes, photos, Address Book and sounds": plot notes and photos, a custom viewing checklist, the Address Book for friends' houses, and EstateKeeper's own alert sounds.

**On the way next:** price drop alerts and layout backup, a login summary, and more languages.

New here? The EstateKeeper install guide is in #faq. Good luck in the next lottery!"""),
    ("ESTATEKEEPER", "roadmap", """# EstateKeeper roadmap

What's planned, roughly in order. Plans can change, and nothing here has a date yet. Ideas welcome in #suggestions.

**Up next**
- Market price drop alerts for your wishlist, and furnishing layout backup
- Login summary: one housing update when you log in instead of separate alerts
- French, German and Japanese game clients

**Lottery and plots**
- Lottery strategy planner: one plot or spread your entries, and your chance that at least one wins
- Compact lottery countdown overlay
- Dream plot tracking: watch a plot even while it's owned, and hear when it opens
- Saved search alerts: save what you want and get told when a matching plot opens
- Housing market insights: which districts and sizes get the fewest entries on your world

**Your homes**
- Private chambers and apartments get their own reminders
- Your own recurring chores per home
- Estate health card for each home
- Visit history for each home
- Furnishing capacity: placed and stored items against the limits
- Relocation readiness check
- Quick travel to your own homes
- New homeowner checklist"""),
    ("ESTATEKEEPER", "roadmap", """**Gardening**
- Gardening tracker: what's planted where, with watering and harvest reminders and seed suggestions
- Plant, water and harvest for you on request (optional, off by default)

**Decorating**
- Full furnishing catalogue search
- Marketboard price history

**Alerts, data and help**
- Quiet hours for alerts
- Full backup and restore for moving to a new PC
- Housing help and tooltips where terms appear

**Later**
- Nearby amenities for each plot
- Crossbreeding planner
- Chocobo stable reminders
- FC planning you can share with your FC: lottery plans, plot shortlist, furnishing wishlist and estate chores (opt in, nothing uploaded)
- Housing alerts sent to your own Discord
- PC companion app: notifications while the game is closed
- Move-out helper for emptying a house into retainers"""),
]
