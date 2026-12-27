#!/usr/bin/env python3
"""Plays three fake raids through the server's real raid routes and checks what Companions keeps of them.

    python3 tools/raid_test.py --session <profileId> --server-dir <game>/SPT_Runtime [--mock http://127.0.0.1:8089]

ONLY use a throwaway test profile: ending a raid rewrites that profile's inventory and stats, the
same as a real raid would. The profile needs a created character, and the server must have saved it
to user/profiles/<profileId>.json (it does on shutdown and after each raid).

Raids: a Scav run on Woods (her scene about the first of Fence's Scavs is played after it), a PMC
death on Factory, and a survived PMC raid on Customs with kills and found-in-raid loot. Each goes through /client/match/local/start and /end, so the mod's hook on
LocationLifecycleService.EndLocalRaidAsync is what records the debrief.

With --mock (tools/mock_llm.py, and the server configured to use it) it also reads the prompt the
companion's comment on the raids was made from: she is told what she could see when the player came
back (where, about how long, the state they were in, what stood out), the Scav run as one of Fence's
men at the door, and none of the player's own tally (kills, names, the extract, the minutes).
"""
import argparse
import json
import os
import secrets
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

AK74N = "5644bd2b4bdc2d3b4c8b4572"
LEDX = "5c0530ee86f774697952d952"
BITCOIN = "59faff1d86f7746c51718c9c"
ROUBLES = "5449016a4bdc2d6f028b456f"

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


def mongo_id():
    return secrets.token_hex(12)


def load_character(kind):
    path = os.path.join(args.server_dir, "user", "profiles", f"{args.session}.json")
    with open(path, encoding="utf-8") as f:
        return json.load(f)["characters"][kind]


def stored_raids():
    path = os.path.join(args.server_dir, "user", "profiles", "companions", args.session, "companions.json")
    if not os.path.isfile(path):
        return []
    with open(path, encoding="utf-8") as f:
        return json.load(f).get("raids", [])


def add_found_in_raid_loot(character):
    """Puts found-in-raid items into free pocket slots, the way the client reports carried loot."""
    items = character["Inventory"]["items"]
    # The character's own pockets: the kit a story character keeps in the save has pockets too
    pockets = next(i for i in items if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
    used = {i.get("slotId") for i in items if i.get("parentId") == pockets["_id"]}
    free = [slot for slot in ("pocket1", "pocket2", "pocket3", "pocket4") if slot not in used]
    loot = [(LEDX, 1), (BITCOIN, 1), (BITCOIN, 1), (ROUBLES, 15000)]
    for (tpl, count), slot in zip(loot, free):
        items.append({
            "_id": mongo_id(), "_tpl": tpl, "parentId": pockets["_id"], "slotId": slot,
            "location": {"x": 0, "y": 0, "r": "Horizontal", "isSearched": True},
            "upd": {"StackObjectsCount": count, "SpawnedInSession": True},
        })
    return min(len(loot), len(free))


def home_at_night(minutes):
    """Whether a raid that started just now would come home while she sleeps (her hours, from the server)."""
    path = os.path.join(args.server_dir, "user", "profiles", "companions", args.session, "companions.json")
    with open(path, encoding="utf-8") as f:
        at = next(iter(json.load(f).get("presence", {}).values()), {}).get("raidAt")
    state = post("/companions/presence/state", {"companionId": ""})
    to_minutes = lambda text: int(text[:2]) * 60 + int(text[3:5])
    start, end = to_minutes(state.get("sleepFrom") or "00:30"), to_minutes(state.get("sleepUntil") or "06:30")
    home = (at + minutes + 45) % 1440 if at is not None else None
    return home is not None and ((start <= home < end) if start <= end else (home >= start or home < end))


def play_raid(title, location, side, result, exit_name, minutes, prepare):
    print(f"\n== {title}")
    before = len(stored_raids())
    # Home in the small hours she would be asleep and say nothing: take the side of the clock that brings the player home by day
    for variant in ("CURR", "PAST"):
        started = post("/client/match/local/start", {
            "location": location, "timeVariant": variant, "mode": "PVE_OFFLINE", "playerSide": side,
            "sptSkipLootGeneration": True,
        })
        if not home_at_night(minutes):
            break
    server_id = (started.get("data") or {}).get("serverId")
    check("raid started", bool(server_id), f"serverId={server_id!r} err={started.get('err')} {started.get('errmsg') or ''}")
    if not server_id:
        return None

    character = load_character("pmc" if side == "Pmc" else "scav")
    stats = character["Stats"]["Eft"]
    stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
    killer_id = prepare(character, stats)

    ended = post("/client/match/local/end", {
        "serverId": server_id,
        "results": {
            "profile": character, "result": result, "killerId": killer_id, "killerAid": None,
            "exitName": exit_name, "inSession": True, "favorite": False, "playTime": minutes * 60,
        },
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    check("raid end accepted by the server", ended.get("err") == 0, f"err={ended.get('err')} {ended.get('errmsg') or ''}")

    deadline = time.time() + 10
    while len(stored_raids()) <= before and time.time() < deadline:
        time.sleep(0.25)
    raids = stored_raids()
    check("debrief recorded", len(raids) == before + 1, f"{before} -> {len(raids)} raids stored")
    if len(raids) <= before:
        return None
    report = raids[-1]
    print(f"  headline: {report['headline']}")
    print(f"  stored:   {json.dumps({k: v for k, v in report.items() if k not in ('id', 'headline', 'endedAt')}, ensure_ascii=False)}")
    return report


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a TEST profile")
    parser.add_argument("--server-dir", required=True, help="server folder (contains user/)")
    parser.add_argument("--base", default="https://127.0.0.1:6969")
    parser.add_argument("--mock", help="address of tools/mock_llm.py, to check what the AI is told about the raids")
    args = parser.parse_args()

    boot = post("/companions/bootstrap")
    active = boot.get("activeCompanionId")
    if not active:
        active = post("/companions/save", {"companion": {"name": "Raid Test Buddy"}})["companion"]["id"]
        print(f"Created companion {active} to receive the raid notes.")
    # A scene that is owed (the first meeting, on a fresh save) is played out first: nobody comments on a raid during one
    scene = post("/companions/chat/history", {"companionId": active, "limit": 5}).get("scene")
    for _ in range(40):
        if not scene:
            break
        scene = post("/companions/scene/choose", {"companionId": active, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                   "choiceId": scene["choices"][0]["id"]}).get("scene")
    notes_before = [m for m in post("/companions/chat/history", {"companionId": active, "limit": 500})["messages"]
                    if m["role"] == "event" and not m.get("divider")]

    report = play_raid("Scav run on Woods, survived", "Woods", "Savage", "Survived", "Outskirts", 15, lambda c, s: None)
    if report:
        check("map name resolved", report["map"] == "Woods", report["map"])
        check("counted as a Scav run", report["asScav"] is True and report["headline"].startswith("Scav run"), report["headline"])
        check("not hidden from her: it brings her scene about Fence's Scavs", report.get("hidden") is None
              and post("/companions/attention").get("sceneId") == "scav-run", str(post("/companions/attention").get("sceneId")))
    scene = post("/companions/chat/history", {"companionId": active, "limit": 5}).get("scene")
    for _ in range(40):
        if not scene:
            break
        scene = post("/companions/scene/choose", {"companionId": active, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                   "choiceId": scene["choices"][0]["id"]}).get("scene")

    def survived(character, stats):
        stats["TotalSessionExperience"] = 4321
        # The game always sends a profile and account id per victim; SPT needs them when a killed PMC "messages" you
        stats["Victims"] = [
            {"Name": "Vasya", "ProfileId": mongo_id(), "AccountId": str(secrets.randbelow(9000000) + 1000000), "Side": "Savage", "Role": "assault", "BodyPart": "Head", "Distance": 41.6, "Level": 1,
             "Weapon": f"{AK74N} ShortName", "Time": "00:03:10", "Location": "bigmap"},
            {"Name": "Chadwick", "ProfileId": mongo_id(), "AccountId": str(secrets.randbelow(9000000) + 1000000), "Side": "Usec", "Role": "pmcUSEC", "BodyPart": "Chest", "Distance": 12.2, "Level": 23,
             "Weapon": f"{AK74N} ShortName", "Time": "00:11:45", "Location": "bigmap"},
            {"Name": "Reshala", "ProfileId": mongo_id(), "AccountId": str(secrets.randbelow(9000000) + 1000000), "Side": "Savage", "Role": "bossBully", "BodyPart": "Head", "Distance": 77.0, "Level": 1,
             "Weapon": f"{AK74N} ShortName", "Time": "00:19:02", "Location": "bigmap"},
        ]
        survived.loot = add_found_in_raid_loot(character)
        return None

    def killed(character, stats):
        stats["Aggressor"] = {"Name": "Tagilla", "Side": "Savage", "Role": "bossTagilla", "BodyPart": "Head",
                              "HeadSegment": "Top", "WeaponName": f"{AK74N} ShortName", "Category": "Boss"}
        return mongo_id()

    report = play_raid("PMC raid on Factory, killed", "factory4_day", "Pmc", "Killed", None, 4, killed)
    if report:
        check("map name resolved", report["map"] == "Factory", report["map"])
        check("outcome is a death", "killed" in report["outcome"], report["outcome"])
        check("killer named with weapon", (report.get("killedBy") or "").startswith("Tagilla using ") and AK74N not in report["killedBy"],
              str(report.get("killedBy")))
        check("no loot claimed after dying", report["loot"] == [] and report["lootValue"] == 0)

    report = play_raid("PMC raid on Customs, survived", "bigmap", "Pmc", "Survived", "Crossroads", 26, survived)
    if report:
        check("map name resolved", report["map"] == "Customs", report["map"])
        check("counted as a PMC raid", report["asScav"] is False)
        check("outcome mentions the extract", "extracted at Crossroads" in report["outcome"], report["outcome"])
        check("three kills with readable roles", len(report["kills"]) == 3 and report["kills"][0].startswith("Scav")
              and 'USEC PMC "Chadwick"' in report["kills"][1] and report["kills"][2].startswith("Reshala"), str(report["kills"]))
        check("weapon ids turned into names", AK74N not in json.dumps(report["kills"]), report["kills"][0])
        check("found-in-raid loot listed with a value", survived.loot > 0 and len(report["loot"]) > 0 and report["lootValue"] > 0,
              f"{report['loot']} ~{report['lootValue']} roubles")
        check("loot ids turned into names", not any(t in json.dumps(report["loot"]) for t in (LEDX, BITCOIN, ROUBLES)))
        check("duration and experience", report["minutes"] == 26 and report["experience"] == 4321,
              f"{report['minutes']} min, {report['experience']} xp")

    print("\n== chat notes")
    opened = post("/companions/chat/history", {"companionId": active, "limit": 500})
    # The rules marking the time between raids ("Day 2 · 14:10") aren't raid notes
    notes = [m for m in opened["messages"] if m["role"] == "event" and not m.get("divider")]
    new_notes = notes[len(notes_before):]
    headlines = [r["headline"] for r in stored_raids()[-len(new_notes):]] if new_notes else []
    check("active companion got one note per raid", len(new_notes) == 3 and [n["text"] for n in new_notes] == headlines,
          f"{len(new_notes)} new notes")

    if args.mock:
        print("\n== what the AI is told")
        pending = opened.get("pendingClientMessageId")
        check("she starts a comment of her own on the new notes", bool(pending))
        deadline = time.time() + 60
        while pending and post("/companions/chat/poll", {"companionId": active, "clientMessageId": pending}).get("state") == "pending" and time.time() < deadline:
            time.sleep(0.3)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            sent = json.load(response)["messages"]
        system, last, everything = sent[0]["content"], sent[-1]["content"], "\n".join(m["content"] for m in sent)
        seen = [line for line in system.splitlines() if "went out to" in line]
        for line in seen:
            print(f"  {line}")
        print(f"  the note she answers: {last[-420:]}")
        check("each raid is there as she saw it from the hideout", "saw them from the hideout" in system and len(seen) == 3)
        check("survived: where, about how long, on their feet, a fight, and the one thing that stood out",
              any(all(t in line for t in ("went out to Customs", "about half an hour", "on their own feet", "real fight", "What caught the eye as it was unpacked: ")) for line in seen))
        check("killed: that it went badly, not who did it", any("went out to Factory and was back within minutes. It went badly" in line for line in seen))
        check("a Scav run is one of Fence's men at the door, not the player", any("One of Fence's Scavs went out to Woods on" in line
              and "didn't go out themselves" in line and "back after a short while, left the bag upstairs" in line for line in seen))
        check("and she knows the arrangement", "Fence's Scavs out on their behalf" in system)
        leaked = [t for t in ("3 kills", "Kills (", "Chadwick", "Reshala", "Tagilla", "Crossroads", "Outskirts", "26 min", "(15 min)", "roubles total", "head shot", "killed by")
                  if t.lower() in everything.lower()]
        check("none of the player's own tally reaches her: kills, names, the extract, the minutes", not leaked, f"leaked: {leaked}")
        check("the note she answers is what she saw, with one way of taking it", "went out to Customs" in last and "This time " in last and "Raid on Customs" not in last)

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
