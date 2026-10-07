#!/usr/bin/env python3
"""Helpers for writing a story character's quests and scenes (no server needed).

    python3 tools/story.py check                      validate the character's story data
    python3 tools/story.py id quest/second-opinion    stable id for a new trader, quest, objective, reward or offer
    python3 tools/story.py item salewa                look up game items: id, handbook price, type

`check` catches the mistakes that are easy to make by hand: a scene reply pointing at a node that
doesn't exist, a flag with no note, a quest without its texts or without an entry under "jobs".

`id` turns a label into the id to use in the trader files. The same label always gives the same
id, so pick a readable one and never rename it once a save has seen it. Labels used so far follow
this pattern: trader, quest/<slug>, quest/<slug>/<objective>, quest/<slug>/reward/<name>,
assort/<item tpl>.

`item` needs the game folder (default /home/manny/Games/SPT, or --game <folder>).
"""
import argparse
import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent / "Server" / "Characters"
QUEST_TEXTS = ("name", "description", "startedMessageText", "successMessageText")


def stable_id(character, label):
    return hashlib.sha1(f"spt-companions/{character}/{label}".encode()).hexdigest()[:24]


def load(path):
    return json.loads(path.read_text(encoding="utf-8")) if path.is_file() else None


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
        for group in ("AvailableForStart", "AvailableForFinish", "Fail"):
            for condition in quest.get("conditions", {}).get(group, []):
                if group == "AvailableForFinish" and not locale.get(condition.get("id", "")):
                    problems.append(f"quest {name}: objective {condition.get('id')} has no text in locale.json")
        job = jobs.get(quest_id)
        if job is None:
            problems.append(f"quest {name}: no entry under \"jobs\" in card.json, so she won't know she asked for it")
        elif not job.get("brief") or not job.get("done"):
            problems.append(f"quest {name}: its job entry needs both \"brief\" and \"done\"")
    for quest_id in set(jobs) - set(quests):
        problems.append(f"card.json jobs: {jobs[quest_id].get('name')} refers to a quest that isn't in quests.json")
    notes.append(f"quests: {len(quests)} ({', '.join(q.get('QuestName', '?') for q in quests.values())})")

    # --- scenes
    flag_notes = card.get("flagNotes", {})
    used_flags, scene_ids = set(), set()
    for path in sorted((folder / "scenes").glob("*.json")):
        scene = load(path)
        label = f"scene {path.name}"
        scene_ids.add(scene.get("id"))
        nodes = scene.get("nodes", {})
        if scene.get("start") not in nodes:
            problems.append(f"{label}: start node '{scene.get('start')}' doesn't exist")
        trigger = scene.get("trigger", {})
        if trigger.get("on") not in ("firstMeeting", "questCompleted"):
            problems.append(f"{label}: unknown trigger '{trigger.get('on')}'")
        if trigger.get("on") == "questCompleted" and trigger.get("quest") not in quests:
            problems.append(f"{label}: triggers on a quest that isn't in quests.json")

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
            if node.get("choices") and node.get("next"):
                problems.append(f"{label}: node '{node_id}' has both choices and next; next is ignored")
            if len(node.get("choices", [])) == 1:
                problems.append(f"{label}: node '{node_id}' offers only one reply")
            for target in [c.get("next") for c in node.get("choices", [])] + [node.get("next")]:
                if target and target not in nodes:
                    problems.append(f"{label}: '{node_id}' points to a node '{target}' that doesn't exist")
            for choice in node.get("choices", []):
                used_flags.update(choice.get("flags", []))
        for node_id in set(nodes) - reachable:
            problems.append(f"{label}: node '{node_id}' can never be reached")
        words = sum(len(n.get("text", "").split()) for n in nodes.values())
        notes.append(f"{label}: {len(nodes)} nodes, {words} words, trigger {trigger.get('on')}")

    for flag in sorted(used_flags - set(flag_notes)):
        problems.append(f"flag '{flag}' is set by a reply but has no sentence under flagNotes in card.json")
    for flag in sorted(set(flag_notes) - used_flags):
        problems.append(f"flagNotes has '{flag}', which no reply sets")
    if len(scene_ids) != len(list((folder / "scenes").glob("*.json"))):
        problems.append("two scene files share the same id")
    return problems, notes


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
    parser.add_argument("command", choices=["check", "id", "item"])
    parser.add_argument("value", nargs="*")
    parser.add_argument("--character", default="rhea")
    parser.add_argument("--game", default="/home/manny/Games/SPT")
    args = parser.parse_args()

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
