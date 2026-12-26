#!/usr/bin/env python3
"""The road with Rhea on it (travel on): what she says on the cards, what she changes about a road, the
choices only she brings, people who know her, and scenes about a place (the "arrive" trigger).

    python3 tools/together_test.py --prepare <a COPY of the repo>
    python3 tools/together_test.py --session <profileId> --server-dir <test server folder> [--base https://127.0.0.1:6970]

--prepare writes made-up content into a copy of the repo (never the real one: it refuses the repo it is in):
a choice that needs her on the toll, and two scenes at Interchange. Build the server from that copy.
ONLY use a throwaway test profile (tools/new_profile.py) on a TEST server, set up as for tools/along_test.py,
with this in the mod's config.json (ORDER below is the encounter of each road, in turn):
    "debugUnlockRuns": true, "enableTravel": true, "debugPlainRoads": true, "debugRoadPerks": "spotting",
    "debugRoadEncounter": "<ORDER>"
"""
import argparse
import json
import pathlib
import sys

import along_test as a
import road_test as r
import travel_test as t

REPO = pathlib.Path(__file__).resolve().parent.parent
ORDER = ("friend-usec-contact,trouble-toll,trouble-ambush:pass,trouble-toll,trouble-minefield:fail,quiet,"
         "trouble-toll,friend-usec-contact,quiet")
WITH_HER = "Test: let Rhea talk to them."
check, call, road = t.check, t.call, r.road


def prepare(copy):
    copy = pathlib.Path(copy).resolve()
    if copy == REPO:
        sys.exit("Give it a copy of the repo, not the repo itself.")
    path = copy / "Server/Characters/rhea/road.json"
    rules = json.loads(path.read_text(encoding="utf-8"))
    toll = next(e for e in rules["encounters"] if e["id"] == "trouble-toll")
    choices = toll["nodes"]["start"]["choices"]
    if not any(c["text"] == WITH_HER for c in choices):
        choices.insert(1, {"text": WITH_HER, "needs": {"together": True}, "next": "paid"})
    path.write_text(json.dumps(rules, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for name, after in (("test-arrive", "intro"), ("test-arrive-later", "test-arrive"), ("test-arrive-never", "rook-done")):
        scene = {"id": name, "trigger": {"on": "arrive", "place": "interchange", "after": after}, "start": "one", "nodes": {
            "one": {"text": f"*Test scene {name}.*", "choices": [{"text": "\"Yes.\"", "next": "two"}, {"text": "\"No.\"", "next": "two"}]},
            "two": {"text": "*It ends.*"}}}
        (copy / f"Server/Characters/rhea/scenes/{name}.json").write_text(json.dumps(scene, indent=2) + "\n", encoding="utf-8")
    print(f"Test content written into {copy}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--prepare")
    parser.add_argument("--session")
    parser.add_argument("--server-dir")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    args = parser.parse_args()
    if args.prepare:
        return prepare(args.prepare)
    if not args.session or not args.server_dir:
        parser.error("--session and --server-dir are needed")
    t.args = a.args = args

    server = pathlib.Path(args.server_dir)
    config = json.loads((server / "user/mods/e4manny-rhea-companion/config.json").read_text(encoding="utf-8"))
    if not config.get("debugUnlockRuns") or config.get("debugRoadEncounter") != ORDER or config.get("debugRoadPerks") != "spotting":
        sys.exit(f"Set the config keys in --help first. ORDER is:\n{ORDER}")
    templates = json.loads((server / "SPT_Data/database/templates/items.json").read_text(encoding="utf-8"))
    rules = json.loads((REPO / "Server/Characters/rhea/road.json").read_text(encoding="utf-8"))
    base = rules["cost"]["energy"]

    call("/client/game/start")
    companion = call("/companions/bootstrap")["companions"][0]["id"]
    history = lambda: call("/companions/chat/history", {"companionId": companion, "limit": 500})
    waiting = lambda: call("/companions/attention")
    roads = lambda: (t.companions_data().get("travel") or {}).get("roads") or []
    fed = lambda location: r.raid(location, 100, 100)

    def play(log):
        scene = log.get("scene")
        name = scene and scene["sceneId"]
        while scene:
            scene = call("/companions/scene/choose", {"companionId": companion, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                       "choiceId": scene["choices"][0]["id"]}).get("scene")
        return name

    def card(now):
        return now.get("road") or {}

    def choice(now, text):
        return next((c for c in card(now).get("choices") or [] if c["text"] == text), None)

    def place(now, key):
        return next((d for d in now.get("destinations") or [] if d["key"] == key), {})

    print("== at home, alone")
    check("the first meeting is played", play(history()) == "intro")
    now = road()
    check("alone a road costs what it did", now["cost"]["energy"] == base, json.dumps(now["cost"]))

    # Her kit, as in trip_test: she won't come without a gun and something medical
    inventory = t.pmc()["Inventory"]
    stand = inventory["hideoutAreaStashes"].get("9401")
    equipment = next(i["_id"] for i in inventory["items"] if i.get("parentId") == stand and i.get("slotId") == "Stand1")
    stash = [i for i in inventory["items"] if i.get("parentId") == inventory["stash"]]

    def pick(parent):
        for item in stash:
            tpl = item["_tpl"]
            while tpl in templates:
                if tpl == parent:
                    return item
                tpl = templates[tpl]["_parent"]
        return None

    gun, backpack, med = pick(a.WEAPON), pick(a.BACKPACK), pick(a.MEDKIT) or pick(a.MEDICAL)
    pistol = templates[gun["_tpl"]]["_props"].get("weapUseType") == "secondary"
    for item, to in ((gun, {"id": equipment, "container": "Holster" if pistol else "FirstPrimaryWeapon"}),
                     (backpack, {"id": equipment, "container": "Backpack"}),
                     (med, {"id": backpack["_id"], "container": "main", "location": {"x": 0, "y": 0, "r": "Horizontal", "isSearched": True}})):
        ok, _, detail = t.move({"Action": "Move", "item": item["_id"], "to": to})
        check("her kit: an item moved", ok, detail)

    print("\n== asked along, and out of the door with her: a man who knows her")
    asked = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("asked along", asked.get("pending") == "along", json.dumps(asked)[:200])
    now = road()
    check("still at home, the road already costs her share too", now["cost"]["energy"] == base + 10 and now["cost"]["hydration"] == rules["cost"]["hydration"] + 10, json.dumps(now["cost"]))
    check("no scene of a place at home", now.get("herScene") is None)
    before = r.bars()
    now = r.set_out("interchange", "friend")
    check("and takes it", r.bars() == (before[0] - base - 10, before[1] - rules["cost"]["hydration"] - 10), f"{before} -> {r.bars()}")
    check("he talks to her, not about her", "Rook. You're walking." in card(now).get("text", ""), card(now).get("text", "")[:120])
    now = road("choose", {"index": 2})
    check("her line is on the card", "still answer" in (card(now).get("her") or ""), card(now).get("her") or "")
    r.finish("interchange")
    event = roads()[-1]
    check("told as the two of them", event.get("withHer") and "ran into one of her old USEC contacts" in event.get("told", ""), json.dumps(event)[:300])

    print("\n== a scene about the place")
    now = road()
    check("the road page says she has something to say", now.get("herScene") == "Rhea", str(now.get("herScene")))
    bubble = waiting()
    check("and so does the chat bubble", bubble.get("kind") == "scene" and "test-arrive" in json.dumps(bubble), json.dumps(bubble)[:200])
    log = history()
    check("it starts in her chat, line by line", (log.get("scene") or {}).get("sceneId") == "test-arrive" and log.get("fresh"), json.dumps(log.get("scene"))[:200])
    check("begun, it is still waiting", road().get("herScene") == "Rhea")
    play(log)
    check("over: nothing more this visit, though another now fits", road().get("herScene") is None and not history().get("scene"))

    print("\n== trouble she sees coming")
    fed("Interchange")
    check("a raid there isn't a new arrival", road().get("herScene") is None and not history().get("scene"))
    there = place(road(), "customs")
    check("she warns of it, with no scouting", there.get("scouted") == "trouble" and there.get("her") in [l["text"] for l in rules["together"]["spotLines"]], json.dumps(there)[:300])
    check("the long way is open, and nobody knows what is on it", there.get("detour") and there["detour"].get("scouted") is None, json.dumps(there.get("detour")))
    check("asked again, she says the same", place(road(), "customs").get("her") == there.get("her"))
    now = r.set_out("customs", "trouble")
    check("her line on the opening", bool(card(now).get("her")), card(now).get("her") or "")
    hers = choice(now, WITH_HER)
    check("a choice only she brings", hers is not None and hers["index"] == 1, json.dumps(card(now).get("choices"))[:300])
    now = road("choose", {"index": 1})
    check("and it can be taken", card(now).get("over") is True, json.dumps(card(now))[:300])
    r.finish("customs")

    print("\n== slipping round it her way")
    fed("bigmap")
    now = r.set_out("interchange", "trouble")
    slip = choice(now, rules["together"]["slipText"])
    if check("her way round is offered", slip is not None, json.dumps(card(now).get("choices"))[:300]):
        now = road("choose", {"index": slip["index"]})
        check("it comes off, in her words", rules["together"]["slipResult"] in r.results(now), r.results(now))
    r.finish("interchange")
    check("and is told as hers", roads()[-1].get("told", "").startswith("{{char}} saw trouble"), roads()[-1].get("told", ""))
    check("a new visit: the next scene is due", road().get("herScene") == "Rhea" and "test-arrive-later" in json.dumps(waiting()))
    check("it plays, and the one whose time hasn't come doesn't", play(history()) == "test-arrive-later" and road().get("herScene") is None)

    print("\n== the long way, on her word")
    fed("Interchange")
    now = road("setout", {"to": "customs", "detour": True})
    check("set out the long way: quiet", card(now).get("kind") == "quiet", json.dumps(now)[:300])
    check("a quiet road has a line of hers", card(now).get("her") in [l["text"] for l in rules["together"]["quiet"]], card(now).get("her") or "")
    r.finish("customs")
    check("told as her warning", "and the two of them went the long way" in roads()[-1].get("told", ""), roads()[-1].get("told", ""))

    print("\n== a wound with a medic there")
    fed("bigmap")
    before = {k: v["Health"]["Current"] for k, v in t.pmc()["Health"]["BodyParts"].items()}
    now = r.set_out("interchange", "trouble")
    straight = next(c for c in card(now)["choices"] if "across" in c["text"].lower() or c["index"] == 1)
    now = road("choose", {"index": straight["index"]})
    after = {k: v["Health"]["Current"] for k, v in t.pmc()["Health"]["BodyParts"].items()}
    lost = sum(before.values()) - sum(after.values())
    check("the mine takes half of its 35 to 50", 17 <= lost <= 25, f"lost {lost}: {r.results(now)}")
    check("and her line is about it", "Look at me" in (card(now).get("her") or ""), card(now).get("her") or "")
    r.finish("interchange")

    print("\n== sent home: the road as it was")
    fed("Interchange")
    sent = call("/companions/along/sendhome", {"companionId": companion})
    check("sent home", sent.get("pending") is None, json.dumps(sent)[:200])
    now = road()
    check("the road costs what it did", now["cost"]["energy"] == base, json.dumps(now["cost"]))
    check("nothing of hers on the page", now.get("herScene") is None and all(not d.get("her") for d in now["destinations"]))
    now = r.set_out("customs", "quiet")
    check("a quiet road without a line of hers", card(now).get("her") is None, card(now).get("her") or "")
    r.finish("customs")
    check("no warning alone", all(not d.get("scouted") and not d.get("detour") for d in road()["destinations"]), json.dumps(road()["destinations"])[:300])
    now = r.set_out("interchange", "trouble")
    check("the toll alone: no line, and no choice of hers", card(now).get("her") is None and choice(now, WITH_HER) is None, json.dumps(card(now).get("choices"))[:300])
    refused = road("choose", {"index": 1})
    check("sent anyway, it is refused", refused.get("code") == "road_choice", json.dumps(refused)[:200])
    back = next(c for c in card(now)["choices"] if c["text"] == "Go round by the fields.")
    check("the others keep their places", back["index"] == 2, str(back))
    road("choose", {"index": back["index"]})
    r.finish("interchange")
    check("no scene of the place without her", road().get("herScene") is None and not history().get("scene"))
    fed("Interchange")
    now = r.set_out("customs", "friend")
    check("alone, he talks about her", "Rook. You're walking." not in card(now).get("text", "") and card(now).get("choices"), card(now).get("text", "")[:120])

    print(f"\n{'ALL PASSED' if t.failures + a.failures == 0 else f'{t.failures + a.failures} FAILED'}")
    return 1 if t.failures + a.failures else 0


if __name__ == "__main__":
    sys.exit(main())
