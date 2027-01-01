#!/usr/bin/env python3
"""Scenes about a place, played in the raid: what the server offers the client there, and the talk itself.

    python3 tools/raid_scene_test.py --prepare <a COPY of the repo>
    python3 tools/raid_scene_test.py --session <profileId> --server-dir <test server folder> [--base https://127.0.0.1:6970]
    python3 tools/raid_scene_test.py ... --menus
    python3 tools/raid_scene_test.py ... --place woods [--scene place-woods] [--pick 0|1|2] [--not-yet]

--prepare gives every spot not marked yet made-up coordinates in a copy of the repo (never the real one).
Build the server from that copy. ONLY on a TEST server, on a save at stage 3 or later, "Carbon Copy" and "The Name
She Doesn't Write" done, away from home with her along. Config: "debugUnlockRuns": true, "enableTravel": true.
--menus wants "enableRaidScenes": false as well: the same scenes then play in her chat after the raid, as unmarked ones do.
--place walks a place's one scene from start to end, always picking the reply --pick (0 when not given). --not-yet: on a
save that hasn't played the scene it comes after, it isn't offered. Woods wants a save at the ending,
Reserve one that has done "Cause of Death". --scene names the one to walk when the place has several; one that belongs to
a quest (KIBA) wants a save that can take that quest: it isn't offered until then, and what the quest has
the player find has to be in the raid's loot. With --not-yet the save has the quest finished, and it isn't offered.
"""
import argparse
import base64
import json
import pathlib
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)

import along_test as t

REPO = pathlib.Path(__file__).resolve().parent.parent
SCENES = REPO / "Server/Characters/rhea/scenes"
check, call = t.check, t.call
# The game's name for a place's map, where it isn't the place's own
MAPS = {"reserve": "RezervBase", "customs": "bigmap"}


def of_place(folder, place="shoreline"):
    for path in sorted(folder.glob("*.json")):
        scene = json.loads(path.read_text(encoding="utf-8"))
        if scene["trigger"]["on"] == "arrive" and (place is None or scene["trigger"].get("place") == place):
            yield path, scene


def prepare(copy):
    copy = pathlib.Path(copy).resolve()
    if copy == REPO:
        sys.exit("Give it a copy of the repo, not the repo itself.")
    n = 0
    for path, scene in of_place(copy / "Server/Characters/rhea/scenes", None):
        for spot in scene.get("spots", {}).values():
            if spot.get("x") is not None:
                continue
            n += 1
            spot.update(x=100.5 * n, y=1.25, z=-50.0 * n)
        path.write_text(json.dumps(scene, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"{n} spots marked in {copy}")


# What she looked like in each raid played
LOOK = []


# Suites every save has or this one has unlocked, and one that costs money: BEAR Standard, USEC Commando
BEAR_TOP, BEAR_BOTTOM, NOT_UNLOCKED = "5cd945d71388ce000a659dfb", "5cd946231388ce000d572fe3", "5d4da10986f77450fc65edc3"


def gives(scene):
    """The outfit a scene gives her, with the card it is in. (None, card) for most scenes."""
    card = json.loads((SCENES.parent / "card.json").read_text(encoding="utf-8"))
    return next((o for o in card.get("outfits", []) if o.get("needs") in scene.get("effects", {}).get("unlocks", ["-"])), None), card


def worn(state):
    clothes = state.get("clothes") or {}
    return [g["id"] for kind in ("tops", "bottoms") for g in clothes.get(kind, []) if g["worn"]]


def dress_up(scene, args, page, companion):
    """Before the scene that gives her something: she can be dressed from the player's own clothes, and not in what the scene is about."""
    new, card = gives(scene)
    if new is None:
        return
    own = card["outfits"][0]
    dress = lambda top=None, bottom=None: call("/companions/runs/clothes", {"companionId": companion, "top": top, "bottom": bottom})
    state = page()
    tops, bottoms = ([g["id"] for g in state["clothes"][kind]] for kind in ("tops", "bottoms"))
    names = {g["id"]: g["name"] for kind in ("tops", "bottoms") for g in state["clothes"][kind]}
    print("  tops:", [names[i] for i in tops], "bottoms:", [names[i] for i in bottoms])
    check("she starts in her own", worn(state) == [own["suite"], own["bottom"]] and state["clothes"]["wearing"] == own["name"], json.dumps(state["clothes"])[:300])
    check("hers come first in the lists", tops[0] == own["suite"] and bottoms[0] == own["bottom"])
    check("each thing once", len(set(tops)) == len(tops) and len(set(bottoms)) == len(bottoms))
    check("the player's own side's are in them", BEAR_TOP in tops and BEAR_BOTTOM in bottoms)
    check(f"the {new['name']} isn't in the list yet", new["suite"] not in tops)
    check("and can't be given", not dress(new["suite"]).get("ok") and worn(page()) == [own["suite"], own["bottom"]])
    offered = call("/companions/portrait/choices", {"companionId": companion})["choices"]
    later = [p["id"] for p in card["portraits"] if p["suite"] == new["suite"]]
    check("nor its portrait picked yet", [c["id"] for c in offered] == ["", card["portraits"][0]["id"]]
          and all(call("/companions/portrait/pick", {"companionId": companion, "id": p}).get("ok") is False for p in later), str([c["id"] for c in offered]))
    check("nor what the player hasn't unlocked", NOT_UNLOCKED not in tops and not dress(NOT_UNLOCKED).get("ok"))
    check("nor trousers as a top, or rubbish", not dress(BEAR_BOTTOM).get("ok") and not dress("ballgown").get("ok"))
    check("a top from the player's", worn(dress(BEAR_TOP)) == [BEAR_TOP, own["bottom"]])
    state = dress(None, BEAR_BOTTOM)
    check("then trousers, the top kept", worn(state) == [BEAR_TOP, BEAR_BOTTOM], json.dumps(state)[:200])
    check("both in words", state["clothes"]["wearing"] == f"{names[BEAR_TOP]}, {names[BEAR_BOTTOM]}", state["clothes"]["wearing"])
    if args.mock:
        told = told_of(args, companion, "clothes-0", "out of their own clothes")
        check("the AI is told both by name", names[BEAR_TOP] in told and names[BEAR_BOTTOM] in told and "{{" not in told)


def told_of(args, companion, message, what):
    """The line of the prompt with something in it, as the AI got it for a message sent now."""
    call("/companions/chat/send", {"companionId": companion, "text": "Nice outfit.", "clientMessageId": message})
    time.sleep(3)
    with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
        system = json.load(response)["messages"][0]["content"]
    told = next((line for line in system.splitlines() if what in line), "")
    print("  told:", told)
    return told


def clothes(scene, args, location, folder, page, companion):
    """The scene gave her something to wear: on her from the raid after it, and her kit screen changes her back."""
    new, card = gives(scene)
    if new is None:
        return
    own, look = card["outfits"][0], card["appearance"]
    table = json.loads((pathlib.Path(args.server_dir) / "SPT_Data/database/templates/customization.json").read_text(encoding="utf-8"))
    part = lambda suite, name: table[suite]["_props"][name]
    wore = lambda seen, top, bottom: seen == {**seen, "Head": seen.get("Head") if seen.get("Head") in (look["head"], (look.get("standIn") or {}).get("head")) else look["head"], "Body": part(top, "Body"), "Hands": part(top, "Hands"), "Feet": part(bottom, "Feet")}
    dress = lambda top=None, bottom=None: call("/companions/runs/clothes", {"companionId": companion, "top": top, "bottom": bottom})
    check("in the raid it plays in she wears what the player picked", wore(LOOK[0], BEAR_TOP, BEAR_BOTTOM), json.dumps(LOOK[0])[:300])
    check(f"in the next one the {new['name']}, put on by herself", wore(LOOK[1], new["suite"], BEAR_BOTTOM), json.dumps(LOOK[1])[:300])
    state = page()
    check("the list has it, as worn, by our name", worn(state) == [new["suite"], BEAR_BOTTOM]
          and [g["name"] for g in state["clothes"]["tops"] if g["hers"]] == [own["name"], new["name"]], json.dumps(state.get("clothes"))[:300])
    check("changed back to her own", worn(dress(own["suite"], own["bottom"])) == [own["suite"], own["bottom"]])
    raid(None, location)
    check("and in the raid after that her own again", wore(LOOK[2], own["suite"], own["bottom"]), json.dumps(LOOK[2])[:300])
    check("which is her look in card.json", all(LOOK[2].get(p.capitalize()) == look[p] for p in ("body", "hands", "feet")))
    if args.mock:
        told = told_of(args, companion, "clothes-1", new["about"].split("{{")[-1].split("}} ")[-1][:30])
        check("the AI is told about it, and that it stays home now", new["kept"] in told and "{{" not in told)
    usual = card["portraits"][0]
    if portrait_of := next((p for p in card["portraits"] if p["suite"] == new["suite"]), None):
        shot = lambda name: (folder.parent / name).read_bytes()
        portrait = lambda: (lambda r: (r["version"], base64.b64decode(r["dataBase64"])))(call("/companions/portrait/get", {"companionId": companion}))
        choices = lambda: call("/companions/portrait/choices", {"companionId": companion})["choices"]
        pick = lambda what: call("/companions/portrait/pick", {"companionId": companion, "id": what})
        wear = lambda o: dress(o["suite"])
        check("out with the player in her own top: the geared portrait", portrait()[1] == shot(usual["geared"]))
        wear(new)
        check(f"out in the {new['name']}: geared with it on", portrait()[1] == shot(portrait_of.get("geared") or usual["geared"]))
        dress(BEAR_TOP)
        check("out in one of the player's: the geared portrait", portrait()[1] == shot(usual["geared"]))
        wear(own)
        call("/companions/runs/cancel", {"companionId": companion})
        before = portrait()
        check("home in her own top: the usual portrait", before[1] == shot(usual["picture"]))
        page_version = wear(new)["portraitVersion"]
        after = portrait()
        check(f"home in the {new['name']}: its portrait, under a new version", after[1] == shot(portrait_of["picture"]) and after[0] == page_version > before[0], str((before[0], after[0], page_version)))
        dress(BEAR_TOP)
        check("home after going out in one of the player's: the usual one again", portrait()[1] == before[1] and portrait()[0] > after[0])
        offered = choices()
        check("to pick from: the one that goes with her clothes, picked, and hers by name", [c["id"] for c in offered] == ["", usual["id"], portrait_of["id"]]
              and [c["picked"] for c in offered] == [True, False, False] and all(c["name"] for c in offered), str([(c["id"], c["name"], c["picked"]) for c in offered]))
        check("each with its picture", [base64.b64decode(c["dataBase64"]) for c in offered] == [shot(usual["picture"]), shot(usual["picture"]), shot(portrait_of["picture"])])
        was = portrait()[0]
        picked = pick(portrait_of["id"])
        check(f"the {portrait_of['name']} one picked: shown at once, under a new version", picked.get("ok") and picked["version"] > was and portrait() == (picked["version"], shot(portrait_of["picture"])), str((was, picked.get("version"))))
        check("and marked as picked", [c["id"] for c in choices() if c["picked"]] == [portrait_of["id"]])
        wear(own)
        check("it stays whatever she wears", portrait()[1] == shot(portrait_of["picture"]))
        check("one she hasn't got is refused", pick("nothing").get("ok") is False and portrait()[1] == shot(portrait_of["picture"]))
        refused = call("/companions/portrait/set", {"companionId": companion, "dataBase64": base64.b64encode(shot("trader/images/rhea_smile.jpg")).decode()})
        check("and one of the player's own is refused", refused.get("ok") is False and portrait()[1] == shot(portrait_of["picture"]), str(refused)[:200])
        pick("")
        check("back to going with her clothes", portrait()[1] == shot(usual["picture"]))
        wear(new)
        check("so it changes with them again", portrait()[1] == shot(portrait_of["picture"]))


def take(quest, location):
    """Accepts the quest the scene belongs to, and looks for what it has the player find in the raid's loot."""
    got = call("/client/game/profile/items/moving", {"data": [{"Action": "QuestAccept", "qid": quest, "type": "CONDITION"}], "tm": 0, "reload": 0})
    warnings = (got.get("data") or {}).get("warnings")
    check("its quest is taken", got.get("err") == 0 and not warnings, json.dumps(warnings))
    wanted = [tpl for c in json.loads((SCENES.parent / "trader/quests.json").read_text(encoding="utf-8"))[quest]["conditions"]["AvailableForFinish"]
              if c["conditionType"] == "FindItem" for tpl in c["target"]]
    started = call("/client/match/local/start", {"location": location, "timeVariant": "CURR", "mode": "PVE_OFFLINE", "playerSide": "Pmc", "sptSkipLootGeneration": False})["data"]
    lying = [(i["_tpl"], loot["Position"]) for loot in (started.get("locationLoot") or {}).get("Loot") or [] for i in loot["Items"] if i["_tpl"] in wanted]
    check("what it asks for lies in the map, once", sorted(tpl for tpl, _ in lying) == sorted(wanted), json.dumps(lying))
    print("  ", lying)
    items = call("/client/items")["data"]
    for tpl in wanted:
        props = items[tpl]["_props"]
        check("a quest item with a model", props.get("QuestItem") and props["Prefab"]["path"], json.dumps(props.get("Prefab")))
        print("  ", items[tpl]["_parent"], props["Prefab"]["path"], props["Width"], props["Height"], props["Weight"], props["ItemSound"])
    check("that raid ends", t.end_raid(started["serverId"]))
    time.sleep(1.5)


def raid(during=None, location="Shoreline"):
    """A raid with her on it. No report of her: her kit stays as it went."""
    server_id = t.start_raid(location)
    got = call("/companions/along/profile", {"location": location, "scav": False})
    check("she comes on the raid", got.get("along"), got.get("reason") or "")
    LOOK.append((got.get("profile") or {}).get("Customization") or {})
    result = during() if during else None
    check("the raid ends", t.end_raid(server_id))
    time.sleep(1.5)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--prepare")
    parser.add_argument("--session")
    parser.add_argument("--server-dir")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--menus", action="store_true")
    parser.add_argument("--place")
    parser.add_argument("--scene")
    parser.add_argument("--pick", type=int, default=0)
    parser.add_argument("--not-yet", action="store_true")
    parser.add_argument("--mock", help="address of tools/mock_llm.py, to check what the AI is told of new clothes")
    t.args = args = parser.parse_args()
    if args.prepare:
        return prepare(args.prepare)

    expected = [scene for _, scene in sorted(of_place(SCENES, args.place or "shoreline"), key=lambda s: s[1]["trigger"].get("stage", 0))]
    call("/client/game/start")
    her = call("/companions/bootstrap")["activeCompanionId"]
    due = lambda: call("/companions/scene/raid").get("scenes")
    begin = lambda scene: call("/companions/scene/raid/begin", {"sceneId": scene})
    history = lambda: call("/companions/chat/history", {"companionId": her})
    # The bubble's question starts nothing, so it can be asked at any time
    bubble = lambda: call("/companions/attention")
    choose = lambda scene, i: call("/companions/scene/choose", {
        "companionId": her, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"], "choiceId": str(i)})

    check("nothing to say in a raid while there is none", due() == [], json.dumps(due()))
    if args.place:
        location = MAPS.get(args.place, args.place.capitalize())
        scene = next(s for s in expected if args.scene in (None, s["id"]))
        quest = scene["trigger"].get("quest")
        if args.not_yet:
            check(f"{scene['id']} isn't offered " + ("once its quest is over" if quest else f"before {scene['trigger']['after']}"), raid(due, location) == [])
            check("nor in the menus", (bubble() or {}).get("kind") != "scene", json.dumps(bubble())[:200])
            return finish()

        def walk():
            offered = due()
            check("the scene is offered, and only that one", [s["id"] for s in offered] == [scene["id"]], json.dumps(offered)[:300])
            play = begin(scene["id"])
            said, walked, ways = [], [], []
            while True:
                said += [m["text"] for m in play["messages"]]
                walked += [s["label"] for s in play["spots"] if s]
                ways.extend(s.get("way") for s in play["spots"] if s)
                if not play.get("scene"):
                    break
                play = choose(play["scene"], args.pick)
            spots = {s["label"]: s["way"] for s in scene["spots"].values()}
            check("through its spots in order (it may come back to one)", list(dict.fromkeys(walked)) == list(spots), f"{walked}")
            check("each with her directions to it", ways == [spots.get(label) for label in walked] and all(ways), f"{ways}")
            check("the first ones before it has begun", offered[0]["spot"].get("way") == ways[0])
            check("no placeholder left in what is said", not any("{{" in text for text in said))
            check("then there is nothing more", due() == [], json.dumps(due())[:200])
            print("\n\n".join(said))

        if quest:
            check("before its quest is taken it isn't offered", raid(due, location) == [])
            take(quest, location)
        dress_up(scene, args, lambda: call("/companions/runs/state", {"companionId": her}), her)
        raid(walk, location)
        check("another raid there: nothing", raid(due, location) == [])
        clothes(scene, args, location, SCENES, lambda: call("/companions/runs/state", {"companionId": her}), her)
        check("nor in the menus", (bubble() or {}).get("kind") != "scene" and not history().get("scene"), json.dumps(bubble())[:200])
        return finish()
    if args.menus:
        check("in the raid she keeps it for later", raid(due) == [])
        check("afterwards her bubble has it", (bubble() or {}).get("kind") == "scene", json.dumps(bubble())[:200])
        opened = history()
        check("and her chat opens on it", (opened.get("scene") or {}).get("sceneId") == expected[0]["id"], json.dumps(opened.get("scene"))[:200])
        return finish()

    def first():
        offered = due()
        check("every scene of the place is offered, by stage", [s["id"] for s in offered] == [s["id"] for s in expected], json.dumps(offered)[:300])
        for view, scene in zip(offered, expected):
            spot = scene["spots"][scene["nodes"][scene["start"]]["spot"]]
            check(f"{view['id']}: starts at {spot['label']}", view["spot"] == {**spot} and not view["resume"], json.dumps(view))
        check("one that doesn't exist is refused", begin("rook-done").get("ok") is False)

        print("== the first one, left half-way and gone on with")
        scene = expected[0]
        before = len(history()["messages"])
        play = begin(scene["id"])
        check("it begins", play.get("ok") is not False and play["scene"]["sceneId"] == scene["id"], json.dumps(play)[:200])
        check("a spot for every message", len(play["spots"]) == len(play["messages"]))
        check("the first line waits for the first spot", (play["spots"][0] or {}).get("label") == scene["spots"][scene["nodes"][scene["start"]]["spot"]]["label"])
        check("what she says is in her chat", len(history()["messages"]) == before + len(play["messages"]))
        again = due()
        check("left there, it is the only one offered, to go on with", [(s["id"], s["resume"]) for s in again] == [(scene["id"], True)], json.dumps(again)[:200])
        back = begin(scene["id"])
        check("she says her last line again", back["messages"][-1]["text"] == play["messages"][-1]["text"] and back["scene"]["nodeId"] == play["scene"]["nodeId"])
        check("without it being in the chat twice", len(history()["messages"]) == before + len(play["messages"]))
        walked, open_scene = [], back["scene"]
        while open_scene:
            play = choose(open_scene, 0)
            check("a spot for every message", len(play["spots"]) == len(play["messages"]) and play["spots"][0] is None)
            walked += [s["label"] for s in play["spots"] if s]
            open_scene = play.get("scene")
        labels = [s["label"] for s in scene["spots"].values()]
        check("it moves on through the other spots", walked == labels[1:], f"{walked}")
        check("then the next one is offered", [s["id"] for s in due()] == [s["id"] for s in expected[1:]], json.dumps(due())[:200])

        print("== the second one, left half-way until after the raid")
        play = begin(expected[1]["id"])
        play = choose(play["scene"], 1)
        return play["scene"]

    left = raid(first)
    check("after the raid nothing is offered in a raid", due() == [])
    opened = history()
    check("the reply it waits for is in her chat", (opened.get("scene") or {}).get("nodeId") == left["nodeId"], json.dumps(opened.get("scene"))[:200])
    open_scene = opened["scene"]
    while open_scene:
        open_scene = choose(open_scene, 0).get("scene")
    print("== another raid there")
    check("nothing left to say", raid(due) == [])
    check("nor in the menus", (bubble() or {}).get("kind") != "scene" and not history().get("scene"), json.dumps(bubble())[:200])
    finish()


def finish():
    print(f"\n{'ALL PASSED' if t.failures == 0 else f'{t.failures} FAILED'}")
    sys.exit(1 if t.failures else 0)


if __name__ == "__main__":
    main()
