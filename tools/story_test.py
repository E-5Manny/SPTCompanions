#!/usr/bin/env python3
"""Plays a story character's whole questline through the server and checks the story around it.

    python3 tools/story_test.py --session <profileId> [--base https://127.0.0.1:6969] [--mock http://127.0.0.1:8089]
                                [--server-dir <server folder>]

ONLY use a throwaway test profile with a fresh character: this levels it up, fills its pockets and
completes every quest the character gives.

The quests are taken in story order from the character's files in this repo. For each one the
profile gets what it needs through a fake raid (the level, the items, and a place visited or an
item left somewhere, reported the way the game client reports it), then the quest is accepted, handed in and completed through
the game's own routes, and the scene that answers it is played to its end. Checks along the way:
a quest only appears once its level and the earlier quest allow it, every quest with a scene starts
that scene, an offer tied to a quest only shows up afterwards, and the relationship stage ends
where the scenes say it should. What she sends when a quest is accepted arrives by messenger, and
anything on the card's "lent" list is sent again when it is lost in a raid or missing at game start.
A quest item of her own comes back from the raid in the quest pouch and is handed over from there.

With --mock (tools/mock_llm.py, and the server configured to use it) it also checks what the AI is
told: only quests that are open to the player, and the relationship text of the current stage.

With --server-dir (the folder that contains user/) it also reads the mod's saved story record and
checks that everything the scenes unlock was recorded.

Place objectives are only simulated here. Whether a zone really triggers in a map can only be seen
in game.
"""
import argparse
import json
import pathlib
import secrets
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import uuid
import zlib

from story import MAPS, ROOT, hideout_levels, idle_lines, load, start_conditions

# Map id in a quest -> the location name a raid is started with
RAID_MAPS = {
    MAPS["groundzero"]: "Sandbox", MAPS["customs"]: "bigmap", MAPS["woods"]: "Woods", MAPS["factory"]: "factory4_day",
    MAPS["interchange"]: "Interchange", MAPS["shoreline"]: "Shoreline", MAPS["reserve"]: "RezervBase",
    MAPS["lighthouse"]: "Lighthouse", MAPS["streets"]: "TarkovStreets",
}

args = None
failures = 0
CTX = ssl._create_unverified_context()
ROUBLES = "5449016a4bdc2d6f028b456f"


def call(path, body=None):
    raw = zlib.compress(json.dumps(body or {}).encode())
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    request = urllib.request.Request(args.base + path, data=raw, headers=headers, method="POST")
    with urllib.request.urlopen(request, context=CTX, timeout=120) as response:
        return json.loads(zlib.decompress(response.read()).decode("utf-8"))


def move(action):
    response = call("/client/game/profile/items/moving", {"data": [action], "tm": 2, "reload": 0})
    warnings = (response.get("data") or {}).get("warnings") or []
    return response.get("err") == 0 and not warnings, f"err={response.get('err')} {response.get('errmsg') or ''} {warnings or ''}"


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail else ""))
    return ok


def pmc():
    return next(p for p in call("/client/game/profile/list")["data"] if p.get("Info", {}).get("Side") != "Savage")


def history(companion_id):
    return call("/companions/chat/history", {"companionId": companion_id, "limit": 500})


# The replies to pick where the first one isn't wanted: (scene, node) -> index
PICKS = {}


def play_scene(companion_id, log):
    """Picks the first reply (or the one in PICKS) until the scene is over. Returns the scene's id, or None if none was waiting."""
    scene = log.get("scene")
    scene_id = scene["sceneId"] if scene else None
    for _ in range(30):
        if not scene:
            break
        index = PICKS.get((scene["sceneId"], scene["nodeId"]), 0)
        scene = call("/companions/scene/choose", {"companionId": companion_id, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                   "choiceId": scene["choices"][index]["id"]}).get("scene")
    return scene_id


def effects_of(scene):
    """What the scene changes, its own effects and those of the node it ends on when play_scene plays it."""
    node_id, last = scene["start"], None
    while node_id:
        last = node_id
        node = scene["nodes"][node_id]
        choices = node.get("choices")
        node_id = choices[PICKS.get((scene["id"], node_id), 0)].get("next") if choices else node.get("next")
    own, ending = scene.get("effects", {}), scene["nodes"][last].get("effects", {})
    return {"stage": max(own.get("stage", 0), ending.get("stage", 0)), "unlocks": own.get("unlocks", []) + ending.get("unlocks", [])}


def mail_items(trader_id):
    """(message, item) for everything still waiting to be taken out of the messenger from this trader."""
    view = call("/client/mail/dialog/view", {"type": 2, "dialogId": trader_id, "limit": 100, "time": 0}).get("data") or {}
    return [(m, i) for m in view.get("messages", []) if not m.get("rewardCollected") for i in (m.get("items") or {}).get("data") or []]


def take_out(waiting, wanted):
    """Moves the wanted items out of the messenger into the pockets. Returns (ok, detail) per item."""
    character = pmc()
    pockets = next(i for i in character["Inventory"]["items"] if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
    return [move({"Action": "Move", "item": item["_id"], "to": {"id": pockets["_id"], "container": f"pocket{n + 1}"},
                  "fromOwner": {"id": message["_id"], "type": "Mail"}})
            for n, (message, item) in enumerate((m, i) for m, i in waiting if i["_tpl"] in wanted)]


def offered(trader_id):
    return {q["_id"] for q in call("/client/quest/list")["data"] if q.get("traderId") == trader_id}


def raid(location, level, exp_table, loot, visited, quest_items=()):
    """One survived raid. The profile comes back at `level`, with `loot` found in raid in its pockets
    and `quest_items` picked up into the quest pouch."""
    started = call("/client/match/local/start", {"location": location, "timeVariant": "CURR", "mode": "PVE_OFFLINE", "playerSide": "Pmc",
                                                  "sptSkipLootGeneration": True})
    server_id = (started.get("data") or {}).get("serverId")
    if not server_id:
        return False, f"raid did not start: err={started.get('err')} {started.get('errmsg') or ''}"

    character = pmc()
    stats = character["Stats"]["Eft"]
    stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
    if character["Info"]["Level"] < level:
        character["Info"]["Level"] = level
        character["Info"]["Experience"] = sum(step["exp"] for step in exp_table[:level])

    # Whatever was in the pockets is "used up" in the raid, so there is always room for the loot
    items = character["Inventory"]["items"]
    # The character's own pockets: the kit a story character keeps in the save has pockets too
    pockets = next(i for i in items if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
    items[:] = [i for i in items if i.get("parentId") != pockets["_id"]]
    free = ["pocket1", "pocket2", "pocket3", "pocket4"]
    if len(loot) > len(free):
        return False, f"{len(loot)} items to carry but only {len(free)} pocket slots"
    for tpl, slot in zip(loot, free):
        items.append({"_id": secrets.token_hex(12), "_tpl": tpl, "parentId": pockets["_id"], "slotId": slot,
                      "location": {"x": 0, "y": 0, "r": "Horizontal", "isSearched": True},
                      "upd": {"StackObjectsCount": 1, "SpawnedInSession": True}})

    for tpl in quest_items:
        items.append({"_id": secrets.token_hex(12), "_tpl": tpl, "parentId": character["Inventory"]["questRaidItems"], "slotId": "hideout",
                      "upd": {"StackObjectsCount": 1}})

    # A place the player walked into, or a quest item picked up: the client counts it and marks the objective as met
    for quest_id, condition in visited:
        if "counter" in condition:
            counter = condition["counter"]["id"]
            # A place counts once; kills count up to what the objective asks for
            character.setdefault("TaskConditionCounters", {})[counter] = {"id": counter, "sourceId": quest_id, "type": condition.get("type", "Exploration"),
                                                                           "value": int(condition.get("value", 1))}
        entry = next(q for q in character["Quests"] if q["qid"] == quest_id)
        entry.setdefault("completedConditions", []).append(condition["id"])

    ended = call("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": "Survived", "killerId": None, "killerAid": None, "exitName": "Test extract",
                    "inSession": True, "favorite": False, "playTime": 900},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    # Home after midnight, she is asleep and her scenes wait for the morning: the player waits for it too
    if ended.get("err") == 0 and call("/companions/presence/state", {"companionId": ""}).get("state") == "resting":
        call("/companions/presence/skip", {"companionId": "", "kind": "morning"})
    return ended.get("err") == 0, f"err={ended.get('err')} {ended.get('errmsg') or ''}"


def prompt_check(companion_id, quests, done, locked, stage_text):
    """Sends one free message and looks at what the mod told the model."""
    client_id = uuid.uuid4().hex
    sent = call("/companions/chat/send", {"companionId": companion_id, "clientMessageId": client_id, "text": "Anything you need?"})
    if not check("free chat is open between scenes", sent.get("ok") is True, json.dumps(sent)[:160]):
        return
    deadline = time.time() + 60
    while call("/companions/chat/poll", {"companionId": companion_id, "clientMessageId": client_id}).get("state") == "pending" and time.time() < deadline:
        time.sleep(0.3)
    with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
        system = json.load(response)["messages"][0]["content"]
    told = [quests[q]["QuestName"] for q in quests if f"- {quests[q]['QuestName']} (" in system]
    wrongly = [quests[q]["QuestName"] for q in locked if quests[q]["QuestName"] in told]
    check("the AI is not told about quests that aren't open yet", not wrongly, f"told about: {told}")
    check("the AI knows the finished quests", all(f"- {quests[q]['QuestName']} (done)" in system for q in done), f"{len(done)} done")
    # The longest stretch with no name in it that only this stage has
    others = [st["relationship"] for st in load(ROOT / args.character / "card.json")["stages"] if st["relationship"] != stage_text]
    parts = [part.strip() for line in stage_text.split("\n") for part in line.replace("{{user}}", "|").replace("{{char}}", "|").split("|")]
    telling = max((part for part in parts if not any(part in other for other in others)), key=len)
    check("the AI gets this stage's relationship text", len(telling) > 40 and telling in system, telling[:80])


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a TEST profile")
    parser.add_argument("--base", default="https://127.0.0.1:6969")
    parser.add_argument("--character", default="rhea")
    parser.add_argument("--mock", help="address of tools/mock_llm.py, to check what the AI is told")
    parser.add_argument("--server-dir", help="server folder (contains user/), to check what the story unlocked")
    parser.add_argument("--no", action="store_true", help="answer \"not like that\" in Blank, then bring it up again")
    args = parser.parse_args()

    folder = ROOT / args.character
    card = load(folder / "card.json")
    quests = load(folder / "trader" / "quests.json")
    run_places = (load(folder / "runs.json") or {}).get("places", [])
    quest_items = {i["id"] for i in load(folder / "trader" / "items.json") or [] if i.get("questItem")}
    quest_assort = load(folder / "trader" / "questassort.json") or {}
    unlocks, resupply = quest_assort.get("success", {}), quest_assort.get("started", {})
    scenes = {s["trigger"].get("quest"): s for s in (load(p) for p in sorted((folder / "scenes").glob("*.json"))) if s["trigger"].get("on") == "questCompleted"}
    asks = {s["trigger"]["flag"]: s for s in (load(p) for p in sorted((folder / "scenes").glob("*.json"))) if s["trigger"].get("on") == "ask"}
    if args.no:
        for scene in scenes.values():
            for node_id, node in scene["nodes"].items():
                for i, choice in enumerate(node.get("choices", [])):
                    if set(choice.get("flags", [])) & set(asks):
                        PICKS[(scene["id"], node_id)] = i
    trader_id = card["traderId"]
    # By level, but never before a quest it follows (a side quest can share its level with that quest)
    by_level, order = sorted(quests, key=lambda q: (start_conditions(quests[q])[0], quests[q]["QuestName"])), []
    while by_level:
        ready = next((q for q in by_level if set(start_conditions(quests[q])[1]) <= set(order)), by_level[0])
        order.append(ready)
        by_level.remove(ready)

    call("/client/game/start")
    locale = call("/client/locale/en")["data"]
    exp_table = call("/client/globals")["data"]["config"]["exp"]["level"]["exp_table"]
    boot = call("/companions/bootstrap")
    companion_id = next((c["id"] for c in boot.get("companions", [])
                         if (call("/companions/get", {"companionId": c["id"]}).get("companion") or {}).get("builtIn") == args.character), None)
    if companion_id is None:
        print("The story character is not in this profile.")
        return 1

    def stage():
        return call("/companions/get", {"companionId": companion_id})["companion"].get("storyStage", 0)

    print("== before any quest")
    play_scene(companion_id, history(companion_id))
    first = {q for q in order if not start_conditions(quests[q])[0] and not start_conditions(quests[q])[1]}
    check("only the opening quest is offered to a new character", offered(trader_id) == first, f"{len(offered(trader_id))} offered")
    check("no quest-locked offer is on sale yet",
          not (set(unlocks) | set(resupply)) & {i["_id"] for i in call(f"/client/trading/api/getTraderAssort/{trader_id}")["data"]["items"]})
    check("the story starts at stage 0", stage() == 0)
    if args.mock:
        prompt_check(companion_id, quests, [], [q for q in order if q not in first], card["stages"][0]["relationship"])

    done, expected_stage, expected_unlocks = [], 0, set()
    def play(quest_id):
        nonlocal expected_stage
        quest = quests[quest_id]
        level, after = start_conditions(quest)
        conditions = quest["conditions"]["AvailableForFinish"]
        print(f"\n== {quest['QuestName']} (level {level})")

        # A weapon build is handed over like an item: only the game client checks the build itself,
        # so here a bare gun of the right kind stands in for it
        handovers = [c for c in conditions if c["conditionType"] in ("HandoverItem", "WeaponAssembly")]
        picked_up = [c for c in conditions if c["conditionType"] == "FindItem" and set(c["target"]) & quest_items]
        visits = [c for c in conditions if c["conditionType"] in ("CounterCreator", "LeaveItemAtLocation")] + picked_up
        other = [c["conditionType"] for c in conditions if c["conditionType"] not in ("HandoverItem", "WeaponAssembly", "FindItem", "CounterCreator", "LeaveItemAtLocation")]
        if other:
            check("only objectives this tool can play", False, f"can't play {other}")
            return

        if level > pmc()["Info"]["Level"]:
            check("not offered below its level", quest_id not in offered(trader_id))
            ok, detail = raid("bigmap", level, exp_table, [], [])
            check(f"levelled up to {level} in a raid", ok and pmc()["Info"]["Level"] >= level, detail)
        check("offered once its level and earlier quest are met", quest_id in offered(trader_id))
        check("texts are in the game's locale", all(locale.get(f"{quest_id} {t}") for t in ("name", "description", "successMessageText"))
              and all(locale.get(c["id"]) for c in conditions))

        ok, detail = move({"Action": "QuestAccept", "qid": quest_id, "type": "CONDITION"})
        check("accepted", ok, detail)

        # What she sends when the quest starts. One of her own items that the quest has the player
        # leave somewhere is sent again when a raid ends without it.
        given = [i["_tpl"] for r in quest["rewards"].get("Started", []) if r["type"] == "Item" for i in r["items"]]
        if given:
            waiting = mail_items(trader_id)
            check(f"she sent {len(given)} item(s) by messenger on accepting: {', '.join(locale.get(t + ' Name', '?') for t in given)}",
                  all(t in [i["_tpl"] for _, i in waiting] for t in given) and all(locale.get(t + " Name") for t in given))
        # What the card says she lends for this quest: sent again whenever the player has none
        lines = {e["item"]: e["line"] for e in card.get("lent", []) if e["quest"] == quest_id}
        if lines:
            check("everything she lends for this quest is sent when it is accepted", set(lines) <= set(given), str(sorted(set(lines) - set(given))))
            ok, detail = raid("bigmap", level, exp_table, [], [])
            check("a raid while they wait in the messenger doesn't send them twice",
                  ok and sorted(i["_tpl"] for _, i in mail_items(trader_id) if i["_tpl"] in lines) == sorted(lines), detail)
            taken = take_out(mail_items(trader_id), lines)
            held = [i["_tpl"] for i in pmc()["Inventory"]["items"]]
            check("they can be taken out of the messenger", all(ok for ok, _ in taken) and all(t in held for t in lines), str([d for ok, d in taken if not ok]))
            ok, detail = raid("bigmap", level, exp_table, [], [])   # the pockets come back empty: all are lost
            time.sleep(0.5)
            again = mail_items(trader_id)
            said = [m.get("text") for m, _ in again]
            check("lost in a raid, each is sent again with her line for it",
                  ok and sorted(i["_tpl"] for _, i in again if i["_tpl"] in lines) == sorted(lines) and all(line in said for line in lines.values()),
                  f"{detail} {[t for t in said if t]}")

            # Gone between sessions (or lent by a quest the save had already accepted): she notices at game start
            taken = take_out(again, lines)
            thrown = [move({"Action": "Remove", "item": i["_id"]}) for i in pmc()["Inventory"]["items"] if i["_tpl"] in lines]
            check("and thrown away", all(ok for ok, _ in taken + thrown) and len(thrown) == len(lines)
                  and not [i for i in pmc()["Inventory"]["items"] if i["_tpl"] in lines], str([d for ok, d in taken + thrown if not ok]))
            call("/client/game/start")
            check("missing when the game starts, each is sent again",
                  sorted(i["_tpl"] for _, i in mail_items(trader_id) if i["_tpl"] in lines) == sorted(lines))
            call("/client/game/start")
            check("and only once", sorted(i["_tpl"] for _, i in mail_items(trader_id) if i["_tpl"] in lines) == sorted(lines))
        loot = [c["target"][0] for c in handovers for _ in range(int(c["value"])) if c["target"][0] not in quest_items]
        pouch = [c["target"][0] for c in picked_up]
        ok, detail = raid(RAID_MAPS.get(quest["location"], "bigmap"), level, exp_table, loot, [(quest_id, c) for c in visits], pouch)
        kills = sum(int(c.get("value", 0)) for c in visits if c.get("type") == "Elimination")
        check(f"raid: {len(loot)} item(s) brought back" + (f", {len(visits) - len(picked_up)} objective(s) met out there" if len(visits) > len(picked_up) else "")
              + (f", {kills} kill(s) counted" if kills else "")
              + (f", {len(pouch)} quest item(s) picked up" if pouch else ""), ok, detail)
        if pouch:
            character = pmc()
            stashed = [i["_tpl"] for i in character["Inventory"]["items"]
                       if i.get("parentId") in (character["Inventory"]["questRaidItems"], character["Inventory"]["questStashItems"])]
            check("the quest item came home in the quest pouch, with its name: " + ", ".join(locale.get(t + " Name", "?") for t in pouch),
                  all(t in stashed for t in pouch) and all(locale.get(t + " Name") for t in pouch), str(stashed))
            check("and is a quest item in the game's item list",
                  all(call("/client/items")["data"].get(t, {}).get("_props", {}).get("QuestItem") is True for t in pouch))

        for condition in handovers:
            carried = [i for i in pmc()["Inventory"]["items"] if i["_tpl"] in condition["target"]
                       and (not condition.get("onlyFoundInRaid") or (i.get("upd") or {}).get("SpawnedInSession"))]
            give = [{"id": i["_id"], "count": 1} for i in carried[:int(condition["value"])]]
            ok, detail = move({"Action": "QuestHandover", "qid": quest_id, "conditionId": condition["id"], "items": give})
            check(f"handed over: {locale.get(condition['id'])}", ok and len(give) == int(condition["value"]), detail)

        ok, detail = move({"Action": "QuestComplete", "qid": quest_id, "removeExcessItems": True})
        check("completed", ok, detail)
        status = next((q.get("status") for q in pmc().get("Quests", []) if q.get("qid") == quest_id), None)
        check("marked done in the profile", status in (4, "Success"), f"status={status}")
        done.append(quest_id)

        time.sleep(0.5)
        scene = scenes.get(quest_id)
        if scene:
            waiting = call("/companions/attention")
            check("she asks for the player before her chat is opened", waiting.get("sceneId") == scene["id"], json.dumps(waiting)[:160])
        played = play_scene(companion_id, history(companion_id))
        if scene:
            check(f"her scene '{scene['id']}' played to its end", played == scene["id"] and history(companion_id).get("scene") is None, f"played: {played}")
            changes = effects_of(scene)
            expected_stage = max(expected_stage, changes["stage"])
            expected_unlocks.update(changes["unlocks"])
        else:
            check("no scene for this quest, and none started", played is None, f"played: {played}")
        check(f"relationship stage is {expected_stage}", stage() == expected_stage, f"stage={stage()}")
        if scene and changes["stage"]:
            # Her days follow her story: the bar's line now comes from the routine of the stage reached
            presence = call("/companions/presence/state", {"companionId": companion_id})
            line = presence.get("idleLine")
            # Or a bad day of hers (tools/low_test.py), which shows in the same place
            allowed = [*idle_lines(card, expected_stage, hideout_levels(pmc())),
                       *(s["trigger"]["line"] for s in map(load, (folder / "scenes").glob("low-*.json")))]
            if line:
                check(f"what she is doing fits stage {expected_stage}", line in allowed, line)

        on_sale = {i["_id"] for i in call(f"/client/trading/api/getTraderAssort/{trader_id}")["data"]["items"]}
        for offer, unlocking in unlocks.items():
            if unlocking == quest_id:
                check("the offer this quest unlocks is on sale now", offer in on_sale)
        if lines:
            before = len(mail_items(trader_id))
            raid("bigmap", level, exp_table, [], [])
            time.sleep(0.5)
            check("nothing is sent again once the quest is done", len(mail_items(trader_id)) == before)

        # Places her loot runs can go: the ones the story holds back appear only once a scene opens them
        call("/client/game/start")
        runs = call("/companions/runs/state", {"companionId": companion_id})
        if runs.get("unlocked") and runs.get("places"):
            expected_places = [pl["id"] for pl in run_places if not pl.get("needs") or pl["needs"] in expected_unlocks]
            check("her loot runs list exactly the places the story has opened", [pl["id"] for pl in runs["places"]] == expected_places,
                  ", ".join(pl["id"] for pl in runs["places"]))
            opened = [pl for pl in runs["places"] if any(r["id"] == pl["id"] and r.get("needs") for r in run_places)]
            if opened:
                check("and the ones her scenes opened are open at once, however few runs she has done", all(pl["open"] for pl in opened),
                      ", ".join(f"{pl['id']}: {'open' if pl['open'] else str(pl.get('runsToOpen')) + ' more runs'}" for pl in opened))

    # Quests that wait for a stage of the story, on top of level and earlier quests
    staged = [j["questId"] for j in card["jobs"] if j.get("stage")]
    needs = {j["questId"]: j["stage"] for j in card["jobs"] if j.get("stage")}
    for quest_id in order:
        if quest_id not in staged:
            play(quest_id)
            early = [q for q in staged if needs[q] > stage() and q in offered(trader_id)]
            if early:
                check("a quest that waits for the story isn't offered before its stage", False, str(early))
    ready = {q for q in staged if needs[q] <= stage() and set(start_conditions(quests[q])[1]) <= set(done)}
    check(f"those that wait for the story ({len(staged)}) are offered only at their stage", set(staged) & offered(trader_id) == ready,
          f"stage {stage()}, {len(ready)} open")
    waiting_for_stage = [q for q in staged if needs[q] > stage()]
    for quest_id in [q for q in order if q in staged and q not in waiting_for_stage]:
        play(quest_id)

    print("\n== after the last quest")
    check("every quest open to the player was completed", len(done) == len(order) - len(waiting_for_stage), f"{len(done)} of {len(order)}")
    check("no scene is left waiting", history(companion_id).get("scene") is None)
    check("and she no longer asks for the player", call("/companions/attention").get("from") is None)
    if args.server_dir:
        saved = load(pathlib.Path(args.server_dir) / "user" / "profiles" / "companions" / args.session / "companions.json") or {}
        unlocked = set(saved.get("story", {}).get(args.character, {}).get("unlocks", []))
        check("what the scenes unlock is recorded in the save", unlocked == expected_unlocks, f"recorded {sorted(unlocked)}, expected {sorted(expected_unlocks)}")
    if args.mock:
        prompt_check(companion_id, quests, done, waiting_for_stage, card["stages"][expected_stage]["relationship"])

    presence = lambda: call("/companions/presence/state", {"companionId": companion_id})
    if not args.no:
        check("nothing to bring up again: she has her answer", presence().get("asks") == [], json.dumps(presence().get("asks")))
    else:
        print("\n== not like that, and bringing it up again")
        flag, ask = next(iter(asks.items()))
        top = max(n["effects"]["stage"] for n in ask["nodes"].values() if n.get("effects"))
        check(f"still at stage {expected_stage}", stage() == expected_stage < top, f"stage={stage()}")
        offer = [{"id": ask["id"], "text": ask["trigger"]["label"]}]
        check("her chat has the button for it", presence().get("asks") == offer, json.dumps(presence().get("asks")))

        call("/companions/presence/rest", {"companionId": companion_id})
        check("not while she sleeps", presence().get("asks") == []
              and call("/companions/scene/ask", {"companionId": companion_id, "sceneId": ask["id"]}).get("code") == "resting")
        call("/companions/presence/wake", {"companionId": companion_id})
        start = ask["nodes"][ask["start"]]["choices"]
        ends = lambda i: ask["nodes"][start[i]["next"]].get("next")
        leave, take = next(i for i in range(len(start)) if not ends(i)), next(i for i in range(len(start)) if ends(i))
        for index, wanted in ((leave, expected_stage), (take, top)):
            PICKS[(ask["id"], ask["start"])] = index
            begun = call("/companions/scene/ask", {"companionId": companion_id, "sceneId": ask["id"]})
            said = begun.get("messages") or []
            check("brought up: your line, then hers", [m["role"] for m in said] == ["user", "companion"] and said[0]["text"] == ask["trigger"]["text"]
                  and (begun.get("scene") or {}).get("sceneId") == ask["id"], json.dumps(begun)[:300])
            twice = call("/companions/scene/ask", {"companionId": companion_id, "sceneId": ask["id"]})
            check("not twice at once", twice.get("code") == "scene_active", json.dumps(twice)[:160])
            play_scene(companion_id, begun)
            check(f"answered {start[index]['text']}: stage {wanted}", stage() == wanted and history(companion_id).get("scene") is None, f"stage={stage()}")
            check("the button " + ("is still there" if index == leave else "is gone"), presence().get("asks") == (offer if index == leave else []))
        gone = call("/companions/scene/ask", {"companionId": companion_id, "sceneId": ask["id"]})
        check("and it can't be asked any more", gone.get("ok") is False and gone.get("code") == "scene_stale", json.dumps(gone)[:160])
        expected_stage = top
        for quest_id in [q for q in order if q in waiting_for_stage]:
            play(quest_id)
        check("and with her answer the last quests opened, and are done", len(done) == len(order), f"{len(done)} of {len(order)}")
        if args.mock:
            prompt_check(companion_id, quests, done, [], card["stages"][top]["relationship"])
            with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
                system = json.load(response)["messages"][0]["content"]
            told = lambda key: card["flagNotes"][key].split("{{user}}")[-1].strip() in system
            check("the AI hears that they came back to it, and no longer that it was a no", told("came_back_to_it") and not told(flag))

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
