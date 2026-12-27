#!/usr/bin/env python3
"""Checks how the player's Scav runs reach her, on a fresh TEST profile.

    python3 tools/scav_test.py --session <profileId> --server-dir <test server> [--base https://127.0.0.1:6970] [--mock http://127.0.0.1:8089]

In her story a Scav run is one of Fence's men going out on the player's word, not the player. Checks
that a Scav run before her first meeting, or one whose man never came back before she knew, is
hidden from her and quiet; that the first one to come back lines up her scene at the door (and its
note is quiet, the scene being her answer); that from then on she is told of them as Fence's man at
the door, with the arrangement in her prompt and no "came back hurt" when he dies; and that a Scav
run doesn't take the place of the player's own raid in a debrief. Run with "enableTravel": false in
the test server's config; wait a minute after new_profile.py (the test reads the save from disk).
Ending a raid rewrites the profile, as a real one would.
"""
import argparse
import json
import os
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

WORKBENCH_AREA = 10
SCAV_CASE_AREA = 14

args = None
failures = 0


def post(path, body=None):
    raw = zlib.compress(json.dumps(body or {}).encode())
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    request = urllib.request.Request(args.base + path, data=raw, headers=headers, method="POST")
    with urllib.request.urlopen(request, context=ssl._create_unverified_context(), timeout=120) as response:
        return json.loads(zlib.decompress(response.read()).decode("utf-8"))


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail else ""))
    return ok


def history(cid):
    return post("/companions/chat/history", {"companionId": cid, "limit": 500})


def finish_scene(cid, log):
    scene, played = log.get("scene"), 0
    while scene and played < 30:
        scene = post("/companions/scene/choose", {"companionId": cid, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                   "choiceId": scene["choices"][0]["id"]}).get("scene")
        played += 1
    return played


def settle(cid, log):
    pending = log.get("pendingClientMessageId")
    deadline = time.time() + 60
    while pending and time.time() < deadline:
        if post("/companions/chat/poll", {"companionId": cid, "clientMessageId": pending}).get("state") != "pending":
            return
        time.sleep(0.3)


def waiting():
    return post("/companions/attention").get("sceneId")


def companions_data():
    path = os.path.join(args.server_dir, "user", "profiles", "companions", args.session, "companions.json")
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def home_at_night(minutes):
    """Whether a raid that started just now would come home while she sleeps (as raid_test.py does it)."""
    at = next(iter(companions_data().get("presence", {}).values()), {}).get("raidAt")
    state = post("/companions/presence/state", {"companionId": ""})
    to_minutes = lambda text: int(text[:2]) * 60 + int(text[3:5])
    start, end = to_minutes(state.get("sleepFrom") or "00:30"), to_minutes(state.get("sleepUntil") or "06:30")
    home = (at + minutes + 45) % 1440 if at is not None else None
    return home is not None and ((start <= home < end) if start <= end else (home >= start or home < end))


def raid(location, side, result, minutes=15, during=None):
    """A raid through the game's own routes, coming home by day; `during` runs between its start and end. Returns the stored report."""
    # A note is matched to its report by its text and the second it ended: keep identical runs a second apart
    time.sleep(1.1)
    before = len(companions_data().get("raids", []))
    for variant in ("CURR", "PAST"):
        started = post("/client/match/local/start", {"location": location, "timeVariant": variant, "mode": "PVE_OFFLINE",
                                                     "playerSide": side, "sptSkipLootGeneration": True})
        if not home_at_night(minutes):
            break
    server_id = (started.get("data") or {}).get("serverId")
    if during:
        during()
    profile = os.path.join(args.server_dir, "user", "profiles", f"{args.session}.json")
    with open(profile, encoding="utf-8") as f:
        character = json.load(f)["characters"]["pmc" if side == "Pmc" else "scav"]
    ended = post("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": result, "killerId": None, "killerAid": None,
                    "exitName": "Gate 3", "inSession": True, "favorite": False, "playTime": minutes * 60},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    check(f"{side} raid on {location} ({result}) started and ended", bool(server_id) and ended.get("err") == 0,
          f"err={ended.get('err')} {ended.get('errmsg') or ''}")
    deadline = time.time() + 10
    while len(companions_data().get("raids", [])) <= before and time.time() < deadline:
        time.sleep(0.25)
    return companions_data()["raids"][-1]


def last_note(cid):
    return [m for m in history(cid)["messages"] if m["role"] == "event" and not m.get("divider")][-1]


def prompt_after(cid, text):
    sent = post("/companions/chat/send", {"companionId": cid, "clientMessageId": f"scav{time.time()}", "text": text})
    settle(cid, {"pendingClientMessageId": sent.get("clientMessageId")})
    with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
        return json.load(response)["messages"]


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a fresh TEST profile")
    parser.add_argument("--server-dir", required=True, help="server folder (contains user/)")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--mock", help="the mock AI's address, when the server is configured for it")
    args = parser.parse_args()

    boot = post("/companions/bootstrap")
    cid = boot["activeCompanionId"]
    about = json.load(open(__file__.rsplit("/", 2)[0] + "/Server/Characters/rhea/card.json"))["scav"]["about"]

    print("== before she has met the player")
    report = raid("Woods", "Savage", "Survived")
    check("hidden from her", report.get("asScav") is True and report.get("hidden") is True, json.dumps(report)[:160])
    check("its note is quiet", last_note(cid).get("quiet") is True)
    check("the first meeting comes first, nothing about Scavs", waiting() == "intro", str(waiting()))
    finish_scene(cid, history(cid))
    settle(cid, history(cid))

    print("\n== a Scav who never came back, before she knows")
    report = raid("bigmap", "Savage", "Killed")
    check("hidden and quiet", report.get("hidden") is True and last_note(cid).get("quiet") is True)
    check("no scene: nobody knocked", waiting() is None, str(waiting()))

    print("\n== the first one back with the bag")
    report = raid("Woods", "Savage", "Survived")
    check("not hidden", report.get("hidden") is None)
    check("its note is quiet: the scene is her answer", last_note(cid).get("quiet") is True)
    check("her scene at the door is lined up", waiting() == "scav-run", str(waiting()))
    log = history(cid)
    check("opening her chat starts it", (log.get("scene") or {}).get("sceneId") == "scav-run", json.dumps(log.get("scene"))[:120])
    check("a Scav with a bag, from Fence", "From Fence" in log["messages"][-1]["text"])
    played = finish_scene(cid, log)
    log = history(cid)
    check("played to its end", played >= 2 and log.get("scene") is None and waiting() is None, f"{played} replies")
    check("no comment of hers on top of it", not log.get("pendingClientMessageId"))
    check("it ends on the dressing for the next one", "For the next one." in log["messages"][-1]["text"])

    if args.mock:
        print("\n== what the AI is told now")
        sent = prompt_after(cid, "So. The Scav.")
        system = sent[0]["content"]
        tail = about[about.find(" sends one of Fence's Scavs"):][:80]
        check("the arrangement, in a section of its own", "'s Scav runs\n" in system and tail in system, system[system.find("Scav runs"):][:200])
        check("the run she saw: Fence's man, the bag left upstairs", system.count("One of Fence's Scavs went out to Woods") == 1
              and "left the bag upstairs" in system and "Scav case" not in system)
        check("the two from before: business of the player's own", system.count("business of their own") == 2)
        check("nothing dressed as a Scav, no gear lost", "dressed as a Scav" not in system and "came back hurt" not in system)

    print("\n== from then on")
    raid("Woods", "Savage", "Survived")
    log = history(cid)
    note = [m for m in log["messages"] if m["role"] == "event" and not m.get("divider")][-1]
    check("she answers the note", note.get("quiet") is None and waiting() is None)
    if args.mock:
        check("she starts a comment", bool(log.get("pendingClientMessageId")))
        settle(cid, log)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            last = json.load(response)["messages"][-1]["content"]
        print(f"  the note she answers: {last[-300:]}")
        check("as Fence's man, no homecoming, one way of taking it", "One of Fence's Scavs went out to Woods" in last
              and "no homecoming" in last and "This time " in last and "Scav run on" not in last)
    else:
        settle(cid, log)

    raid("Shoreline", "Savage", "Killed")
    log = history(cid)
    check("a lost Scav is answered too", last_note(cid).get("quiet") is None)
    if args.mock:
        settle(cid, log)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            last = json.load(response)["messages"][-1]["content"]
        print(f"  the note she answers: {last[-300:]}")
        check("he never came back; the player was never in danger", "never came back" in last and "never in danger" in last)
        check("not a death of the player's", "came back hurt" not in last and "without the gear" not in last and "This time " not in last)
    else:
        settle(cid, log)

    print("\n== once there is a Scav case")
    built = post("/client/game/profile/items/moving", {"data": [{"Action": "HideoutUpgradeComplete", "areaType": SCAV_CASE_AREA,
                                                                 "timestamp": int(time.time())}], "tm": 2, "reload": 0})
    check("the Scav case built", built.get("err") == 0)
    report = raid("Woods", "Savage", "Survived")
    check("the bag went in the case", report.get("viaCase") is True, json.dumps(report)[:160])
    log = history(cid)
    if args.mock:
        settle(cid, log)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            sent = json.load(response)["messages"]
        last, system = sent[-1]["content"], sent[0]["content"]
        print(f"  the note she answers: {last[-300:]}")
        check("dropped in the case, nobody saw him", "left the bag in the Scav case" in last and "called down" not in last)
        case = json.load(open(__file__.rsplit("/", 2)[0] + "/Server/Characters/rhea/card.json"))["scav"]["case"]
        tail = case[case.find(" built the Scav case"):][:60]
        check("the arrangement says so", tail in system, tail)
    else:
        settle(cid, log)

    print("\n== the debrief")
    raid("bigmap", "Pmc", "Survived")
    settle(cid, history(cid))

    def build_workbench():
        # News from the second a raid starts counts as from before it: be a second later
        time.sleep(1.1)
        built = post("/client/game/profile/items/moving", {"data": [{"Action": "HideoutUpgradeComplete", "areaType": WORKBENCH_AREA,
                                                                     "timestamp": int(time.time())}], "tm": 2, "reload": 0})
        check("the Workbench built while the Scav was out", built.get("err") == 0)

    raid("Woods", "Savage", "Survived", during=build_workbench)
    settle(cid, history(cid))
    state = post("/companions/presence/state", {"companionId": cid})
    check("something to tell her", state.get("debriefable") is True, f"held {state.get('held')}")
    told = post("/companions/presence/debrief", {"companionId": cid})
    lines = (told.get("message") or {}).get("text", "").split("\n")
    print(f"  card: {lines}")
    check("the player's own raid, not the Scav's", "Customs: how it went" in lines and not any(l.startswith("Woods") for l in lines), str(lines))
    check("and the Workbench", "Hideout — Workbench built" in lines, str(lines))
    settle(cid, history(cid))

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
