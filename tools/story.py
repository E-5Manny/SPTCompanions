#!/usr/bin/env python3
"""Helpers for writing a story character's quests and scenes (no server needed).

    python3 tools/story.py check                      validate the character's story data
    python3 tools/story.py chain                      the quests in order: level, what they follow, map, scenes
    python3 tools/story.py id quest/second-opinion    stable id for a new trader, quest, objective, reward or offer
    python3 tools/story.py item salewa                look up game items: id, handbook price, type
    python3 tools/story.py hideout [MedStation]       what each hideout area is at every level, in the game's words,
                                                      next to what her card says and the scene for it
    python3 tools/story.py scaffold boil-order --name "Boil Order" --level 2 --after field-dressing \
        --handover 5448fee04bdc2dbc018b4567:2 --xp 1500 --standing 0.02 --reward 590c5f0d86f77413997acfab:1

`check` catches the mistakes that are easy to make by hand: a scene reply pointing at a node that
doesn't exist, a flag with no note, a quest without its texts or without an entry under "jobs", a
quest that follows one that doesn't exist.

`id` turns a label into the id to use in the trader files. The same label always gives the same
id, so pick a readable one and never rename it once a save has seen it. Labels used so far follow
this pattern: trader, quest/<slug>, quest/<slug>/<objective>, quest/<slug>/reward/<name>,
assort/<item tpl>.

`scaffold` adds a quest to trader/quests.json in the game's format, with ids made from the slug,
and puts placeholder texts in trader/locale.json ("TODO", which `check` reports until they are
written). Objectives: --handover tpl:count (any source), --find tpl:count (found in raid, then
handed over), --pickup tpl (a quest item of her own, picked up where it lies and handed over),
--visit zone (a place in a map), --leave zone:tpl (leave that item at a spot in a map), --kill
role:count (exUsec are the Rogues, pmcBot the Raiders; with --map the kills only count there). A
zone is one the game already has (see docs/story-bible.md) or one of ours from
Server/db/CustomQuestZones.
Rewards: --xp, --standing, --reward tpl:count, --unlock tpl (an offer in assort.json that only
appears once the quest is done). --give tpl:count sends the player items by messenger when the
quest is accepted. A tpl can be one of the character's own items from trader/items.json. It
prints the "jobs" entry to add to card.json by hand.

Things a quest can't be finished without (a pack to leave somewhere, a key to a door) go in the
"lent" list in card.json: quest, item, the objective it is for ("until") and her line. While that
objective is open she sends the item again whenever the player has none.

`hideout` is what to read before writing anything about a hideout area. Level 1 is usually the
crudest version of the thing (the level 1 Medstation is boxes on pallets, the level 1 Lavatory a
bucket), and her text for a level may only describe what the game shows at that level.

`item`, `hideout` and `scaffold` need the game folder (default /home/manny/Games/SPT5, or --game <folder>).
"""
import argparse
import hashlib
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent / "Server" / "Characters"
# Read by WTT-ServerCommonLib from the mod's folder: our own places and the quest items lying in the maps
PLACES = ROOT.parent / "db"
ZONE_TYPES = {"LeaveItemAtLocation": "placeitem", "VisitPlace": "visit"}
ZONE_MAPS = {"Sandbox": "groundzero", "bigmap": "customs", "Woods": "woods", "factory4_day": "factory", "Interchange": "interchange",
             "Shoreline": "shoreline", "RezervBase": "reserve", "Lighthouse": "lighthouse", "TarkovStreets": "streets"}
QUEST_TEXTS = ("name", "description", "startedMessageText", "successMessageText")
OTHER_TEXTS = ("failMessageText", "acceptPlayerMessage", "declinePlayerMessage", "completePlayerMessage", "note", "changeQuestMessageText")
ROUBLES = "5449016a4bdc2d6f028b456f"
MAPS = {
    "any": "any",
    "groundzero": "653e6760052c01c1c805532f",
    "customs": "56f40101d2720b2a4d8b45d6",
    "woods": "5704e3c2d2720bac5b8b4567",
    "factory": "55f2d3fd4bdc2d5f408b4567",
    "interchange": "5714dbc024597771384a510d",
    "shoreline": "5704e554d2720bac5b8b456e",
    "reserve": "5704e5fad2720bc05b8b4567",
    "lighthouse": "5704e4dad2720bb55b8b4567",
    "streets": "5714dc692459777137212e12",
}
# Map name in a raid, as a kill objective's Location condition wants it
RAID_NAMES = {"groundzero": "Sandbox", "customs": "bigmap", "woods": "Woods", "factory": "factory4_day", "interchange": "Interchange",
              "shoreline": "Shoreline", "reserve": "RezervBase", "lighthouse": "Lighthouse", "streets": "TarkovStreets"}
# Who a kill objective can be about: the game's bot role -> what her text calls them
KILL_ROLES = {"exUsec": "Rogues", "pmcBot": "Raiders"}
# Hideout areas a scene can be about (names and numbers from the server's HideoutAreas enum)
HIDEOUT_AREAS = {
    "Vents": 0, "Security": 1, "WaterCloset": 2, "Stash": 3, "Generator": 4, "Heating": 5, "WaterCollector": 6,
    "MedStation": 7, "Kitchen": 8, "RestSpace": 9, "Workbench": 10, "IntelligenceCenter": 11, "ShootingRange": 12,
    "Library": 13, "ScavCase": 14, "Illumination": 15, "PlaceOfFame": 16, "AirFilteringUnit": 17, "SolarPower": 18,
    "BoozeGenerator": 19, "BitcoinFarm": 20, "Gym": 23, "WeaponStand": 24,
    "EquipmentPresetsStand": 26,
}


def stable_id(character, label):
    return hashlib.sha1(f"spt-companions/{character}/{label}".encode()).hexdigest()[:24]


def load(path):
    return json.loads(path.read_text(encoding="utf-8")) if path.is_file() else None


def own_zones():
    """Our own places (Server/db/CustomQuestZones), by zone id."""
    zones = {}
    for path in sorted((PLACES / "CustomQuestZones").glob("*.json")):
        for zone in load(path) or []:
            zones[zone.get("ZoneId")] = zone
    return zones


def placed_items():
    """Item ids that lie in a map from the start of a raid (Server/db/CustomLootspawns), with the map's name."""
    placed = {}
    for path in sorted((PLACES / "CustomLootspawns").glob("*/*.json")):
        for map_name, spawns in (load(path) or {}).items():
            for spawn in spawns:
                for item in spawn.get("template", {}).get("Items", []):
                    placed[item.get("_tpl")] = map_name
    return placed


def check(character):
    folder = ROOT / character
    problems, notes = [], []
    card = load(folder / "card.json")
    if card is None:
        return [f"{folder}/card.json not found"], []

    for name in ("personality.md", "greeting.md"):
        if not (folder / name).is_file() and not card.get(name[:-3]):
            problems.append(f"{name} is missing")
    if len(card.get("stages", [])) == 0:
        problems.append("card.json has no stages")

    # --- trader
    trader = folder / "trader"
    base, assort = load(trader / "base.json"), load(trader / "assort.json")
    quests, locale = load(trader / "quests.json") or {}, load(trader / "locale.json") or {}
    if card.get("traderId"):
        if base is None or assort is None:
            problems.append("card.json has a traderId but trader/base.json or trader/assort.json is missing")
        else:
            if base.get("_id") != card["traderId"]:
                problems.append("traderId in card.json differs from _id in trader/base.json")
            offers = {i["_id"] for i in assort.get("items", []) if i.get("slotId") == "hideout"}
            for key in ("barter_scheme", "loyal_level_items"):
                missing = offers - set(assort.get(key, {}))
                extra = set(assort.get(key, {})) - offers
                if missing or extra:
                    problems.append(f"assort.json: {key} doesn't match the offers (missing {sorted(missing)}, extra {sorted(extra)})")
            for suffix in ("FullName", "FirstName", "Nickname", "Location", "Description"):
                if not locale.get(f"{card['traderId']} {suffix}"):
                    problems.append(f"locale.json: no text for the trader's {suffix}")
            notes.append(f"trader: {len(offers)} offers")

    own_items = load(trader / "items.json") or []
    for item in own_items:
        label = f"items.json '{item.get('name') or item.get('id')}'"
        if len(str(item.get("id", ""))) != 24 or len(str(item.get("copyOf", ""))) != 24:
            problems.append(f"{label}: id and copyOf must be item ids")
        if len(str(item.get("looksLike", "0" * 24))) != 24:
            problems.append(f"{label}: looksLike must be an item id")
        for text in ("name", "shortName", "description"):
            if not str(item.get(text, "")).strip():
                problems.append(f"{label}: no {text}")
    if len({i.get("id") for i in own_items}) != len(own_items):
        problems.append("items.json: two items share an id")
    finish = {c.get("id"): (q, c) for q in quests.values() for c in q.get("conditions", {}).get("AvailableForFinish", [])}

    # --- things lent for a quest, sent again when the player has none
    lent = card.get("lent", [])
    for entry in lent:
        label = f"card.json lent '{entry.get('item')}'"
        if entry.get("quest") not in quests:
            problems.append(f"{label}: its quest isn't in quests.json")
        elif finish.get(entry.get("until"), ({}, None))[0].get("_id") != entry["quest"]:
            problems.append(f"{label}: \"until\" must be the id of an objective of that quest")
        if len(str(entry.get("item", ""))) != 24:
            problems.append(f"{label}: item must be an item id")
        line = str(entry.get("line", ""))
        if not line.strip():
            problems.append(f"{label}: no line for her to send it with")
        elif "{{" in line or "*" in line:
            problems.append(f"{label}: her line goes to the messenger as it is: plain speech, no {{{{placeholders}}}} or *actions*")
    for _, condition in finish.values():
        if condition.get("conditionType") == "LeaveItemAtLocation":
            for tpl in condition.get("target", []):
                if tpl in {i.get("id") for i in own_items} and not any(e.get("item") == tpl and e.get("until") == condition["id"] for e in lent):
                    problems.append(f"objective {condition['id']} has one of her own items left somewhere, so it needs an entry under "
                                    f"\"lent\" in card.json: lost in a raid, the quest would be stuck")
    if lent:
        notes.append(f"lent: {len(lent)} item(s) she sends again while their quest needs them")

    # --- our own places in the maps, and the quest items lying in them
    zones, placed = own_zones(), placed_items()
    used_zones = set()
    for quest, condition in finish.values():
        places = [(condition.get("conditionType"), condition.get("zoneId"))] if condition.get("conditionType") == "LeaveItemAtLocation" else \
                 [(c.get("conditionType"), c.get("target")) for c in condition.get("counter", {}).get("conditions", []) if c.get("conditionType") == "VisitPlace"]
        for kind, zone_id in places:
            zone = zones.get(zone_id)
            if zone is None:
                continue
            used_zones.add(zone_id)
            if zone.get("ZoneType") != ZONE_TYPES[kind]:
                problems.append(f"quest {quest.get('QuestName')}: zone {zone_id} is a '{zone.get('ZoneType')}' zone, but the objective needs '{ZONE_TYPES[kind]}'")
            if MAPS.get(ZONE_MAPS.get(zone.get("ZoneLocation"))) != quest.get("location"):
                problems.append(f"quest {quest.get('QuestName')}: zone {zone_id} is on {zone.get('ZoneLocation')}, not on the quest's map")
    for zone_id, zone in zones.items():
        label = f"db/CustomQuestZones '{zone_id}'"
        if zone.get("ZoneLocation") not in ZONE_MAPS:
            problems.append(f"{label}: unknown ZoneLocation '{zone.get('ZoneLocation')}' (one of {', '.join(ZONE_MAPS)})")
        for part in ("Position", "Rotation", "Scale"):
            if any(not isinstance(zone.get(part, {}).get(axis), str) for axis in "XYZW"):
                problems.append(f"{label}: {part} needs X, Y, Z and W, each written as a string")
        if zone_id not in used_zones:
            problems.append(f"{label}: no quest uses it")
    for item in own_items:
        found = [c for _, c in finish.values() if c.get("conditionType") == "FindItem" and item.get("id") in c.get("target", [])]
        if item.get("questItem") and item.get("id") not in placed:
            problems.append(f"items.json '{item.get('name')}': a quest item has to lie somewhere; nothing in Server/db/CustomLootspawns places it")
        if item.get("questItem") and not found:
            problems.append(f"items.json '{item.get('name')}': a quest item that no quest has the player find")
        if found and not item.get("questItem"):
            problems.append(f"items.json '{item.get('name')}': a quest has it picked up in a raid, so it needs \"questItem\": true")
    for tpl in set(placed) - {i.get("id") for i in own_items}:
        problems.append(f"db/CustomLootspawns places item {tpl}, which isn't in trader/items.json")
    if zones or placed:
        notes.append(f"in the maps: {len(zones)} zone(s) ({', '.join(zones)}), {len(placed)} placed item(s)")
    if own_items:
        notes.append(f"own items: {len(own_items)} ({', '.join(i.get('name', '?') for i in own_items)})")

    quest_assort = load(trader / "questassort.json") or {}
    offer_ids = {i["_id"] for i in (assort or {}).get("items", [])}
    for status, unlocks in quest_assort.items():
        if status not in ("started", "success", "fail"):
            problems.append(f"questassort.json: unknown section '{status}' (use started, success, fail)")
        for offer, quest_id in unlocks.items():
            if offer not in offer_ids:
                problems.append(f"questassort.json: offer {offer} isn't in assort.json")
            if quest_id not in quests:
                problems.append(f"questassort.json: offer {offer} waits for a quest that isn't in quests.json")

    jobs = {j.get("questId"): j for j in card.get("jobs", [])}
    for quest_id, quest in quests.items():
        name = quest.get("QuestName", quest_id)
        if quest.get("_id") != quest_id:
            problems.append(f"quest {name}: the key and its _id differ")
        if card.get("traderId") and quest.get("traderId") != card["traderId"]:
            problems.append(f"quest {name}: traderId is not this character's trader")
        for text in QUEST_TEXTS:
            if not locale.get(f"{quest_id} {text}"):
                problems.append(f"quest {name}: locale.json has no '{text}'")
            elif "TODO" in locale[f"{quest_id} {text}"]:
                problems.append(f"quest {name}: '{text}' in locale.json is still a placeholder")
        for group in ("AvailableForStart", "AvailableForFinish", "Fail"):
            for condition in quest.get("conditions", {}).get(group, []):
                if group == "AvailableForFinish" and not locale.get(condition.get("id", "")):
                    problems.append(f"quest {name}: objective {condition.get('id')} has no text in locale.json")
                elif group == "AvailableForFinish" and "TODO" in locale[condition["id"]]:
                    problems.append(f"quest {name}: the text of objective {condition['id']} is still a placeholder")
        # A picture of her own ships under trader/images/; a 24-character name is one of the game's own
        picture = pathlib.PurePosixPath(quest.get("image") or "").name
        if picture and len(pathlib.PurePosixPath(picture).stem) != 24 and not (trader / "images" / picture).exists():
            problems.append(f"quest {name}: its image {quest.get('image')} isn't in trader/images/")
        level, after = start_conditions(quest)
        for earlier in after:
            if earlier not in quests:
                problems.append(f"quest {name}: follows a quest that isn't in quests.json ({earlier})")
            elif start_conditions(quests[earlier])[0] > level:
                problems.append(f"quest {name}: opens at level {level}, before the quest it follows ({quests[earlier].get('QuestName')})")
        for reward in quest.get("rewards", {}).get("Success", []):
            if reward.get("type") == "AssortmentUnlock":
                tpl = (reward.get("items") or [{}])[0].get("_tpl")
                offer = next((i["_id"] for i in (assort or {}).get("items", []) if i.get("_tpl") == tpl and i.get("slotId") == "hideout"), None)
                if offer is None:
                    problems.append(f"quest {name}: unlocks an item that isn't in assort.json ({tpl})")
                elif quest_assort.get("success", {}).get(offer) != quest_id:
                    problems.append(f"quest {name}: questassort.json doesn't tie offer {offer} to this quest")
        job = jobs.get(quest_id)
        if job is None:
            problems.append(f"quest {name}: no entry under \"jobs\" in card.json, so she won't know she asked for it")
        elif not job.get("brief") or not job.get("done"):
            problems.append(f"quest {name}: its job entry needs both \"brief\" and \"done\"")
        elif "stage" in job and (not isinstance(job["stage"], int) or not 0 < job["stage"] < len(card.get("stages", []))):
            problems.append(f"quest {name}: its job waits for stage {job['stage']}, which card.json doesn't have")
        elif "TODO" in job["brief"] + job["done"]:
            problems.append(f"quest {name}: its job entry is still a placeholder")
    for quest_id in set(jobs) - set(quests):
        problems.append(f"card.json jobs: {jobs[quest_id].get('name')} refers to a quest that isn't in quests.json")
    notes.append(f"quests: {len(quests)} ({', '.join(q.get('QuestName', '?') for q in quests.values())})")

    # --- hideout
    hideout_texts = card.get("hideout", {}).get("areas", {})
    for area, texts in hideout_texts.items():
        if area not in HIDEOUT_AREAS:
            problems.append(f"card.json hideout: unknown area '{area}'")
        for level in texts.get("levels", {}):
            if not level.isdigit() or int(level) < 1:
                problems.append(f"card.json hideout {area}: level '{level}' is not a level (use \"1\", \"2\", ...)")

    # --- scenes
    flag_notes = card.get("flagNotes", {})
    used_flags, scene_ids, granted = set(), set(), set()
    hideout_scenes, cat_scenes, scav_scenes, item_scenes = {}, [], 0, {}
    game_items = load(pathlib.Path(DEFAULT_GAME) / "SPT_Runtime" / "SPT_Data" / "database" / "templates" / "items.json")
    for path in sorted((folder / "scenes").glob("*.json")):
        scene = load(path)
        label = f"scene {path.name}"
        scene_ids.add(scene.get("id"))
        nodes = scene.get("nodes", {})
        if scene.get("start") not in nodes:
            problems.append(f"{label}: start node '{scene.get('start')}' doesn't exist")
        trigger = scene.get("trigger", {})
        if trigger.get("on") not in ("firstMeeting", "questCompleted", "hideoutArea", "cat", "catPetted", "scavRun", "fire", "item", "arrive", "ask", "evening", "low"):
            problems.append(f"{label}: unknown trigger '{trigger.get('on')}'")
        if trigger.get("on") in ("cat", "catPetted"):
            cat_scenes.append(trigger["on"])
            if not card.get("cat"):
                problems.append(f"{label}: triggers on the hideout cat, but card.json has no \"cat\"")
        if trigger.get("on") == "scavRun":
            scav_scenes += 1
        if trigger.get("on") == "fire":
            lo, hi = trigger.get("stage", 0), trigger.get("until", 99)
            if not isinstance(lo, int) or not isinstance(hi, int) or lo > hi:
                problems.append(f"{label}: a fire scene's 'stage' and 'until' should be whole numbers, lowest first")
            if scene.get("at"):
                problems.append(f"{label}: a fire scene plays in the evening it is asked for; it takes no 'at'")
        elif trigger.get("on") == "item":
            # By the fire, about a thing the player has: offered as its text, played once
            lo, hi = trigger.get("stage", 0), trigger.get("until", 99)
            if not isinstance(lo, int) or not isinstance(hi, int) or lo > hi:
                problems.append(f"{label}: an item scene's 'stage' and 'until' should be whole numbers, lowest first")
            if not trigger.get("items") or not str(trigger.get("text") or "").strip() or not isinstance(trigger.get("usedUp"), bool):
                problems.append(f"{label}: an item scene needs 'items', the 'text' the player picks, and 'usedUp' true or false")
            for tpl in trigger.get("items") or []:
                if game_items and tpl not in game_items:
                    problems.append(f"{label}: item '{tpl}' isn't in the game")
                if tpl in item_scenes:
                    problems.append(f"{label}: item '{tpl}' already has a scene ({item_scenes[tpl]})")
                item_scenes[tpl] = path.name
            if scene.get("at"):
                problems.append(f"{label}: an item scene plays when it is picked by the fire; it takes no 'at'")
        elif trigger.get("on") == "ask":
            # Brought up by the player at home while they hold the flag; an ending has to be able to take it away
            for key in ("flag", "label", "text"):
                if not str(trigger.get(key) or "").strip():
                    problems.append(f"{label}: an ask scene needs '{key}' (the flag held, what the button says, what the player says)")
            if trigger.get("flag") not in flag_notes:
                problems.append(f"{label}: waits for the flag '{trigger.get('flag')}', which has no sentence under flagNotes")
            if not any(trigger.get("flag") in (n.get("effects") or {}).get("forgets", []) for n in nodes.values()):
                problems.append(f"{label}: no ending forgets '{trigger.get('flag')}', so the button would never go away")
            if scene.get("at"):
                problems.append(f"{label}: an ask scene plays when the player brings it up; it takes no 'at'")
        elif trigger.get("on") == "arrive":
            # About a place, with her there: road.json's arrival or a raid's end brings them
            places = (load(folder / "travel.json") or {}).get("places") or {}
            if trigger.get("place") not in places:
                problems.append(f"{label}: place '{trigger.get('place')}' isn't in travel.json")
            lo, hi = trigger.get("stage", 0), trigger.get("until", 99)
            if not isinstance(lo, int) or not isinstance(hi, int) or lo > hi:
                problems.append(f"{label}: an arrive scene's 'stage' and 'until' should be whole numbers, lowest first")
            if trigger.get("after") and trigger["after"] not in {(load(p) or {}).get("id") for p in (folder / "scenes").glob("*.json")}:
                problems.append(f"{label}: after '{trigger['after']}' isn't a scene")
            if scene.get("at"):
                problems.append(f"{label}: an arrive scene plays when they get there; it takes no 'at'")
        elif trigger.get("on") == "evening":
            # At home in the evening, picked by the player: once per save, one an evening, some only once a room is built
            lo, hi = trigger.get("stage", 0), trigger.get("until", 99)
            if not isinstance(lo, int) or not isinstance(hi, int) or lo > hi:
                problems.append(f"{label}: an evening's 'stage' and 'until' should be whole numbers, lowest first")
            if not str(trigger.get("text") or "").strip():
                problems.append(f"{label}: an evening needs the 'text' the player starts it with")
            if ("area" in trigger) != ("level" in trigger) or trigger.get("area", "Kitchen") not in HIDEOUT_AREAS:
                problems.append(f"{label}: an evening that needs a room names a hideout 'area' and its 'level'")
            if scene.get("at"):
                problems.append(f"{label}: an evening plays when the player asks for it; it takes no 'at'")
        elif trigger.get("on") == "low":
            # A bad day at home: the chat bar says what she looks like, the player goes to her or doesn't
            lo, hi = trigger.get("stage", 0), trigger.get("until", 99)
            if not isinstance(lo, int) or not isinstance(hi, int) or lo > hi:
                problems.append(f"{label}: a bad day's 'stage' and 'until' should be whole numbers, lowest first")
            for key in ("line", "label", "text"):
                if not str(trigger.get(key) or "").strip():
                    problems.append(f"{label}: a bad day needs '{key}' (what she is doing, what the button says, what the player does)")
            if str(trigger.get("line") or "").endswith("."):
                problems.append(f"{label}: the bar puts the full stop after 'line' itself")
            if trigger.get("weekday", "monday") not in ("monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"):
                problems.append(f"{label}: weekday '{trigger.get('weekday')}' isn't a day")
            if trigger.get("after") and trigger["after"] not in {(load(p) or {}).get("id") for p in (folder / "scenes").glob("*.json")}:
                problems.append(f"{label}: after '{trigger['after']}' isn't a scene")
            if scene.get("at"):
                problems.append(f"{label}: a bad day plays when the player goes to her; it takes no 'at'")
        elif "stage" in trigger or "until" in trigger:
            problems.append(f"{label}: 'stage' and 'until' are only for fire, item, arrive, evening and low scenes")
        if trigger.get("on") != "arrive" and ("place" in trigger or ("after" in trigger and trigger.get("on") != "low")):
            problems.append(f"{label}: 'place' is only for arrive scenes, 'after' for arrive and low")
        # Spots in the map: an arrive scene whose every spot is marked is played in the raid, part by part
        spots = scene.get("spots") or {}
        if spots and trigger.get("on") != "arrive":
            problems.append(f"{label}: 'spots' are only for arrive scenes")
        named = {n.get("spot") for n in nodes.values() if n.get("spot")}
        for name in sorted(named - set(spots)):
            problems.append(f"{label}: a node is at the spot '{name}', which the scene's 'spots' doesn't have")
        for name in sorted(set(spots) - named):
            problems.append(f"{label}: no node is at the spot '{name}'")
        if spots and not nodes.get(scene.get("start"), {}).get("spot"):
            problems.append(f"{label}: has spots, but its first node names none")
        unmarked = []
        for name, spot in spots.items():
            at = [spot.get(k) for k in "xyz"]
            if not str(spot.get("label") or "").strip():
                problems.append(f"{label}: the spot '{name}' has no label")
            if not str(spot.get("way") or "").strip():
                problems.append(f"{label}: the spot '{name}' has no 'way' (what she says when the player asks her where it is)")
            if set(spot) - {"label", "way", "x", "y", "z", "radius"}:
                problems.append(f"{label}: the spot '{name}' has unknown keys")
            if any(v is not None and not isinstance(v, (int, float)) for v in at) or 0 < at.count(None) < 3:
                problems.append(f"{label}: the spot '{name}' needs x, y and z as numbers, or all three null until it is marked")
            elif None in at:
                unmarked.append(name)
            if not isinstance(spot.get("radius", 6), (int, float)) or not 1 <= spot.get("radius", 6) <= 40:
                problems.append(f"{label}: the spot '{name}' has a radius outside 1 to 40 m")
        if unmarked:
            notes.append(f"{label}: spot(s) not marked yet: {', '.join(unmarked)}; it plays in the menus until they are")
        if (trigger.get("on") == "questCompleted" or "quest" in trigger) and trigger.get("quest") not in quests:
            problems.append(f"{label}: its trigger names a quest that isn't in quests.json")
        if "quest" in trigger and trigger.get("on") not in ("questCompleted", "arrive"):
            problems.append(f"{label}: 'quest' is only for questCompleted and arrive scenes")
        if "at" in scene and scene["at"] not in DAY_PARTS:
            problems.append(f"{label}: 'at' must be a part of the day ({', '.join(DAY_PARTS)})")
        if trigger.get("on") == "hideoutArea" and trigger.get("area") not in HIDEOUT_AREAS:
            problems.append(f"{label}: unknown hideout area '{trigger.get('area')}'")
        elif trigger.get("on") == "hideoutArea":
            where = (trigger["area"], trigger.get("level", 1))
            if where in hideout_scenes:
                problems.append(f"{label}: {hideout_scenes[where]} is already the scene for {where[0]} level {where[1]}")
            hideout_scenes[where] = path.name
            # the AI is told the card's text for the level, so it has to exist next to what the scene showed
            if not hideout_texts.get(where[0], {}).get("levels", {}).get(str(where[1]), "").strip():
                problems.append(f"{label}: card.json has no hideout text for {where[0]} level {where[1]}")
        effects = scene.get("effects", {})
        endings = {node_id: node["effects"] for node_id, node in nodes.items() if node.get("effects")}
        for node_id in endings:
            if nodes[node_id].get("choices") or nodes[node_id].get("next"):
                problems.append(f"{label}: node '{node_id}' has effects, but the scene doesn't end there")
        for where in [effects, *endings.values()]:
            for key in where:
                if key not in ("stage", "unlocks", "forgets", "minutes", "rests"):
                    problems.append(f"{label}: unknown effect '{key}'")
            if not isinstance(where.get("minutes", 0), int) or not 0 <= where.get("minutes", 0) <= 240 or not isinstance(where.get("rests", False), bool):
                problems.append(f"{label}: 'minutes' is a whole number up to 240, and 'rests' true or false")
            for unlock in where.get("unlocks", []):
                if unlock not in card.get("unlocks", {}):
                    problems.append(f"{label}: unlocks '{unlock}', which isn't declared under \"unlocks\" in card.json")
            granted.update(where.get("unlocks", []))
            for flag in where.get("forgets", []):
                if flag not in flag_notes:
                    problems.append(f"{label}: forgets the flag '{flag}', which has no sentence under flagNotes")
            if "stage" in where and not 0 < where["stage"] < len(card.get("stages", [])):
                problems.append(f"{label}: sets stage {where['stage']}, which card.json doesn't have")

        voices = set()
        reachable, todo = set(), [scene.get("start")]
        while todo:
            node_id = todo.pop()
            if node_id in reachable or node_id not in nodes:
                continue
            reachable.add(node_id)
            node = nodes[node_id]
            todo += [c.get("next") for c in node.get("choices", []) if c.get("next")] + ([node["next"]] if node.get("next") else [])
        for node_id, node in nodes.items():
            if not node.get("text", "").strip():
                problems.append(f"{label}: node '{node_id}' has no text")
            for side, text in (node.get("bySide") or {}).items():
                if side not in ("bear", "usec") or not str(text or "").strip():
                    problems.append(f"{label}: node '{node_id}': 'bySide' takes a text for \"bear\" and \"usec\"")
            if node.get("choices") and node.get("next"):
                problems.append(f"{label}: node '{node_id}' has both choices and next; next is ignored")
            if len(node.get("choices", [])) == 1:
                problems.append(f"{label}: node '{node_id}' offers only one reply")
            for target in [c.get("next") for c in node.get("choices", [])] + [node.get("next")]:
                if target and target not in nodes:
                    problems.append(f"{label}: '{node_id}' points to a node '{target}' that doesn't exist")
            for choice in node.get("choices", []):
                used_flags.update(choice.get("flags", []))
                if re.search(r"\[\w", choice.get("text", "")):
                    problems.append(f"{label}: a reply in '{node_id}' has a voice marker; only her lines can")
            # "[Tower] ..." opens a paragraph someone else says; the chat gives it its own bubble
            for paragraph in node.get("text", "").split("\n\n"):
                marker = re.match(r"\[([^\]\n]+)\]", paragraph)
                if marker:
                    voices.add(marker.group(1).strip())
                if re.search(r"\[\w", paragraph[marker.end() if marker else 0:]):
                    problems.append(f"{label}: '{node_id}' has a voice marker that doesn't open a paragraph")
        for node_id in set(nodes) - reachable:
            problems.append(f"{label}: node '{node_id}' can never be reached")
        words = sum(len(n.get("text", "").split()) for n in nodes.values())
        notes.append(f"{label}: {len(nodes)} nodes, {words} words, trigger {trigger.get('on')}"
                     + (f", sets stage {effects['stage']}" if "stage" in effects else "")
                     + "".join(f", sets stage {e['stage']} when it ends on '{n}'" for n, e in endings.items() if "stage" in e)
                     + (f", unlocks {', '.join(effects['unlocks'])}" if effects.get("unlocks") else "")
                     + (f", voices {', '.join(sorted(voices))}" if voices else ""))

    for flag in sorted(used_flags - set(flag_notes)):
        problems.append(f"flag '{flag}' is set by a reply but has no sentence under flagNotes in card.json")
    for flag in sorted(set(flag_notes) - used_flags):
        problems.append(f"flagNotes has '{flag}', which no reply sets")
    for unlock in sorted(set(card.get("unlocks", {})) - granted):
        problems.append(f"card.json declares the unlock '{unlock}', which no scene grants")
    if len(scene_ids) != len(list((folder / "scenes").glob("*.json"))):
        problems.append("two scene files share the same id")

    for on in ("cat", "catPetted"):
        if cat_scenes.count(on) > 1:
            problems.append(f"two scenes trigger on '{on}'; the cat has one of each")
    if card.get("cat") is not None:
        check_cat(card["cat"], cat_scenes, problems)
    if scav_scenes > 1:
        problems.append("two scenes trigger on 'scavRun'; she meets the first of Fence's Scavs once")
    if card.get("scav") is not None:
        scav = card["scav"]
        for key in scav:
            if key not in ("about", "case"):
                problems.append(f"card.json scav: unknown key '{key}'")
        if not str(scav.get("about") or "").strip():
            problems.append("card.json scav: no 'about' (what the AI is told about the Scav runs)")
        if scav_scenes == 0:
            problems.append("card.json scav: no scene triggers on 'scavRun', so she is never told")

    if card.get("appearance") is not None:
        check_appearance(card["appearance"], problems, notes)
        check_outfits(card, folder, problems, notes)
    runs = load(folder / "runs.json")
    if runs is not None:
        check_runs(runs, card, problems, notes)
    if card.get("work") is not None:
        check_work(card, folder, problems)
    travel = load(folder / "travel.json")
    if travel is not None:
        check_travel(travel, folder, problems)
        radio = travel.get("radio") or {}
        for i, checkin in enumerate((radio.get("checkins") or []) + (radio.get("checkinsPlain") or [])):
            if checkin.get("cat") and not card.get("cat"):
                problems.append(f"travel.json radio check-in {i}: is about the cat, but card.json has no \"cat\"")
        road = load(folder / "road.json")
        if road is not None:
            check_road(road, travel, folder, problems, card)
            check_road_perks(road, card, problems)
            check_road_together(road.get("together"), card, problems)
            check_road_rest(road, problems)
            check_road_camp(road.get("camp"), problems, notes)
    check_time_words(folder, problems)
    return problems, notes


# Her squad died eight days before she met the player, so nothing of hers is "a year" old (docs/story-bible.md,
# "The day of Ground Zero"). Anything here that is right all the same goes into YEAR_IS_FINE, as it is written.
STALE_TIME = re.compile(r"\b(?:(?:a|one|this|last|whole|entire|over a|first) year|years? alone|months alone|years ago)\b", re.IGNORECASE)
YEAR_IS_FINE = ()


def check_time_words(folder, problems):
    """Every text of hers, and the words the AI is given, for a time that is too long to be true."""
    for path in sorted([*folder.rglob("*.json"), *folder.rglob("*.md")]):
        for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            for found in STALE_TIME.finditer(line):
                around = line[max(0, found.start() - 50):found.end() + 30].strip()
                if not any(fine in line for fine in YEAR_IS_FINE):
                    problems.append(f"{path.relative_to(folder)}:{number}: '{found.group(0)}' is longer ago than her story: ...{around}...")


# The customization tree's node for each part of her look (templates/customization.json), and the
# folders of WTT-CommonLib mods where a modded one of that kind is declared.
APPEARANCE = {
    "head": ("5cc085e214c02e000c6bea67", "CustomHeads"),
    "body": ("5cc0868e14c02e000c6bea68", None),
    "hands": ("5cc086a314c02e000c6bea69", None),
    "feet": ("5cc0869814c02e000a4cad94", None),
    "voice": ("5fc100cf95572123ae738483", "CustomVoices"),
}


def check_stand_in(stand_in, table, runtime, problems):
    """What she looks like in the hideout while her own head isn't installed: a head of the game's, a mask and a cap."""
    where = "card.json appearance.standIn"
    if not isinstance(stand_in, dict) or set(stand_in) != {"head", "faceCover", "headwear"}:
        problems.append(f"{where}: must have head, faceCover and headwear")
        return
    head = table.get(stand_in["head"])
    if table and (head is None or head.get("_parent") != APPEARANCE["head"][0]):
        problems.append(f"{where}: head {stand_in['head']} isn't one of the game's heads")
    items = load(runtime / "SPT_Data" / "database" / "templates" / "items.json") or {}
    for key, parent in (("faceCover", "5a341c4686f77469e155819e"), ("headwear", "5a341c4086f77401f2541505")):
        above = stand_in[key]
        while above and above != parent:
            above = (items.get(above) or {}).get("_parent")
        if items and not above:
            problems.append(f"{where}: {key} {stand_in[key]} isn't one of the game's items of that kind")


def check_appearance(appearance, problems, notes, game=None):
    """Her 3D look in raid: customization ids from the game or from installed mods. A modded id the
    install doesn't have is a warning, not a problem: the mod may not be installed on this machine."""
    runtime = pathlib.Path(game or DEFAULT_GAME) / "SPT_Runtime"
    table = load(runtime / "SPT_Data" / "database" / "templates" / "customization.json") or {}
    mods = runtime / "user" / "mods"
    found = []
    for key in appearance:
        if key not in APPEARANCE and key != "standIn":
            problems.append(f"card.json appearance: unknown key '{key}' (expected {', '.join(APPEARANCE)} or standIn)")
    check_stand_in(appearance.get("standIn"), table, runtime, problems)
    for key, (parent, folder) in APPEARANCE.items():
        tpl = appearance.get(key)
        if not isinstance(tpl, str) or not re.fullmatch(r"[0-9a-f]{24}", tpl):
            problems.append(f"card.json appearance: '{key}' must be a 24-character id")
            continue
        entry = table.get(tpl)
        if entry is not None:
            if entry.get("_parent") != parent:
                problems.append(f"card.json appearance: {key} {tpl} is '{entry.get('_name')}', which is not a {key}")
                continue
            if "Usec" not in (entry.get("_props") or {}).get("Side", ["Usec"]):
                notes.append(f"WARNING: appearance {key} '{entry.get('_name')}' isn't a USEC one; she spawns as a USEC PMC")
            found.append(f"{key} {entry.get('_name')}")
            continue
        modded = None
        if folder and mods.is_dir():
            # This mod's own first (Server/db), then what other mods declare
            own = pathlib.Path(__file__).resolve().parent.parent / "Server" / "db" / folder
            for path in sorted(own.glob("*.json")) + sorted(mods.glob(f"*/db/{folder}/*.json")):
                declared = load(path) or {}
                if tpl in declared:
                    name = (declared[tpl].get("locales") or {}).get("en") or declared[tpl].get("name") or tpl
                    modded = f"{key} {name} ({'this mod' if path.is_relative_to(own) else path.relative_to(mods).parts[0]})"
                    break
        if modded:
            found.append(modded)
        else:
            notes.append(f"WARNING: appearance {key} {tpl} is neither in the game's customization table nor "
                         f"declared by an installed mod{f' under db/{folder}' if folder else ''}")
    if found:
        notes.append(f"appearance: {', '.join(found)}")


# An outfit's suites: the key, the kind it is in the game's table, and the parts of her body it is
SUITES = (("suite", "5cd944ca1388ce03a44dc2a4", ("body", "hands")), ("bottom", "5cd944d01388ce000a659df9", ("feet",)))


def check_outfits(card, folder, problems, notes, game=None):
    """What she can wear on raids: the first from the start, every other one behind a story unlock, its
    suites of the right kind in the game's own customization table."""
    table = load(pathlib.Path(game or DEFAULT_GAME) / "SPT_Runtime" / "SPT_Data" / "database" / "templates" / "customization.json") or {}
    outfits = card.get("outfits") or []
    seen = set()
    for i, outfit in enumerate(outfits):
        label = f"card.json outfits '{outfit.get('id') or i}'"
        for key in outfit:
            if key not in ("id", "name", "needs", "suite", "bottom", "bottomName", "about", "worn", "kept", "lines"):
                problems.append(f"{label}: unknown key '{key}'")
        if not outfit.get("id") or outfit["id"] in seen:
            problems.append(f"{label}: needs an id of its own")
        seen.add(outfit.get("id"))
        if not str(outfit.get("name") or "").strip():
            problems.append(f"{label}: no name")
        if i == 0 and outfit.get("needs"):
            problems.append(f"{label}: the first outfit is what she has from the start, so it can't wait for an unlock")
        if i > 0:
            if outfit.get("needs") not in card.get("unlocks", {}):
                problems.append(f"{label}: waits for the unlock '{outfit.get('needs')}', which isn't declared under \"unlocks\" in card.json")
            for key in ("about", "worn", "kept"):
                if not str(outfit.get(key) or "").strip():
                    problems.append(f"{label}: no '{key}' (what the AI is told)")
        if ("bottom" in outfit or "bottomName" in outfit) and i > 0:
            problems.append(f"{label}: only the first outfit has 'bottom' and 'bottomName' (her own trousers)")
        for key, kind, parts in SUITES if i == 0 else SUITES[:1]:
            entry = table.get(outfit.get(key))
            if not outfit.get(key):
                problems.append(f"{label}: no '{key}' (a suite of the game)")
            elif table and (entry is None or entry.get("_parent") != kind):
                problems.append(f"{label}: {key} {outfit[key]} isn't a {key} in the game")
            elif table and i == 0:
                for part in parts:
                    if entry["_props"].get(part.capitalize()) != (card.get("appearance") or {}).get(part):
                        problems.append(f"{label}: {key} {outfit[key]} has another {part} than her appearance")
        if i == 0 and not str(outfit.get("bottomName") or "").strip():
            problems.append(f"{label}: no 'bottomName'")
        for part, lines in (outfit.get("lines") or {}).items():
            if part not in ("night", "early-morning", "morning", "afternoon", "evening", "late-evening"):
                problems.append(f"{label}: '{part}' isn't a part of the day")
            elif not lines or not all(str(line).strip() for line in lines):
                problems.append(f"{label}: an empty line under '{part}'")
    if outfits:
        notes.append(f"outfits: {', '.join(o.get('name', '?') for o in outfits)}")
    check_portraits(card, folder, table, problems, notes)


def check_portraits(card, folder, table, problems, notes):
    """Her portraits: each in a top of the game's, the usual one first, their pictures next to the card."""
    portraits, seen = card.get("portraits") or [], set()
    if not portraits:
        problems.append("card.json: no 'portraits' (the first is her usual one)")
    for i, portrait in enumerate(portraits):
        label = f"card.json portraits '{portrait.get('id') or i}'"
        for key in portrait:
            if key not in ("id", "name", "suite", "picture", "geared"):
                problems.append(f"{label}: unknown key '{key}'")
        if not portrait.get("id") or portrait["id"] in seen:
            problems.append(f"{label}: needs an id of its own")
        seen.add(portrait.get("id"))
        if not str(portrait.get("name") or "").strip():
            problems.append(f"{label}: no name")
        if sum(p.get("suite") == portrait.get("suite") for p in portraits) > 1:
            problems.append(f"{label}: another portrait is in the same top")
        if table and (table.get(portrait.get("suite")) or {}).get("_parent") != SUITES[0][1]:
            problems.append(f"{label}: suite {portrait.get('suite')} isn't a top in the game")
        for picture in ("picture", "geared"):
            if (i == 0 or picture == "picture") and not portrait.get(picture):
                problems.append(f"{label}: no '{picture}'")
            elif portrait.get(picture) and not (folder / portrait[picture]).is_file():
                problems.append(f"{label}: its {picture} {portrait[picture]} isn't next to card.json")
    if portraits:
        notes.append(f"portraits: {', '.join(p.get('name', '?') for p in portraits)}")


def check_cat(cat, cat_scenes, problems):
    """The hideout cat (Tarkin's Hideout Cat): what she is told about it and its lines beside hers."""
    for key in cat:
        if key not in ("about", "petted", "lines", "asleep", "chance"):
            problems.append(f"card.json cat: unknown key '{key}'")
    if not str(cat.get("about") or "").strip():
        problems.append("card.json cat: no 'about' (what the AI is told about the cat)")
    if "cat" not in cat_scenes:
        problems.append("card.json cat: no scene triggers on 'cat', so she never meets it and it is never mentioned")
    if str(cat.get("petted") or "").strip() and "catPetted" not in cat_scenes:
        problems.append("card.json cat: 'petted' is only told after a scene that triggers on 'catPetted', and there is none")
    if not 0 <= cat.get("chance", 0.6) <= 1:
        problems.append("card.json cat: 'chance' must be between 0 and 1")
    for key in ("lines", "asleep"):
        for line in cat.get(key) or []:
            if "{{" in line:
                problems.append(f"card.json cat {key}: '{line}' has a placeholder; these lines are shown as they are")
            if not line.rstrip().endswith((".", "!", "?")):
                problems.append(f"card.json cat {key}: '{line}' should be a whole sentence")


def check_travel(travel, folder, problems):
    """travel.json: where the player can be between raids. Places, home, traders and wake-ups must agree."""
    places = travel.get("places") or {}
    if not places:
        problems.append("travel.json: no places")
    seen_maps = {}
    for key, place in places.items():
        if key != key.lower() or key == "home":
            problems.append(f"travel.json place '{key}': keys are lower case, and 'home' is reserved for the hideout")
        if not (place.get("name") or "").strip():
            problems.append(f"travel.json place '{key}': no name")
        if not place.get("maps"):
            problems.append(f"travel.json place '{key}': no maps")
        for location in place.get("maps") or []:
            if location != location.lower():
                problems.append(f"travel.json place '{key}': map '{location}' should be lower case")
            if location in seen_maps:
                problems.append(f"travel.json: map '{location}' is in both '{seen_maps[location]}' and '{key}'")
            seen_maps[location] = key
    home = travel.get("home") or []
    if not home:
        problems.append("travel.json: no home places")
    for key in home:
        if key not in places:
            problems.append(f"travel.json home: '{key}' isn't a place")
    neighbours = travel.get("neighbours") or {}
    for key, others in neighbours.items():
        if key not in places:
            problems.append(f"travel.json neighbours: '{key}' isn't a place")
        for other in others:
            if other not in places:
                problems.append(f"travel.json neighbours: '{key}' lists '{other}', which isn't a place")
            elif other == key:
                problems.append(f"travel.json neighbours: '{key}' lists itself")
            elif key not in (neighbours.get(other) or []):
                problems.append(f"travel.json neighbours: '{key}' lists '{other}' but '{other}' doesn't list '{key}'")
    for source, target in (travel.get("extractTo") or {}).items():
        if source not in places or target not in places:
            problems.append(f"travel.json extractTo: '{source}' -> '{target}' names a place that doesn't exist")
    traders = travel.get("traders") or {}
    for trader, place in traders.items():
        if len(trader) != 24 or any(c not in "0123456789abcdef" for c in trader):
            problems.append(f"travel.json traders: '{trader}' isn't a trader id")
        if place not in ("home", "post") and place not in places:
            problems.append(f"travel.json traders: '{trader}' is at '{place}', which isn't a place")
    base = load(folder / "trader" / "base.json")
    if base is not None and traders.get(base.get("_id")) != "home":
        problems.append("travel.json traders: the character's own trader should be at 'home'")
    radio = travel.get("radio")
    if radio is not None:
        card = load(folder / "card.json") or {}
        if radio.get("needs") is not None:
            if not isinstance(radio["needs"], dict):
                problems.append("travel.json radio: needs is like a road perk's (an area, an unlock, anyOf...)")
            else:
                check_road_needs("travel.json radio", radio["needs"], card, problems)
        callsigns = radio.get("callsigns") or ""
        if callsigns and callsigns not in (card.get("unlocks") or {}):
            problems.append(f"travel.json radio: callsigns '{callsigns}', which card.json doesn't declare under unlocks")
        for key in ("asleep", "prompt"):
            if not str(radio.get(key) or "").strip():
                problems.append(f"travel.json radio: no '{key}'")
        if callsigns and not (str(radio.get("promptPlain") or "").strip() and radio.get("checkinsPlain")):
            problems.append("travel.json radio: with callsigns, a promptPlain and checkinsPlain for before them")
        for list_key in ("checkins", "checkinsPlain"):
            checkins = radio.get(list_key) or []
            if list_key == "checkinsPlain" and not checkins:
                continue
            if not any(not c.get("parts") and not c.get("minLegs") and not c.get("cat") for c in checkins):
                problems.append(f"travel.json radio {list_key}: needs at least one check-in for any time and any trip")
            for i, checkin in enumerate(checkins):
                for key in ("player", "reply"):
                    if not str(checkin.get(key) or "").strip():
                        problems.append(f"travel.json radio {list_key} {i}: no '{key}'")
                for part in checkin.get("parts") or []:
                    if part not in DAY_PARTS:
                        problems.append(f"travel.json radio {list_key} {i}: '{part}' isn't a part of the day ({', '.join(DAY_PARTS)})")
                if list_key == "checkinsPlain" and ("Bunker" in json.dumps(checkin) or "Rook" in json.dumps(checkin)):
                    problems.append(f"travel.json radio checkinsPlain {i}: no callsigns before they have them")
    wake = travel.get("wake") or []
    if not any(w.get("stage") == 0 for w in wake):
        problems.append("travel.json wake: needs an entry for stage 0")
    for entry in wake:
        if entry.get("place") not in home:
            problems.append(f"travel.json wake (stage {entry.get('stage')}): '{entry.get('place')}' isn't a home place")
        if not (entry.get("where") or "").strip():
            problems.append(f"travel.json wake (stage {entry.get('stage')}): no 'where'")
        for key in ("note", "told"):
            if not str(entry.get(key) or "").strip():
                problems.append(f"travel.json wake (stage {entry.get('stage')}): no '{key}'")
        for side, texts in (entry.get("bySide") or {}).items():
            if side not in ("bear", "usec"):
                problems.append(f"travel.json wake (stage {entry.get('stage')}): bySide '{side}' isn't bear or usec")
            for key in ("note", "told"):
                if not str((texts or {}).get(key) or "").strip():
                    problems.append(f"travel.json wake (stage {entry.get('stage')}) bySide {side}: no '{key}'")


DEFAULT_GAME = "/home/manny/Games/SPT5"
ROAD_KINDS = ("post", "btr", "pmc", "trouble", "find", "trader", "local", "friend", "radio", "camp", "rhea")
ROAD_OUTCOME_KEYS = {"give", "time", "turnBack", "hurt", "rob", "bars", "heal", "standing", "fatigue", "told"}
ROAD_CHOICE_KEYS = {"text", "needs", "next", "pay", "take", "ride", "chance", "fail"} | ROAD_OUTCOME_KEYS
ROAD_NODE_KEYS = {"text", "bySide", "her", "post", "choices"} | ROAD_OUTCOME_KEYS
ROAD_WOUNDABLE = ("LeftArm", "RightArm", "LeftLeg", "RightLeg", "Stomach")


def check_road_detour(detour, problems):
    """road.json detour: the long way round trouble scouted ahead, and slipping round it."""
    if detour is None:
        return
    where = "road.json detour"
    for key in detour:
        if key not in ("minutes", "fatigue", "cost", "texts", "line", "told", "slipChance", "slipText",
                       "slipResult", "spottedResult", "slipLine", "slipTold"):
            problems.append(f"{where}: unknown key '{key}'")
    if not isinstance(detour.get("minutes", 30), int) or detour.get("minutes", 30) < 0:
        problems.append(f"{where}: 'minutes' should be a whole number, 0 or more")
    if not isinstance(detour.get("fatigue", 10), (int, float)) or detour.get("fatigue", 10) < 0:
        problems.append(f"{where}: 'fatigue' should be 0 or more")
    cost = detour.get("cost") or {}
    for key in ("energy", "hydration"):
        if not isinstance(cost.get(key, 0), (int, float)) or not 0 <= cost.get(key, 0) <= 100:
            problems.append(f"{where} cost: '{key}' should be a number from 0 to 100")
    if not 0 <= float(detour.get("slipChance", 0.7)) <= 1:
        problems.append(f"{where}: 'slipChance' should be between 0 and 1")
    if not detour.get("texts"):
        problems.append(f"{where}: no texts for a quiet long way")
    for i, text in enumerate(detour.get("texts") or []):
        if not (text.get("text") or "").strip():
            problems.append(f"{where} texts {i + 1}: empty")
    for key in ("line", "told", "slipText", "slipResult", "spottedResult", "slipLine", "slipTold"):
        if not (detour.get(key) or "").strip():
            problems.append(f"{where}: '{key}' is missing")
        elif "{{char}}" in detour[key] and key not in ("told", "slipTold"):
            problems.append(f"{where}: '{key}' has {{{{char}}}}, which only 'told' texts may use")


def check_road(road, travel, folder, problems, card):
    """road.json: what can happen on the road between places. Nodes must connect, effects must be known."""
    places = travel.get("places") or {}
    post = road.get("postTrader") or ""
    if post:
        if (travel.get("traders") or {}).get(post) != "post":
            problems.append(f"road.json postTrader '{post}': travel.json traders should put it at 'post'")
        base = load(folder / "road" / "trader" / "base.json")
        if base is None or base.get("_id") != post:
            problems.append("road.json postTrader: road/trader/base.json is missing or has another _id")
        assort = load(folder / "road" / "trader" / "assort.json") or {}
        offers = {i.get("_id") for i in assort.get("items") or []}
        if not offers:
            problems.append("road/trader/assort.json: no offers")
        for key in ("barter_scheme", "loyal_level_items"):
            if set(assort.get(key) or {}) != offers:
                problems.append(f"road/trader/assort.json: {key} doesn't match the offers")
    if not 0 <= float(road.get("quietChance", 0)) <= 1:
        problems.append("road.json quietChance: should be between 0 and 1")
    if not road.get("quiet"):
        problems.append("road.json: no quiet road texts")
    if not isinstance(road.get("walkMinutes", 60), int) or road.get("walkMinutes", 60) <= 0:
        problems.append("road.json walkMinutes: should be a whole number of minutes above 0")
    home = set(travel.get("home") or [])
    neighbours = travel.get("neighbours") or {}

    def borders(a, b):
        sources = home if a == "home" else {a}
        targets = home if b == "home" else {b}
        return any(t in (neighbours.get(s) or []) for s in sources for t in targets)

    # Roads of their own: walked like any other, never a raid neighbour
    unwalkable = set(travel.get("extractTo") or {})
    roads = set()
    for i, link in enumerate(road.get("roads") or []):
        between = link.get("between") or []
        where = f"road.json roads {i + 1}"
        if len(between) != 2 or between[0] == between[1]:
            problems.append(f"{where}: 'between' should name two places")
            continue
        for place in between:
            if place != "home" and place not in places:
                problems.append(f"{where}: '{place}' isn't a place (or 'home')")
            elif place in unwalkable:
                problems.append(f"{where}: '{place}' is never a road's end (travel.json extractTo)")
        if borders(between[0], between[1]):
            problems.append(f"{where}: {between[0]} and {between[1]} already border each other in travel.json neighbours")
        if frozenset(between) in roads:
            problems.append(f"{where}: {between[0]}-{between[1]} is listed twice")
        roads.add(frozenset(between))
        if "minutes" in link and (not isinstance(link["minutes"], int) or link["minutes"] <= 0):
            problems.append(f"{where}: 'minutes' should be a whole number above 0")
        for key in link:
            if key not in ("between", "minutes"):
                problems.append(f"{where}: unknown key '{key}'")
    check_road_detour(road.get("detour"), problems)

    pairs = set()
    for i, length in enumerate(road.get("roadMinutes") or []):
        between = length.get("between") or []
        where = f"road.json roadMinutes {i + 1}"
        if len(between) != 2 or between[0] == between[1]:
            problems.append(f"{where}: 'between' should name two places")
            continue
        for place in between:
            if place != "home" and place not in places:
                problems.append(f"{where}: '{place}' isn't a place (or 'home')")
        if not borders(between[0], between[1]) and frozenset(between) not in roads:
            problems.append(f"{where}: {between[0]} and {between[1]} don't border each other in travel.json neighbours or road.json roads")
        if frozenset(between) in pairs:
            problems.append(f"{where}: {between[0]}-{between[1]} is listed twice")
        pairs.add(frozenset(between))
        if not isinstance(length.get("minutes"), int) or length["minutes"] <= 0:
            problems.append(f"{where}: 'minutes' should be a whole number above 0")
    cost = road.get("cost") or {}
    for key in ("energy", "hydration"):
        if not isinstance(cost.get(key), (int, float)) or not 0 <= cost[key] <= 100:
            problems.append(f"road.json cost: '{key}' should be a number from 0 to 100")
    game_items = load(pathlib.Path(DEFAULT_GAME) / "SPT_Runtime" / "SPT_Data" / "database" / "templates" / "items.json")
    her_items = {i.get("id") for i in load(folder / "trader" / "items.json") or []}
    ids = set()
    has_post = False
    for encounter in road.get("encounters") or []:
        eid = encounter.get("id") or "?"
        label = f"road.json encounter '{eid}'"
        if eid in ids:
            problems.append(f"{label}: the id is used twice")
        ids.add(eid)
        if encounter.get("kind") not in ROAD_KINDS:
            problems.append(f"{label}: kind should be one of {', '.join(ROAD_KINDS)}")
        if not isinstance(encounter.get("once", False), bool):
            problems.append(f"{label}: 'once' is true or left out")
        camp = bool(encounter.get("camp"))
        if encounter.get("watch") and not camp:
            problems.append(f"{label}: 'watch' (a night about the player's watch) is only for a camp encounter")
        if camp != (encounter.get("kind") == "camp"):
            problems.append(f"{label}: a camp encounter (\"camp\": true) has kind 'camp', and only a camp encounter has it")
        if camp:
            if encounter.get("trader") or encounter.get("to"):
                problems.append(f"{label}: a camp has no 'trader' or 'to' (it is a night where the player is)")
            for key in ("turnBack", "ride", "standing", "post"):
                if f'"{key}"' in json.dumps(encounter.get("nodes") or {}):
                    problems.append(f"{label}: a camp can't use '{key}' (nobody is on a road)")
        for key in ("title", "line", "told"):
            if not str(encounter.get(key) or "").strip():
                problems.append(f"{label}: no '{key}'")
        shown = {k: v for k, v in encounter.items() if k not in ("told", "toldWithHer")}
        shown["nodes"] = {n: {k: v for k, v in (node or {}).items() if k != "told"} for n, node in (encounter.get("nodes") or {}).items()}
        for node in shown["nodes"].values():
            node["choices"] = [{k: v for k, v in c.items() if k != "told"} for c in node.get("choices") or []]
        if "{{char}}" in json.dumps(shown):
            problems.append(f"{label}: only 'told' texts have {{{{char}}}} in them (the card is the player's)")
        trader = encounter.get("trader")
        if trader is not None and trader not in ("to", "from") and trader not in (travel.get("traders") or {}):
            problems.append(f"{label}: trader '{trader}' should be \"to\", \"from\" or a trader in travel.json")
        if "{{trader}}" in json.dumps(encounter) and not trader:
            problems.append(f"{label}: {{{{trader}}}} in its texts but no 'trader'")
        uses_standing = '"standing"' in json.dumps(encounter.get("nodes") or {})
        if uses_standing and not trader:
            problems.append(f"{label}: gives standing but has no 'trader'")
        if encounter.get("needs") is not None:
            check_road_needs(label, encounter["needs"], card, problems)
        for key in ("from", "to"):
            for place in encounter.get(key) or []:
                if place != "home" and place not in places:
                    problems.append(f"{label}: {key} '{place}' isn't a place")
        nodes = encounter.get("nodes") or {}
        start = encounter.get("start") or "start"
        if start not in nodes:
            problems.append(f"{label}: start node '{start}' doesn't exist")
            continue
        hers = encounter.get("startWithHer")
        if hers is not None and hers not in nodes:
            problems.append(f"{label}: startWithHer '{hers}' doesn't exist")
        if encounter.get("toldWithHer") is not None and not str(encounter["toldWithHer"]).strip():
            problems.append(f"{label}: toldWithHer is empty")

        def walk(first):
            seen, open_ = set(), [first]
            while open_:
                at = open_.pop()
                if at in seen or at not in nodes:
                    continue
                seen.add(at)
                for c in nodes[at].get("choices") or []:
                    if not (c.get("needs") or {}).get("together"):
                        open_ += [c[k] for k in ("next", "fail") if c.get(k)]
            return seen

        # Nodes the player can stand on without her: each needs a choice that is always there
        alone = set() if (encounter.get("needs") or {}).get("together") else walk(start)
        reached, todo = set(), [start] + ([hers] if hers else [])
        while todo:
            name = todo.pop()
            if name in reached or name not in nodes:
                continue
            reached.add(name)
            todo += [c.get(k) for c in nodes[name].get("choices") or [] for k in ("next", "fail") if c.get(k)]
        for name in sorted(set(nodes) - reached):
            problems.append(f"{label}: node '{name}' can't be reached")
        for name, node in nodes.items():
            where = f"{label} node '{name}'"
            if not str(node.get("text") or "").strip():
                problems.append(f"{where}: no text")
            for side in node.get("bySide") or {}:
                if side not in ("bear", "usec"):
                    problems.append(f"{where}: bySide '{side}' isn't bear or usec")
            for key in sorted(set(node) - ROAD_NODE_KEYS):
                problems.append(f"{where}: unknown key '{key}'")
            check_road_outcome(where, node, game_items, problems, her_items)
            check_her_lines(where, node.get("her"), card, problems)
            choices = node.get("choices") or []
            if choices and all(c.get("needs") and (name in alone or c["needs"] != {"together": True}) for c in choices):
                problems.append(f"{where}: every choice needs something, so the player could be left with none")
            has_post |= bool(node.get("post"))
            for i, choice in enumerate(node.get("choices") or []):
                at = f"{where} choice {i}"
                for key in sorted(set(choice) - ROAD_CHOICE_KEYS):
                    problems.append(f"{at}: unknown key '{key}'")
                if not str(choice.get("text") or "").strip():
                    problems.append(f"{at}: no text")
                if choice.get("needs") is not None:
                    check_road_needs(at, choice["needs"], card, problems)
                if choice.get("next") and choice["next"] not in nodes:
                    problems.append(f"{at}: next '{choice['next']}' doesn't exist")
                if choice.get("ride") and not choice.get("pay"):
                    problems.append(f"{at}: a ride should cost something ('pay')")
                if choice.get("fail") and choice["fail"] not in nodes:
                    problems.append(f"{at}: fail '{choice['fail']}' doesn't exist")
                if "chance" in choice:
                    if not 0 < choice["chance"] < 1:
                        problems.append(f"{at}: chance should be between 0 and 1")
                    if not choice.get("fail"):
                        problems.append(f"{at}: a gamble needs a 'fail' node")
                elif choice.get("fail"):
                    problems.append(f"{at}: 'fail' without a 'chance'")
                take = choice.get("take")
                if take is not None:
                    if not take.get("tpl") and not take.get("parent"):
                        problems.append(f"{at}: take needs 'tpl' (a list) or 'parent'")
                    if not str(take.get("what") or "").strip():
                        problems.append(f"{at}: take has no 'what' (\"a bandage\")")
                    for tpl in (take.get("tpl") or []) + ([take["parent"]] if take.get("parent") else []):
                        if game_items is not None and tpl not in game_items:
                            problems.append(f"{at}: take item '{tpl}' isn't in the game")
                check_road_outcome(at, choice, game_items, problems, her_items)
    if post and not has_post:
        problems.append("road.json: there's a post trader but no encounter has a 'post' node")
    # A card's own picture: road/images/<encounter id or kind>.jpg or .png
    names = ids | set(ROAD_KINDS) | {"quiet", "taxi"}
    for picture in sorted((folder / "road" / "images").glob("*")):
        if picture.suffix.lower() not in (".jpg", ".png"):
            problems.append(f"road/images/{picture.name}: a card picture should be .jpg or .png")
        elif picture.stem not in names:
            problems.append(f"road/images/{picture.name}: no encounter or kind is called '{picture.stem}'")


def check_her_lines(where, lines, card, problems):
    """Lines of hers on a road card: [{"stage": 0, "text": ...}], by relationship stage."""
    if lines is None:
        return
    if not isinstance(lines, list) or not lines:
        problems.append(f"{where}: 'her' is a list of lines")
        return
    for line in lines:
        for key in sorted(set(line) - {"stage", "text"}):
            problems.append(f"{where}: her line has an unknown key '{key}'")
        if not str(line.get("text") or "").strip():
            problems.append(f"{where}: her line has no text")
        if "{{char}}" in str(line.get("text")) or "{{user}}" in str(line.get("text")):
            problems.append(f"{where}: her line is on the player's card: write her name, and no {{{{user}}}}")
        if not 0 <= line.get("stage", 0) < len(card.get("stages") or []):
            problems.append(f"{where}: her line's stage {line.get('stage')} isn't one of the card's stages")


def check_road_together(rules, card, problems):
    """road.json together: what her being on the road does."""
    if rules is None:
        return
    where = "road.json together"
    known = {"cost", "spotChance", "spotLines", "slipBonus", "gambleBonus", "hurt", "slipText", "slipResult", "slipTold", "detourTold", "quiet"}
    for key in sorted(set(rules) - known):
        problems.append(f"{where}: unknown key '{key}'")
    for key in ("spotChance", "slipBonus", "gambleBonus", "hurt"):
        if not isinstance(rules.get(key, 0), (int, float)) or not 0 <= rules.get(key, 0) <= 1:
            problems.append(f"{where}: {key} should be a number from 0 to 1")
    for key in ("energy", "hydration"):
        if not 0 <= (rules.get("cost") or {}).get(key, 0) <= 50:
            problems.append(f"{where}: cost '{key}' should be 0 to 50")
    if rules.get("spotChance") and not rules.get("spotLines"):
        problems.append(f"{where}: she spots trouble but has no spotLines")
    check_her_lines(f"{where} spotLines", rules.get("spotLines"), card, problems)
    check_her_lines(f"{where} quiet", rules.get("quiet"), card, problems)


ROAD_PERK_KEYS = {"id", "name", "blurb", "group", "needs", "needsText", "energy", "hydration", "kindWeight", "restPrice", "scout", "taxi", "orders", "tasks"}
ROAD_NEEDS_KEYS = {"area", "level", "fence", "unlock", "stage", "quest", "awake", "together", "anyOf"}


def area_levels(area):
    """How many levels the game gives a hideout area (0 when the game data isn't there)."""
    names = load(pathlib.Path(DEFAULT_GAME) / "SPT_Runtime" / "SPT_Data" / "database" / "locales" / "global" / "en.json") or {}
    number, level = HIDEOUT_AREAS.get(area), 0
    while names.get(f"hideout_area_{number}_stage_{level + 1}_description"):
        level += 1
    return level


def check_road_outcome(at, outcome, game_items, problems, hers=frozenset()):
    """What a road choice or node does: gifts, wounds, robbery, bars, a patch-up, standing."""
    give = outcome.get("give")
    if give is not None:
        gifts = give.get("items") or []
        if not gifts:
            problems.append(f"{at}: give has no items")
        if give.get("pick", 0) > len(gifts):
            problems.append(f"{at}: give picks more than it lists")
        for gift in gifts:
            tpl = gift.get("tpl")
            if bool(tpl) == bool(gift.get("ammo")):
                problems.append(f"{at}: a gift is either 'tpl' (with 'count') or 'ammo'")
            elif tpl and game_items is not None and tpl not in game_items and tpl not in hers:
                problems.append(f"{at}: item '{tpl}' isn't in the game")
    hurt = outcome.get("hurt")
    if hurt is not None:
        if not 0 < hurt.get("damage", 20) <= 60:
            problems.append(f"{at}: hurt damage should be 1 to 60")
        if hurt.get("max", 0) and hurt["max"] < hurt.get("damage", 20):
            problems.append(f"{at}: hurt max is less than its damage")
        for part in hurt.get("parts") or []:
            if part not in ROAD_WOUNDABLE:
                problems.append(f"{at}: hurt part '{part}' should be one of {', '.join(ROAD_WOUNDABLE)}")
        if not 0 <= hurt.get("fracture", 0) <= 1:
            problems.append(f"{at}: hurt fracture is a chance from 0 to 1")
    rob = outcome.get("rob")
    if rob is not None:
        if not 0 <= rob.get("money", 0) <= 1:
            problems.append(f"{at}: rob money is a share from 0 to 1")
        if not rob.get("money") and not rob.get("items"):
            problems.append(f"{at}: rob takes nothing")
    for key in ("energy", "hydration"):
        if not -50 <= (outcome.get("bars") or {}).get(key, 0) <= 100:
            problems.append(f"{at}: bars '{key}' should be -50 to 100")
    if not -0.1 <= outcome.get("standing", 0) <= 0.1:
        problems.append(f"{at}: standing should be small, -0.1 to 0.1")
    if not -180 <= outcome.get("time", 0) <= 600:
        problems.append(f"{at}: time should be -180 to 600 minutes")
    if not -50 <= outcome.get("fatigue", 0) <= 50:
        problems.append(f"{at}: fatigue should be -50 to 50")


def check_road_needs(label, needs, card, problems):
    for key in sorted(set(needs) - ROAD_NEEDS_KEYS):
        problems.append(f"{label}: needs has an unknown key '{key}'")
    if "anyOf" in needs:
        if set(needs) != {"anyOf"} or not needs["anyOf"]:
            problems.append(f"{label}: 'anyOf' is a list of needs, on its own")
        for other in needs.get("anyOf") or []:
            check_road_needs(label, other, card, problems)
        return
    if not set(needs) & {"area", "fence", "unlock", "stage", "quest", "awake", "together"}:
        problems.append(f"{label}: needs nothing (give 'area', 'fence', 'unlock', 'stage', 'quest', 'awake' or 'together')")
    if "together" in needs and not isinstance(needs["together"], bool):
        problems.append(f"{label}: 'together' is true (she is out with the player) or false (she is at the hideout)")
    if "stage" in needs and not 0 <= needs["stage"] < len(card.get("stages") or []):
        problems.append(f"{label}: stage {needs['stage']} isn't one of the card's stages")
    quest = needs.get("quest")
    if quest is not None:
        quests = load(pathlib.Path(__file__).resolve().parent.parent / "Server" / "Characters" / "rhea" / "trader" / "quests.json") or {}
        if quest not in quests:
            problems.append(f"{label}: quest '{quest}' isn't one of her quests")
    area = needs.get("area")
    if area is not None:
        if area not in HIDEOUT_AREAS:
            problems.append(f"{label}: '{area}' isn't a hideout area ({', '.join(HIDEOUT_AREAS)})")
        else:
            most = area_levels(area)
            if most and not 1 <= needs.get("level", 1) <= most:
                problems.append(f"{label}: {area} has levels 1 to {most}")
    elif "level" in needs:
        problems.append(f"{label}: 'level' without an 'area'")
    unlock = needs.get("unlock")
    if unlock is not None and unlock not in card.get("unlocks", {}):
        problems.append(f"{label}: unlock '{unlock}' isn't declared under \"unlocks\" in card.json")


def check_road_perks(road, card, problems):
    """road.json "perks": what makes the road easier as the save grows. Needs must be real, effects known."""
    ids = set()
    for perk in road.get("perks") or []:
        pid = perk.get("id") or "?"
        label = f"road.json perk '{pid}'"
        if pid in ids:
            problems.append(f"{label}: the id is used twice")
        ids.add(pid)
        for key in sorted(set(perk) - ROAD_PERK_KEYS):
            problems.append(f"{label}: unknown key '{key}'")
        for key in ("name", "blurb"):
            if not str(perk.get(key) or "").strip():
                problems.append(f"{label}: no '{key}'")
        if "{{" in json.dumps(perk):
            problems.append(f"{label}: perk texts have no placeholders")
        check_road_needs(label, perk.get("needs") or {}, card, problems)
        for key in ("energy", "hydration"):
            if not 0 <= perk.get(key, 0) <= 25:
                problems.append(f"{label}: '{key}' is points off a road's cost, 0 to 25")
        for kind, factor in (perk.get("kindWeight") or {}).items():
            if kind not in ROAD_KINDS:
                problems.append(f"{label}: kindWeight '{kind}' isn't one of {', '.join(ROAD_KINDS)}")
            if not 0 <= factor <= 5:
                problems.append(f"{label}: kindWeight '{kind}' should be a factor from 0 to 5")
        if not 0 < perk.get("restPrice", 1) <= 2:
            problems.append(f"{label}: restPrice is a factor above 0")
        if perk.get("taxi") not in (None, "out", "home"):
            problems.append(f"{label}: taxi is \"out\" (from home) or \"home\" (back home)")
        if perk.get("taxi") and not road.get("taxi"):
            problems.append(f"{label}: opens a taxi, but road.json has no \"taxi\"")
        orders = perk.get("orders")
        if orders is not None:
            if set(orders) - {"minutes", "markup"}:
                problems.append(f"{label}: orders has 'minutes' and 'markup' only")
            if not isinstance(orders.get("minutes", 60), int) or not 1 <= orders.get("minutes", 60) <= 1440:
                problems.append(f"{label}: orders minutes should be a whole number from 1 to 1440")
            if not 0 <= orders.get("markup", 0) <= 2:
                problems.append(f"{label}: orders markup is a share of the price, 0 to 2")
    if not 0 <= road.get("minCost", 10) <= 25:
        problems.append("road.json minCost: should be from 0 to 25")
    taxi = road.get("taxi")
    if taxi is not None:
        for key in ("title", "line", "told"):
            if not str(taxi.get(key) or "").strip():
                problems.append(f"road.json taxi: no '{key}'")
        if not taxi.get("texts"):
            problems.append("road.json taxi: no texts")
        if "{{char}}" in json.dumps(taxi):
            problems.append("road.json taxi: road texts don't have {{char}} in them")
        for key in ("price", "pricePerRoad", "minutes", "minutesPerRoad"):
            if not isinstance(taxi.get(key, 0), int) or taxi.get(key, 0) < 0:
                problems.append(f"road.json taxi: '{key}' should be a whole number, 0 or more")
        for key in ("energy", "hydration"):
            if not 0 <= (taxi.get("cost") or {}).get(key, 8) <= 100:
                problems.append(f"road.json taxi cost: '{key}' should be from 0 to 100")


ROAD_NIGHT_TIER_KEYS = {"id", "name", "parents", "nightVisionProps", "slots", "minutes", "kindWeight", "quiet", "fatigue", "line", "effect", "told"}
ROAD_SLEEP_KEYS = {"minutes", "fatigue", "bars", "price", "priceByLoyalty", "quietChance", "title", "texts", "line", "told"}


def check_road_camp(camp, problems, notes):
    """road.json camp: the storage, a fire and bedding, what can be shared, and the raid-long conditions."""
    if camp is None:
        return
    known = {"storage", "fire", "bedding", "share", "meal", "conditions", "talks", "lines", "talkMessages", "offered"}
    for key in camp:
        if key not in known:
            problems.append(f"road.json camp: unknown key '{key}'")
    items = load(pathlib.Path(DEFAULT_GAME) / "SPT_Runtime" / "SPT_Data" / "database" / "templates" / "items.json")

    def item(tpl, where, kinds=None):
        if not isinstance(tpl, str) or not re.fullmatch(r"[0-9a-f]{24}", tpl):
            problems.append(f"{where}: '{tpl}' isn't an item id")
        elif items is not None and tpl not in items:
            problems.append(f"{where}: no game item {tpl}")

    storage = camp.get("storage") or {}
    if not re.fullmatch(r"[0-9a-f]{24}", str(storage.get("id", ""))):
        problems.append("road.json camp storage: 'id' should be a 24-character id (story.py id item/camp-storage)")
    item(storage.get("copyOf"), "road.json camp storage copyOf")
    for key in ("cellsH", "cellsV"):
        if not isinstance(storage.get(key), int) or not 1 <= storage[key] <= 30:
            problems.append(f"road.json camp storage: '{key}' should be a whole number from 1 to 30")
    for key in ("name", "shortName", "description"):
        if not str(storage.get(key) or "").strip():
            problems.append(f"road.json camp storage: no '{key}'")
    fire = camp.get("fire") or {}
    for key in ("kept", "usedUp", "fuel"):
        for tpl in fire.get(key) or []:
            item(tpl, f"road.json camp fire {key}")
    if not (fire.get("kept") or fire.get("usedUp")) or not fire.get("fuel"):
        problems.append("road.json camp fire: needs something to light it with and something to burn")
    bedding = camp.get("bedding") or {}
    for tpl in bedding.get("tpl") or []:
        item(tpl, "road.json camp bedding")
    if not bedding.get("tpl") or not isinstance(bedding.get("count", 1), int) or bedding.get("count", 1) < 1:
        problems.append("road.json camp bedding: needs items and a count of 1 or more")
    for i, share in enumerate(camp.get("share") or []):
        where = f"road.json camp share {i + 1}"
        if share.get("kind") not in ("drink", "smoke"):
            problems.append(f"{where}: 'kind' should be drink or smoke")
        for tpl in share.get("tpl") or []:
            item(tpl, where)
        if "{{" in " ".join(share.get("her") or []).replace("{{item}}", ""):
            problems.append(f"{where}: her lines take only {{{{item}}}}")
        if not share.get("give") or "{{item}}" not in share.get("give", ""):
            problems.append(f"{where}: needs 'give', the player handing it over, with {{{{item}}}}")
    meal = camp.get("meal")
    if meal is not None:
        for tpl in meal.get("parents") or []:
            item(tpl, "road.json camp meal parents")
    ids = set()
    for i, condition in enumerate(camp.get("conditions") or []):
        where = f"road.json camp condition {i + 1}"
        if condition.get("needs") not in ("comfort", "her"):
            problems.append(f"{where}: 'needs' should be comfort or her")
        if not str(condition.get("buff") or "").startswith("Buffs"):
            problems.append(f"{where}: 'buff' should be a buff set name starting with Buffs")
        if condition.get("id") in ids:
            problems.append(f"{where}: id '{condition.get('id')}' is used twice")
        ids.add(condition.get("id"))
        for buff in condition.get("buffs") or []:
            if buff.get("type") not in ("StaminaRate", "MaxStamina", "HealthRate", "EnergyRate", "HydrationRate", "WeightLimit", "DamageModifier"):
                problems.append(f"{where}: buff type '{buff.get('type')}' isn't one the camp knows")
        if not condition.get("buffs"):
            problems.append(f"{where}: no buffs")
        for key in ("name", "blurb", "morning"):
            if not str(condition.get(key) or "").strip():
                problems.append(f"{where}: no '{key}'")
    talk_ids = set()
    for i, talk in enumerate(camp.get("talks") or []):
        if not talk.get("you") or not talk.get("her"):
            problems.append(f"road.json camp talk {i + 1}: needs 'you' and 'her'")
        if not talk.get("id") or talk.get("id") in talk_ids or talk.get("id") == "scene":
            problems.append(f"road.json camp talk {i + 1}: needs an 'id' of its own (not 'scene'): each is had once on a save")
        talk_ids.add(talk.get("id"))
        if not isinstance(talk.get("stage", 0), int) or talk.get("stage", 0) > talk.get("until", 99):
            problems.append(f"road.json camp talk {i + 1}: 'stage' and 'until' should be whole numbers, lowest first")
    if not isinstance(camp.get("offered", 4), int) or camp.get("offered", 4) < 1:
        problems.append("road.json camp: 'offered' (things to talk about at once) should be 1 or more")
    lines = camp.get("lines") or {}
    for key in ("pitched", "struck", "storage", "her", "herWatch", "yourWatch", "morningWithHer", "herWatchTold", "yourWatchTold", "awayTold", "campTold", "fireTold", "fireScene", "fireDone"):
        if not lines.get(key):
            problems.append(f"road.json camp lines: no '{key}'")
    for key in ("her", "herWatch", "yourWatch"):
        if "{{" in " ".join(lines.get(key) or []):
            problems.append(f"road.json camp lines {key}: her lines go on the page as they are; no placeholders")
    notes.append(f"road.json camp: storage {storage.get('cellsH')}×{storage.get('cellsV')}, "
                 f"{len(camp.get('conditions') or [])} condition(s), {len(camp.get('share') or [])} kinds to share, {len(camp.get('talks') or [])} written talks")


def check_road_rest(road, problems):
    """road.json "fatigue", "night" and "sleep": tiredness, night roads by the gear worn, and sleeping away."""
    fatigue = road.get("fatigue") or {}
    top = fatigue.get("max", 100)
    for key in ("road", "taxi", "raid"):
        if not 0 <= fatigue.get(key, 0) <= top:
            problems.append(f"road.json fatigue: '{key}' should be from 0 to max ({top})")
    if not 0 < fatigue.get("tired", 60) < fatigue.get("exhausted", 85) <= top:
        problems.append("road.json fatigue: tired should come before exhausted, and exhausted no higher than max")
    if not 1 <= fatigue.get("tiredMinutes", 1.25) <= 3:
        problems.append("road.json fatigue: tiredMinutes is a factor from 1 to 3")
    for kind in fatigue.get("tiredKindWeight") or {}:
        if kind not in ROAD_KINDS:
            problems.append(f"road.json fatigue: tiredKindWeight '{kind}' isn't one of {', '.join(ROAD_KINDS)}")

    game_items = load(pathlib.Path(DEFAULT_GAME) / "SPT_Runtime" / "SPT_Data" / "database" / "templates" / "items.json")
    night = road.get("night")
    if night is not None:
        for key in ("from", "until"):
            if not re.fullmatch(r"([01]\d|2[0-3]):[0-5]\d", str(night.get(key) or "")):
                problems.append(f"road.json night: '{key}' must read \"HH:MM\"")
        tiers = night.get("tiers") or []
        if len(tiers) < 2:
            problems.append("road.json night: at least two tiers, the first being in the dark")
        ids = [t.get("id") for t in tiers]
        if len(set(ids)) != len(ids):
            problems.append("road.json night: a tier id is used twice")
        for i, tier in enumerate(tiers):
            label = f"road.json night tier '{tier.get('id') or i}'"
            for key in sorted(set(tier) - ROAD_NIGHT_TIER_KEYS):
                problems.append(f"{label}: unknown key '{key}'")
            for key in ("id", "name", "line", "effect", "told"):
                if not str(tier.get(key) or "").strip():
                    problems.append(f"{label}: no '{key}'")
            if "{{char}}" in json.dumps({k: v for k, v in tier.items() if k != "told"}):
                problems.append(f"{label}: only 'told' has {{{{char}}}} in it")
            matches = tier.get("parents") or tier.get("slots") or tier.get("nightVisionProps")
            if i == 0 and matches:
                problems.append(f"{label}: the first tier is walking in the dark and matches no gear")
            if i > 0 and not matches:
                problems.append(f"{label}: matches no gear (parents, slots or nightVisionProps)")
            for parent in tier.get("parents") or []:
                if game_items is not None and parent not in game_items:
                    problems.append(f"{label}: parent '{parent}' isn't in the game's items")
            if not 0.5 <= tier.get("minutes", 1) <= 3:
                problems.append(f"{label}: minutes is a factor from 0.5 to 3")
            if not 0 <= tier.get("quiet", 0) <= 0.5:
                problems.append(f"{label}: quiet is added to the chance of a quiet road, 0 to 0.5")
            if not 0 <= tier.get("fatigue", 0) <= 50:
                problems.append(f"{label}: fatigue should be 0 to 50")
            for kind, factor in (tier.get("kindWeight") or {}).items():
                if kind not in ROAD_KINDS or not 0 <= factor <= 5:
                    problems.append(f"{label}: kindWeight '{kind}' should be a kind and a factor from 0 to 5")
        for key in sorted(set(night) - {"from", "until", "tiers", "extra", "notLight", "mounts"}):
            problems.append(f"road.json night: unknown key '{key}'")
        for parent in night.get("mounts") or []:
            if game_items is not None and parent not in game_items:
                problems.append(f"road.json night mounts: '{parent}' isn't in the game's items")
        for tpl, tier in (night.get("extra") or {}).items():
            if game_items is not None and tpl not in game_items:
                print(f"  note: road.json night extra '{tpl}' isn't in the game's own items (a mod's, presumably)")
            if tier not in ids:
                problems.append(f"road.json night extra '{tpl}': '{tier}' isn't a tier")

    sleep = road.get("sleep")
    if sleep is not None:
        for kind in sorted(set(sleep) - {"camp", "post", "trader"}):
            problems.append(f"road.json sleep: unknown kind '{kind}' (camp, post, trader)")
        for kind, rules in sleep.items():
            label = f"road.json sleep {kind}"
            for key in sorted(set(rules or {}) - ROAD_SLEEP_KEYS):
                problems.append(f"{label}: unknown key '{key}'")
            if not isinstance(rules.get("minutes", 480), int) or not 60 <= rules.get("minutes", 480) <= 900:
                problems.append(f"{label}: minutes should be a whole number from 60 to 900")
            if not 0 <= rules.get("fatigue", 0) <= top:
                problems.append(f"{label}: fatigue (what is left after) should be from 0 to max")
            if not str(rules.get("told") or "").strip():
                problems.append(f"{label}: no 'told'")
            if "{{char}}" in json.dumps({k: v for k, v in rules.items() if k != "told"}):
                problems.append(f"{label}: only 'told' has {{{{char}}}} in it")
            prices = rules.get("priceByLoyalty") or []
            if any(not isinstance(p, int) or p < 0 for p in prices + [rules.get("price", 0)]):
                problems.append(f"{label}: prices are whole roubles, 0 or more")
        camp = sleep.get("camp")
        if camp is not None:
            for key in ("title", "line"):
                if not str(camp.get(key) or "").strip():
                    problems.append(f"road.json sleep camp: no '{key}'")
            if not camp.get("texts"):
                problems.append("road.json sleep camp: no texts for a quiet night")
            if not 0 <= camp.get("quietChance", 1) <= 1:
                problems.append("road.json sleep camp: quietChance should be between 0 and 1")
        if sleep.get("trader") is not None and not sleep["trader"].get("priceByLoyalty") and not sleep["trader"].get("price"):
            problems.append("road.json sleep trader: no price")
    if any(e.get("camp") for e in road.get("encounters") or []) and not (sleep or {}).get("camp"):
        problems.append("road.json: camp encounters, but no \"sleep\": {\"camp\"} to roll them")


DAY_PARTS = ("night", "early-morning", "morning", "afternoon", "evening", "late-evening")


def check_lines(label, lines, problems):
    """Lines of what she is doing read on after "she is": lower case, no placeholders, no full stop."""
    for line in lines:
        if not str(line).strip() or "{{" in line or line.strip() != line or line.endswith(".") or line[:1].isupper():
            problems.append(f"{label}: '{line}' should read on after \"she is\": lower case, no placeholders, no full stop")


# Poses of our own (HideoutPose.cs), and the game's mannequin poses that suit her (the rest are jokes)
STAND_POSES = ("table", "arms", "mug", "counter", "chairback", "desk", "radio", "sit", "stool", "bench", "sofa", "read", "lie", "asleep", "standing", "preorder_1_right", "preorder_2_left", "preorder_3_center")


def check_work(card, folder, problems):
    """card.json "work": where she can be put to work in the hideout, and how much faster crafts run there."""
    work = card["work"]
    unlocks = card.get("unlocks", {})
    cap = work.get("cap", 0.35)
    if not 0 < cap < 0.9:
        problems.append("work: cap is a share of a craft's time, above 0 and below 0.9")
    areas = work.get("areas", {})
    if not areas:
        problems.append("work: no areas")
    for name, area in areas.items():
        label = f"work area '{name}'"
        if name not in HIDEOUT_AREAS:
            problems.append(f"{label}: not a hideout area (one of {', '.join(HIDEOUT_AREAS)})")
        if area.get("needs") and area["needs"] not in unlocks:
            problems.append(f"{label}: waits for the unlock '{area['needs']}', which isn't declared under \"unlocks\" in card.json")
        if not 0 < area.get("base", 0) <= cap:
            problems.append(f"{label}: base must be above 0 and no more than the cap")
        if not [l for l in area.get("lines", []) if str(l).strip()]:
            problems.append(f"{label}: no lines (what she is doing there)")
        check_lines(label, area.get("lines", []), problems)
    # Her routine is keyed by relationship stage: the highest key at or below hers applies
    stages = len(card.get("stages", []))
    routine = work.get("routine", {})
    if routine and "0" not in routine:
        problems.append("work routine: needs an entry for stage 0, or she has nothing to do at the start")
    for stage, entry in routine.items():
        label = f"work routine stage {stage}"
        if not stage.isdigit() or int(stage) >= stages:
            problems.append(f"{label}: not a relationship stage (0 to {stages - 1})")
        sleep = entry.get("sleep", "")
        if sleep and not re.fullmatch(r"([01]\d|2[0-3]):[0-5]\d-([01]\d|2[0-3]):[0-5]\d", sleep):
            problems.append(f"{label}: sleep must read \"HH:MM-HH:MM\", not '{sleep}'")
        for part, lines in entry.get("lines", {}).items():
            if part not in DAY_PARTS:
                problems.append(f"{label}: '{part}' is not a part of the day ({', '.join(DAY_PARTS)})")
            check_lines(f"{label} {part}", lines, problems)
        missing = [p for p in DAY_PARTS if not entry.get("lines", {}).get(p)]
        if missing:
            problems.append(f"{label}: nothing for {', '.join(missing)}")
    # Lines that hold only while an area stands at some level, added to the routine's own
    for i, entry in enumerate(work.get("home", [])):
        label = f"work home line {i + 1} ({entry.get('area')})"
        if set(entry) - {"area", "level", "until", "stage", "untilStage", "lines"}:
            problems.append(f"{label}: unknown keys")
        if entry.get("area") not in HIDEOUT_AREAS:
            problems.append(f"{label}: not a hideout area")
        if entry.get("level", 0) > entry.get("until", 99) or entry.get("stage", 0) > entry.get("untilStage", 99) or not {"level", "until"} & set(entry):
            problems.append(f"{label}: needs 'level' (from) or 'until' (the last level it holds at), lowest first, and the same for its stages")
        for part, lines in entry.get("lines", {}).items():
            if part not in DAY_PARTS:
                problems.append(f"{label}: '{part}' is not a part of the day ({', '.join(DAY_PARTS)})")
            check_lines(f"{label} {part}", lines, problems)
    # Where she is in the hideout. A place naming her line goes first, then the first of the area her line is about, then the one with no area
    stands = work.get("stands", [])
    if sum(1 for s in stands if not s.get("area")) != 1:
        problems.append("work stands: needs one place with no area, for when no other fits")
    placed, reached = {}, set()
    said = {line for entry in [*work.get("routine", {}).values(), *work.get("home", [])]
            for lines in entry.get("lines", {}).values() for line in lines}
    said |= {(load(path) or {}).get("trigger", {}).get("line") for path in (folder / "scenes").glob("low-*.json")}
    for i, stand in enumerate(stands):
        label = f"work stand {i + 1} ({stand.get('area') or 'anywhere else'})"
        if set(stand) - {"area", "level", "until", "x", "y", "z", "facing", "pose", "lines", "holds", "clears", "chair", "asleep"}:
            problems.append(f"{label}: unknown keys")
        pose, asleep, lines = stand.get("pose", "standing"), stand.get("asleep", False), stand.get("lines", [])
        if any(not isinstance(stand.get(k), (int, float)) for k in ("x", "y", "z", "facing")):
            problems.append(f"{label}: needs x, y, z and facing, as F9 notes them")
        if pose not in STAND_POSES:
            problems.append(f"{label}: pose must be one of {', '.join(STAND_POSES)}")
        if (pose == "asleep") != asleep:
            problems.append(f"{label}: the pose \"asleep\" and \"asleep\": true go together")
        if stand.get("holds") and pose not in ("mug", "counter", "read"):
            problems.append(f"{label}: she only holds something in the poses mug, counter and read")
        chair = stand.get("chair")
        if chair is not None and (set(chair) != {"copy", "x", "y", "z", "facing"} or not chair["copy"]
                                  or any(not isinstance(chair[k], (int, float)) for k in ("x", "y", "z", "facing"))
                                  or max(abs(chair[k] - stand[k]) for k in ("x", "y", "z")) > 0.5):
            problems.append(f"{label}: a chair needs copy (its name in the game's scene), x, y, z and facing, and stands where she sits")
        if not stand.get("area"):
            if lines or asleep or {"level", "until"} & set(stand):
                problems.append(f"{label}: the usual place has no level, no lines of its own, and isn't where she sleeps")
            continue
        if stand["area"] not in HIDEOUT_AREAS:
            problems.append(f"{label}: not a hideout area")
        levels = set(range(stand.get("level", 0), stand.get("until", 9) + 1))
        if not levels:
            problems.append(f"{label}: its levels are empty")
        if asleep and lines:
            problems.append(f"{label}: asleep she has no line")
        for line in lines:
            if line not in said:
                problems.append(f"{label}: '{line}' is no line of her routine, home or a bad day")
            # In two areas is fine (a book: the armchair, or the sofa while there is none); twice in one, the second is never used
            if levels & placed.setdefault((stand["area"], line), set()):
                problems.append(f"{label}: '{line}' has a place in this area already")
            placed[stand["area"], line] |= levels
        # With no line of its own it can only be the area's first
        for level in levels if not asleep else ():
            if (stand["area"], level) in reached and not lines:
                problems.append(f"{label}: never used, another place of this area comes first and this one names no line")
                break
            reached.add((stand["area"], level))
    for name, area in areas.items():
        for part, lines in area.get("at", {}).items():
            if part not in DAY_PARTS:
                problems.append(f"work area '{name}': '{part}' is not a part of the day ({', '.join(DAY_PARTS)})")
            check_lines(f"work area '{name}' at {part}", lines, problems)
    for boost in work.get("boosts", []):
        label = f"work boost '{boost.get('needs')}'"
        if boost.get("needs") not in unlocks:
            problems.append(f"{label}: waits for the unlock '{boost.get('needs')}', which isn't declared under \"unlocks\" in card.json")
        if boost.get("area") not in areas:
            problems.append(f"{label}: names an area that isn't under work.areas ('{boost.get('area')}')")
        if not 0 < boost.get("add", 0) < 1:
            problems.append(f"{label}: add must be a share above 0")


def idle_lines(card, stage, levels):
    """What she may be doing with nothing to do, at a relationship stage and with the hideout at `levels` (area name -> level)."""
    work = card.get("work", {})
    routine = work.get("routine", {})
    at = max((int(k) for k in routine if int(k) <= stage), default=None)
    groups = [routine[str(at)]["lines"]] if at is not None else []
    groups += [h["lines"] for h in work.get("home", []) if h.get("level", 0) <= levels.get(h["area"], 0) <= h.get("until", 99)
               and h.get("stage", 0) <= stage <= h.get("untilStage", 99)]
    return {line for lines in groups for part in lines.values() for line in part}


def hideout_levels(pmc):
    """Area name -> level, from a profile."""
    built = {a["type"]: a.get("level") or 0 for a in pmc["Hideout"]["Areas"]}
    return {name: built.get(number, 0) for name, number in HIDEOUT_AREAS.items()}


def check_runs(runs, card, problems, notes):
    """runs.json: the rules of her loot runs. Checked for shape and for her lines, not against the game's items."""
    if "runs" not in card.get("unlocks", {}):
        problems.append("runs.json exists but card.json declares no unlock 'runs', so nothing opens them")
    types = runs.get("types", [])
    for run_type in types:
        label = f"runs.json type '{run_type.get('id')}'"
        for key in ("id", "name", "blurb", "ask"):
            if not str(run_type.get(key, "")).strip():
                problems.append(f"{label}: no {key}")
        if not 0 <= run_type.get("danger", -1) <= 1:
            problems.append(f"{label}: danger must be between 0 and 1")
        if run_type.get("budget", 0) <= 0:
            problems.append(f"{label}: needs a budget in roubles")
        if not run_type.get("itemTypes") or any(len(t) != 24 for t in run_type.get("itemTypes", [])):
            problems.append(f"{label}: itemTypes must be item parent ids")
        if not run_type.get("containers") or any(len(c) != 24 for c in run_type.get("containers", [])):
            problems.append(f"{label}: containers must be container ids from a map's static loot table")
    if len({t.get("id") for t in types}) != len(types):
        problems.append("runs.json: two run types share an id")
    for run_type in types:
        if run_type.get("needs") and run_type["needs"] not in card.get("unlocks", {}):
            problems.append(f"runs.json type '{run_type.get('id')}': waits for the unlock '{run_type['needs']}', which isn't declared under \"unlocks\" in card.json")
    if types and all(t.get("needs") for t in types):
        problems.append("runs.json types: every kind of run waits for an unlock, so none is offered when runs open")

    # Perks: each waits for an unlock a scene records, and changes the numbers by a factor
    perks = runs.get("perks", [])
    for perk in perks:
        label = f"runs.json perk '{perk.get('name') or perk.get('unlock')}'"
        if not str(perk.get("name", "")).strip() or not str(perk.get("blurb", "")).strip():
            problems.append(f"{label}: needs a name and a blurb for the page")
        if perk.get("unlock") not in card.get("unlocks", {}):
            problems.append(f"{label}: waits for the unlock '{perk.get('unlock')}', which isn't declared under \"unlocks\" in card.json")
        for factor in ("danger", "loss", "recovery", "eat", "drink"):
            if perk.get(factor, 1) <= 0:
                problems.append(f"{label}: {factor} is a factor and must be above 0")
        if not isinstance(perk.get("wish", 0), int) or perk.get("wish", 0) < 0:
            problems.append(f"{label}: wish is how many more things her wish list holds, a whole number")
    if len({p.get("unlock") for p in perks}) != len(perks):
        problems.append("runs.json perks: two perks wait for the same unlock")
    for tpl, worth in runs.get("worth", {}).items():
        if len(tpl) != 24 or not isinstance(worth, (int, float)) or worth <= 0:
            problems.append(f"runs.json worth: '{tpl}' must be an item id with a price in roubles above 0")

    places = runs.get("places", [])
    for place in places:
        label = f"runs.json place '{place.get('id')}'"
        if not str(place.get("id", "")).strip() or not str(place.get("name", "")).strip():
            problems.append(f"{label}: needs an id and a name")
        if place.get("refuses"):
            continue
        if place.get("needs") and place["needs"] not in card.get("unlocks", {}):
            problems.append(f"{label}: waits for the unlock '{place['needs']}', which isn't declared under \"unlocks\" in card.json")
        if not place.get("maps"):
            problems.append(f"{label}: no maps to draw loot from")
        if not str(place.get("blurb", "")).strip():
            problems.append(f"{label}: no blurb")
        if place.get("danger", 0) <= 0 or place.get("value", 0) <= 0:
            problems.append(f"{label}: danger and value must be above 0")
        for focus in set(place.get("focus", {})) - {t.get("id") for t in types}:
            problems.append(f"{label}: focus names a run type that doesn't exist ('{focus}')")
    if len({pl.get("id") for pl in places}) != len(places):
        problems.append("runs.json: two places share an id")
    if places and (places[0].get("opensAfter", 0) != 0 or places[0].get("refuses")):
        problems.append("runs.json places: the first place must be open from the start")
    # A place the story opens (needs) sits where it fits by danger and value; the others open by runs, in order
    opening = [pl.get("opensAfter", 0) for pl in places if not pl.get("refuses") and not pl.get("needs")]
    if opening != sorted(opening):
        problems.append("runs.json places: list the places that open by runs in the order they open")

    pools = runs.get("keyPools", {})
    for pool_id, pool in pools.items():
        if not pool.get("itemTypes") or any(len(t) != 24 for t in pool.get("itemTypes", [])):
            problems.append(f"runs.json keyPools '{pool_id}': itemTypes must be item parent ids")
        if not 0 < pool.get("minPrice", 0) < pool.get("maxPrice", 0):
            problems.append(f"runs.json keyPools '{pool_id}': needs a minPrice below its maxPrice")
    listed = [key.get("tpl") for key in runs.get("keys", [])]
    going = {pl.get("id") for pl in places if not pl.get("refuses")}
    for key in runs.get("keys", []):
        label = f"runs.json key '{key.get('name') or key.get('tpl')}'"
        if len(str(key.get("tpl", ""))) != 24:
            problems.append(f"{label}: tpl must be the key's item id")
        if key.get("place") not in going:
            problems.append(f"{label}: its place '{key.get('place')}' isn't somewhere she goes")
        if key.get("pool") not in pools:
            problems.append(f"{label}: no keyPools entry '{key.get('pool')}'")
        if key.get("budget", 0) <= 0:
            problems.append(f"{label}: needs a budget in roubles")
        if key.get("needs") and key["needs"] not in listed:
            problems.append(f"{label}: needs a key that isn't in the list")
    if len(set(listed)) != len(listed):
        problems.append("runs.json keys: the same key is listed twice")

    kit = runs.get("kit", {})
    full = (sum(kit.get(key, 0) for key in ("gunValue", "rounds", "penetration", "sidearm", "bodyArmor", "helmet", "headset", "healing",
                                           "painkiller", "food", "drink", "carry"))
            + kit.get("treatment", 0) * kit.get("treatmentMax", 0) + kit.get("stim", 0) * kit.get("stimMax", 0)
            + kit.get("grenade", 0) * kit.get("grenadeMax", 0))
    if abs(full - 100) > 0.01:
        problems.append(f"runs.json kit: a full kit adds up to {full:g} points, not 100")

    outcomes = ("haul", "empty", "hurt")
    for outcome in set(runs.get("loss", {})) | set(runs.get("wear", {}).get("intensity", {})) | set(runs.get("wear", {}).get("grenade", {})):
        if outcome not in outcomes:
            problems.append(f"runs.json: unknown outcome '{outcome}' (use haul, empty, hurt)")
    slots = {"loose", "key", "Backpack", "Eyewear", "Earpiece", "Headwear", "FaceCover", "Holster", "SecondPrimaryWeapon", "FirstPrimaryWeapon",
             "TacticalVest", "ArmorVest", "ArmBand", "Scabbard"}
    for outcome, chances in runs.get("loss", {}).items():
        for slot in set(chances) - slots:
            problems.append(f"runs.json loss.{outcome}: unknown slot '{slot}'")

    recovery = runs.get("recovery", {})
    if not recovery.get("treat"):
        problems.append("runs.json recovery: no 'treat' list, so nothing the player hands her treats an injury")
    for rate in recovery.get("treat", []):
        if len(str(rate.get("item", ""))) != 24 or rate.get("per", 0) <= 0:
            problems.append(f"runs.json recovery.treat: each entry needs an item id (an item or a parent) and a 'per' above 0: {rate}")
    if not 0 < recovery.get("treatShare", 0) <= 1:
        problems.append("runs.json recovery: treatShare must be above 0 and at most 1")
    lines = runs.get("lines", {})
    spoken = [(f"type '{t.get('id')}' ask", t.get("ask", "")) for t in types]
    spoken += [(f"place '{pl.get('id')}' go", pl["go"]) for pl in places if pl.get("go")]
    refusals = [(f"place '{pl.get('id')}' refuses", pl["refuses"]) for pl in places if pl.get("refuses")]
    for key in ("haul", "empty"):
        if not lines.get(key):
            problems.append(f"runs.json lines: nothing for '{key}'")
        spoken += [(key, line) for line in lines.get(key, [])]
    for injury in runs.get("recovery", {}).get("injuries", []):
        if not lines.get("hurt", {}).get(injury.get("id")):
            problems.append(f"runs.json lines.hurt: nothing for the injury '{injury.get('id')}'")
    for injury, said in lines.get("hurt", {}).items():
        spoken += [(f"hurt.{injury}", line) for line in said]
    for key in ("noWeapon", "noMedical", "benched", "notYet", "treated", "nothingToTreat", "treatedEnough", "healed"):
        if not lines.get(key, "").strip():
            problems.append(f"runs.json lines: no '{key}'")
        spoken.append((key, lines.get(key, "")))
    along = runs.get("along")
    if along is not None:
        label = "runs.json along"
        for key in sorted(set(along) - {"name", "blurb", "ask", "away", "difficulty", "hurtBelow", "hurtInjury", "lines", "opensAfter", "orStage", "limbHealth", "headHealth",
                                         "refusesUntil", "waits", "sentHome", "goesHome"}):
            problems.append(f"{label}: unknown key '{key}'")
        for key in ("name", "blurb", "away"):
            if not str(along.get(key, "")).strip():
                problems.append(f"{label}: no {key}")
        if not along.get("ask"):
            problems.append(f"{label}: no 'ask' lines (her answer when asked along)")
        if along.get("difficulty", "normal") not in ("easy", "normal", "hard", "impossible"):
            problems.append(f"{label}: difficulty must be easy, normal, hard or impossible")
        if not isinstance(along.get("opensAfter", 0), int) or along.get("opensAfter", 0) < 0:
            problems.append(f"{label}: opensAfter must be a whole number of runs, 0 or more")
        if not isinstance(along.get("limbHealth", 0), int) or along.get("limbHealth", 0) < 0:
            problems.append(f"{label}: limbHealth must be a whole number, 0 or more (0 = the game's own)")
        if not isinstance(along.get("headHealth", 0), int) or along.get("headHealth", 0) < 0:
            problems.append(f"{label}: headHealth must be a whole number, 0 or more (0 = the game's own 35)")
        if along.get("orStage", 0) not in range(0, 5):
            problems.append(f"{label}: orStage must be a story stage from 0 to 4 (0: no story rule)")
        if not 0 <= along.get("hurtBelow", 0.4) <= 1:
            problems.append(f"{label}: hurtBelow is a share of her health, 0 to 1")
        injuries = {i.get("id") for i in recovery.get("injuries", [])}
        if along.get("hurtInjury") and along["hurtInjury"] not in injuries:
            problems.append(f"{label}: hurtInjury '{along['hurtInjury']}' isn't one of recovery.injuries")
        for outcome in ("out", "hurt", "withdrew"):
            if not (along.get("lines") or {}).get(outcome):
                problems.append(f"{label}.lines: nothing for '{outcome}'")
        for outcome in sorted(set(along.get("lines") or {}) - {"out", "hurt", "withdrew"}):
            problems.append(f"{label}.lines: unknown outcome '{outcome}' (use out, hurt, withdrew)")
        until = along.get("refusesUntil")
        if until and not (pathlib.Path(__file__).resolve().parent.parent / "Server" / "Characters" / "rhea" / "scenes" / f"{until}.json").exists():
            problems.append(f"{label}: refusesUntil '{until}' isn't one of her scenes")
        if until and not along.get("waits"):
            problems.append(f"{label}: refusesUntil without 'waits' (what she says when she waits out a raid there)")
        if not along.get("sentHome") or not along.get("goesHome"):
            problems.append(f"{label}: 'sentHome' (the note) and 'goesHome' (her lines) say what happens when she is sent home from a trip")
        spoken += [("along ask", line) for line in along.get("ask", [])] + [("along away", along.get("away", ""))]
        refusals += [("along waits", along.get("waits", ""))]
        spoken += [("along goesHome", line) for line in along.get("goesHome", [])]
        spoken += [(f"along.{outcome}", line) for outcome, said in (along.get("lines") or {}).items() for line in said]
        if not card.get("appearance"):
            problems.append(f"{label}: card.json has no 'appearance', so she has no look to come along in")
        notes.append(f"runs.json along: {len(along.get('ask', []))} ask line(s), {sum(len(v) for v in (along.get('lines') or {}).values())} line(s) after")
    for where, line in spoken + refusals:
        # These go to the game's messenger as they are: plain speech, no placeholders, no stage directions
        if "{{" in line or "*" in line:
            problems.append(f"runs.json line ({where}): plain speech only, no {{{{placeholders}}}} or *actions*")
    for where, line in spoken:
        if "woods" in line.lower():
            problems.append(f"runs.json line ({where}): she does not go to Woods")
    spoken += refusals
    notes.append(f"runs.json: {len(types)} run types, {len(places)} places, {len(listed)} keys, {len(spoken)} lines, {sum(len(line.split()) for _, line in spoken)} words")


def start_conditions(quest):
    """(level needed, [ids of the quests it follows])."""
    level, after = 0, []
    for condition in quest.get("conditions", {}).get("AvailableForStart", []):
        if condition.get("conditionType") == "Level":
            level = condition.get("value", 0)
        elif condition.get("conditionType") == "Quest":
            after.append(condition.get("target"))
    return level, after


def chain(character):
    folder = ROOT / character
    quests = load(folder / "trader" / "quests.json") or {}
    scenes = [load(path) for path in sorted((folder / "scenes").glob("*.json"))]
    map_names = {map_id: name for name, map_id in MAPS.items()}
    for quest_id, quest in sorted(quests.items(), key=lambda item: (start_conditions(item[1])[0], item[1].get("QuestName", ""))):
        level, after = start_conditions(quest)
        follows = ", ".join(quests.get(a, {}).get("QuestName", a) for a in after) or "-"
        objectives = []
        for condition in quest.get("conditions", {}).get("AvailableForFinish", []):
            kind = condition.get("conditionType")
            if kind == "CounterCreator":
                kind = "+".join(c.get("conditionType", "?") for c in condition.get("counter", {}).get("conditions", []) if c.get("conditionType") != "Location")
                if kind == "Kills":
                    kind = f"Kills x{condition.get('value')}"
            objectives.append(kind + (" (in raid)" if condition.get("onlyFoundInRaid") and kind == "HandoverItem" else ""))
        after_it = [s for s in scenes if s.get("trigger", {}).get("quest") == quest_id]
        told = ", ".join(s["id"] + (f" -> stage {s['effects']['stage']}" if "stage" in s.get("effects", {}) else "")
                         + "".join(f" + {u}" for u in s.get("effects", {}).get("unlocks", [])) for s in after_it) or "no scene"
        print(f"  lvl {level:>2}  {quest.get('QuestName', quest_id):<22} after {follows:<18} {map_names.get(quest.get('location'), '?'):<11} "
              f"{', '.join(objectives):<40} {told}")
    for scene in sorted(scenes, key=lambda s: (s.get("trigger", {}).get("area", ""), s.get("trigger", {}).get("level", 1))):
        trigger = scene.get("trigger", {})
        if trigger.get("on") == "hideoutArea":
            print(f"  hideout  {trigger.get('area')} level {trigger.get('level', 1)}: {scene['id']}")
    return 0


def hideout(character, game, only):
    """Each area level by level: what the game says it is, what her card says, and the scene for it."""
    names = load(pathlib.Path(game) / "SPT_Runtime" / "SPT_Data" / "database" / "locales" / "global" / "en.json")
    if not names:
        sys.exit(f"Game database not found under {game}")
    card = load(ROOT / character / "card.json") or {}
    texts = card.get("hideout", {}).get("areas", {})
    scenes = {}
    for path in sorted((ROOT / character / "scenes").glob("*.json")):
        trigger = load(path).get("trigger", {})
        if trigger.get("on") == "hideoutArea":
            scenes[(trigger.get("area"), trigger.get("level", 1))] = path.stem
    wanted = [a for a in HIDEOUT_AREAS if a.lower() in {o.lower() for o in only}] if only else list(texts)
    if not wanted:
        sys.exit(f"No such area. Areas: {', '.join(HIDEOUT_AREAS)}")
    for area in wanted:
        number = HIDEOUT_AREAS[area]
        print(f"\n{area} ({names.get(f'hideout_area_{number}_name', '?')})")
        print(f"  not built  card: {texts.get(area, {}).get('missing') or '-'}")
        level = 1
        while names.get(f"hideout_area_{number}_stage_{level}_description"):
            print(f"  level {level}    game: {names[f'hideout_area_{number}_stage_{level}_description']}")
            print(f"             card: {texts.get(area, {}).get('levels', {}).get(str(level)) or '-'}")
            print(f"             scene: {scenes.get((area, level), '-')}")
            level += 1
    return 0


def scaffold(character, args):
    folder = ROOT / character / "trader"
    card = load(ROOT / character / "card.json")
    quests, locale = load(folder / "quests.json") or {}, load(folder / "locale.json") or {}
    database = pathlib.Path(args.game) / "SPT_Runtime" / "SPT_Data" / "database"
    names = load(database / "locales" / "global" / "en.json") or {}
    items = load(database / "templates" / "items.json") or {}
    slug = args.value[0] if args.value else sys.exit("Give the quest's slug, e.g. boil-order")
    if not args.name:
        sys.exit("Give the quest's name with --name")

    def new_id(label):
        return stable_id(character, f"quest/{slug}{'/' + label if label else ''}")

    own = {i["id"]: i for i in load(folder / "items.json") or []}

    def split(spec):
        tpl, _, count = spec.partition(":")
        if items and tpl not in items and tpl not in own:
            sys.exit(f"No item with id {tpl} in the game data or in trader/items.json")
        return tpl, int(count or 1)

    def item_name(tpl):
        return own[tpl]["name"] if tpl in own else names.get(f"{tpl} Name", tpl)

    quest_id = new_id("")
    if quest_id in quests:
        sys.exit(f"{slug} is already in quests.json")
    map_id = MAPS.get(args.map) or sys.exit(f"Unknown map '{args.map}'; one of {', '.join(MAPS)}")
    texts, finish, start = {}, [], []

    def hand_over(tpl, count, in_raid):
        common = {"dogtagLevel": 0, "dynamicLocale": False, "globalQuestCounterId": "", "isEncoded": False, "maxDurability": 100,
                  "minDurability": 0, "onlyFoundInRaid": in_raid, "parentId": "", "target": [tpl], "value": count, "visibilityConditions": []}
        if in_raid:
            find = new_id(f"find-{tpl}")
            finish.append({"conditionType": "FindItem", "countInRaid": False, "id": find, "index": len(finish), **common})
            texts[find] = f"Find in raid: {item_name(tpl)}"
        give = new_id(f"handover-{tpl}")
        finish.append({"conditionType": "HandoverItem", "id": give, "index": len(finish), **common})
        texts[give] = f"Hand over{' the found in raid' if in_raid else ''}: {item_name(tpl)}"

    for spec in args.visit:
        visit = new_id(f"visit-{spec}")
        finish.append({
            "completeInSeconds": 0, "conditionType": "CounterCreator",
            "counter": {"conditions": [{"conditionType": "VisitPlace", "dynamicLocale": False, "id": new_id(f"visit-{spec}/place"), "target": spec, "value": 1}],
                        "id": new_id(f"visit-{spec}/counter")},
            "doNotResetIfCounterCompleted": False, "dynamicLocale": False, "globalQuestCounterId": "", "id": visit, "index": len(finish),
            "isNecessary": False, "isResetOnConditionFailed": False, "oneSessionOnly": False, "parentId": "", "type": "Exploration", "value": 1,
            "visibilityConditions": []})
        texts[visit] = f"TODO locate {spec}"
    for spec in args.leave:
        zone, _, tpl = spec.partition(":")
        tpl, _ = split(tpl)
        leave = new_id(f"leave-{zone}-{tpl}")
        finish.append({"conditionType": "LeaveItemAtLocation", "dogtagLevel": 0, "dynamicLocale": False, "globalQuestCounterId": "", "id": leave,
                       "index": len(finish), "isEncoded": False, "maxDurability": 100, "minDurability": 0, "onlyFoundInRaid": False, "parentId": "",
                       "plantTime": 15, "target": [tpl], "value": 1, "visibilityConditions": [], "zoneId": zone})
        texts[leave] = f"TODO leave {item_name(tpl)} at {zone}"
    for spec in args.kill:
        role, _, count = spec.partition(":")
        if role not in KILL_ROLES:
            sys.exit(f"--kill {role}: one of {', '.join(KILL_ROLES)}")
        kill = new_id(f"kill-{role}")
        counted = [{"bodyPart": [], "compareMethod": ">=", "conditionType": "Kills", "daytime": {"from": 0, "to": 0},
                    "distance": {"compareMethod": ">=", "value": 0}, "dynamicLocale": False, "enemyEquipmentExclusive": [],
                    "enemyEquipmentInclusive": [], "enemyHealthEffects": [], "id": new_id(f"kill-{role}/kills"), "resetOnSessionEnd": False,
                    "savageRole": [role], "target": "Savage", "value": 1, "weapon": [], "weaponCaliber": [], "weaponModsExclusive": [],
                    "weaponModsInclusive": []}]
        if args.map in RAID_NAMES:
            counted.append({"conditionType": "Location", "dynamicLocale": False, "id": new_id(f"kill-{role}/where"), "target": [RAID_NAMES[args.map]]})
        finish.append({
            "completeInSeconds": 0, "conditionType": "CounterCreator", "counter": {"conditions": counted, "id": new_id(f"kill-{role}/counter")},
            "doNotResetIfCounterCompleted": False, "dynamicLocale": False, "globalQuestCounterId": "", "id": kill, "index": len(finish),
            "isNecessary": False, "isResetOnConditionFailed": False, "oneSessionOnly": False, "parentId": "", "type": "Elimination",
            "value": int(count or 1), "visibilityConditions": []})
        texts[kill] = f"Eliminate {KILL_ROLES[role]}" + (f" on {args.map.capitalize()}" if args.map in RAID_NAMES else "")
    for spec in args.pickup:
        # One of her own quest items: it lies in the map (Server/db/CustomLootspawns) and is never "found in raid"
        tpl, _ = split(spec)
        if not own.get(tpl, {}).get("questItem"):
            sys.exit(f"--pickup {tpl}: not a quest item in trader/items.json (\"questItem\": true)")
        common = {"dogtagLevel": 0, "dynamicLocale": False, "globalQuestCounterId": "", "isEncoded": False, "maxDurability": 100,
                  "minDurability": 0, "onlyFoundInRaid": False, "parentId": "", "target": [tpl], "value": 1}
        find, give = new_id(f"pickup-{tpl}"), new_id(f"handover-{tpl}")
        finish.append({"conditionType": "FindItem", "countInRaid": False, "id": find, "index": len(finish), **common, "visibilityConditions": []})
        finish.append({"conditionType": "HandoverItem", "id": give, "index": len(finish), **common,
                       "visibilityConditions": [{"conditionType": "CompleteCondition", "id": new_id(f"handover-{tpl}/after"), "target": find}]})
        texts[find] = f"TODO find {item_name(tpl)}"
        texts[give] = f"Hand over: {item_name(tpl)}"
    for spec in args.find:
        hand_over(*split(spec), True)
    for spec in args.handover:
        hand_over(*split(spec), False)
    if not finish:
        sys.exit("Give at least one objective: --handover, --find, --pickup, --visit, --leave or --kill")

    if args.level > 1:
        start.append({"compareMethod": ">=", "conditionType": "Level", "dynamicLocale": False, "globalQuestCounterId": "", "id": new_id("start/level"),
                      "index": len(start), "parentId": "", "value": args.level, "visibilityConditions": []})
    for earlier in args.after:
        earlier_id = stable_id(character, f"quest/{earlier}")
        if earlier_id not in quests:
            sys.exit(f"--after {earlier}: no such quest in quests.json")
        start.append({"availableAfter": 0, "conditionType": "Quest", "dispersion": 0, "dynamicLocale": False, "globalQuestCounterId": "",
                      "id": new_id(f"start/after-{earlier}"), "index": len(start), "parentId": "", "status": [4], "target": earlier_id,
                      "visibilityConditions": []})

    def reward(kind, label, **fields):
        return {"availableInGameEditions": [], "gameMode": ["regular", "pve"], "id": new_id(f"reward/{label}"), "isHidden": False, "type": kind,
                "unknown": False, **fields}

    rewards = []
    if args.xp:
        rewards.append(reward("Experience", "xp", value=args.xp))
    if args.standing:
        rewards.append(reward("TraderStanding", "standing", target=card["traderId"], value=args.standing))
    for spec in args.reward:
        tpl, count = split(spec)
        stacked = tpl == ROUBLES or items.get(tpl, {}).get("_props", {}).get("StackMaxSize", 1) >= count > 1
        given = [{"_id": new_id(f"reward/{tpl}/item{'' if n == 0 else n}"), "_tpl": tpl, "upd": {"StackObjectsCount": count if stacked else 1}}
                 for n in range(1 if stacked else count)]
        rewards.append(reward("Item", tpl, findInRaid=False, isEncoded=False, target=given[0]["_id"], value=count, items=given))
    started = []
    for spec in args.give:
        tpl, count = split(spec)
        given = [{"_id": new_id(f"given/{tpl}/item{'' if n == 0 else n}"), "_tpl": tpl, "upd": {"StackObjectsCount": 1}} for n in range(count)]
        started.append({**reward("Item", f"given-{tpl}", findInRaid=False, isEncoded=False, target=given[0]["_id"], value=count, items=given),
                        "id": new_id(f"given/{tpl}")})
    unlocks = {}
    assort = load(folder / "assort.json") or {}
    for tpl in args.unlock:
        offer = next((i for i in assort.get("items", []) if i.get("_tpl") == tpl and i.get("slotId") == "hideout"), None)
        if offer is None:
            sys.exit(f"--unlock {tpl}: add the offer to assort.json first")
        shown = new_id(f"reward/unlock-{tpl}/item")
        rewards.append(reward("AssortmentUnlock", f"unlock-{tpl}", items=[{"_id": shown, "_tpl": tpl}], target=shown,
                              loyaltyLevel=assort.get("loyal_level_items", {}).get(offer["_id"], 1), traderId=card["traderId"]))
        unlocks[offer["_id"]] = quest_id

    # The picture her other quests show (shipped under trader/images/), or a stock one for a first quest
    image = next((q["image"] for q in quests.values() if q.get("image")), "/files/quest/icon/59689e1c86f7740d14064725.jpg")
    quests[quest_id] = {
        "QuestName": args.name, "_id": quest_id, "acceptPlayerMessage": f"{quest_id} acceptPlayerMessage", "acceptanceAndFinishingSource": "eft",
        "arenaLocations": [], "canShowNotificationsInGame": True, "changeQuestMessageText": f"{quest_id} changeQuestMessageText",
        "completePlayerMessage": f"{quest_id} completePlayerMessage",
        "conditions": {"AvailableForFinish": finish, "AvailableForStart": start, "Fail": []},
        "declinePlayerMessage": f"{quest_id} declinePlayerMessage", "description": f"{quest_id} description",
        "failMessageText": f"{quest_id} failMessageText", "gameModes": [], "image": image,
        "instantComplete": False, "isKey": False, "location": map_id, "name": f"{quest_id} name", "note": f"{quest_id} note",
        "progressSource": "eft", "rankingModes": [], "restartable": False, "rewards": {"Fail": [], "Started": started, "Success": rewards},
        "secretQuest": False, "side": "Pmc", "startedMessageText": f"{quest_id} startedMessageText", "status": 0,
        "successMessageText": f"{quest_id} successMessageText", "traderId": card["traderId"],
        "type": "PickUp" if args.find or args.handover or args.pickup else "Exploration" if args.visit or args.leave else "Elimination",
    }
    locale[f"{quest_id} name"] = args.name
    for text in QUEST_TEXTS[1:]:
        locale[f"{quest_id} {text}"] = "TODO"
    for text in OTHER_TEXTS:
        locale[f"{quest_id} {text}"] = ""
    locale.update(texts)

    def save(path, data):
        path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")

    save(folder / "quests.json", quests)
    save(folder / "locale.json", locale)
    if unlocks:
        quest_assort = load(folder / "questassort.json") or {"started": {}, "success": {}, "fail": {}}
        quest_assort["success"].update(unlocks)
        save(folder / "questassort.json", quest_assort)
    print(f"{quest_id}  {args.name}: added to quests.json, texts to write in locale.json. Add under \"jobs\" in card.json:")
    print(json.dumps({"questId": quest_id, "name": args.name, "brief": "TODO", "done": "TODO"}, indent=2))
    return 0


def find_items(game, query):
    database = pathlib.Path(game) / "SPT_Runtime" / "SPT_Data" / "database"
    items = load(database / "templates" / "items.json")
    names = load(database / "locales" / "global" / "en.json")
    handbook = load(database / "templates" / "handbook.json")
    if not items or not names or not handbook:
        sys.exit(f"Game database not found under {database}")
    prices = {entry["Id"]: entry["Price"] for entry in handbook["Items"]}
    query = query.lower()
    found = [(names.get(f"{tpl} Name", ""), tpl) for tpl in items if query in names.get(f"{tpl} Name", "").lower()]
    for name, tpl in sorted(found)[:40]:
        parent = items[tpl].get("_parent", "")
        print(f"{tpl}  {prices.get(tpl, '-'):>8}  {name}  [{items.get(parent, {}).get('_name', '?')}]")
    if not found:
        print("No item with that in its name.")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("command", choices=["check", "chain", "hideout", "id", "item", "scaffold"])
    parser.add_argument("value", nargs="*")
    parser.add_argument("--character", default="rhea")
    parser.add_argument("--game", default=DEFAULT_GAME)
    scaffolding = parser.add_argument_group("scaffold")
    scaffolding.add_argument("--name")
    scaffolding.add_argument("--level", type=int, default=1)
    scaffolding.add_argument("--after", action="append", default=[], help="slug of a quest that has to be completed first")
    scaffolding.add_argument("--map", default="any", help=", ".join(MAPS))
    scaffolding.add_argument("--handover", action="append", default=[], metavar="TPL:COUNT")
    scaffolding.add_argument("--find", action="append", default=[], metavar="TPL:COUNT")
    scaffolding.add_argument("--pickup", action="append", default=[], metavar="TPL", help="a quest item from trader/items.json")
    scaffolding.add_argument("--visit", action="append", default=[], metavar="ZONE")
    scaffolding.add_argument("--leave", action="append", default=[], metavar="ZONE:TPL")
    scaffolding.add_argument("--kill", action="append", default=[], metavar="ROLE:COUNT", help=", ".join(f"{r} ({n})" for r, n in KILL_ROLES.items()))
    scaffolding.add_argument("--give", action="append", default=[], metavar="TPL:COUNT")
    scaffolding.add_argument("--xp", type=int, default=0)
    scaffolding.add_argument("--standing", type=float, default=0)
    scaffolding.add_argument("--reward", action="append", default=[], metavar="TPL:COUNT")
    scaffolding.add_argument("--unlock", action="append", default=[], metavar="TPL")
    args = parser.parse_args()

    if args.command == "chain":
        return chain(args.character)
    if args.command == "scaffold":
        return scaffold(args.character, args)
    if args.command == "hideout":
        return hideout(args.character, args.game, args.value)

    if args.command == "id":
        for label in args.value or sys.exit("Give at least one label, e.g. quest/second-opinion"):
            print(f"{stable_id(args.character, label)}  {label}")
        return 0
    if args.command == "item":
        find_items(args.game, " ".join(args.value) or sys.exit("Give part of an item name."))
        return 0

    problems, notes = check(args.character)
    for note in notes:
        print(f"  {note}")
    for problem in problems:
        print(f"  PROBLEM: {problem}")
    print("OK" if not problems else f"{len(problems)} problem(s)")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
