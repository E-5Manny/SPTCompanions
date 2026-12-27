#!/usr/bin/env python3
"""The camp (travel on): its storage, pitching and striking, and the two raid-long conditions a night there
gives: Rested (a fire and bedding) and Medic's Watch (Rhea with you, and a talk by the fire or something
shared with her).

    python3 tools/camp_test.py --session <profileId> --server-dir <test server folder> [--base https://127.0.0.1:6970] [--mock http://127.0.0.1:8089]

ONLY use a throwaway test profile (tools/new_profile.py) on a TEST server, with travel on and plain, quiet
roads in the mod's config.json:
    "debugUnlockRuns": true, "enableTravel": true, "debugPlainRoads": true, "debugRoadEncounter": "quiet,camp-quiet"
For the fire scenes, and those about things the player has, set the companion's "storyStage" to 2 in the profile's companions.json while the test
server is stopped (after /companions/bootstrap has written it once); with stage 0 the talk is a written one.
The camp's things (fleece, matches, dry fuel, vodka, food) come home from the test's fake raids, as if found.
With --mock, also "apiBaseUrl": "http://127.0.0.1:8089/v1", "model": "mock", and tools/mock_llm.py running: a
message at the camp checks she is told of the camp and the fire, and not of the bunker's furniture.
"""
import argparse
import json
import pathlib
import secrets
import sys
import time

import along_test as t
from along_test import call, check, pmc, under, MEDKIT, MEDICAL, WEAPON, VEST, BACKPACK

ROAD = json.loads((pathlib.Path(__file__).resolve().parent.parent / "Server/Characters/rhea/road.json").read_text(encoding="utf-8"))["camp"]
STORAGE_TPL = ROAD["storage"]["id"]
RAID_PACK = "5df8a4d786f77412672a1e3b"  # 6Sh118, a 6x8 main grid
FLEECE, MATCHES, FUEL = "5e2af47786f7746d404f3aaa", "57347b8b24597737dd42e192", "590a373286f774287540368b"
VODKA, STEW, WATER = "5d40407c86f774318526545a", "57347da92459774491567cf5", "60098b1705871270cd5352a1"
WHISKEY, HORSE = "5d403f9186f7743cac3f229b", "573478bc24597738002c6175"  # a scene that uses the thing up, one that doesn't
SCENES = [json.loads(p.read_text(encoding="utf-8")) for p in sorted((pathlib.Path(__file__).resolve().parent.parent / "Server/Characters/rhea/scenes").glob("*.json"))]


def new_id():
    return secrets.token_hex(12)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--mock")
    t.args = args = parser.parse_args()

    server = pathlib.Path(args.server_dir)
    templates = json.loads((server / "SPT_Data/database/templates/items.json").read_text(encoding="utf-8"))
    config = json.loads((server / "user/mods/e4manny-rhea-companion/config.json").read_text(encoding="utf-8"))
    if not config.get("debugUnlockRuns") or not config.get("enableTravel", True) or config.get("debugRoadEncounter") != "quiet,camp-quiet":
        sys.exit("Set the config keys in --help in the test server's config.json first.")

    def kind(tpl, parent):
        while tpl in templates:
            if tpl == parent:
                return True
            tpl = templates[tpl]["_parent"]
        return False

    call("/client/game/start")
    companion = call("/companions/bootstrap")["companions"][0]["id"]
    travel = lambda: call("/companions/travel/state")
    road = lambda path="state", body=None: call(f"/companions/road/{path}", body)
    camp = lambda: road().get("camp") or {}
    history = lambda: call("/companions/chat/history", {"companionId": companion, "limit": 500})
    items = lambda: pmc()["Inventory"]["items"]
    count = lambda tpl: sum(1 for i in items() if i["_tpl"] == tpl)

    print("== what the game is given")
    globals_ = call("/client/globals")["data"]["config"]["Health"]["Effects"]["Stimulator"]["Buffs"]
    for condition in ROAD["conditions"]:
        buffs = globals_.get(condition["buff"]) or []
        want = {(b["type"], b["value"]) for b in condition["buffs"]}
        got = {(b.get("BuffType"), b.get("Value")) for b in buffs}
        check(f"the globals have {condition['buff']}", want == got and all(b.get("Duration", 0) >= 3600 for b in buffs), json.dumps(buffs)[:200])
    inventory = pmc()["Inventory"]
    root = inventory["hideoutAreaStashes"].get("9402")
    storage = next((i for i in inventory["items"] if i["_id"] == root), None)
    check("the camp's storage is in the save (hideout area stash 9402)", storage is not None and storage["_tpl"] == STORAGE_TPL, json.dumps(storage))
    grid = templates.get(STORAGE_TPL)  # not in the database file: the server makes it at load
    check("its template isn't a database file (made at load)", grid is None)

    print("== at home")
    refused = call("/companions/camp/pitch")
    check("pitching at home is refused", refused.get("code") == "camp_refused" and "home" in (refused.get("error") or refused.get("message") or "").lower(),
          json.dumps(refused)[:200])

    # Her kit, as in trip_test, for the raids she comes on later
    stand = inventory["hideoutAreaStashes"].get("9401")
    equipment = next(i["_id"] for i in inventory["items"] if i.get("parentId") == stand and i.get("slotId") == "Stand1")
    stash = [i for i in inventory["items"] if i.get("parentId") == inventory["stash"]]
    pick = lambda parent: next((i for i in stash if kind(i["_tpl"], parent)), None)
    gun, rig, backpack, med = pick(WEAPON), pick(VEST), pick(BACKPACK), pick(MEDKIT) or pick(MEDICAL)
    pistol = templates[gun["_tpl"]]["_props"].get("weapUseType") == "secondary"
    moved = call("/client/game/profile/items/moving", {"data": [
        {"Action": "Move", "item": gun["_id"], "to": {"id": equipment, "container": "Holster" if pistol else "FirstPrimaryWeapon"}},
        {"Action": "Move", "item": rig["_id"], "to": {"id": equipment, "container": "TacticalVest"}},
        {"Action": "Move", "item": backpack["_id"], "to": {"id": equipment, "container": "Backpack"}},
        {"Action": "Move", "item": med["_id"], "to": {"id": backpack["_id"], "container": "main",
                                                      "location": {"x": 0, "y": 0, "r": "Horizontal", "isSearched": True}}},
    ], "tm": 2, "reload": 0})
    check("her kit is set", moved.get("err") == 0 and not moved["data"].get("warnings"))

    def end(server_id, add=(), result="Survived"):
        """Ends a raid with the player fed and `add` [(tpl, x, y, vertical)] in their raid backpack, as if found."""
        character = pmc()
        inv = character["Inventory"]
        pack = next((i for i in inv["items"] if i.get("parentId") == inv["equipment"] and i.get("slotId") == "Backpack"), None)
        if pack is None or pack["_tpl"] != RAID_PACK:
            if pack is not None:
                gone = {pack["_id"]} | {i["_id"] for i in under(inv["items"], pack["_id"])}
                inv["items"] = [i for i in inv["items"] if i["_id"] not in gone]
            pack = {"_id": new_id(), "_tpl": RAID_PACK, "parentId": inv["equipment"], "slotId": "Backpack", "upd": {"SpawnedInSession": True}}
            inv["items"].append(pack)
        for tpl, x, y, vertical in add:
            inv["items"].append({"_id": new_id(), "_tpl": tpl, "parentId": pack["_id"], "slotId": "main",
                                 "location": {"x": x, "y": y, "r": 1 if vertical else 0, "isSearched": True},
                                 "upd": {"SpawnedInSession": True, "StackObjectsCount": 1}})
        for bar in ("Energy", "Hydration"):
            character["Health"][bar]["Current"] = character["Health"][bar]["Maximum"]
        stats = character["Stats"]["Eft"]
        stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
        ended = call("/client/match/local/end", {
            "serverId": server_id,
            "results": {"profile": character, "result": result, "killerId": None, "killerAid": None, "exitName": "Test extract",
                        "inSession": True, "favorite": False, "playTime": 1200},
            "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
        })
        time.sleep(1.5)  # the raid's record is written after the end-of-raid answer
        return ended.get("err") == 0

    def raid(location="bigmap", add=(), result="Survived", her=False):
        server_id = t.start_raid(location)
        came = None
        if her:
            got = call("/companions/along/profile", {"location": location, "scav": False})
            came = got.get("along")
            if came and got.get("profile"):
                bot = got["profile"]
                bot_items = bot.get("Inventory", {}).get("items", [])
                eq = bot.get("Inventory", {}).get("equipment")
                call("/companions/along/report", {"botId": got.get("botId"), "outcome": "out",
                                                  "items": [i for i in bot_items if i["_id"] == eq] + under(bot_items, eq),
                                                  "limbs": [{"part": "Chest", "current": 700, "max": 750}], "kills": 0})
        return end(server_id, add, result), came

    print("== out to Customs alone, with fleece and food")
    ok, _ = raid(add=[(FLEECE, 0, 0, False), (FLEECE, 2, 0, False), (STEW, 4, 0, False), (WATER, 5, 0, False)])
    check("extracted at Customs", ok and travel().get("at") == "customs", str(travel().get("at")))
    now = camp()
    check("no camp yet; one can be pitched here", now.get("pitched") is None and now.get("canPitch") and not now.get("here"), json.dumps(now)[:300])
    check("bedding found (2 fleece), no fire", now.get("bedding", {}).get("ok") and not now.get("fire", {}).get("ok"),
          json.dumps({k: now.get(k) for k in ("fire", "bedding")}))
    pitched = call("/companions/camp/pitch")
    check("pitched at Customs", (pitched.get("camp") or {}).get("pitched") == "Customs" and (pitched.get("camp") or {}).get("here"),
          json.dumps(pitched.get("camp"))[:200])
    check("with a notice", bool(pitched.get("notice")), pitched.get("notice") or "")
    check("the travel state says the camp is here", travel().get("campHere") is True)

    water = next(i for i in items() if i["_tpl"] == WATER)
    grid_name = "main"
    stored = call("/client/game/profile/items/moving", {"data": [
        {"Action": "Move", "item": water["_id"], "to": {"id": root, "container": grid_name,
                                                        "location": {"x": 0, "y": 0, "r": "Horizontal", "isSearched": True}}}], "tm": 2, "reload": 0})
    check("a water ration moved into the camp's storage", stored.get("err") == 0 and not (stored.get("data") or {}).get("warnings"), json.dumps(stored)[:300])
    now = camp()
    check("the storage holds 1", now.get("stored") == 1 and not now.get("canStrike"), json.dumps({k: now.get(k) for k in ("stored", "canStrike", "strikeReason")}))
    struck = call("/companions/camp/strike")
    check("striking a camp with things in it is refused", struck.get("code") == "camp_refused", json.dumps(struck)[:200])

    print("== a night alone with no fire")
    rested = next(c for c in now["conditions"] if c["id"] == "rested")
    check("Rested isn't ready: no fire", not rested["ready"] and rested.get("why"), json.dumps(rested))
    fleece = count(FLEECE)
    slept = road("sleep", {"kind": "camp"})
    check("made camp", (slept.get("road") or {}).get("camp"), json.dumps(slept)[:300])
    woke = road("finish")
    check("slept 7 hours, still at Customs", woke.get("slept") and woke.get("at") == "customs", json.dumps(woke)[:300])
    check("nothing earned", travel().get("conditions") == [] and (woke.get("camp") or {}).get("earned") == [], json.dumps(travel().get("conditions")))
    check("the fleece is kept", count(FLEECE) == fleece, f"{fleece} -> {count(FLEECE)}")

    print("== away from the camp")
    road("setout", {"to": "interchange"})
    road("finish")
    now = camp()
    check("at Interchange: the camp isn't here", not now.get("here") and not travel().get("campHere"))
    check("and another can't be pitched while Customs holds things", not now.get("canPitch") and "Customs" in (now.get("pitchReason") or ""),
          now.get("pitchReason") or "")
    refused = call("/companions/camp/pitch")
    check("pitching at Interchange is refused", refused.get("code") == "camp_refused", json.dumps(refused)[:200])
    road("setout", {"to": "home"})
    road("finish")
    check("home", travel().get("at") is None, str(travel().get("at")))

    print("== back to Customs with her, matches, dry fuel and a vodka")
    asked = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("asked along at home", asked.get("pending") == "along", asked.get("said") or "")
    ok, came = raid(add=[(MATCHES, 0, 1, False), (MATCHES, 1, 1, False), (MATCHES, 2, 1, False), (FUEL, 3, 1, False), (FUEL, 4, 1, False),
                         (VODKA, 5, 1, True), (WHISKEY, 0, 3, True), (HORSE, 2, 3, True)], her=True)
    check("she came; at Customs together", ok and came and travel().get("together") and travel().get("at") == "customs")
    now = camp()
    check("the camp is here and still holds the water", now.get("here") and now.get("stored") == 1 and travel().get("campHere"),
          json.dumps({k: now.get(k) for k in ("here", "stored")}))
    check("a fire and bedding", now.get("fire", {}).get("ok") and now.get("bedding", {}).get("ok"),
          json.dumps({k: now.get(k) for k in ("fire", "bedding")}))
    check("she is here, with a line", now.get("together") and now.get("herLine"), now.get("herLine") or "")
    shares = now.get("shares") or []
    vodka = next((s for s in shares if s["tpl"] == VODKA), None)
    check("the vodka can be shared (a drink, carried)", vodka and vodka["kind"] == "drink" and vodka["where"] == "carried", json.dumps(shares)[:300])
    meals = now.get("meals") or []
    stew = next((m for m in meals if m["tpl"] == STEW), None)
    check("the stew is a meal, and the vodka isn't", stew and not any(m["tpl"] == VODKA for m in meals), json.dumps(meals)[:300])
    conditions = {c["id"]: c for c in now.get("conditions") or []}
    check("Rested ready; Medic's Watch not yet (no talk, nothing shared)", conditions["rested"]["ready"] and not conditions["medics-watch"]["ready"],
          json.dumps(conditions)[:300])

    print("== a talk by the fire")
    check("no fire options before sitting down", history().get("fire") is None)
    sat = call("/companions/camp/sit")
    check("sat down by the fire", sat.get("ok") is not False, json.dumps(sat)[:200])
    fire = history().get("fire") or {}
    options = [o["id"] for o in fire.get("options") or []]
    stage = json.loads((server / f"user/profiles/companions/{args.session}/companions.json").read_text(encoding="utf-8"))["companions"][0].get("storyStage", 0)
    fits = lambda thing: thing.get("stage", 0) <= stage <= thing.get("until", 99)
    talk_ids = [talk["id"] for talk in ROAD["talks"] if fits(talk)]
    fires = sorted((s for s in SCENES if s["trigger"]["on"] == "fire" and fits(s["trigger"])), key=lambda s: (s["trigger"].get("stage", 0), s["id"]))
    things = [s for s in SCENES if s["trigger"]["on"] == "item" and fits(s["trigger"]) and {WHISKEY, HORSE} & set(s["trigger"]["items"])]
    offered = lambda left: ([f"item:{s['id']}" for s in left[0]] + (["scene"] if left[1] else []) + left[2])[:ROAD["offered"]]
    ids = lambda talk: [o["id"] for o in (talk.get("fire") or {}).get("options") or []]
    left = [list(things), list(fires), list(talk_ids)]
    check(f"at stage {stage}: {len(things)} thing(s) she has a scene about, {len(fires)} fire scene(s), {len(talk_ids)} talks", len(things) == (2 if stage >= 2 else 0))
    check(f"the options: things first, then her fire scene, then talks, {ROAD['offered']} at most", options == offered(left), str(options))

    def play(scene):
        steps = 0
        while scene and steps < 20:
            result = call("/companions/scene/choose", {"companionId": companion, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                       "choiceId": scene["choices"][0]["id"]})
            scene = result.get("scene")
            steps += 1
        return scene is None and steps > 0

    for about in things:
        trigger = about["trigger"]
        tpl = trigger["items"][0]
        option = next((o for o in (history().get("fire") or {}).get("options") or [] if o["id"] == f"item:{about['id']}"), None)
        check(f"{about['id']}: offered in the card's words", option and option["text"] == trigger["text"], json.dumps(option))
        had = count(tpl)
        talk = call("/companions/camp/talk", {"id": f"item:{about['id']}"})
        said = talk.get("messages") or []
        check("  it begins: taking it out is your line, then hers", (talk.get("scene") or {}).get("sceneId") == about["id"] and len(said) >= 2
              and said[0]["role"] == "user" and said[0]["text"] == trigger["text"] and said[1]["role"] == "companion"
              and all(m.get("scripted") for m in said), json.dumps(talk)[:300])
        gone = ((talk.get("changes") or {}).get("items") or {}).get("del") or []
        if trigger["usedUp"]:
            check("  it is used up, and the game is told", count(tpl) == had - 1 and len(gone) == 1, f"{had} -> {count(tpl)}, {json.dumps(talk.get('changes'))[:200]}")
        else:
            check("  it is kept", count(tpl) == had and not talk.get("changes"), f"{had} -> {count(tpl)}")
        check("  played to its end", play(talk.get("scene")))
        left[0].remove(about)
        check("  not offered again", [o["id"] for o in (history().get("fire") or {}).get("options") or []] == offered(left), str(offered(left)))
        again = call("/companions/camp/talk", {"id": f"item:{about['id']}"})
        check("  nor had again", again.get("ok") is False and again.get("code") == "fire_gone", json.dumps(again)[:200])
    if stage >= 2:
        missing = next(s["id"] for s in SCENES if s["trigger"]["on"] == "item" and s not in things)
        refused = call("/companions/camp/talk", {"id": f"item:{missing}"})
        check("a scene about a thing you don't have is refused", refused.get("ok") is False and refused.get("code") == "fire_gone", json.dumps(refused)[:200])

    for about in fires:
        option = next(o for o in (history().get("fire") or {}).get("options") or [] if o["id"] == "scene")
        check("the scene's option reads as the card says", option["text"] == ROAD["lines"]["fireScene"], option["text"])
        talk = call("/companions/camp/talk", {"id": "scene"})
        scene = talk.get("scene")
        check(f"{about['id']} begins, in person", scene and scene["sceneId"] == about["id"], json.dumps(scene)[:200])
        check("  its opening lines come back with it, to show one at a time", len(talk.get("messages") or []) >= 1
              and all(m.get("scripted") for m in talk["messages"]), f"{len(talk.get('messages') or [])} message(s)")
        check("  played to its end", play(scene))
        left[1].remove(about)
    again = call("/companions/camp/talk", {"id": "scene"})
    check("no fire scene is left to ask for", again.get("ok") is False and again.get("code") == "fire_gone", json.dumps(again)[:200])
    talk = call("/companions/camp/talk", {"id": talk_ids[0]})
    said = talk.get("messages") or []
    check("a written talk: your line and hers, scripted", [m["role"] for m in said] == ["user", "companion"] and all(m.get("scripted") for m in said),
          json.dumps(said)[:300])
    left[2].remove(talk_ids[0])
    check("the written talk is no longer offered, the next one is", ids(talk) == offered(left), str(ids(talk)))
    again = call("/companions/camp/talk", {"id": talk_ids[0]})
    check("nor can it be had again", again.get("ok") is False and again.get("code") == "fire_gone", json.dumps(again)[:200])
    for rest in talk_ids[1:]:
        call("/companions/camp/talk", {"id": rest})
    fire = history().get("fire") or {}
    check("with every talk had: no options, and the line that says so", fire.get("options") == [] and fire.get("line") == ROAD["lines"]["fireDone"],
          json.dumps(fire)[:200])

    print("== something shared with her")
    before_share = count(VODKA)
    shared = call("/companions/camp/share", {"item": vodka["id"]})
    now = shared.get("camp") or {}
    check("the vodka is shared, and she says something to it", now.get("sharedTpl") == VODKA and now.get("shared") and now.get("sharedLine"),
          json.dumps({k: now.get(k) for k in ("shared", "sharedTpl", "sharedLine")})[:300])
    check("the vodka is gone", count(VODKA) == before_share - 1, f"{before_share} -> {count(VODKA)}")
    drink = next(s for s in ROAD["share"] if s["kind"] == "drink")
    last = [m for m in history()["messages"] if m.get("scripted")][-2:]
    check("her chat has you passing it over and her answer", len(last) == 2 and last[0]["text"] == drink["give"].replace("{{item}}", now.get("shared") or "")
          and last[1]["text"] == now.get("sharedLine"), json.dumps(last)[:300])
    twice = call("/companions/camp/share", {"item": (now.get("shares") or [{"id": vodka["id"]}])[0]["id"]})
    check("once an evening", twice.get("ok") is False and twice.get("code") == "camp_share", json.dumps(twice)[:200])
    now = camp()
    conditions = {c["id"]: c for c in now.get("conditions") or []}
    check("talked; Medic's Watch is ready", now.get("talked") and conditions["medics-watch"]["ready"], json.dumps(conditions["medics-watch"]))

    if args.mock:
        import urllib.request
        sent = call("/companions/chat/send", {"companionId": companion, "clientMessageId": f"camp{int(time.time())}", "text": "Could bring some cards next time."})
        deadline = time.time() + 60
        while time.time() < deadline and call("/companions/chat/poll", {"companionId": companion, "clientMessageId": sent.get("clientMessageId")}).get("state") == "pending":
            time.sleep(0.3)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            prompt = json.load(response)["messages"][0]["content"]
        lines = ROAD["lines"]
        check("her prompt: nothing of the bunker is out here", lines["awayTold"].split(":")[0] in prompt)
        check("her prompt: their camp at Customs", lines["campTold"].replace("{{place}}", "Customs").split(":")[0] in prompt)
        check("her prompt: by the fire this evening", lines["fireTold"][:40] in prompt)
        check("her prompt: none of the hideout's areas", "Each area is exactly as its line says" not in prompt and "neither of them is there" in prompt)

    print("== the night: her watch, the stew eaten")
    before = {tpl: count(tpl) for tpl in (MATCHES, FUEL, FLEECE, STEW)}
    slept = road("sleep", {"kind": "camp", "watch": "her", "meal": stew["id"]})
    card = slept.get("road") or {}
    lines = " | ".join(r["text"] for r in card.get("results") or [])
    check("the card tells the evening", card.get("camp") and len(card.get("results") or []) >= 3, lines[:400])
    woke = road("finish")
    earned = [c["id"] for c in (woke.get("camp") or {}).get("earned") or []]
    check("both conditions earned", sorted(earned) == ["medics-watch", "rested"], str(earned))
    check("the travel state has both for the next raid", sorted(c["id"] for c in travel().get("conditions") or []) == ["medics-watch", "rested"],
          json.dumps(travel().get("conditions"))[:200])
    after = {tpl: count(tpl) for tpl in before}
    check("one box of matches and one dry fuel used", after[MATCHES] == before[MATCHES] - 1 and after[FUEL] == before[FUEL] - 1, f"{before} -> {after}")
    check("the stew is gone, the fleece kept", after[STEW] == before[STEW] - 1 and after[FLEECE] == before[FLEECE], f"{before} -> {after}")
    check("the evening is over: nothing shared, not sat by the fire", not (woke.get("camp") or {}).get("shared") and history().get("fire") is None)

    print("== a raid ends: the conditions are spent")
    ok, came = raid(her=True)
    check("a raid with her at Customs", ok and came)
    check("no conditions after it", travel().get("conditions") == [], json.dumps(travel().get("conditions")))

    print("== a night alone with a fire: Rested only")
    sent = call("/companions/along/sendhome", {"companionId": ""})
    check("sent her home", sent.get("pending") is None and not travel().get("together"), json.dumps(sent)[:160])
    now = camp()
    conditions = {c["id"]: c for c in now.get("conditions") or []}
    check("Medic's Watch needs her", not conditions["medics-watch"]["ready"] and conditions["medics-watch"].get("why"), json.dumps(conditions["medics-watch"]))
    slept = road("sleep", {"kind": "camp"})
    check("made camp alone", (slept.get("road") or {}).get("camp"), json.dumps(slept)[:300])
    woke = road("finish")
    check("Rested alone", [c["id"] for c in (woke.get("camp") or {}).get("earned") or []] == ["rested"], json.dumps((woke.get("camp") or {}).get("earned")))
    check("the last dry fuel is used", count(FUEL) == 0 and count(MATCHES) == 1, f"fuel {count(FUEL)}, matches {count(MATCHES)}")

    print("== a death: home, and the camp waits")
    ok, _ = raid(result="Killed")
    check("killed: home", ok and travel().get("at") is None, str(travel().get("at")))
    inventory = pmc()["Inventory"]
    left = under(inventory["items"], inventory["hideoutAreaStashes"].get("9402"))
    check("the camp's storage still holds the water", [i["_tpl"] for i in left] == [WATER], json.dumps([i["_tpl"] for i in left]))
    check("the conditions are gone", travel().get("conditions") == [])
    saved = json.loads((server / f"user/profiles/companions/{args.session}/companions.json").read_text(encoding="utf-8")).get("travel") or {}
    check("the camp is still pitched at Customs (in the save)", (saved.get("camp") or {}).get("place") == "customs", json.dumps(saved.get("camp")))

    print(f"\n{'ALL PASSED' if t.failures == 0 else f'{t.failures} FAILED'}")
    sys.exit(1 if t.failures else 0)


if __name__ == "__main__":
    main()
