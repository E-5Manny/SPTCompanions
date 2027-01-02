# Rhea: story bible

How her storyline was planned and what was decided along the way. **Spoilers for everything.**
This file is not shipped: it lives outside `Server/Characters/` on purpose, because everything in
that folder is embedded in the DLL.

**The story is finished and built (2026-10-12), and the user has played all of it.** What is in
the game is listed in `CLAUDE.md` under "Rhea: the story so far" and must not be contradicted.
This file is the why behind it: the decisions, who made them, what each place really looks like,
and the zones. Anything new (side quests, hideout scenes, run lines) has to fit both.

## How she looks (her pictures and her 3D model, 2026-12-14)

On 2026-12-13/14 her look was changed to match her in-raid 3D model (the "Valen" head of TRAPPUSS's COD Head Pack 1,
shipped with the mod on SPT 5.0 with their permission,
see CLAUDE.md, "Rhea in raid"), and every picture was remade by the user in the same anime/cel-shaded
style (originals in `/home/manny/Pictures/rhea_/NEW REAH/`). **This is canon now and is in her card**
(`personality.md`, card version 5):
- Tall (5'9", 175 cm) and muscular: broad shoulders, strong arms. Bleached platinum-blonde hair, swept
  back on top and braided tight along shaved sides. Narrow, heavy-lidded amber-yellow eyes, heavy low
  brows. Silver hoop earrings, a small silver nose stud, a rose tattoo on the left side of her neck,
  black tribal sleeves on both arms. Off duty a dark grey tank top.
- Geared: the game's "Baseball cap (Zaebtsa Flecktarn)", a red patch reading «Заебца»; a camouflage
  headset with a boom mic; a black long-sleeve with the sleeves pushed up and an orange print on the
  sleeve; a multicam plate carrier with 9x19 magazines, a radio, trauma shears, a medic's pouch and a
  skeleton flag patch; light grey-beige gloves; in raid a balaclava printed with a skull's jaw.
- **The cap was Dmitri's gift** (the user, 2026-12-13): why its patch is Russian slang. Not told yet;
  the card says only that she never says where it came from. Not before stage 3; a later scene or
  side quest can tell it.
- The rook over the medic's cross is worked into the tribal sleeve of her left forearm (no picture
  shows it; Empty Cache and Rook's Rifle mention it).
- The old look (wavy blue-gray hair, the black cap with a yellow "DONT TREAD ON ME" snake patch) is
  gone; the intro scene's line about it was rewritten.

## The day of Ground Zero, and the eight days before it (branch `spt-5.0`, decided with the user 2026-12-27)

SPT 5.0 opens with a tutorial: the day TerraGroup's office blows up. The player walks out of the gate alone and meets her
in the road outside it that same evening. `main` (4.1) keeps the old start. The user's rule for all of it: **grounded**. Her
loss is a week old when they meet, not a year, and it has to read that way.

| Day | What happened |
|---|---|
| Wed | TerraGroup is closing the coast. The squad is told to leave the resort for the camp on Woods. 22:40, 23:05, 23:30: Tower's three transmissions |
| Thu, day 0 | Ambush just after 06:00. She drags all three into the bunker. Her handset gets nothing under the mountain. The cache is empty. 10:00: Victor writes "Confirmed complete. Four." Marcus orders her out. The shooters are between her and the camp, so she goes the other way. She writes WOODS and OKAFOR that night |
| Fri, day 1 | On the river road the handset works and she raises Tower. She knows how long the three had, so she asks only for bandages. Victor hears a dead woman: come to the city, but don't report in at the office until I've squared the paperwork |
| Sat to Wed | She walks to the city, at night, off the roads, alone. Victor talks her to two drops on the way |
| Thu, day 7 | She reaches the city after dark, finds the steel door, can't shift it, sleeps on the steps. The handset's batteries die after Victor's last message: box first, then the office |
| Fri, day 8 | She is at the drop, a few streets away, when the building goes up. New batteries in the box: she hears the USEC team at the parking lot call for a pickup. Scavs corner her at dusk. The player comes out of the gate |

- Nobody corrected Victor's "four" because the company was gone that same day. Whether he knew about the building when he
  sent her for the box first is **never answered**.
- She took the same wound as Dmitri, eight days after his.
- **Time words**: "days" and "weeks" in Acts I and II, "since Woods" or "since that Thursday" in Act III, "months" only from
  Act IV. Never "a year". Never a number of days except the eight. (The clock shows the player the day: a fast playthrough
  reaches Roll Call around day 35 and the ending around day 82.)
- **Her grief**: Act I is shock (busy, no sleep, slips she covers: four mess tins, "Okie. Light"). Act II is avoiding it, and Roll
  Call is the first time she tells anyone. Act III hurts more, not less. Act IV is anger, then emptiness. After the ending she
  is not healed: more nights sleep than not, some bad days.
- The AI is told only how she behaves at stage 0; the eight days are in the stage 1 text, after Weight Bearing has said them.

Done: batch 1 (the first meeting, Act I) and batch 2 (Act II). In Act II: her handset has been dead since the day they met, so
the AA batteries of Old Numbers are hers; Victor "never once made me say why it was only me" (kind on a first read, not after
Act III); Roll Call says it was a Thursday just after six, that the shooters were between her and the camp, and that on the
Friday she asked for bandages, not a stretcher. Batch 3 (Act III): Last Rites is a burial (she warns the player to cover
their face, and says the names over them in her report voice); the coffee ring on Marcus's book is Okie's, from the Monday;
the families still think the post is slow; Victor "walked me home"; Dmitri's wound and hers, eight days apart.
Batch 4 (Act IV and after, read with the user 2026-12-27): after the tape she throws Victor's last box off the shelf and picks the
dressings up again. Chain of Command is where the player first hears that Victor told her not to report in until he had "squared
the paperwork" (his "four" was the paperwork), and that his last message was "box first, then the office". On the open net she asks
him whether he knew about the building; he only says "I had your box made up, Rook". After him the anger is gone and there is
nothing under it. At the end "there'll still be Thursdays".
Batch 5 (the side texts, read with the user the same day): the last "a year" lines are gone, and four early scenes show the loss: she
reads at night because she is awake anyway, the wooden cat "doesn't ask anything", three people talked over the film, and people
fought over the remote where she was before. `story.py check` fails on "a year", "months alone" and the like in any of her texts.

### Her bad days (the user's idea, 2026-12-27)

"Perhaps some scenes where the player goes out of his way to cheer her or comfort her when she is feeling down." She doesn't
call: her chat bar says what she looks like and offers **Go to her**; if nobody comes, the day passes and it is offered again
another time. **Four in the Morning** (`low-door`, stage 0: she won't sleep; the player takes the door), **Thursday**
(`low-thursday`, stages 2 and 3, only on a Thursday: the hour it happened, "it's the same size every week"), **The Forecast**
(`low-forecast`, stages 2 and 3, after Empty Cache: the player does Okie's weather report). **The Smell**
(`low-smell`, stage 1: a sealed dressing, opened; she had forty and opened every one), **Clean** (`low-clean`, stage 3, after The
Name: hands scrubbed raw, Dmitri's blood), **"I'm Having One"** (`low-having-one`, from the ending on: she comes and says so
herself; "it used to be the whole week, now it's a day").

## Shape

20 main quests, five per act, from level 1 to 40, and five side quests. The first three stages are
about her squad and her grief. The last one shows the ambush was not an accident.

| Act | Stage while playing | Levels | Maps | The scene that ends it |
|---|---|---|---|---|
| I, Rescued | 0 `rescued` | 1-8 | any, Ground Zero, Customs | She walks again and says the squad is dead. Sets stage 1 |
| II, Partners | 1 `partners` | 10-18 | Customs, Woods, Interchange | The ambush, the photo, the cigarette packs. Sets stage 2 |
| III, Trust | 2 `trust` | 20-28 | Woods, Shoreline, Reserve | Dmitri. Sets stage 3 |
| IV, Anchor | 3 `anchor` | 30-40 | Reserve, Lighthouse, Woods | She writes Dmitri's name and the player lays it with the others. Sets stage 4, `rest` |

Why these levels: her own loyalty levels need player level 10, 20 and 30 (`trader/base.json`), and
stock traders reach loyalty 2 at 13-20, 3 at 22-32 and 4 at 33-42. The flea market opens at 15.
Each act starts where the player is getting a new tier of everything else.

## Decided (2026-10-07)

Agreed with the user. Acts I and II are written to it; the rest is to be written towards it.

- **The squad was four people: Rhea and three others.** Sergeant Marcus Woods, the team leader,
  who gave her the callsign; Tobias "Okie" Okafor, who made the coffee; and Dmitri, the private.
  The three she pulled to cover were all of them. Two cigarette packs carry names (WOODS,
  OKAFOR); the third is blank, because she has never been able to write Dmitri's.
- **They died on Woods.** Ordered to the temporary USEC camp there when the contracts collapsed,
  they were hit on the track under the mountain, a kilometre short of it. She dragged them into
  the mouth of the bunker under the mountain and left them there, alive, on Marcus's order.
- **The dispatcher is Victor, callsign Tower.** He ran routes, pickups and resupply for the USEC
  teams. Warm, talkative, haggles, likes the player. She pays him in Strike cigarettes.
- **The truth**: the squad's route was sold and their resupply cache was emptied beforehand, by
  Victor. See Act IV. Planted so far: the cache was "stocked, checked, signed for" in dispatch's
  log and empty when she reached it; she puts that down to looters.
- **She stays in the bunker until the end of Act II.** The leg needs that long. The scene that
  ends Act II records the unlock `runs` in the save, and from then on she goes out on runs of her
  own, off screen. (Since Phase 3 of the
  road she also comes along in raids; to Woods only at the player's side and only after Last Rites, and to the bunker's
  door only after the ending, in `place-woods`.)
- **The hideout is in the city, in the blocks between Ground Zero and the Streets of Tarkov**
  (2026-10-10; before that the card said "on the outskirts").
- **Her range grows** (2026-10-10). Her first runs are in that neighbourhood. As she comes home from
  more of them she goes further: Ground Zero, the Streets, Customs, Interchange, Factory. Asked to go
  to Woods she refuses and closes the subject. Shoreline, Reserve and Lighthouse are closed to her
  until the acts that are about them open them: Shoreline and Reserve in Act III (built),
  Lighthouse in Act IV. The feature is described under "Loot runs" in
  `CLAUDE.md`; its rules and her lines are in `Server/Characters/rhea/runs.json`.

## How it is paced

- Every main quest needs a player level and the main quest before it. Both are ordinary start
  conditions, the same as stock quests. `python3 tools/story.py chain` prints the result.
- Side quests need a level and only the first quest, so they never block the story.
- A stage changes when the last scene of an act has been played to its end (`effects.stage` in
  the scene file), not when the quest is handed in. The player always sees the scene before any
  free chat at the new stage.
- The AI is told only about quests that are open to the player. It learns what happened in a
  scene from the quest's `done` text and from flags, so write `done` as the summary of the scene.

## Rules for writing it

- A reveal belongs to the scene that ends its act. Earlier scenes can point at it (a pause, a
  subject closed) but never say it.
- Hideout scenes and side-quest scenes can play at any stage. Write them about the place or the
  thing, in her constant voice, with nothing that depends on how close the two of them are.
- A scene may not state what the player's hideout looks like beyond the area it is about, and it
  describes that area at one level, as the game shows it (`python3 tools/story.py hideout`).
- The player decides nothing factual in a reply. Replies are attitudes; she supplies the facts.
- A place in a quest is a spot the user has shown: they mark a zone with the WTT tool and send a
  screenshot, and the text is written to fit what is there. Zones the game already has are listed
  at the end, but two of the five used were not where their description said, and four of five
  places looked nothing like the text first written for them.

## Act I, Rescued (built)

She met the player in a Scav ambush outside the gate of Ground Zero, on the day it blew up, and is living in the
bunker they opened together with a bullet hole in her thigh. She is benched and hates it, and hates owing them more. The jobs are about making the place
hold and about her leg, and each one makes her accept a little more help than she wants to. The
first two ask for things a new character already has in their stash.

| # | Lvl | Quest | What the player does | Scene |
|---|---|---|---|---|
| 1 | 1 | Field Dressing | Hand over 2 aseptic bandages, 1 Analgin (from the starting stash) | She redresses the leg; lets slip "half my squad" |
| 2 | 2 | Boil Order | Hand over 2 water, 2 large Tushonka (from the starting stash) | First shared meal. She sets out four mess tins before she catches herself. She moves food to their side and asks what they were before |
| 3 | 2 | Clean Hands | Find in raid: 1 saline, 2 syringes | The wound has closed badly. She talks them through flushing it: the first time she is the patient. Feverish, she calls the player Okie |
| 4 | 6 | Dead Weight | Ground Zero: the dead USEC team at the TerraGroup parking lot | She did not send them for kit. She was a few streets away and heard that team on the radio. "Same patch, different team" |
| 5 | 8 | Weight Bearing | Customs: the paramedic's car; hand over an aluminium splint | She walks to the door and back. "I had a squad. They're dead. I walked away. The day you found me, it was eight days old." **Stage 1** |

Side quests: **For the Inventory** (lvl 3, 3 Analgin found in raid; unlocks ibuprofen in her stock;
no scene) and **Cold Coffee** (lvl 5, a can of Majaica; short scene).

Hideout scenes follow the hideout, not the acts: see "Hideout scenes" below.

Set up for later: her contacts (the ibuprofen, the IFAK she pays with in Dead Weight), a USEC team
she heard die on the net, the unopened cigarette pack in her vest, wanting to see the other side of
the door.

## Act II, Partners (built)

The leg is good enough to stand on, not to run on. She is inside for the whole act: she rebuilds
her trade line through Victor, and sends the player to places that matter to her without saying
why. The act ends with her fit to go out, and with the reason she has been putting it off.

| # | Lvl | Quest | What the player does | Scene |
|---|---|---|---|---|
| 6 | 10 | Old Numbers | Hand over 2 Strike, 2 AA batteries | She raises Victor on the radio. She keeps one pack of Strike, unopened. Unlocks Salewa |
| 7 | 12 | Rally Point | Woods: the temporary USEC camp | She has drawn the camp from memory and has never been there. It was the rally point |
| 8 | 14 | Chain of Custody | Find in raid: 2 piles of meds, 1 medical tools | Coffee and the tambourines story. Why a medic. Unlocks CMS |
| 9 | 16 | Range of Motion | Hand over a Bank Robber rig, 2 STANAG magazines | She kits up, opens the door, cannot go. "I had three people behind me" |
| 10 | 18 | Roll Call | Woods: the bunker under the mountain | The photograph, the names, the ambush, the empty cache, the packs, the blank one. **Stage 2**, unlocks `runs` and Golden Star |

Side quest: **Dead Air** (lvl 13, after Old Numbers; 2 rechargeable batteries found in raid; Victor
talks to the player directly; unlocks aluminium splints).

Offers a quest unlocks are at loyalty level 1 on purpose: the quest is the gate, so what she
promises in a scene is always on the shelf afterwards.

Set up for later: Victor is likeable and the player may have been friendly with him
(`friendly_with_victor`); "paperwork is never wrong, it's describing a different world"; the cache
dispatch had logged as stocked; she never saw who fired; the three were alive when she left.

## Hideout scenes (built)

One short scene for a level of an area, played when the area reaches that level, at any stage.
Level 1 of most areas is improvised and the real thing arrives at level 2, so the first scene is
about making do and the second about what changed.

| Area | Level 1 | Level 2 | Level 3 |
|---|---|---|---|
| Medstation | Boxes on pallets, labelled. She works on the floor | A table, a chair, a drip stand. The only clean surface | no scene |
| Heating | A barrel of firewood. Carbon monoxide rules | The potbelly stove. "Medical reasons" | no scene |
| Generator | It rattles; she listens to it like a chest. Fuel | no scene | no scene |
| Illumination | no scene (candles) | The bulbs come on. "It's worse than I thought" | no scene |
| Lavatory | A bucket and a litter box, run like a hospital | Running water, the greatest advance. The bucket is a war story | no scene |
| Rest space | One mattress on pallets, shared in shifts | A real bed, a bedside table, a dead television | no scene |

Every area in her card has a line for each of its three levels, so the AI describes the right
thing even where there is no scene. Not written: level 3 scenes, and any scene for the water
collector, nutrition unit, vents, security or workbench.

## Act III, Trust (built)

Laying them to rest, and finding out it was done to them. She goes out now, further each time,
but not to Woods: the leg would hold and she will not. Each quest sends the player somewhere she
cannot make herself go, and each one comes back with a document that she reads.

| # | Lvl | Quest | What the player does | Scene |
|---|---|---|---|---|
| 11 | 20 | Last Rites | Woods: leave the WOODS pack, the OKAFOR pack and a length of fleece with the squad inside the bunker under the mountain (our own zone `rhea_tarp`) | The packs are down and the three of them are covered. The cache was not just empty, it was clean |
| 12 | 22 | Carbon Copy | Shoreline, the resort: find the billet (room 220, east wing), pick up Marcus's duplicate book there and hand it over, open her aid post (room 218, west wing; our own zone `rhea_post`) with the key she sends | Marcus's duplicate book. Cache full on Tuesday; route changed Wednesday night "per Tower". Opens Shoreline for her runs. Unlocks AFAK |
| 13 | 24 | Empty Cache | Woods: the dead courier crew by their burnt-out car (`Lost_caravan`); the lot numbers come from their job sheet | The lot numbers match. The cache was collected by USEC logistics. "I was run out" |
| 14 | 26 | After Action | Reserve: find the signals office in the underground command bunker (our own zone `rhea_logs`), pick up the signals log from a desk there and hand it over | The Russian signals logs. Three transmissions from the dispatch desk in fifty minutes; the third sold them. Opens Reserve for her runs. Unlocks Surv12 |
| 15 | 28 | The Name She Doesn't Write | Shoreline: the fisherman's house in the abandoned village in the swamp, a log cabin with its roof fallen in (`huntsman_024_2`) | Dmitri Orlov. The triage she did not do. "I said yes." She says his name and does not write it. **Stage 3** |

Side quest: **Next of Kin** (lvl 23, after Carbon Copy; 2 printer paper; she writes to Okie's
mother and Marcus's wife and gives the letters to Victor; unlocks morphine).

The two packs are real items of hers (`trader/items.json`). They arrive by messenger when Last
Rites is accepted, and if a raid ends without one she sends it again: "I've got the pen and I've
got the names." Her key to room 218 arrives the same way with Carbon Copy and is replaced the same
way (the `lent` list in `card.json`). Marcus's book is a quest item of hers, lying on the crate by
the window in room 220.

What those two places really are, from the user playing them on 2026-10-11:
- **The bunker under the mountain is the marked cultist bunker.** Cultist writing and graffiti on
  the walls, a cultist circle, and two bodies: one under a tarp, one dead BEAR PMC. Her text says
  so before the player goes: it was bare concrete when she left, the cultists took those hills
  afterwards, and anybody else lying in there came later.
- **All three of the squad are under the tarp** (decided by the user). Nobody counts
  what is left. She never covered them, because they were still breathing when she left; the
  player brings the fleece and does it, so her scene can open on "you covered them".
- **What lies there now (2026-10-15, the user's idea):** the map's own cloth in the bunker covers a
  single body. The mod swaps it, in every Woods raid, for the wider bloodstained cloth with two shapes
  under it that the map has by the burnt-out car of the logistics crew (`Lost_caravan`). The user saw
  that cloth while playing "Empty Cache" and wanted it for the squad. It reads better as three
  people under one tarp. No text names or describes the cloth, so the scenes stand as written; the
  same model still lies at the car as well.
- **The billet is room 220**, second floor, east wing: portable generators, jerry cans, a fuel
  drum, a TerraGroup crate by the window, a balcony shared with room 219. **Her aid post is room
  218**, west wing, a locked room. From the user's screenshots (2026-10-12) it has no generator:
  a table and chair by the window with a laptop on it, two white steel cabinets, TerraGroup crates
  and boxes, a table with two camp stoves, water-cooler bottles, a tiled bathroom stacked with
  boxed survey meters, and a balcony shared with the room next door (TerraGroup crates, a long
  weapon case, a television). In the game 218 is a strong loot room (rare spawns, keycards,
  weapons, food) and the room next door spawns meds. Her text: she picked 218 for the cabinets and
  the lock, next door took the overflow, and TerraGroup stacked its crates in with her stock.
  Nothing was in a basement; the
  first version of the text said so and was wrong.

How the facts reach her without the player supplying any: each objective says what the player did
("note the lot numbers", "find the signals logs"), and the scene opens with her already reading
what they brought. The replies stay attitudes.

Set up for Act IV:
- Three transmissions from one transmitter on the Wednesday night. One operator of four. She has
  not let herself conclude it was Victor; the player may have said so (`named_victor`).
- She has told nobody on the radio. Victor does not know she knows anything.
- Victor volunteered where the dressings came from, and is carrying her letters to the families
  (if the side quest was done). Whether he sent them is open.
- The logistics crew that emptied the cache died the same week, beside their car, and the car was
  burned. In the game the place is a burnt-out SUV by a gate, bodies on the ground and under
  tarps, no load. Who killed them and who burned the car is open. So is Victor's account of the
  dressings: he says a Scav stripped them from that wreck, which is hard to square with a car
  that burned. She has not remarked on it.
- Who fired on the squad is unknown: someone who was told in Russian on a civilian band.
- "There are other weeks in that bunker, and other nets": she goes to Reserve on her own runs now.
- Dmitri's pack goes where the other two went: with the squad, at `rhea_tarp`.
- She has said the order of things: find who sat at the desk, then write his name.

## Act IV, Anchor (built)

Decided by the user on 2026-10-12:
- **Victor was told to.** The order came from above him and he was the calm voice that passed it
  on. The company that gave it is gone. He is guilty of obeying and of keeping quiet about it.
- **She cuts him off.** She makes him say the names on the open net and never answers him again.
  Her stock then comes from a new source found during the act, an ex-USEC at Lighthouse.
- **Places and items, plus some kill objectives.**
- **A fifth stage for after the ending**, "at rest".

Claude's choices, shown to the user in the plan and not objected to: the new contact is Hale,
callsign "Lantern", an ex-USEC signals sergeant who left the Rogues; the order comes from "the
contract office" with an authority code and no person's name; her squad was listed because of
what they saw at the resort and because Marcus kept carbons; **Victor reported her dead and kept
her off the books** (his first line to her was "I had you down as dead again"); the last pack
says ORLOV; whether he really sent her letters is left unsaid.

| # | Lvl | Quest | What the player does | Scene | State |
|---|---|---|---|---|---|
| 16 | 30 | Differential | Hand over an Electric motor, 2 Capacitors, a Bundle of wires | The tape. It was Victor | built |
| 17 | 32 | Deserters | Lighthouse: leave a pack of Strike at Hale's dead drop (`rhea_drop`); eliminate 8 Rogues | Hale on the radio: Tower read orders, the contract office at the water treatment plant wrote them. He becomes her supplier. Opens Lighthouse for her runs | built |
| 18 | 35 | Chain of Command | Lighthouse: find the contract office (`rhea_order`), take the order, hand it over | The order: her squad, the reason, Logistics Two "released after task", authority K-11 and no name; her own name on it; Victor obeyed, then hid her | built |
| 19 | 38 | Cause of Death | Leave her relay on the upstairs balcony of the same chalet (`rhea_relay`, the stone post of the railing, looking over the peninsula) | The confrontation on the open net. She cuts him off. She writes ORLOV on the blank pack at the end of this scene | built |
| 20 | 40 | Rook | Woods: leave the ORLOV pack at `rhea_tarp` | The grave, the hot coffee, the photograph on the shelf, her IFAK, staying, Seattle. **Stage 4** | built |

Side quest: **Standing Watch** (lvl 33, after Differential; eliminate 6 Raiders on Reserve), built.

How it differs from the first outline (2026-10-07), in case the old one is remembered: "it was
Victor" moved from quest 18 to quest 16 (the tape), so the act could spend three quests on why;
there is no rota (shipped text says nobody in the field ever knew it), his voice gives him away;
and the Rogues do not "know", one man who left them does.

## Left open on purpose, and choices that were Claude's

None of these is a gap to fill without asking the user.
- Never said in shipped text: who typed the order (an authority code, K-11, no name), who fired on
  the squad (told in Russian on a civilian band), who killed the logistics crew and burned their
  car, and whether Victor really sent her letters to the families.
- Victor's account of the dressings (a Scav stripped them from the wreck) sits oddly with a car
  that burned. She never remarks on it.
- Claude's choices, shipped and not objected to: Dmitri's surname Orlov, Seattle, Tacoma, the times
  of the three transmissions, Hale and his callsign Lantern, the authority code, the wording of the
  order, Victor's "soup", Marcus's "You owe me a coffee", the IFAK as the last reward, and the
  ending's last beat (she will go and see Seattle for Dmitri one day, and not alone).
- The relationship is close and physical in small ways (a hand, a shoulder) and nothing in shipped
  text says more than that. The user's own copy has a local addendum that is never shipped.
- The AI is given every finished quest's `done` text: about 4,650 words of prompt at the end, after
  the summaries of Acts I to III were shortened on 2026-10-12.

## Zones that exist and are worth using

Place objectives are checked by the game client against zones in the map. The table below is
zones the game already has (full list: every `VisitPlace`, `LeaveItemAtLocation` and `PlaceBeacon`
condition in the game's `templates/quests.json`).

A place the game has no zone for can be added as one of our own, through WTT-CommonLib (how is in
`CLAUDE.md`, "Places and things in the maps"). Ours so far:

| Map | Zone id | What it is |
|---|---|---|
| Woods | `rhea_tarp` | The squad under the tarp inside the bunker under the mountain (since 2026-10-15 the two-body cloth the mod lays there): leave an item (used: Last Rites, Rook) |
| Shoreline | `rhea_post` | Just inside the door of room 218, west wing of the resort: visit (used: Carbon Copy) |
| Lighthouse | `rhea_drop` | The white cabinet by the stairs in the old ops room of the Grand Chalet: leave an item (used: Deserters) |
| Lighthouse | `rhea_relay` | The stone post of the balcony railing, upstairs at the Grand Chalet, looking over the peninsula, the sea, the bridge and the city: leave an item (used: Cause of Death) |
| Lighthouse | `rhea_order` | The contract office in the north building of the water treatment plant: visit (used: Chain of Command). The order, a quest item, lies on the chair by the desk |
| Reserve | `rhea_logs` | An office in the underground bunker (the one D-2 belongs to), picked by the user: tiled floor, dark wood panelling, desks with monitors and phones, a wall map, a civil defence poster, a notice board, a filing cabinet, a printer. The zone is a strip 7.5 m long from where the user marked it to the desk with the log (used: After Action) |

Things placed in a map: Marcus's duplicate book, on the TerraGroup crate by the window of room 220
in the Shoreline resort (Carbon Copy); the signals intercept log (the game's "Military documents
#1" model), on a desk beside a printer in that Reserve office (After Action).

| Map | Zone id | What it is |
|---|---|---|
| Ground Zero | `Sandbox_5_DeadGroup_exploration` | Dead USEC group, TerraGroup parking lot (used: Dead Weight) |
| Ground Zero | `Sandbox_1_MedicalArea_exploration` | Emercom station |
| Customs | `vaz_feld` | Paramedic's car (used: Weight Bearing) |
| Customs | `dead_posylni` | A messenger's body |
| Woods | `pr_scout_base` | Temporary USEC camp (used: Rally Point) |
| Woods | `pr_scout_col` | A missing convoy |
| Woods | `Lost_caravan` | Missing courier crew: a burnt-out SUV by a gate, bodies, no cargo (used: Empty Cache) |
| Woods | `huntsman_005_1`, `huntsman_005_2` | Bunkers ZB-016 and ZB-014 (leave an item) |
| Woods | `Bunker_enter` | Bunker under the mountain (used: Roll Call) |
| Woods | `Pack_of_cartridges_1`, `_2`, `_3` | Three spots inside that bunker (leave an item). Not used any more: Last Rites first used 1 and 2, then moved to `rhea_tarp` |
| Shoreline | `ter_023_area_1_1`, `_2_1`, `_3_1` | Groups sent to the health resort, the cottages, the pier |
| Shoreline | `place_peacemaker_008_4_N1`, `_N2` | Generators in the resort. `_N1` is east wing room 220 (used: Carbon Copy). `_N2` is somewhere in the west wing but **not** in room 218: the user walked all over 218 and it never ticked, so it is not used |
| Shoreline | `huntsman_024_1`, `_2`, `_3` | Chairman's, fisherman's and priest's houses in the abandoned village in the swamp (`_2` used: The Name She Doesn't Write; it works, and is a collapsed log cabin) |
| Reserve | `tar_event_1_1_exp1`, `exp3`, `exp4` | From an old event quest: command bunker offices, medical building commander's office, school offices. **`exp1` is unusable**: the user's map showed its marker outside the map area and they could not find it. Treat the other two as suspect |
| Lighthouse | `meh_42_radio_area_mark_2` | Abandoned USEC cottage (place a marker) |
| Lighthouse | `qlight_extension_prapor1_exploration1`-`3` | Roofs of the water treatment plant |
| Lighthouse | `qlight_find_crushed_heli` | Crashed helicopter |

## Place scenes (Phase 3, batch 3): what the places look like

They play in the raid at their spots once those are marked, until then in her chat between raids, the first time the two
of them are at the place (`arrive` trigger). Written
from the user's screenshots; no weather or season in the text (the pictures were taken in winter).

Each spot has a `way`: what she says when the player asks "Where to?". She only describes what she has seen herself, or
reminds the player that they have been there on one of her quests (she has never seen the paramedics' car on Customs).

- **Shoreline, the resort** (`place-resort`, read with the user 2026-12-24). A gate and concrete blocks with razor
  wire, then a parked helicopter with «Дикие места» ("Wild places") painted on its nose. The main entrance is brick
  with ЛАЗУРНЫЙ БЕРЕГ ("Azure Coast") in blue letters under a sailing boat, and ВАЛИТЕ НАХЕР ("get the fuck out") in
  white paint under it; boxes, a table and a sun chair by the doors. The wings go off to either side with balconies,
  each with its own entrance. Outside them is a park: paved paths, benches, wooden pavilions with railings, a fenced
  court; from the upper floor the sea shows over the trees. New facts: she uses the west door for stores, the salute to
  the sign on their first day, Okie's sea view off the balcony with her holding his belt, the pavilion as their mess
  hall, the fish that was made a corporal and outranked "the kid" for nine days.
- **Shoreline, Dmitri's village** (`place-dmitri`, read with the user 2026-12-24). In the swamp, past telegraph poles and
  broken fences: a footbridge of logs and loose boards over the water, then log houses along one lane with a wooden
  church at the end (the user calls it the sunken church) and a pylon behind it. His father's house is a log cabin with the front
  roof standing and the back caved in, three windows at the front, a fishing net over a pole beside it, a tipped table
  and chair, and iron bed frames inside; a yellowish house stands further off. New facts: the one board you don't stand on
  (she finds it), the bed under the window, the knot she tied that he kept "for the museum", the dinner his father was
  going to cook with Marcus in a tie, and that she mended the net with her suture kit. Her hand goes to her cap; that he
  gave it to her is never said.
- **Woods, the bunker under the mountain** (`place-woods`, read with the user 2026-12-24; after Rook, stage 4). No proper
  path, only faint trails. The trail from the south bends round a slope, hill on one side and trees falling away on the
  other. The entrance is a concrete arch in the rock, facing a dense treeline. Open rocks on top of the bunker overlook
  the treeline and the entrance; a trail reaches them from behind. The USEC camp is far to the west; a road by the water
  goes round to it (the river road). How they were hit, on that ground (the user's version): crossing the rocks on top,
  shot from the treeline below, then down the side, round the rock and in at the door. New facts: the order they walked
  in (Marcus, Okie, Rhea, Dmitri), Marcus's coffees, Dmitri's bears, and why she wasn't touched: she dropped beside
  Marcus to treat him, from the trees that looked like four down, they had been told four, and they left. She stops at the
  door, tells Dmitri "Yes", and introduces {{user}}. She takes her cap off there; who gave it to her is still never said.
- **Reserve, the roof of the White Pawn building** (`place-reserve`, read with the user 2026-12-24; after Cause of Death,
  stage 3, because she uses the open net). A flat roof with a low brick parapet, a tall antenna mast on guy wires, a
  satellite dish on a tripod with sandbags beside it, brick huts and liquid tanks. It looks over the tarmac with the big
  helicopter and parked trucks, barracks to both sides, the mountains and the cable bridge; behind it is a wooded hill
  with the broken radar dome. New facts: Okie's report was always the same ("Sunny, twenty-two degrees, light wind off
  the sea"); the log has it on the Tuesday and the Wednesday, with "It is raining" in the margin, and "No weather today"
  on the Thursday they died; she carries that page. She reads the report out on the listeners' own frequency and
  somebody keys twice. **Who it was is never said.**
- **Lighthouse, the balcony of the Grand Chalet** (`place-lighthouse`, read with the user 2026-12-24; after Cause of Death,
  stage 3). A big chalet of stone and dark timber with "USEC" on the gable. The balcony has a wooden rail with one stone
  post in it, where the relay stood; a door joins it to the living room (fireplace, boar's head, an electric guitar on a
  trunk). The view: trees and rocks falling away to the sea, the cable bridge with its cables hanging, the city small
  behind it; below, a drained pool with crates in it. New facts: Hale's man took the relay down again; the balcony was
  page one of the brochure she was shown when she signed up at twenty-two ("soon"); she catches herself looking for the
  bunker in the city, the way in instead of the way out, and calls it a navigation thing.
- **Customs, the paramedics' car** (`place-customs`, read with the user 2026-12-25; after Weight Bearing, stage 1). By the
  military checkpoint: a dark blue Lada hatchback, bonnet up, back wide open and emptied, the same car the quest sent the
  player to. Behind it a two-storey brick guard building with a flat railed roof one floor up, a mast beside it. From the
  roof the road runs past the works and two tall chimneys, trees on the other side, the city small at the end. New facts:
  she had pictured a van; she leaves a new splint in the back with a thank-you in Russian taped to it (whether hers came
  from that car is left open, the quest took one from anywhere); in the first week she had the bunker measured in steps
  (the water four, the door seven).
- **Interchange, the ADIK shop** (`place-interchange`, read with the user 2026-12-25; after Roll Call, stage 2). A sports shop
  turned into storage and a makeshift clinic: boxes and crates to the ceiling, drums, a rack of weights, a big "impossible
  is nothing" sign; behind hung tarps, camp beds, blue folding screens and a heater; a clothes rail with a few tracksuit
  tops left (dark blue with bright green edges, pale blue), shoes on a shelf. KIBA is across the corridor, about 25 m off.
  New facts: the squad came to the mall on leave; she tried the black jacket with white stripes on four times and never
  bought it, Marcus holding her rifle each time; the girl on the till, about nineteen, put it by for her with a slip in
  Russian, "for the blonde soldier. Next leave."; the slip is in the lining of her vest now. What became of the girl, and
  who ran the clinic, is never said. She has the jacket from then on and wears it (see "outfits" in `card.json`). The
  furniture store (IDEA) was looked at and dropped: the user found its showroom dirty and broken.
- **Interchange, KIBA Arms** (`place-kiba` and the side quest "Window Shopping", read with the user 2026-12-26; level 28, after
  Parts Bin; the scene plays only while the quest runs). From the user's screenshots: a lion sign "KIBA ARMS INTERNATIONAL" over
  a white steel door, two windows behind mesh, a barred grate inside the door; a plank floor with old newspapers, brick walls,
  Russian flags, a mounted deer head, a slat wall with a rifle or two left, empty glass cases, a till on a white counter,
  TerraGroup crates on a pallet, a mannequin with a helmet, a caged area at the back with paper targets. The bag lies on the
  last glass case, nearest the window. New facts: Marcus never let her in ("he said I'd come out broke"); she wanted the little
  prism scope; nobody ever broke the bag's seal; the armband at the bottom was the shop's first aider's, never worn, and
  she ties it on the player.

## By the fire (Phase 3, batch 4, read with the user 2026-12-26)

Camp only, in person, each once per save. New facts: she whistles with two fingers, very loud (Marcus was jealous of it); alone,
she talked to her boots, and stopped about a week after moving in; on a raid she counts the bandages until she hears the door
stick; she fears stairwells, dogs that don't bark, and not hearing that door; on the day they met she expected to be dropped; she
was the best at Tetriz in "a small barracks" and signs scores ROK; Dmitri let her suck at a condensed milk tin with one hole for
ten minutes while the truck watched (stage 3); she keeps the Alyonka wrapper in her pocket; the rest of the moonshine is in a
saline bottle marked FOR WOUNDS, AND BIRTHDAYS.
At stage 4 she takes the player's hand first and says she is glad it was them and that she is happy. Nobody says what the two of
them are: it has to read right for a player who later says no.

## The hideout when it is finished (the user's screenshots, 2026-12-26)

**From about Act IV on, picture this, not the bunker of the first weeks**: by level 40 most players have built nearly everything.
A candle, a cot or a crate for a table is wrong then, unless she chose it (she turned the lights off). What a scene needs from a
room goes in its trigger, so it only plays once that room is built.

- **One big open room**, concrete, low ceiling with pipes and ducts, fluorescent tubes, red bar heaters high on the walls. The
  areas are corners of it, not rooms. It bends in an L round the corner with the bitcoin farm (a rack of fans, green light).
- **The way in**: rubble room upstairs (two dusty red armchairs, a bookcase, a bench, graffiti; the Cultist Circle goes here),
  stairs down, a steel door with red levers, then a small entrance hall: coat hooks with jackets, a bench, a doormat, a screen
  that shows the stairs, the Scav case with a laptop on it, a barred gate.
- **Kitchen**: a tall fridge with pictures stuck on it, a wooden table with **one** chair, electric kettle, microwave, a stove with an
  oven and a hood, a sink, an enamel kettle, shelves with a lamp under them, a towel on a hook. A camouflage net at one end.
- **Medstation**: an L-shaped desk with a microscope, scales, a lamp; a swivel chair, a drip stand, a wash basin, a skeleton chart
  and first aid posters. Only a camouflage net and a cabinet stand between it and the sofa.
- **Rest space**: a tan buttoned leather corner sofa, a red patterned rug, the TV and console (the games are on the TV table), a
  stereo and books on the shelf above, antlers, a reading lamp that lights the wall. **One narrow bed** at the end of the sofa. A football
  under it. Next to it the **library**: a tall bookshelf with a bronze horse, two small cacti and picture frames, a leather tub
  chair, a floor lamp.
- **Heating**: a potbelly stove with a pot on top, a stack of split firewood, a chair, spare mattresses on a shelf. A few steps from the sofa.
- **Lavatory**: a wash basin with a mirror, a shower in a lit niche with a curtain, hot water, a blue cabin toilet.
- **Workbench** (tool cabinet, swivel chair, lamp) and **intelligence center** (monitors, a map, a whiteboard, a green radio set with a
  headset on its own cabinet) side by side; the **shooting range** beyond them, with yellow targets.
- Through a hole in the wall: lockers, the **gym** (punch bag, benches, blue mats, a stereo) and the hall of fame (a carpet on the wall,
  an armchair, an empty bookcase).
- Not in the screenshots: the built Cultist Circle, gear rack and weapon rack. **Don't write about** the Christmas tree and lights (an
  event), or the colour of walls, floor and ceiling (the player picks them).

## After the ending: the two of them (Phase 4, 2026-12-26)

Five small quests at level 40 after "Rook", then the player chooses. Read with the user: the outline and the choice scene.

- **Two Plates**: the Tushonka pie; a candle, though the lights work, and gauze for napkins; she sits with her back to the door
  and doesn't notice. (She doesn't say where the cook book is from: "By the Clock" may not have been done.)
- **The Back of My Head**: the braid she can't see. She doesn't let people stand behind her, and has stopped checking on the player.
- **Slow Song**: Hale plays records on a dead frequency on Tuesday nights; nobody had ever answered. Her leg has been fine for months.
- **Spare**: two tags, "MERCER, R.", a number and a blood group (never say which). On paper she has been dead since before the player met her. The player has the
  spare; she wears the other, with one of the player's if they gave it. "I've got a system for bad days, and you're not in it."
- **Blank**: she had tried to write the player's name on a pack, in case, and couldn't. She says it first: "I'm in love with you. I'm
  sure. I checked it twice." She opens the new pack; the old blank one she keeps (after a no and a later yes, she gives it to the player).
- **Yes** is stage 5, `together`. **"Not like that"** changes nothing between them but that it has been said: she takes it with dignity
  and never raises it. Anything written for stage 4 has to read right after a no.

The evenings at home (a button, each once; read with the user) and what they established:

- From stage 4: **The Corner** (Marcus taught her chess on a ration box; she had never won until now), **Player Two** (she plays the
  console as the medic), **Shadows** (her rook is a duck; she does both voices).
- From stage 5: **Door Side** (she says it plainly: "I'd like to sleep next to you"; she has the door side of the bed), **Dumplings**
  (folded like field dressings; giving the better half away is "my move"), **Tourniquet** (their one quarrel, ten minutes long),
  **Requests** (Hale speaks before a record for the first time: "For whoever presses twice."), **Inventory** (their scars),
  **Sweetheart** (she says it, denies it, and says it again asleep).

Two quests as a couple: **One Blanket** (two blankets sewn into one) and **Two Tickets** (the route to Seattle for Dmitri, with a dotted
line back, and both their names written in the corner: the name she couldn't write on a pack, "That's what it's for").

On the road as a couple (stage 5, each once; read with the user 2026-12-27 and 2027-01-01), and what they established:

- **My turn**: the player carried her four streets the day they met, and she has been keeping count (three to go, or five).
- **The locks**: a carabiner with two letters scratched into it hangs on a footbridge between Oleg and Sveta.
- **One left**: an old photographer's last picture. Of both: she keeps it inside her vest, where the squad's photograph was. Of her alone:
  the player has it (a real item, **Photograph of Rhea**), halfway through "absolutely not", with EVIDENCE on the envelope in her small square capitals.
- **The bad shot**: a boy of about sixteen who pulls left. **Nobody on watch**: she slept in the open without dreaming; Hale never hears about the fox.
- By the fire: she knew when the player came in with a bag of saline and she looked at them first (she took her temperature). Of the squad:
  Marcus would have shaken their hand for too long, Okie made them a coffee, Dmitri wanted to know who said it first. It was her.
- Turned down: "Two witnesses" (a street wedding, a clerk), too cartoonish. Keep the road grounded: no farcical strangers.

**The hideout by player level (the user's rule)**: below about 30, areas at level 1 or 2; from 30, level 2 or 3. She is on a cot and at a
crate only in the scenes of the first eight levels.
