#!/usr/bin/env python3
"""Rhea on a trip with the player (travel on): asked at home, she stays with them raid after raid and road
after road until they are home; she talks in person away, waits out Woods before Last Rites, and can be
sent home.

    python3 tools/trip_test.py --session <profileId> --server-dir <test server folder> [--base https://127.0.0.1:6970] [--mock http://127.0.0.1:8089]

ONLY use a throwaway test profile (tools/new_profile.py) on a TEST server, set up as for
tools/along_test.py, but with travel on and plain, quiet roads in the mod's config.json:
    "debugUnlockRuns": true, "enableTravel": true, "debugPlainRoads": true, "debugRoadEncounter": "quiet"
With --mock, also "apiBaseUrl": "http://127.0.0.1:8089/v1", "model": "mock", and tools/mock_llm.py running:
the chat away is checked to be in person (no radio) with the road in her prompt.
"""
import argparse
import json
import pathlib
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)

import along_test as t
from along_test import call, check, pmc, under, MEDKIT, MEDICAL, WEAPON, VEST, BACKPACK

RUNS = json.loads((pathlib.Path(__file__).resolve().parent.parent / "Server/Characters/rhea/runs.json").read_text(encoding="utf-8"))["along"]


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
    if not config.get("debugUnlockRuns") or not config.get("enableTravel", True) or config.get("debugRoadEncounter") != "quiet":
        sys.exit("Set the config keys in --help in the test server's config.json first.")

    def kind(tpl, parent):
        while tpl in templates:
            if tpl == parent:
                return True
            tpl = templates[tpl]["_parent"]
        return False

    call("/client/game/start")
    companion = call("/companions/bootstrap")["companions"][0]["id"]
    state = lambda: call("/companions/runs/state", {"companionId": companion})
    travel = lambda: call("/companions/travel/state")
    presence = lambda: call("/companions/presence/state", {"companionId": companion})
    history = lambda: call("/companions/chat/history", {"companionId": companion, "limit": 500})

    # Her kit: a gun, a rig, a backpack with a med kit, as in along_test
    inventory = pmc()["Inventory"]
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

    def raid_with_her(location, outcome="out"):
        """A raid on `location` that she comes on; returns whether she came."""
        server_id = t.start_raid(location)
        got = call("/companions/along/profile", {"location": location, "scav": False})
        if got.get("along") and got.get("profile"):
            bot = got["profile"]
            items = bot.get("Inventory", {}).get("items", [])
            eq = bot.get("Inventory", {}).get("equipment")
            report = [i for i in items if i["_id"] == eq] + under(items, eq)
            call("/companions/along/report", {"botId": got.get("botId"), "outcome": outcome, "items": report,
                                              "limbs": [{"part": "Chest", "current": 700, "max": 750}], "kills": 1})
        ended = t.end_raid(server_id)
        return got, ended

    def end_fed(server_id):
        """Ends a raid with the player's energy and hydration full."""
        character = pmc()
        for bar in ("Energy", "Hydration"):
            character["Health"][bar]["Current"] = character["Health"][bar]["Maximum"]
        stats = character["Stats"]["Eft"]
        stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
        call("/client/match/local/end", {
            "serverId": server_id,
            "results": {"profile": character, "result": "Survived", "killerId": None, "killerAid": None, "exitName": "Test extract",
                        "inSession": True, "favorite": False, "playTime": 1200},
            "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
        })

    print("== asked at home, out on a road, and a raid away")
    asked = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("asked along at home", asked.get("pending") == "along", asked.get("said") or "")
    check("at home she isn't 'together' yet", not travel().get("together"))
    call("/companions/road/setout", {"to": "interchange"})
    check("on the road she is with you", travel().get("together") is True and travel().get("togetherName"), json.dumps(travel().get("togetherName")))
    check("her line says so on the road", "with you on the road" in (presence().get("idleLine") or ""), presence().get("idleLine") or "")
    call("/companions/road/finish")

    got, ended = raid_with_her("interchange")
    check("she comes on the raid away", got.get("along") is True, got.get("reason") or "")
    check("raid end accepted (an extract at Interchange)", ended)
    time.sleep(1.5)  # the raid's record is written after the end-of-raid answer
    page = state()
    check("after it she is still with you, still asked", page.get("pending") == "along", str(page.get("pending")))
    now = travel()
    check("the travel state says together, at Interchange", now.get("together") is True and now.get("at") == "interchange", json.dumps({k: now.get(k) for k in ("together", "at")}))
    line = presence().get("idleLine") or ""
    check("her line: with you at Interchange", "with you at Interchange" in line, line)
    check("no hideout work while she is out", presence().get("state") != "working" and presence().get("craftArea", -1) == -1)
    refused = call("/companions/presence/work", {"companionId": companion, "area": "MedStation"})
    check("putting her to work is refused (together)", refused.get("code") == "together", json.dumps(refused)[:160])
    skip = call("/companions/presence/skip", {"companionId": companion, "kind": "later"})
    check("a time skip is refused away with her", skip.get("code") == "together", json.dumps(skip)[:160])
    log = history()
    notes = [m for m in log["messages"] if m.get("role") == "event" and not m.get("divider")]
    check("the raid's note isn't quiet: she has her say in person", notes and not notes[-1].get("quiet"), json.dumps(notes[-1] if notes else None)[:200])
    check("no scene starts away", log.get("scene") is None)

    if args.mock:
        pending = log.get("pendingClientMessageId")
        deadline = time.time() + 60
        while pending and time.time() < deadline and call("/companions/chat/poll", {"companionId": companion, "clientMessageId": pending}).get("state") == "pending":
            time.sleep(0.3)
        sent = call("/companions/chat/send", {"companionId": companion, "clientMessageId": f"trip{int(time.time())}", "text": "How's the leg?"})
        check("a typed message away is taken (no radio needed)", sent.get("state") in ("pending", "done"), json.dumps(sent)[:200])
        deadline = time.time() + 60
        while time.time() < deadline and call("/companions/chat/poll", {"companionId": companion, "clientMessageId": sent.get("clientMessageId")}).get("state") == "pending":
            time.sleep(0.3)
        mine = next((m for m in reversed(history()["messages"]) if m.get("role") == "user"), {})
        check("and it isn't marked radio", not mine.get("radio"), json.dumps(mine)[:200])
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            prompt = json.load(response)["messages"][0]["content"]
        check("her prompt has the road with you", "## On the road with" in prompt and "at Interchange" in prompt)
        check("and no radio section", "## On the radio right now" not in prompt)
        check("the hideout heading says neither of them is there", "neither of them is there" in prompt)
        check("the raid away is told as the two of them still out there", "are still out there together" in prompt)
        check("nothing says she went back to the bunker", "made her own way back to the bunker" not in prompt)

    print("== a second raid away: she comes by herself")
    got, ended = raid_with_her("interchange")
    check("she comes again, not asked again", got.get("along") is True and ended, got.get("reason") or "")

    print("== Woods before Last Rites: she waits")
    server_id = t.start_raid("woods")
    got = call("/companions/along/profile", {"location": "woods", "scav": False})
    check("she won't come to Woods yet, and says she'll wait", not got.get("along") and got.get("reason") == RUNS["waits"], got.get("reason") or "")
    check("raid end at Woods", t.end_raid(server_id))
    time.sleep(1.5)
    check("after Woods she is still with you", state().get("pending") == "along" and travel().get("together") is True)

    print("== sending her home")
    sent = call("/companions/along/sendhome", {"companionId": ""})
    check("sent home: no longer asked", sent.get("pending") is None, json.dumps(sent)[:200])
    check("with one of her lines", sent.get("said") in RUNS["goesHome"], sent.get("said") or "")
    check("no longer together", not travel().get("together"))
    note = [m for m in history()["messages"] if m.get("role") == "event"][-1]
    check("a note says she walked home", note.get("text") == RUNS["sentHome"], note.get("text") or "")
    again = call("/companions/along/sendhome", {"companionId": companion})
    check("sending her home again is refused", again.get("code") == "not_away", json.dumps(again)[:160])
    refused = call("/companions/along/profile", {"location": "woods", "scav": False})
    check("and the next raid away doesn't take her", not refused.get("along"))

    print("== walking home (Woods, Factory, home)")
    for to in ("factory", "home"):
        call("/companions/road/setout", {"to": to})
        done = call("/companions/road/finish")
        check(f"arrived: {to}", (done.get("arrived") or {}).get("key") == to or (to == "home" and (done.get("arrived") or {}).get("home")),
              json.dumps(done.get("arrived"))[:160])

    print("== a trip that ends at home by road")
    # The roads home have left the player too hungry for one with her, which costs more
    end_fed(t.start_raid("tarkovstreets"))
    time.sleep(1.5)
    asked = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("asked along again at home", asked.get("pending") == "along", asked.get("said") or "")
    call("/companions/road/setout", {"to": "interchange"})
    call("/companions/road/finish")
    check("with you at Interchange", travel().get("together") is True)

    # Hungry again after the road: a raid at Interchange (with her) comes back fed
    server_id = t.start_raid("interchange")
    got = call("/companions/along/profile", {"location": "interchange", "scav": False})
    end_fed(server_id)
    time.sleep(1.5)
    check("a raid there (no report: her kit as it went), still with you", got.get("along") and travel().get("together") is True)
    out = call("/companions/road/setout", {"to": "home"})
    check("set out for home", out.get("ok") is not False, json.dumps(out)[:200])
    done = call("/companions/road/finish")
    check("walked home", (done.get("arrived") or {}).get("home"), json.dumps(done.get("arrived"))[:160])
    check("home: she is home too, no longer asked", state().get("pending") is None and not travel().get("together"))
    p = presence()
    check("her line: just home with you", "just home with you" in (p.get("idleLine") or ""), p.get("idleLine") or "")
    log = history()
    walked = next((m for m in reversed(log["messages"]) if m.get("role") == "event" and not m.get("divider")), {})
    check("the note: you and her walked home", walked.get("text", "").startswith("You and Rhea walked home"), walked.get("text") or "")
    if args.mock:
        pending = log.get("pendingClientMessageId")
        deadline = time.time() + 60
        while pending and time.time() < deadline and call("/companions/chat/poll", {"companionId": companion, "clientMessageId": pending}).get("state") == "pending":
            time.sleep(0.3)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            prompt = json.load(response)["messages"][0]["content"]
        check("her prompt: just in through the door with you", "has just come in through the door with" in prompt)
        check("not found at something she had been at for hours", "Until {{user}} turned up" not in prompt and "turned up, " not in prompt)
    check("the roads she walked with you aren't for a debrief", not p.get("debriefable"), json.dumps({k: p.get(k) for k in ("held", "debriefable")}))

    print(f"\n{'ALL PASSED' if t.failures == 0 else f'{t.failures} FAILED'}")
    sys.exit(1 if t.failures else 0)


if __name__ == "__main__":
    main()
