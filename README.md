# Rhea Companion — v1.1.0

A story companion for **Single Player Tushonka 5.0.x**. (For SPT 4.1, use the 4.1 download: neither version loads on the other.)

You meet **Rhea "Rook" Mercer**, an ex-USEC combat medic, on the evening TerraGroup's office on Ground Zero
blows up, just outside the gate. She takes a round through the leg, the two of you find a bunker to hide in,
and she stays: she runs the medical
side of the bunker, trades through a few old contacts, and slowly tells you what happened to her
squad. She has her own section in the main menu, her own trader, a four-act questline, and, once she
is on her feet again, loot runs of her own while you raid.

Her story is told in **scripted scenes**: at the moments that matter she speaks written lines and you
pick your reply from a few options, so the story plays the same for everyone and works with no AI
key. Between scenes, with an AI key, you can talk to her about anything.

> The move to SPT 5.0 is finished: everything in this README is in this version, raids with Rhea beside you included.

**Good to know first:** make a copy of `SPT_Runtime\user\profiles` before you try the mod on a save you care about, and read
[Before you uninstall](#before-you-uninstall) before you take it out. Her story has strong language, death and grief, and, late and only if you
choose it, a romance (kisses, nothing explicit).

---

## Install in short

1. Close the game and the server.
2. Install **WTT-CommonLib 4.0.0** or newer, both halves (server and client). The mod doesn't load without it.
3. For Rhea to come on raids with you, install **BigBrain 2.0.0**, **SAIN 5.0** and **FemalePMCVoice 2.0.0** too (see Requirements for
   what each is for).
4. Extract this mod's zip into your SPT game folder, the one with `EscapeFromTarkov.exe` in it, and let it merge with the folders there.
5. Start the server, then the game. In the main menu press **COMPANIONS** (or F7): Rhea's first scene starts.

That is all: no AI key is needed for her story. To talk to her freely between scenes as well, see [Configure the AI](#configure-the-ai).

---

## What's in it

| Feature | Where it lives |
|---|---|
| **COMPANIONS** button in the main menu and a tab in the bottom taskbar (both cloned from the game's own HIDEOUT ones), plus an F7 hotkey | client |
| **Rhea**, a built-in story character: her card ships inside the mod and is added to every profile | server |
| **Scripted scenes** with reply choices at story moments: the evening you meet outside Ground Zero and find the bunker, handing in her quests, and building the hideout areas she cares about. Your choices are remembered and colour how she talks to you later | client + server |
| A **chat bubble** over the menus when she has a scene waiting for you or is back from a loot run: it points at the COMPANIONS tab, and clicking it opens her conversation or her Loot Runs page | client + server |
| Hideout awareness: a chat note when an upgrade completes, and a description of the hideout as you have actually built it in her context | server |
| **Her time**: a bar above the chat says what she is doing. **Let her rest** and she sleeps: no scene, no comment of hers and no chat bubble until you wake her, and if you talk to her she only stirs. **Put her to work** at an area she knows (the Medstation first, the Workbench and Nutrition unit later in her story) and crafts there take less time, 10% at first and up to 35% as side quests earn it. **Skip time** (a while later, that evening, the next morning) tells her time has passed. News of what you did while out (other traders' tasks, hideout upgrades) waits and reaches her together when you come home from a raid or skip time. No AI key needed | client + server |
| **Her bad days**: her loss is fresh when you meet, and some days it catches up with her. She won't call you: the bar in her chat only says what she is doing, and **Go to her** appears beside it. If you don't go, the day passes. A few days apart, each scene once. No AI key needed | client + server |
| **Evenings with her**: after the ending, **Spend the evening with her** appears in her chat when it is evening at home: nine short scenes, one an evening, each once. Three are for the two of you as friends, six for the two of you together, and some wait for the finished rest space or kitchen. No AI key needed | client + server |
| **Rhea in the hideout**: walk around your hideout and she is there once her leg allows it, where the line above her chat says she is: at a table, in the kitchen with a mug, on the sofa, in the armchair with a book, asleep in her bed. Most of these need the area built to level 3. If you work out on the bench she is sitting on, she gets up and stands by. **F** on her opens her chat. | client + server |
| **Her clock**: the hideout has a time of day, and the raids you play set it. A night raid on Factory brings you home in the small hours; a day raid after that, the next afternoon. Talking moves it a little. A rule in the chat ("Day 12 · 21:40") marks each jump. She keeps her own hours (asleep after midnight, up in the morning and back at her work) and does different things at different times of day, at different points of her story and with what you have built (she eats from a can until there is a kitchen, and has a side of the sofa once there is one): on her back with her leg up while she is hurt (and asleep from ten at night until eight), light work once she walks with the splint, everything once she is back on her feet. Scenes set "tonight" wait for the evening. She is told the time of day, never the day number. Her chat bubbles show the story's day and time | client + server |
| **Debrief**: tasks you hand in to other traders and hideout work you finish after a raid count as part of that trip home. **Debrief her** tells her all of it in one card (which jobs for which traders, how the raid went in brief), and she answers once. What you never tell her comes in with your next raid or time skip | client + server |
| **Travel** (on by default): you no longer pick any map from the menu. Your hideout is between Ground Zero and the Streets, and every other trader lives on a map of their own (Skier on Customs, Jaeger on Woods, Prapor on Reserve...). Where you extract is where you are: you trade and hand in tasks only with the trader there, from what you carry, and the next raid starts on that map or a neighbouring one; transits carry you on. The stash, the hideout, Rhea and the flea market are at home. Dying brings you home. A trip of several raids is one homecoming for her, and she hears about it all in one debrief. You can also walk on foot from map to map, as often as you have the food, water and rest for (the story clock in the taskbar shows the hours go by; sleep in a camp or a trader's bed, and at night a light or night vision makes the road safer), and something may happen on the road: a Fence post to rest and restock at, the BTR driver, friendly PMCs, finds, traders' people, locals to trade with, and trouble that can hurt or rob you. A map's own trader can send what you carry home for you. As you build up the hideout and earn Fence's trust the road gets easier: cheaper walks, roads scouted before you set out, a taxi, orders from traders away delivered home, and their tasks taken from home. Take Rhea along from home and she stays with you for the whole trip, raid after raid and road after road, and you talk in person on the way; you can send her home any time | client + server |
| **Tarkin's Hideout Cat**, if you run it: once the cat turns up (with the Nutrition unit), Rhea meets it in a scene of its own and names it, has a scene the first time you pet it, mentions it in her chat bar and on the radio, and her AI knows about it. Without that mod she never mentions a cat | client + server |
| Rhea is a **trader**: basic medical supplies on the game's own trader screen, with her own portrait there and a picture on each of her quests | server |
| On Woods, the bunker where her squad lies shows the map's own two-body tarp from the car crash in place of its single-body one | client |
| Her whole **questline**, four acts: twenty story quests from level 1 to 40 (hand-overs, things found in raid, places on Ground Zero, Customs, Woods, Shoreline, Reserve and Lighthouse, things of hers to leave where they belong, and in the last act two that ask for kills) and five optional ones, with written text and real rewards. Each act ends by moving the two of you to the next stage of the relationship; some quests put new items on her shelves, and three open new places for her loot runs. **After the ending**, five small quests about the two of you lead to a choice that is yours: together, or close friends. If you say no, **Bring it up again** in her chat (at home) lets you change your mind whenever you like; if you say yes, two more quests follow after your next raid. No AI key needed | client + server |
| Task awareness: a chat note when you complete a task for any trader (another trader's when you are next home), and her own jobs listed in her context | server |
| **Loot runs**, once her story has her on her feet (the end of the second act): you kit her out with real gear in the game's own equipment screen, say where to go and what to look for, and she goes out while you raid. She starts with the blocks around the hideout and goes further as she comes home from more runs. She comes back with a haul in your messenger, with nothing, or hurt and benched for a few raids. Her kit gets used, worn and sometimes lost. No AI key needed | client + server |
| She speaks first: open her chat after a raid, hideout upgrade or completed task and she comments without being asked | server |
| Her portrait goes with what she wears, or keep one of hers whatever she has on (**Change portrait**) | client + server |
| **Your profile** (the PROFILE tab): your name, gender, pronouns, age, looks and background, so she knows who she's talking to. The name replaces your PMC's nickname in her chat and scenes | client + server |
| AI chat (any OpenAI-compatible API: OpenRouter, OpenAI, DeepSeek, Groq…) with regenerate and new conversation | server |
| Long-term memory: old conversation gets summarized into memories she keeps | server |
| Raids: a note in her chat with your own tally (map, outcome, kills, killer). She wasn't there, so the AI is only told what she could see when you came back: where you went, about how long, the state you were in, and what stood out as you unpacked. The rest she has to ask you. A task finished for another trader is the same: she can tell a job was settled, not whose or which. A Scav run, in her story, is one of Fence's men going out on your word: the first time one comes back he lets himself in upstairs, leaves the bag and calls down, which is a scene of its own; from then on she hears of them as Fence's man (once you have a Scav case, he drops the bag there and goes unseen), never as a raid of yours (one who doesn't come back costs you nothing). Scav runs from before that scene she isn't told about | server |
| Your API key stays on the server and is never sent to the game client | server |

---

## How it works

```
 Game client (BepInEx plugin)          SPT server (C# server mod)              AI provider
 ┌──────────────────────────┐   HTTP   ┌──────────────────────────────┐ HTTPS ┌────────────┐
 │ Companions screen        │ ───────► │ /companions/* routes         │ ────► │ OpenRouter │
 │  her dossier ·           │ ◄─────── │ companion data + portraits   │ ◄──── │ (or other) │
 │  TALK · PROFILE · RUNS   │   poll   │ prompt builder + memory      │       └────────────┘
 └──────────────────────────┘          │ raid debrief hook            │
                                       └──────────────────────────────┘
```

- Chat replies are generated in the background; the client polls for them. A slow model never holds
  an HTTP request open, and every message carries a client-generated id, so retries never double-post.
- The prompt follows character-card conventions (SillyTavern / JanitorAI style): `{{char}}` and
  `{{user}}` placeholders, scenario, example dialogue, first message.
- When the recent history outgrows `historyCharBudget`, the oldest part is summarized into the
  companion's **long-term memory**, so nothing important is simply forgotten.

---

## Requirements

- Single Player Tushonka **5.0.x**
- **WTT-CommonLib 4.0.0 or newer**, both halves: `WTT-ServerCommonLib` in the server's `user/mods` and
  `WTT-ClientCommonLib` in `BepInEx/plugins`. From her third act on, several of Rhea's quests send
  you to spots and things this mod adds to the maps (on Woods, Shoreline, Reserve and Lighthouse),
  and that library is what puts them there. Without the server half this mod doesn't load; without
  the client half those spots don't exist in the raid and those quests can't be finished.
  ([GitHub](https://github.com/WelcomeToThursday/WTT-CommonLib/releases))
- For Rhea in your raids (everything else works without these three):
  - **BigBrain 2.0.0** (client; by [DrakiaXYZ](https://github.com/DrakiaXYZ/SPT-BigBrain)): she can't come along without it.
  - **SAIN 5.0** (client and server; tried with 5.0.0-rc5.1, take the download for SPT 5.0 from
    [GitHub](https://github.com/Chazut/SAIN/releases)): how she fights beside you is built on it. Without it she fights as the
    game's own bots do.
  - **FemalePMCVoice 2.0.0** (client and server): her voice. Without it she comes along with one of the game's own USEC voices, picked at random.
- Optional: **Dynamic Maps**, which then marks the places she wants to show you.
- Optional: **Tarkin's Hideout Cat** (client mod), for Rhea's scenes and lines about the cat. It had no version for SPT 5.0 when this was released.
- Optional: an API key for an OpenAI-compatible provider, for free chat between scenes.
  [OpenRouter](https://openrouter.ai) is the default. Everything else works without one.
- To build from source: the **.NET 10 SDK** (`dotnet --version` should print 10.x).

---

## Install

Install WTT-CommonLib first (see Requirements). Then close the server and extract the zip into your
game folder. You should end up with:

```
<game>\SPT_Runtime\user\mods\e4manny-rhea-companion\SPTCompanions.Server.dll
<game>\SPT_Runtime\user\mods\e4manny-rhea-companion\bundles.json
<game>\SPT_Runtime\user\mods\e4manny-rhea-companion\bundles\
<game>\SPT_Runtime\user\mods\e4manny-rhea-companion\db\
<game>\SPT_Runtime\user\mods\e4manny-rhea-companion\README.md, LICENSE, THIRD-PARTY-NOTICES.md
<game>\BepInEx\plugins\e4manny-rhea-companion\SPTCompanions.Client.dll
```

Start the server once. It creates `config.json` and `traits.json` next to the server DLL and logs:

```
[Companions] 1.1.0 loaded, but AI chat is off: No API key set...
```

### Before you uninstall

Rhea is a trader, and SPT refuses to start a save that knows a trader who no longer exists. Once a
save has been loaded with this mod, removing the mod means that save won't start until you open
`SPT_Runtime\SPT_Data\configs\core.json`, set both `removeModItemsFromProfile` and
`removeInvalidTradersFromProfile` to `true`, and start the server once. That removes her from the
save (her stock, standing and quest progress are lost; your other progress is kept). Back up
`SPT_Runtime\user\profiles` before trying the mod on a save you care about.

Rhea's loot run kit is real gear kept in your save. Before removing the mod, open **Change her kit**
on the **Loot Runs** tab and move everything back to your stash, set `enableLootRuns` to `false` in
the config and start the game once: that removes her empty kit from the save. Gear left on her when
the mod is removed is no longer reachable.

Travel switches traders off in your save while you are away from them. If you remove the mod while
you are away from home, those traders stay switched off in that save. Set `enableTravel` to `false`
in the config and start the game once before removing the mod: that switches every one of them back on.
The Roadside Post is a trader of this mod's; SPT removes it from the save with the rest of the mod
(see `removeInvalidTradersFromProfile` above).
Take everything out of your camp's storage first (go to the camp, open the character screen): with
travel off the game starts once with the storage still in the save and tells the server log it holds
things; once it is empty, the next start with travel off removes it.

Her own data (chat, memory, your profile) is in `SPT_Runtime\user\profiles\companions\`;
delete that folder too if you don't want to keep it.

---

## Configure the AI

Edit the config in the **SIC config editor** (the Server Information Center web app opened from the
launcher), or directly in `SPT_Runtime\user\mods\e4manny-rhea-companion\config.json`:

```json
{
  "apiBaseUrl": "https://openrouter.ai/api/v1",
  "apiKey": "sk-or-...",
  "model": "vendor/model-name",
  "temperature": 0.9,
  "maxReplyTokens": 500
}
```

1. Create a key at openrouter.ai → Keys.
2. Pick a model at openrouter.ai/models and paste its id into `model`.
3. Save. SIC changes apply live; a manual file edit needs a server restart.

| Setting | Default | What it does |
|---|---|---|
| `apiBaseUrl` | OpenRouter | Any endpoint that serves `/chat/completions` |
| `apiKey` | empty | Leave empty to use the `COMPANIONS_API_KEY` or `OPENROUTER_API_KEY` environment variable |
| `model` | empty | Model id as the provider names it |
| `temperature` | 0.9 | Higher is more creative |
| `maxReplyTokens` | 500 | Reply length cap. Reasoning models need more |
| `requestTimeoutSeconds` | 75 | Give up on a reply after this long |
| `historyCharBudget` | 16000 | Recent chat sent with each message (~4 chars per token) |
| `enableLongTermMemory` | true | Summarize older chat into memory |
| `memoryMaxChars` | 2500 | Target size of the memory summary |
| `raidsInContext` | 3 | How many of your recent raids the companion is told about (what could be seen of them from the hideout) |
| `postRaidChatNote` | true | Post a "back from raid" note in the active companion's chat |
| `postHideoutChatNote` | true | Post a note in the active companion's chat when a hideout upgrade completes |
| `postQuestChatNote` | true | Post a note in the active companion's chat when you complete a trader's task |
| `reactToEvents` | true | Let the companion comment on new raid, hideout and task notes when you open their chat. Costs one AI reply each time there are new notes |
| `enableTravel` | true | Travel: where you extract is where you are, each trader on their own map, the stash, hideout, Rhea and the flea market at home. Off gives back free map choice and every trader (traders switched off by travel are switched back on at the next game start) |
| `enableRoad` | true | The road: walking from map to map, 25 energy and 25 hydration a road, and what happens on the way. Nothing happens with travel off |
| `debugRoadEncounter` | empty | For testing: what every road brings, an encounter id from `road.json` or `quiet`; a comma-separated list is used in turn, one per road walked; an id ending in `:pass` or `:fail` decides that road's gambles |
| `debugPlainRoads` | `false` | For testing: walking and raids never tire you and night roads are like day ones (the older road tests want it) |
| `debugRoadPerks` | empty | For testing: road perks counted as earned whatever your save has, perk ids from `road.json` (comma-separated) or `all` |
| `debugOrderSeconds` | 0 | For testing: an order from a trader away comes in after this many seconds instead of the perk's minutes |
| `debugTravelAt` | empty | Put you somewhere at every game start, for testing: a place (`groundzero`, `streets`, `customs`, `factory`, `woods`, `interchange`, `reserve`, `shoreline`, `lighthouse`, `labs`) or `home`. Empty leaves you where you are |
| `enableHerWork` | true | Putting her to work at a hideout area, which makes crafts there faster. Off hides the choice and leaves every craft at its own speed |
| `enableHideoutRhea` | true | Rhea standing in the hideout when you walk around it, F on her to talk. Off, she is only in the menus |
| `debugHideoutRhea` | false | For testing: she is in the hideout however early the story is and whatever she is doing |
| `debugHideoutPlace` | empty | For testing: her place in the hideout whatever she is doing. Poses with commas (`radio,read,sit,arms`) or `all`; another one each time you leave the hideout for the main menu |
| `enableRaidScenes` | true | Rhea's scenes about a place play in the raid, at the place, with the raid paused. Off plays them in her chat after the raid |
| `enableLootRuns` | true | Rhea's loot runs and the kit she keeps in your save. Off hides the page and removes her kit from the save at the next game start, if it is empty |
| `debugUnlockRuns` | false | Open the Loot Runs page before her story does (for testing) |
| `debugOpenPlaces` | false | Let her go to every place at once, however few runs she has come home from (for testing) |
| `debugRunOutcome` | empty | Force every loot run to end as `haul`, `empty` or `hurt` (for testing). A forced haul also finds everything on the wish list |
| `debugLogPrompts` | false | Print full prompts in the server console (for tuning characters) |

### What the AI chat sends, and where

As it comes, the mod sends nothing anywhere: the game only talks to your own SPT server.

With a key and a model set, your SPT server sends requests to **one address, the `apiBaseUrl` in your config**
(`https://openrouter.ai/api/v1/chat/completions` unless you change it) and to nowhere else. That happens when you write to her, when you press
Regenerate, when you open her chat and there is something new for her to comment on (`reactToEvents`), and when older chat is summarised into her memory
(`enableLongTermMemory`). Each request holds:

- your API key, as the login, the model's name, and this mod's name for the provider's statistics ("SPT Companions", sp-mod.com);
- your recent chat with her, and her memory of the older chat;
- the name you go by (your profile's, or your PMC's nickname), your side and level, and whatever you filled in on the PROFILE tab;
- her character text, with your `rhea.local.md` if you made one, how far her story is and the replies you picked in it, and her quests with where you are in them;
- what she knows of your game: your hideout's areas and levels, your last few raids as she could see them (the map, roughly how long, the state you came back in,
  something you carried), Scav runs, where you are and the roads you walked, her own loot runs, and the story's time of day.

It doesn't send your save, your account, or anything about your computer. What the provider does with what it gets is up to the provider: read its
terms. A model running on your own machine works too: point `apiBaseUrl` at it.

---

## Using it

1. Main menu → **COMPANIONS**, the **COMPANIONS** tab in the bottom taskbar, or **F7** in the main menu.
2. **Rhea** is already there. Her portrait goes with what she wears;
   **Change portrait** lets you keep one of hers whatever she has on. A portrait shows up there once she has the clothes in it.
3. **Talk** tab: the first time, the two of you meet outside the gate of Ground Zero and find the bunker, and you answer her by picking replies. A scene
   like this also starts when you hand in one of her quests or build certain hideout areas. While one is running, the text box is
   replaced by the reply buttons. When a scene is waiting, a chat bubble with her portrait appears over the
   menus, above the COMPANIONS tab: click it to open her chat, or press its **X** to hide it until she has
   something new. The same bubble tells you when she is back from a loot run, and then opens her Loot Runs page.
4. Between scenes, with AI configured: Enter sends, Shift+Enter adds a new line, **Regenerate** rerolls
   her last free reply (written story lines can't be rerolled). Without AI, her story still plays;
   the Talk tab just has nothing between scenes.
5. Play. A note appears in her chat for a raid, a hideout upgrade or a completed task, and she brings
   it up herself the next time you open it. A task for another trader and a hideout upgrade count as
   things you did while out: their notes (and her scene about a new hideout area) wait until you come
   home from your next raid or use **Skip time**, and then arrive together.
6. The bar above the chat box says what she is doing, with three buttons. **Let her rest** puts her to
   sleep: nothing starts and she doesn't speak up until **Wake her**, a time skip or the end of a raid;
   what you say to her meanwhile gets at most a mumble. **Put her to work** sends her to the Medstation
   (and later in her story the Workbench or the Nutrition unit), once it is built: while she is there,
   crafts in that area take less time (the percentage shown, which grows as some of her side quests are
   done, to at most 35%). She can't work and go out on a loot run at once; sending her out stops her
   work. **Skip time** lets an hour or two, the evening or the night pass.

   The bar also shows **her clock**: the day and the time. A raid moves it to the game's own time of
   day in that raid, plus how long you were in and the way back, so a night raid on Factory brings you
   home around two in the morning. A rule across the chat ("DAY 12 · 21:40") marks each time it jumps.
   Between half past midnight and half past six she is asleep on her own when you get back (you can
   still wake her); in the morning she is up and back at her work. While her leg is still bad (until
   "Weight Bearing") she sleeps from ten at night until eight and mostly lies on the cot; with the
   splint she does light work; after "Roll Call" she does everything. Some of her scenes are set in the
   evening ("tonight"), and the clock moves on to the evening before they start. Each chat bubble
   shows the day and time it was said.

   **Debrief her** (the first button in the bar, with a count) appears when you have something to tell
   her: the tasks you handed in to other traders and the hideout work you finished since your last raid
   came home. It puts it all in her chat as one card (the raid, then "Prapor — Shooting Cans", and so
   on), and she answers it once. Told this way she knows which trader and which job, and the raid as
   you came in; never your kill count, the names or the extract. If you don't debrief her, it comes in
   on its own with your next raid or time skip, as separate notes, and then she only knows that jobs
   were settled.
7. **Traders** → **Rhea** to buy medical supplies and take her tasks. Her trader picture is her own and
   doesn't change with her portrait in the Companions screen; to replace it, put a
   `rhea.trader.png` or `.jpg` in `<server>/user/mods/e4manny-rhea-companion/characters/` (the game caches
   trader pictures, so it can take a restart to show). From the moment you send her on a loot run until
   she is back, her portrait in the Companions screen is her geared one.
8. **Loot Runs** tab (opens at the end of her second act): **Change her kit** opens the game's equipment screen on her own loadout; drag gear
   from your stash onto her. She needs at least a gun and something medical; a better kit means safer runs and better finds, and her free backpack space is what she can carry. Put up to three items on her **wish list** (search by name) and she keeps an eye out for them on every run; cheap things turn up often, rare ones rarely. Some keys open a door for her: put one in her kit, send her to its place, and she brings back what was behind it too, at the cost of one use of the key and a more dangerous run (the page shows which keys count where). Pick where she goes and what she should look for, and **Send her**: she leaves
   when you start your next raid and is back when it ends. What she found arrives as a message from her in the messenger; the tab shows
   what the run used up, wore down or lost from her kit. If she comes back hurt she sits out a few of your raids, fewer with a better
   Medstation and Rest space. **Treat her** lets you hand her a med kit or a surgical kit from your stash or her own kit to
   shorten it: the list shows how many raids each one takes off, the item is used up whole, and meds can do about half the
   healing at most.
9. **Travel** (turn it off with `enableTravel`). The bottom taskbar says where you are: **HOME** or
   **AT CUSTOMS**.
   - **Home** is your hideout, between Ground Zero and the Streets. From home a PMC raid starts on
     Ground Zero, the Streets, or their neighbours Interchange and the Lab (with its keycard, as
     always); a Scav run can start anywhere and doesn't move you.
   - **Where you extract is where you are.** Extract on Customs and you are at Skier's: the next raid
     starts on Customs or a neighbouring map, and Skier is the trader you can see (Fence and traders added by other mods are
     everywhere). A transit takes you straight into the next map. Extracting from the Lab leaves you in
     the city, so at home. Dying, or running out of time, brings you home: to Therapist's clinic on the
     Streets while Rhea is still hurt, to your bunker after that.
   - **Neighbouring maps** are the ones the game joins with a transit both ways (and the Lab and
     Ground Zero): Ground Zero, Streets and the Lab border each other; Streets–Interchange;
     Interchange–Customs; Customs–Factory and Reserve; Factory–Woods and the Lab; Woods–Reserve and
     Lighthouse; Reserve–Lighthouse; Lighthouse–Shoreline. Starting a raid on a neighbouring map
     doesn't move you; how it ends does. Anything further takes more than one raid: Customs to
     Woods is through Factory.
   - Where each trader is: Skier on Customs, Ragman on Interchange, Mechanic on Factory, Prapor on
     Reserve, Jaeger on Woods, Peacekeeper on Shoreline, Lightkeeper on Lighthouse, Therapist on the
     Streets, Rhea at home. The transits between maps are the game's own: from the Streets you reach
     Interchange, the Lab and Ground Zero, and from there the rest.
   - **Away from home you live out of what you carry.** The stash, the hideout, the Companions screen
     and the flea market wait at home. At a trader's you sell from your backpack, rig, pockets and
     secure container, pay with the money you carry, and what you buy goes onto you (a purchase you
     have no room for is refused). Task items are handed in from what you carry as well, and only to the
     trader who is there: Prapor's on Reserve, Rhea's at home (traders travel doesn't place, like Ref,
     take them anywhere). The HAND OVER button is hidden wherever the trader isn't. Therapist's paid
     healing after a raid is only offered at home.
   - **The road.** Walk on foot from map to map. On the map select of a PMC raid, the roads from
     where you are are drawn on the map and your place is marked; pick a neighbouring map and a
     **WALK TO ...** button shows under NEXT, with what the road costs (or **WALK HOME**, from a map
     that borders home). The taskbar's **AT CUSTOMS · SET OUT** opens the same road from any menu
     screen. You arrive there without raiding it and its trader opens, and the map select is drawn
     again for where you now are. There's no limit, but **every road costs 25 energy and 25 hydration**,
     taken as you set out, and below that you can't walk on until you've eaten and drunk (from what
     you carry, in the character screen, or bought at a trader). Pack food and water before a long
     walk: home to Prapor is two roads. Besides the neighbouring maps, three roads of their own are
     for walking only (no raid starts across them): Shoreline–Reserve, Reserve–Factory and
     Factory–home (an hour and a half). The Lab is never a road's end. On the way something may
     happen, shown as a card with choices:
     - **A Fence post**: pay to eat, drink and rest (energy and hydration filled, paid from the money
       you carry), and **Items for sale**: the Roadside Post's shop of rounds, food, water and
       bandages. The Roadside Post only shows in the trader list while you're at one.
     - **The BTR driver**: a ride for money to a place up to two roads away, for the food and water of
       one road.
     - **Friendly PMCs** of your side, who share rounds for your gun, or water and food, and a medic
       who patches you up.
     - **Finds**: an abandoned car, a dead man in a ditch, someone's cache, a spring.
     - **Traders' people**: a runner of the trader where you're going, who remembers a favour
       (standing with that trader), or their men selling a crate off the books.
     - **Locals**: a shortcut, a hot meal, a lift on a cart, a man who trades food for a bandage.
     - **Trouble**: a toll, a roadblock, an ambush, robbers, a minefield, a sniper, dogs, bad weather.
       Pay, go round (it takes longer and more food and water), or turn back (you stay where you were,
       and the walk is still paid).
     - **People Rhea knows**, as her story goes on: one of her old contacts, Hale's men, a patient of
       her clinic, and, once you both have headsets, her voice on the radio warning you.
     - Or a quiet road.
     Some choices are a gamble: the card doesn't say the odds, only what you can see. Trouble can
     **hurt** you (a wound on an arm, leg or stomach, sometimes a break, never below 1 HP and never
     the head or chest), **rob** you (money you carry, or one loose thing from your pockets, rig or
     backpack, never what you wear or the secure container) or leave you hungrier and thirstier. Heal
     with what you carry, as after a raid. A choice that asks for something you carry (water, a
     bandage, food) is greyed when you have none. What you're given goes onto you, what you pay comes
     from what you carry. Nothing on the road kills you. A road home is a homecoming, like an extract
     at home.
   - **Time on the road.** The story clock ("DAY 3 · 22:10") shows beside where you are in the
     taskbar, on the road's pages and under WALK on the map select, with when you'd arrive. A road
     takes about an hour (half an hour between Customs and Factory, which are next door); arriving,
     the clock runs on from when you set out. A raid away from home starts when you're ready and only
     its length passes; from home it starts at the raid's own time of day, as before.
     **Tiredness** fills as you walk (10 a road) and raid (20 a raid), whatever the hour. Past 60
     you're tired: roads take a quarter longer and trouble finds you more. At 85 you can't walk on
     until you've slept (a taxi still takes you). Sleep away from home in three ways: **make camp**
     anywhere (free, seven hours, and something may come by in the night: dogs, a thief, rain, a
     stranger's fire), a **bed at the trader's** where you are (8 hours, 6,000 roubles, cheaper with
     loyalty), or a **bed at a Fence post** on the road. At home, "The next morning" in Rhea's chat is
     your own bed. Dying leaves you rested.
   - **Night roads** (21:00 to 05:00) depend on what you wear. In the dark with nothing, a road is
     slower, more tiring and rougher. A light on your gun or helmet takes most of that away. Night
     vision or thermal goggles make a night road better than a day one: you slip past most of the
     trouble. Only what you wear counts, not what's in your bag. Lights and goggles from other mods
     count too.
   - **Your camp.** On the road's page, **MAKE CAMP OR SLEEP ›** opens the camp page. **Pitch camp**
     where you are (away from home, off the road) and it stays there: whenever you are at that place,
     the character screen shows its **storage** (10×10) where the stash would be, so you can leave
     things there, raid, and come back to them. A death sends you home, but the camp and what is in it
     wait. One camp at a time: empty it before you pitch another, or strike it.
     A night at your camp can give your **next PMC raid** a condition that lasts the whole raid:
     **Rested** (+2 stamina a second, +20 max stamina) with a fire (matches or a lighter, and dry
     fuel) and bedding (two fleece fabrics); and, when Rhea is travelling with you, **Medic's Watch**
     (5 HP every 10 seconds) after a talk by the fire or a drink or cigarettes shared with her. Matches,
     fuel, food, drinks and cigarettes are used up; lighters and fleece are kept. With her along you
     choose who keeps watch (her watch: nothing bothers you in the night; yours: she rests and heals),
     and can eat a meal from what you carry. The conditions are spent at the end of that raid, or by
     dying. A trader's or a post's bed gives none.
     By the fire she also has something to say about some of the things you carry (a bottle, a bar of
     chocolate, a toy): bring one and it shows up among what you can talk about. Food and drink get
     used up, the rest you keep.
   - **On the road with Rhea.** When she travels with you she has her say on what you meet, and people
     who know her talk to her. She often sees trouble ahead without any scouting, which opens the long
     way round it; slipping past trouble and talking or running your way out of it goes better, and
     what hurts you hurts half as much. Some things only happen when she is there, a few of them once.
     Two eat more than one: each road costs 10 more energy and 10
     more hydration with her along.
   - **Places she knows.** Some maps mean something to her. If she comes along on a raid there, she
     tells you where she wants to stop; get there and press **F** (or **Talk to Rhea** when you look
     at her). In a fight she waits until it's quiet, and the prompt says so. The raid is paused while
     you talk: **Space** or **Enter** goes on, **W/S** or the arrow keys pick a reply, **Esc** steps
     away and you can take it up again.
     What was said is in her chat too.
     Can't find the place? **Where to?** on the order wheel (hold the mouse's back side button): she
     tells you the way and it's marked on your screen for a few seconds. With the mod **Dynamic Maps**
     installed (optional) the place is marked on its map and minimap as well.
   - **Her clothes.** **Change her kit** on the Loot Runs page has a TOP and a BOTTOM dropdown beside
     the weight: her own clothes, what her story has given her, and everything you have unlocked for
     yourself, both sides'. Pick something and you see her in it, or press
     **Show her** any time: she wears whatever you put in her kit as you put it there. Her clothes
     count from the next raid.
   - **Send it home.** At the trader who lives where you are (Skier at Customs, Ragman at
     Interchange...; not Fence or the Roadside Post), **SEND HOME** above your gear on the trade
     screen lists what's in your bags. Pick what to send, pay the BTR driver's own price (500 roubles
     a cell, at least 1,000; USEC pay half again) from the money you carry, and it goes home as a
     message from the trader: take it into your stash from the messenger when you're home.
   - **On your side.** The road gets easier as your save grows. **ON YOUR SIDE** on the road's
     where-to page lists what you've earned and what the rest needs:
     - **Gym**, **Nutrition unit** (1 to 3) and **Water collector** (1 to 3): each road costs less
       energy or hydration, down to 12 and 17 with all of them.
     - **Fence standing 2**: his posts turn up more often and a rest there costs a quarter less.
     - Rhea's side quest **"On the Net"**: she calls trouble early on the radio, so you meet less of it.
     - **Intelligence center 2: scouting.** Each place on the where-to page (and the map select's
       WALK line) says what is on the road there: quiet, a Fence post, the BTR, friendly PMCs, trouble.
       Trouble seen ahead can be avoided: **THE LONG WAY** round it (half an hour, 10 tiredness, 10 energy
       and 10 hydration more, and no trouble on it), or walk in and **take the way round you scouted**,
       a gamble that leaves you with the trouble's own choices when it fails.
     - **Scav case, or Fence standing 2: a taxi** from home to any place in one go (8,000 roubles and
       4,000 a road, from your stash; 8 energy and 8 hydration; nothing on the way). **Fence standing
       4** adds a taxi home from anywhere, paid from what you carry. On the where-to page under the
       roads, and as **TAXI TO ...** under WALK on the map select.
     - **Intelligence center: orders.** At home, **ORDER** in the taskbar opens the traders who live
       away: pick an offer and how many, pay from your stash (a fifth on top at level 1, a tenth at 2,
       nothing at 3), and it comes by that trader's messenger in about an hour (50 minutes at 2, 40 at
       3, in real time). Their stock, limits and your loyalty count as if you were there.
     - **Intelligence center: trader contacts.** At home the traders who live away open for their
       tasks: their screen opens on TASKS, where you can read, take and turn in their tasks. Buying,
       selling, services (insurance, repairs) and handing items over still happen where they are.
   - Rhea hears about a trip when you get home: the raids away are quiet in her chat, and **Debrief
     her** tells her about every leg of it at once, the roads included.
   - **The radio.** Once you've built the **Intelligence Center** (or finished her side quest "On the
     Net", whichever comes first), COMPANIONS opens while you're away as the radio: only her chat,
     "ON THE NET" above it. Until "On the Net" you talk plainly; after it, she's Rook and you're Bunker. **Check in** sends a short
     call and gets her answer (no AI key needed); with an AI key you can talk, in short
     transmissions. She is at the hideout and can't see you, keeps her own hours, and doesn't answer
     in the middle of the night. Her scenes, comments and the debrief wait until you're home.
10. **Profile** is about you: what you write there (all optional) is what she knows about you, and the
   name you give replaces your PMC's nickname in her chat and her scenes. It is kept per save.

Her own text ships with the mod and isn't edited in the game. For additions on your machine, put them in
`SPT_Runtime\user\mods\e4manny-rhea-companion\characters\rhea.local.md` (restart the server
afterwards). That file is yours: it is added to her character text on your machine only and is never
part of a release.

The hotkey, the menu button, the taskbar tab and the chat bubble can each be changed or turned off in the BepInEx config
(`BepInEx\config\com.e4manny.rheacompanion.cfg`) or with the F12 configuration manager if installed.

---

## Where data lives

```
SPT_Runtime\user\profiles\companions\<profileId>\companions.json   her data and memory, your profile, raid debriefs
SPT_Runtime\user\profiles\companions\<profileId>\chat\<id>.json     chat history per companion
SPT_Runtime\user\mods\e4manny-rhea-companion\characters\             her pictures as the game serves them, and your rhea.local.md
```

It sits next to your SPT profiles, so updating or reinstalling the mod never touches it. SPT only reads
`user\profiles\*.json`, so the subfolder doesn't interfere with profile loading. Back it up with your
profiles.

---

## Troubleshooting

| Symptom | Check |
|---|---|
| No COMPANIONS button | Press F7 in the main menu. Check `BepInEx\LogOutput.log` for `Companions` errors |
| Taskbar tabs overflow on a narrow (4:3) screen | Turn off "Show taskbar button" in the BepInEx config |
| The chat bubble is in the way | Press its **X**, or turn off "Show chat bubble" in the BepInEx config |
| `/companions/attention` lines in the server console | That is the chat bubble asking whether she is waiting: after a click in the menus and twice a minute otherwise. "Show chat bubble" off stops it |
| "Can't reach the SPT server" | Is the server mod installed and loaded? Look for `[Companions]` in the server console |
| "AI chat is off" banner | `apiKey` and `model` must both be set |
| "API key was rejected" / "out of credits" | Check the key and your provider balance |
| Replies cut off or empty | Raise `maxReplyTokens` (reasoning models spend tokens thinking) |
| Character feels off | Turn on `debugLogPrompts` and read exactly what the model receives |

---

## Build

From this folder, in PowerShell (Windows) or a terminal (Linux):

```powershell
.\build.ps1 -GamePath "C:\Games\SPT"
```

```bash
./build.sh "$HOME/Games/SPT"
```

The path is your SPT game folder (the one containing `EscapeFromTarkov.exe`), with WTT-ServerCommonLib
already installed in it: the server mod is compiled against that DLL (if it is somewhere else, give
its path with `-WttServerLib`, or `WTT_SERVER_LIB=...` on Linux). The script builds
both projects and writes `Release/e4manny-rhea-companion-1.1.0-spt5.0.zip`. Add `-Install` (`--install` on
Linux) to also copy the files into your game folder.

Her head's model isn't in this repository: it is TRAPPUSS's (see Credits). To build with it, put
`mw4_valen_default_head_eft_head.bundle` in `Server/bundles/heads/` (it is in the mod's download, under
`SPT_Runtime/user/mods/e4manny-rhea-companion/bundles/heads/`). Without it everything builds and works, and she
wears a balaclava and a cap over one of the game's own heads.

If your server folder isn't `SPT_Runtime`, pass `-ServerFolder "YourFolderName"`
(`SERVER_FOLDER=YourFolderName ./build.sh ...` on Linux).

**Building the parts separately**

```powershell
# Server mod (pulls SPTushonka.* packages from NuGet; SptPath is where it finds WTT-ServerCommonLib,
# or pass -p:WttServerLib="<path>\WTT-ServerCommonLib.dll")
dotnet build Server\SPTCompanions.Server.csproj -c Release -p:SptPath="C:\Games\SPT"

# Client plugin (needs no game install: its references come from SPT's package feed, see nuget.config)
dotnet build Client\SPTCompanions.Client.csproj -c Release
```

Debug builds copy themselves into the game for quick iteration (the server one includes its `db` folder):

```powershell
dotnet build Server\SPTCompanions.Server.csproj -p:SptPath="C:\Games\SPT"
dotnet build Client\SPTCompanions.Client.csproj -p:EFTPath="C:\Games\SPT"
```

---

## Testing the server without the game

The scripts in `tools/` talk to a running SPT server directly (Python 3, no extra packages). Use a
throwaway profile, not the one you play on: `raid_test.py` ends raids on it.

```bash
# Every /companions/* route. AI steps run when the server has AI configured.
python3 tools/route_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# Also send 30 long messages and expect the long-term memory to update
python3 tools/route_test.py --session <profileId> --memory-test 30

# Three fake raids through the real raid routes, then check the debriefs and chat notes
python3 tools/raid_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# The built-in character, hideout upgrade notes, her unprompted reaction, and her hideout scenes
python3 tools/hideout_test.py --session <profileId>

# What she is doing: rest, work, time skips, and news held until you are home
python3 tools/presence_test.py --session <profileId> --server-dir <game>/SPT_Runtime --mock http://127.0.0.1:8089

# Scav runs: hidden from her until her scene at the door, then told as one of Fence's men, never in a debrief
python3 tools/scav_test.py --session <profileId> --server-dir <game>/SPT_Runtime --mock http://127.0.0.1:8089

# Scripted scenes: the first meeting, the rules around it, and free chat opening afterwards
python3 tools/scene_test.py --session <profileId> --transcript

# Travel: a trip out and home, trading and handing in from what you carry, a death away, a Scav run
# (needs enableTravel on; every other test wants "enableTravel": false in the test server's config)
python3 tools/travel_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# The road: every kind of encounter, roads back to back, the road home (needs travel on and
# "debugRoadEncounter": "post-crossroads,btr-driver,pmc-friendly,trouble-toll,trouble-wounded,quiet,trouble-roadblock")
python3 tools/road_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# What encounters do to the player: wounds, a medic, robbery, barter, standing, bars, a shortcut, gambles
# (needs travel on and "debugRoadEncounter": "trouble-minefield:fail,trader-runner,local-barter,find-spring,
# pmc-medic,local-shortcut,trouble-ambush:pass,trouble-robbers,trouble-robbers,quiet")
python3 tools/encounter_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# Road perks, scouting, the taxi and orders (needs travel on and, in the config,
# "debugRoadPerks": "gym,rations-3,canteens-3,fence-friend,rook-on-the-net,scouting,taxi,taxi-home,orders-1"
# and "debugOrderSeconds": 3); with --none and no debugRoadPerks, a fresh save earns nothing.
# The road, encounter and perk tests also want "debugPlainRoads": true
python3 tools/perk_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# Ways round scouted trouble and the walking-only roads (needs travel on and "debugRoadPerks": "scouting",
# "debugRoadEncounter": "trouble-ambush,trouble-ambush:pass,trouble-ambush:fail,quiet", "debugPlainRoads": true)
python3 tools/detour_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# Time on the road: the clock, tiredness, a camp, a trader's bed, night gear and a night road
# (needs travel on and "debugRoadEncounter": "quiet,camp-rain", "debugRoadPerks": "taxi,taxi-home")
python3 tools/night_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# Rhea on a trip with you: asked at home, with you raid after raid and road after road until you're
# both home, in person away, waiting out Woods, sent home (needs travel on and "debugUnlockRuns": true,
# "debugPlainRoads": true, "debugRoadEncounter": "quiet"; --mock checks her prompt)
python3 tools/trip_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# The road with Rhea on it: her lines, her odds, choices only she brings, people who know her, scenes about
# a place. First write its made-up content into a COPY of the repo (--prepare <copy>) and build the server
# from that copy; the config it needs is at the top of the file.
python3 tools/together_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# Her scenes about a place, played in the raid: mark their spots in a COPY of the repo (--prepare <copy>), build the
# server from that copy; the save and config it needs are at the top of the file.
python3 tools/raid_scene_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# The encounters only she brings, every choice of each, on a save where she is out with the player.
# The config it needs is at the top of the file; --rolls 60 walks roads as they come instead.
python3 tools/her_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# A save whose traders were left shut (a server closed too early): --break with the server stopped, then again
python3 tools/stuck_traders_test.py --session <profileId> --server-dir <game>/SPT_Runtime

# Rhea as a trader: stock, buying, and her first quest from accept to completion
python3 tools/trader_test.py --session <profileId>

# Her whole questline in story order: levels, hand-ins, every scene, the relationship stage,
# what she sends by messenger and sends again when it is lost
python3 tools/story_test.py --session <profileId>

# A fake AI provider, for testing replies and error messages without a key or credits
python3 tools/mock_llm.py
```

`tools/story.py` helps when writing her content: `check` validates scenes, flags and quest texts,
`id` makes ids for new quests, `item` looks up game items. It needs no server.

`tools/dump_ui.py` (needs `pip install UnityPy`) prints a game UI object's hierarchy from the game's
asset files. Use it before cloning or moving a game UI element, to see whether a layout group
positions it.

---

## Project layout

```
Server/                      C# server mod (.NET 10, SPTushonka.* NuGet packages)
  CompanionsMod.cs           startup: traits, raid and hideout hooks, status log
  Characters/rhea/           the shipped character: card.json (stages, hideout scene, jobs) + long texts
  Characters/rhea/scenes/    scripted scenes: her lines, the replies you can pick, the flags they set
  Characters/rhea/trader/    her trader in the game's own formats: base, assort, quests, locale, avatar
  db/                        read by WTT-ServerCommonLib: CustomQuestZones (spots for a quest objective),
                             CustomLootspawns (a quest item lying in a map), CustomHeads (her own head)
  bundles.json, bundles/     her head's model, from TRAPPUSS's head pack. The model isn't in this repository
  Config/                    config.json + SIC config editor registration
  Models/                    stored data and API contracts
  Routes/CompanionRouter.cs  /companions/* HTTP routes
  Services/
    CompanionStore.cs        per-profile persistence (locked, atomic writes)
    CompanionService.cs      her data, your profile, her portraits
    ChatService.cs           background replies, polling, regenerate, memory updates
    PromptBuilder.cs         character card + memory + raids → messages
    LlmClient.cs             OpenAI-compatible client with friendly errors
    RaidReportService.cs     end-of-raid debriefs
    HideoutReportService.cs  hideout state and upgrade notes
    QuestReportService.cs    quest progress and completed-task notes
    SceneService.cs          scripted scenes: starting, walking and remembering choices
    CharacterCatalog.cs      shipped characters: loading, seeding into profiles, local notes
    StoryTraderRegistration.cs  adds a character's trader, stock, quests and texts to the game
    TraderAvatarService.cs   her pictures: trader photo, quest pictures
    RunService.cs            her loot runs: the page, playing a run out, treating her
    RunKitService.cs         her kit in the save: scoring it, wearing it, keys
  Patches/                   hooks on raid end, game start, hideout upgrades and quest completion
Client/                      BepInEx 6 plugin (IL2CPP, net10.0)
  CompanionsPlugin.cs        entry point, config, hotkey
  Patches/MenuPatches.cs     menu button, menu state, input blocking
  Patches/TaskBarPatches.cs  COMPANIONS tab in the bottom taskbar
  Patches/KitScreenPatches.cs  the game's equipment screen opened on her kit
  Patches/RaidPatches.cs     things of her story laid into a map when its raid starts
  Net/                       API client and models
  UI/                        screen, chat, your profile, loot runs, portraits, modal, theme
  UI/AttentionBubble.cs      the chat bubble over the menus while a scene or a loot run report is waiting
  World/BunkerTarp.cs        the two-body tarp in the bunker on Woods
tools/                       server test scripts and a mock AI provider
build.ps1 / build.sh         build both and package the release zip (Windows / Linux)
```

## Credits

- **TRAPPUSS**: Rhea's head, "Valen" from
  [DLC - COD Head Pack 1](https://github.com/trappuss/SPT-Mods-Release), included here with their permission until
  the pack has a version for SPT 5.0.
- **TricolourSky**: [VisitAPI](https://github.com/TricolourSky/VisitAPI), which Rhea standing in the hideout is adapted from.
- **WTT** for WTT-CommonLib, **DrakiaXYZ** for BigBrain and **Solarint** for SAIN, which the mod runs on, and the makers of
  FemalePMCVoice for her voice.

The mod itself is under the MIT licence (`LICENSE`), all but Rhea's head, which is TRAPPUSS's. Details are in `THIRD-PARTY-NOTICES.md`.

## Roadmap

The plan changed from "create any companion, later bring them into raids" to one fleshed-out
character with a story you play through outside raids.

- Medical **services** and stock that grows with her loyalty levels. Ten offers are already
  unlocked by quests
- More things she notices: level-ups, trader loyalty
- The chat bubble also showing when an unprompted comment from her is waiting, not only a scene or a loot run report
