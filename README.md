# Companions — v0.1.0

An AI companion system for **Single Player Tushonka 4.1.x** (built against 4.1.6).

The mod ships with **Rhea "Rook" Mercer**, an ex-USEC combat medic who dragged you out of a raid gone
wrong and now runs the bunker you both live in. She has her own section in the main menu, remembers
your conversations, hears about every raid you come back from, and notices what you build in the
hideout.

Her story is told in **scripted scenes**: at the moments that matter she speaks written lines and you
pick your reply from a few options, so the story plays the same for everyone and works with no AI
key. Between scenes, with an AI key, you can talk to her about anything.

> **Status: working on SPT 4.1.6.** The menu button, taskbar tab, Companions screen and AI chat have
> been used in game, and every server route, long-term memory and raid debriefs pass the scripts in
> `tools/` on a real 4.1.6 server. Still to be confirmed through normal play: a memory update on a
> real model after a long conversation, and the debrief after an actual raid.

---

## What's in v1

| Feature | Where it lives |
|---|---|
| **COMPANIONS** button in the main menu and a tab in the bottom taskbar (both cloned from the game's own HIDEOUT ones), plus an F7 hotkey | client |
| **Rhea**, a built-in story character: her card ships inside the mod and is added to every profile | server |
| **Scripted scenes** with reply choices at story moments: waking up in the bunker, and handing in her first quest. Your choices are remembered and colour how she talks to you later | client + server |
| Hideout awareness: a chat note when an upgrade completes, and a description of the hideout as you have actually built it in her context | server |
| Rhea is a **trader**: basic medical supplies on the game's own trader screen, wearing the portrait you gave her | server |
| Her first **quest**, "Field Dressing", with written text and real rewards. No AI key needed | server |
| Task awareness: a chat note when you complete a task for any trader, and her own jobs listed in her context | server |
| She speaks first: open her chat after a raid, hideout upgrade or completed task and she comments without being asked | server |
| Roster with multiple companions, one marked *active* (you can still create your own) | client + server |
| Custom portraits: pick from a Portraits folder or browse any PNG/JPG on your PC (auto-resized) | client + server |
| Profile editor: name, callsign, tagline, traits, personality, scenario, speech style, first message, example dialogue | client + server |
| AI chat (any OpenAI-compatible API: OpenRouter, OpenAI, DeepSeek, Groq…) with regenerate and new conversation | server |
| Long-term memory: old conversation gets summarized into memories the companion keeps (editable) | server |
| Raid debriefs: map, outcome, kills, killer, found-in-raid loot, fed to the AI and posted in chat | server |
| Your API key stays on the server and is never sent to the game client | server |

Not built yet: the rest of her questline, and the story stages that open her up over time. See the
roadmap at the end.

---

## How it works

```
 Game client (BepInEx plugin)          SPT server (C# server mod)              AI provider
 ┌──────────────────────────┐   HTTP   ┌──────────────────────────────┐ HTTPS ┌────────────┐
 │ Companions screen        │ ───────► │ /companions/* routes         │ ────► │ OpenRouter │
 │  roster · dossier ·      │ ◄─────── │ companion data + portraits   │ ◄──── │ (or other) │
 │  TALK · PROFILE          │   poll   │ prompt builder + memory      │       └────────────┘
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

- Single Player Tushonka **4.1.x** (tested target: 4.1.6)
- **.NET 10 SDK** to build (`dotnet --version` should print 10.x)
- An API key for an OpenAI-compatible provider. [OpenRouter](https://openrouter.ai) is the default.

---

## Build

From this folder, in PowerShell (Windows) or a terminal (Linux):

```powershell
.\build.ps1 -GamePath "C:\Games\SPT"
```

```bash
./build.sh "$HOME/Games/SPT"
```

The path is your SPT game folder (the one containing `EscapeFromTarkov.exe`). The script builds
both projects and writes `Release/daddyfrostt-Companions-0.1.0.zip`. Add `-Install` (`--install` on
Linux) to also copy the files into your game folder.

If your server folder isn't `SPT_Runtime`, pass `-ServerFolder "YourFolderName"`
(`SERVER_FOLDER=YourFolderName ./build.sh ...` on Linux).

**Building the parts separately**

```powershell
# Server mod (pulls SPTushonka.* packages from NuGet)
dotnet build Server\SPTCompanions.Server.csproj -c Release

# Client plugin (references DLLs from your game install)
dotnet build Client\SPTCompanions.Client.csproj -c Release -p:EFTPath="C:\Games\SPT"
```

Debug builds copy themselves into the game for quick iteration:

```powershell
dotnet build Server\SPTCompanions.Server.csproj -p:SptPath="C:\Games\SPT"
dotnet build Client\SPTCompanions.Client.csproj -p:EFTPath="C:\Games\SPT"
```

---

## Install

Close the server, then extract the zip into your game folder. You should end up with:

```
<game>\SPT_Runtime\user\mods\daddyfrostt-Companions\SPTCompanions.Server.dll
<game>\BepInEx\plugins\daddyfrostt-Companions\SPTCompanions.Client.dll
<game>\BepInEx\plugins\daddyfrostt-Companions\Portraits\
```

Start the server once. It creates `config.json` and `traits.json` next to the server DLL and logs:

```
[Companions] 0.1.0 loaded, but AI chat is off: No API key set...
```

### Before you uninstall

Rhea is a trader, and SPT refuses to start a save that knows a trader who no longer exists. Once a
save has been loaded with this mod, removing the mod means that save won't start until you open
`SPT_Runtime\SPT_Data\configs\core.json`, set both `removeModItemsFromProfile` and
`removeInvalidTradersFromProfile` to `true`, and start the server once. That removes her from the
save (her stock, standing and quest progress are lost; your other progress is kept). Back up
`SPT_Runtime\user\profiles` before trying the mod on a save you care about.

---

## Configure the AI

Edit the config in the **SIC config editor** (the Server Information Center web app opened from the
launcher), or directly in `SPT_Runtime\user\mods\daddyfrostt-Companions\config.json`:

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
| `raidsInContext` | 3 | How many recent raid debriefs the companion knows |
| `postRaidChatNote` | true | Post a "back from raid" note in the active companion's chat |
| `postHideoutChatNote` | true | Post a note in the active companion's chat when a hideout upgrade completes |
| `postQuestChatNote` | true | Post a note in the active companion's chat when you complete a trader's task |
| `reactToEvents` | true | Let the companion comment on new raid, hideout and task notes when you open their chat. Costs one AI reply each time there are new notes |
| `maxPortraitKilobytes` | 4096 | Upload size limit |
| `debugLogPrompts` | false | Print full prompts in the server console (for tuning characters) |

**Privacy note:** chat messages, your PMC nickname, level and faction, the companion's profile, and
raid debriefs are sent to the AI provider you configure.

---

## Using it

1. Main menu → **COMPANIONS**, the **COMPANIONS** tab in the bottom taskbar, or **F7** in the main menu.
2. **Rhea** is already there. **Change portrait** → pick an image or **Browse files…**.
3. **Talk** tab: the first time, you wake up in the bunker and answer her by picking replies. A scene
   like this also starts when you hand in one of her quests. While one is running, the text box is
   replaced by the reply buttons.
4. Between scenes, with AI configured: Enter sends, Shift+Enter adds a new line, **Regenerate** rerolls
   her last free reply (written story lines can't be rerolled). Without AI, her story still plays;
   the Talk tab just has nothing between scenes.
5. Play. After a raid, a hideout upgrade or a completed task, a note appears in her chat, and she
   brings it up herself the next time you open it.
6. **Traders** → **Rhea** to buy medical supplies and take her tasks. Her picture there is the portrait
   you chose for her (the game caches trader pictures, so a changed portrait can take a restart to show).
7. **Recruit** still lets you write a companion of your own on the **Profile** tab.

Rhea can't be dismissed. You can edit her text on the Profile tab, but an update of the mod that
changes her card replaces your edits. For additions that should survive updates, put them in
`SPT_Runtime\user\mods\daddyfrostt-Companions\characters\rhea.local.md` (restart the server
afterwards). That file is yours: it is added to her character text on your machine only and is never
part of a release.

The hotkey, the menu button and the taskbar tab can each be changed or turned off in the BepInEx config
(`BepInEx\config\com.daddyfrostt.companions.cfg`) or with the F12 configuration manager if installed.

### Writing a good personality

The **Personality** field is the companion's AI context, like a character card. Concrete details
beat adjectives. A sample:

```
{{char}} is Mira Sokolova, 34, a former EMERCOM paramedic from Tarkov who stayed when the city fell.
She patched up {{user}} after a bad night on Customs and has been running with them ever since.

She's blunt, tired and funny in a dry way. Hides how much she cares behind complaints about
{{user}}'s "terrible life choices". Hates Scavs who loot the dead, loves strong tea and old Soviet
cartoons. Afraid of the Lab and won't explain why.

She keeps a notebook of every medical kit she's ever found.
```

Traits add short behavior notes on top. Edit or add traits in `traits.json` (restart the server).

---

## Where data lives

```
SPT_Runtime\user\profiles\companions\<profileId>\companions.json   roster, profiles, memories, raid debriefs
SPT_Runtime\user\profiles\companions\<profileId>\chat\<id>.json     chat history per companion
SPT_Runtime\user\profiles\companions\<profileId>\portraits\         uploaded portraits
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
| "Can't reach the SPT server" | Is the server mod installed and loaded? Look for `[Companions]` in the server console |
| "AI chat is off" banner | `apiKey` and `model` must both be set |
| "API key was rejected" / "out of credits" | Check the key and your provider balance |
| Replies cut off or empty | Raise `maxReplyTokens` (reasoning models spend tokens thinking) |
| Character feels off | Turn on `debugLogPrompts` and read exactly what the model receives |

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

# The built-in character, hideout upgrade notes, and her unprompted reaction to them
python3 tools/hideout_test.py --session <profileId>

# Scripted scenes: the first meeting, the rules around it, and free chat opening afterwards
python3 tools/scene_test.py --session <profileId> --transcript

# Rhea as a trader: stock, buying, and her first quest from accept to completion
python3 tools/trader_test.py --session <profileId>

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
  Config/                    config.json + SIC config editor registration
  Models/                    stored data and API contracts
  Routes/CompanionRouter.cs  /companions/* HTTP routes
  Services/
    CompanionStore.cs        per-profile persistence (locked, atomic writes)
    CompanionService.cs      roster, profiles, portraits
    ChatService.cs           background replies, polling, regenerate, memory updates
    PromptBuilder.cs         character card + memory + raids → messages
    LlmClient.cs             OpenAI-compatible client with friendly errors
    RaidReportService.cs     end-of-raid debriefs
    HideoutReportService.cs  hideout state and upgrade notes
    QuestReportService.cs    quest progress and completed-task notes
    SceneService.cs          scripted scenes: starting, walking and remembering choices
    CharacterCatalog.cs      shipped characters: loading, seeding into profiles, local notes
    StoryTraderRegistration.cs  adds a character's trader, stock, quests and texts to the game
    TraderAvatarService.cs   trader picture: the player's portrait, or the shipped placeholder
  Patches/                   read-only hooks on raid end, hideout upgrades and quest completion
Client/                      BepInEx plugin (netstandard2.1)
  CompanionsPlugin.cs        entry point, config, hotkey
  Patches/MenuPatches.cs     menu button, menu state, input blocking
  Patches/TaskBarPatches.cs  COMPANIONS tab in the bottom taskbar
  Net/                       API client and models
  UI/                        screen, chat, profile, portraits, modal, theme
tools/                       server test scripts and a mock AI provider
build.ps1 / build.sh         build both and package the release zip (Windows / Linux)
```

## Roadmap

The plan changed from "create any companion, later bring them into raids" to one fleshed-out
character with a story you play through outside raids.

- More of her **questline**, each quest with its scripted scenes. The trader, her first quest and
  the first two scenes exist; quests, rewards and scenes are authored and work without an AI key
- Medical **services** and stock that grows with her loyalty levels
- **Story stages**: the four relationship stages already written in her card (`Server/Characters/rhea/`)
  unlock through quests. Everyone starts at the first, a few days after the rescue
- More things she notices: quests finished for other traders, level-ups, trader loyalty
- An unread marker on the taskbar tab when a scene or a comment from her is waiting
