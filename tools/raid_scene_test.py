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


def clothes(scene, args, location, folder, page, companion):
    """The scene gave her something to wear: on her from the raid after it, and the page changes her back."""
    card = json.loads((folder.parent / "card.json").read_text(encoding="utf-8"))
    own = card["appearance"]
    new = next((o for o in card.get("outfits", []) if o.get("needs") in scene.get("effects", {}).get("unlocks", ["-"])), None)
    if new is None:
        return
    wore = lambda look, o: all(look.get(part.capitalize()) == (o.get(part) or own[part]) for part in ("body", "hands", "feet")) and look.get("Head") == own["head"]
    check("in the raid it plays in she still wears her own", wore(LOOK[0], {}), json.dumps(LOOK[0])[:200])
    check(f"in the next one the {new['name']}", wore(LOOK[1], new), json.dumps(LOOK[1])[:200])
    check("the page has it, as worn", [o["id"] for o in page().get("outfits", []) if o["worn"]] == [new["id"]], json.dumps(page().get("outfits")))
    changed = call("/companions/runs/outfit", {"companionId": companion, "outfit": card["outfits"][0]["id"]})
    check("changed back on the page", [o["id"] for o in changed.get("outfits", []) if o["worn"]] == [card["outfits"][0]["id"]], json.dumps(changed)[:200])
    check("something she doesn't have is refused", not call("/companions/runs/outfit", {"companionId": companion, "outfit": "ballgown"}).get("ok"))
    raid(None, location)
    check("and in the raid after that her own again", wore(LOOK[2], {}), json.dumps(LOOK[2])[:200])
    if args.mock:
        call("/companions/chat/send", {"companionId": companion, "text": "Nice jacket.", "clientMessageId": "jacket-1"})
        time.sleep(3)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            system = json.load(response)["messages"][0]["content"]
        told = next((line for line in system.splitlines() if "ADIK" in line and "track jacket" in line), "")
        print("  told:", told)
        check("the AI is told about it, and that it stays home now", new["kept"] in told and "{{" not in told)
    if new.get("portrait"):
        shot = lambda name: (folder.parent / name).read_bytes()
        portrait = lambda: (lambda r: (r["version"], base64.b64decode(r["dataBase64"])))(call("/companions/portrait/get", {"companionId": companion}))
        wear = lambda o: call("/companions/runs/outfit", {"companionId": companion, "outfit": o["id"]})
        check("out with the player in her own top: the geared portrait", portrait()[1] == shot("portrait-geared.jpg"))
        wear(new)
        check(f"out in the {new['name']}: geared with it on", portrait()[1] == shot(new.get("geared") or "portrait-geared.jpg"))
        wear(card["outfits"][0])
        call("/companions/runs/cancel", {"companionId": companion})
        before = portrait()
        check("home in her own top: the usual portrait", before[1] == shot("portrait.jpg"))
        page_version = wear(new)["portraitVersion"]
        after = portrait()
        check(f"home in the {new['name']}: its portrait, under a new version", after[1] == shot(new["portrait"]) and after[0] == page_version > before[0], str((before[0], after[0], page_version)))
        chosen = shot("trader/images/rhea_smile.jpg")
        call("/companions/portrait/set", {"companionId": companion, "dataBase64": base64.b64encode(chosen).decode()})
        check("a portrait the player chose stays", portrait()[1] == chosen)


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
            said, walked = [], []
            while True:
                said += [m["text"] for m in play["messages"]]
                walked += [s["label"] for s in play["spots"] if s]
                if not play.get("scene"):
                    break
                play = choose(play["scene"], args.pick)
            check("through its spots in order", walked == [s["label"] for s in scene["spots"].values()], f"{walked}")
            check("no placeholder left in what is said", not any("{{" in text for text in said))
            check("then there is nothing more", due() == [], json.dumps(due())[:200])
            print("\n\n".join(said))

        if quest:
            check("before its quest is taken it isn't offered", raid(due, location) == [])
            take(quest, location)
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
