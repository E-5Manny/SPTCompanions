# Companions — v0.1.0

An AI companion system for **Single Player Tushonka 4.1.x** (built against 4.1.6).

Companions get their own section in the main menu. Each one has a custom portrait, traits, and a
character-card personality that drives an AI chat partner. They remember your conversations and hear
about every raid you come back from.

> **Status: working on SPT 4.1.6.** The menu button, taskbar tab, Companions screen and AI chat have
> been used in game, and every server route, long-term memory and raid debriefs pass the scripts in
> `tools/` on a real 4.1.6 server. Still to be confirmed through normal play: a memory update on a
> real model after a long conversation, and the debrief after an actual raid.

---

## What's in v1

| Feature | Where it lives |
|---|---|
| **COMPANIONS** button in the main menu and a tab in the bottom taskbar (both cloned from the game's own HIDEOUT ones), plus an F7 hotkey | client |
| Roster with multiple companions, one marked *active* | client + server |
| Custom portraits: pick from a Portraits folder or browse any PNG/JPG on your PC (auto-resized) | client + server |
| Profile editor: name, callsign, tagline, traits, personality, scenario, speech style, first message, example dialogue | client + server |
| AI chat (any OpenAI-compatible API: OpenRouter, OpenAI, DeepSeek, Groq…) with regenerate and new conversation | server |
| Long-term memory: old conversation gets summarized into memories the companion keeps (editable) | server |
| Raid debriefs: map, outcome, kills, killer, found-in-raid loot, fed to the AI and posted in chat | server |
| Your API key stays on the server and is never sent to the game client | server |

Not in v1 yet: loadout management, in-raid companions, hideout presence, 3D appearance (face, voice,
clothing), loot runs.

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
| `maxPortraitKilobytes` | 4096 | Upload size limit |
| `debugLogPrompts` | false | Print full prompts in the server console (for tuning characters) |

**Privacy note:** chat messages, your PMC nickname, level and faction, the companion's profile, and
raid debriefs are sent to the AI provider you configure.

---

## Using it

1. Main menu → **COMPANIONS**, the **COMPANIONS** tab in the bottom taskbar, or **F7** in the main menu.
2. **Recruit** → fill in the **Profile** tab → **Save**.
3. **Change portrait** → pick an image or **Browse files…**.
4. **Talk** tab: Enter sends, Shift+Enter adds a new line. **Regenerate** rerolls the last reply.
5. Every companion knows your recent raids. The **active** one also gets a "back from raid" note in their chat.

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

# A fake AI provider, for testing replies and error messages without a key or credits
python3 tools/mock_llm.py
```

`tools/dump_ui.py` (needs `pip install UnityPy`) prints a game UI object's hierarchy from the game's
asset files. Use it before cloning or moving a game UI element, to see whether a layout group
positions it.

---

## Project layout

```
Server/                      C# server mod (.NET 10, SPTushonka.* NuGet packages)
  CompanionsMod.cs           startup: traits, raid hook, status log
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
  Patches/EndLocalRaidPatch.cs  read-only hook on raid end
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

- v0.2: loadout tab (companion gear in the game's own item format), 3D appearance preview
- v0.3: loot runs started from chat, results delivered by mail
- later: in-raid companion, hideout presence
