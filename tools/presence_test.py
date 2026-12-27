#!/usr/bin/env python3
"""Checks what the story character is doing at the hideout: rest, work, time skips and held news.

    python3 tools/presence_test.py --session <profileId> --base https://127.0.0.1:6970 \\
        --server-dir <test server> [--mock http://127.0.0.1:8089]

ONLY use a fresh throwaway test profile: this finishes hideout upgrades, completes a Prapor task
and plays a raid on it. With --mock (the mock AI configured on the server) it also checks what the
AI is told while she sleeps and after a time skip.

What it checks:
- another trader's task and a hideout upgrade are held: no note, no scene, no comment of hers
- while she rests nothing starts, the chat bubble is quiet, and a message gets her asleep
- waking her doesn't bring the news; a time skip does, in order, and starts the area's scene
- her work: only at a built area the story opened, what it speeds up, resting stops it
- a raid ending brings the news too, before the raid's own note, and wakes her
- the debrief: what the player settles after a raid waits for DEBRIEF and goes in as one card; what
  was never told comes with the next raid; her messages carry the story time
- the story clock: Day 1 at 18:00, talk moves it, skips land where they say, a raid comes home at
  the game's own raid time plus its length, dividers mark the jumps, she sleeps in the small hours
  and goes back to her work in the morning, and the AI hears the time of day but never the day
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

MEDSTATION, HEATING, WORKBENCH = 7, 5, 10
PRAPOR_TASK = "657315df034d76585f032e01"  # Shooting Cans
THERAPIST_TASK = "657315ddab5a49b71f098853"  # First in Line
SKIER_TASK = "657315e270bb0b8dba00cc48"  # Burning Rubber
MECHANIC_TASK = "657315e4a6af4ab4b50f3459"  # Saving the Mole
WORKBENCH_AREA = 10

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


def move(action):
    return post("/client/game/profile/items/moving", {"data": [action], "tm": 2, "reload": 0})


def history(cid):
    return post("/companions/chat/history", {"companionId": cid, "limit": 500})


def presence(action, cid, **extra):
    return post(f"/companions/presence/{action}", {"companionId": cid, **extra})


def upgrade(area):
    return move({"Action": "HideoutUpgradeComplete", "areaType": area, "timestamp": int(time.time())})


def finish_scene(cid, log):
    scene, played = log.get("scene"), 0
    while scene and played < 30:
        scene = post("/companions/scene/choose", {"companionId": cid, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                   "choiceId": scene["choices"][0]["id"]}).get("scene")
        played += 1
    return played


def settle(cid, log):
    """Lets a comment she started finish, so the next step starts clean."""
    pending = log.get("pendingClientMessageId")
    deadline = time.time() + 60
    while pending and time.time() < deadline:
        if post("/companions/chat/poll", {"companionId": cid, "clientMessageId": pending}).get("state") != "pending":
            return True
        time.sleep(0.3)
    return not pending


def last_prompt():
    with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
        return json.load(response)["messages"]


def raid(location, time_variant, minutes, result="Survived"):
    """A raid through the game's own routes; returns the time of day the mod noted when it started."""
    started = post("/client/match/local/start", {"location": location, "timeVariant": time_variant, "mode": "PVE_OFFLINE",
                                                 "playerSide": "Pmc", "sptSkipLootGeneration": True})
    server_id = (started.get("data") or {}).get("serverId")
    noted = (stored("presence") or {}).get("rhea", {}).get("raidAt")
    profile = os.path.join(args.server_dir, "user", "profiles", f"{args.session}.json")
    with open(profile, encoding="utf-8") as f:
        character = json.load(f)["characters"]["pmc"]
    ended = post("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": result, "killerId": None, "killerAid": None,
                    "exitName": "Gate 3", "inSession": True, "favorite": False, "playTime": minutes * 60},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    check(f"raid on {location} ({time_variant}) started and ended", bool(server_id) and ended.get("err") == 0,
          f"err={ended.get('err')} {ended.get('errmsg') or ''}")
    time.sleep(1)
    return noted


def complete(quest):
    accepted = move({"Action": "QuestAccept", "qid": quest, "type": "CONDITION"})
    done = move({"Action": "QuestComplete", "qid": quest, "removeExcessItems": True})
    return accepted.get("err") == 0 and done.get("err") == 0


def minutes_of(state):
    hours, minutes = state["time"].split(":")
    return (state["day"] - 1) * 1440 + int(hours) * 60 + int(minutes)


def stored(name):
    path = os.path.join(args.server_dir, "user", "profiles", "companions", args.session, "companions.json")
    with open(path, encoding="utf-8") as f:
        return json.load(f).get(name)


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a fresh TEST profile")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--mock", help="the mock AI's address, when the server is configured for it")
    args = parser.parse_args()

    boot = post("/companions/bootstrap")
    cid = boot["activeCompanionId"]
    first = history(cid)
    finish_scene(cid, first)
    settle(cid, history(cid))

    print("== the clock at the start")
    dividers = [m["text"] for m in history(cid)["messages"] if m.get("divider")]
    check("the first meeting opens on Day 1 at 18:00", dividers[:1] == ["Day 1 · 18:00"], str(dividers))
    state = presence("state", cid)
    check("the bar has the day and the time", state.get("day") == 1 and state.get("time", "") >= "18:00", f"Day {state.get('day')} {state.get('time')}")
    check("picking replies moved it a little", state.get("time") != "18:00", state.get("time"))
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Server", "Characters", "rhea", "card.json"), encoding="utf-8") as f:
        work = json.load(f)["work"]
    # Nothing is built yet: the lines of a bare bunker count too
    hurt = work["routine"]["0"]["lines"]["evening"] + [l for h in work.get("home", []) if not h.get("level") and not h.get("stage")
                                                       for l in h["lines"].get("evening", [])]
    check("she is doing something of her evening, and hurt", state.get("idleLine") in hurt, state.get("idleLine"))
    check("hurt, she sleeps from 22:00 to 08:00", state.get("sleepFrom") == "22:00" and state.get("sleepUntil") == "08:00",
          f"{state.get('sleepFrom')}-{state.get('sleepUntil')}")

    print("\n== at the start")
    check("she is up and about", state.get("available") and state.get("state") == "awake", json.dumps(state)[:200])
    areas = {a["area"]: a for a in state.get("areas", [])}
    check("the Medstation is listed, not built yet", areas.get("MedStation", {}).get("open") is False
          and areas["MedStation"].get("reason") == "Not built yet", json.dumps(areas))
    check("areas the story hasn't opened aren't listed", "Workbench" not in areas and "Kitchen" not in areas)
    refused = presence("work", cid, area="MedStation")
    check("no work at an area that isn't built", refused.get("ok") is False and refused.get("code") == "work_closed", json.dumps(refused))
    check("no craft speed while she isn't working", state.get("craftArea") == -1 and state.get("craftSpeed") == 1)

    print("\n== news is held while the player is about")
    count = len(history(cid)["messages"])
    check("upgrade accepted", upgrade(MEDSTATION).get("err") == 0)
    accepted = move({"Action": "QuestAccept", "qid": PRAPOR_TASK, "type": "CONDITION"})
    completed = move({"Action": "QuestComplete", "qid": PRAPOR_TASK, "removeExcessItems": True})
    check("Prapor's task done", accepted.get("err") == 0 and completed.get("err") == 0)
    time.sleep(0.5)
    log = history(cid)
    check("no note in her chat yet", len(log["messages"]) == count, f"{count} -> {len(log['messages'])}")
    check("no scene, no comment of hers", log.get("scene") is None and not log.get("pendingClientMessageId"))
    check("two things held", presence("state", cid).get("held") == 2)

    print("\n== she rests")
    rested = presence("rest", cid)
    check("asleep", rested.get("state") == "resting", json.dumps(rested)[:200])
    check("a quiet note says so", (rested.get("message") or {}).get("text", "").endswith("is asleep."))
    log = history(cid)
    check("the note is in her chat", log["messages"][-1]["role"] == "event" and "asleep" in log["messages"][-1]["text"])
    check("nothing starts while she sleeps", log.get("scene") is None and not log.get("pendingClientMessageId"))
    check("the chat bubble is quiet", post("/companions/attention").get("from") is None)
    if args.mock:
        before_talk = minutes_of(presence("state", cid))
        sent = post("/companions/chat/send", {"companionId": cid, "clientMessageId": f"whisper{int(time.time())}", "text": "You awake?"})
        check("a message is taken while she sleeps", sent.get("state") in ("pending", "done"), json.dumps(sent)[:200])
        settle(cid, {"pendingClientMessageId": sent.get("clientMessageId")})
        prompt = last_prompt()[0]["content"]
        check("the AI is told she is asleep and doesn't wake", "is asleep" in prompt and "never have" in prompt)
        check("still asleep afterwards", presence("state", cid).get("state") == "resting")
        check("talking moved the clock two minutes", minutes_of(presence("state", cid)) == before_talk + 2)

    print("\n== waking her")
    woke = presence("wake", cid)
    check("awake", woke.get("state") == "awake")
    check("the news is still held", woke.get("held") == 2)
    log = history(cid)
    check("the Medstation's scene waits for the news", log.get("scene") is None)
    if args.mock:
        check("she says something on waking", bool(log.get("pendingClientMessageId")))
        settle(cid, log)

    print("\n== time passes")
    skipped = presence("skip", cid, kind="evening")
    check("held news told", skipped.get("held") == 0)
    log = history(cid)
    events = [m for m in log["messages"] if m["role"] == "event"]
    tail = [m["text"] for m in events[-3:]]
    check("the skip, then the news in the order it happened", tail[0].endswith("· 19:00 · That evening") and "Medstation" in tail[1] and "Prapor" in tail[2], str(tail))
    check("the skip is a divider", events[-3].get("divider") is True)
    check("it lands at 19:00", skipped.get("time") == "19:00" and skipped.get("partOfDay") == "evening", f"{skipped.get('time')} {skipped.get('partOfDay')}")
    check("the Medstation's scene starts", (log.get("scene") or {}).get("sceneId") == "hideout-medstation", json.dumps(log.get("scene"))[:120])
    finish_scene(cid, log)
    log = history(cid)
    if args.mock and log.get("pendingClientMessageId"):
        settle(cid, log)
    bad = presence("skip", cid, kind="tomorrow")
    check("an unknown skip is refused", bad.get("ok") is False and bad.get("code") == "skip_kind")

    print("\n== her work")
    working = presence("work", cid, area="MedStation")
    check("she works at the Medstation", working.get("state") == "working" and working.get("area") == "MedStation", json.dumps(working)[:240])
    check("with something to do there", bool(working.get("line")))
    check("crafts there run faster: 10% less time", working.get("craftArea") == MEDSTATION
          and abs(working.get("craftSpeed", 0) - 1 / 0.9) < 0.001, f"{working.get('craftArea')} x{working.get('craftSpeed')}")
    log = history(cid)
    check("a quiet note, nothing she brings up", not log.get("pendingClientMessageId"))
    if args.mock:
        post("/companions/chat/send", {"companionId": cid, "clientMessageId": f"work{int(time.time())}", "text": "Busy?"})
        settle(cid, history(cid))
        prompt = last_prompt()
        check("the AI is told where she works", "is at the Medstation, working" in prompt[0]["content"])
        check("and the time of day", "It is evening, 19:" in prompt[0]["content"])
        everything = "\n".join(m["content"] for m in prompt)
        check("but never the day", "Day 1" not in everything and "Day 2" not in everything and "DAY " not in everything)
    refused = presence("work", cid, area="Kitchen")
    check("no work where the story hasn't opened it", refused.get("ok") is False and refused.get("code") == "work_area")
    rested = presence("rest", cid)
    check("resting stops her work", rested.get("state") == "resting" and rested.get("craftArea") == -1)
    presence("work", cid, area="MedStation")
    check("putting her to work wakes her", presence("state", cid).get("state") == "working")

    print("\n== a raid ending brings the news")
    presence("rest", cid)
    check("upgrade accepted", upgrade(HEATING).get("err") == 0)
    time.sleep(0.5)
    started = post("/client/match/local/start", {"location": "factory4_day", "timeVariant": "CURR", "mode": "PVE_OFFLINE",
                                                 "playerSide": "Pmc", "sptSkipLootGeneration": True})
    server_id = (started.get("data") or {}).get("serverId")
    profile = os.path.join(args.server_dir, "user", "profiles", f"{args.session}.json")
    with open(profile, encoding="utf-8") as f:
        character = json.load(f)["characters"]["pmc"]
    ended = post("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": "Survived", "killerId": None, "killerAid": None,
                    "exitName": "Gate 3", "inSession": True, "favorite": False, "playTime": 900},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    check("raid ended", bool(server_id) and ended.get("err") == 0, f"err={ended.get('err')} {ended.get('errmsg') or ''}")
    time.sleep(1)
    log = history(cid)
    events = [m["text"] for m in log["messages"] if m["role"] == "event"]
    check("the hideout news, then the raid", "Heating" in events[-2] and events[-1].startswith("Raid on"), str(events[-2:]))
    check("she is awake again", presence("state", cid).get("state") == "awake")
    check("the Heating scene starts", (log.get("scene") or {}).get("sceneId") == "hideout-heating", json.dumps(log.get("scene"))[:120])
    finish_scene(cid, log)
    saved = (stored("presence") or {}).get(boot["companions"][0].get("builtIn") or "rhea", {})
    check("nothing held in the save", not saved.get("held") and not saved.get("heldHideout"), json.dumps(saved)[:200])

    print("\n== raids set the clock")
    check("the raid report is dated on the story clock", isinstance((stored("raids") or [{}])[-1].get("storyAt"), int))
    now = minutes_of(presence("state", cid))
    day_raid = raid("factory4_day", "CURR", 20)
    after = presence("state", cid)
    expected = now + 30 + ((day_raid - (now + 30) % 1440) % 1440) + 20 + 45
    check("Factory by day: there at 13:00, home after the raid and the way back", day_raid == 780 and minutes_of(after) == expected,
          f"raidAt {day_raid}, home {after.get('time')} (day {after.get('day')}), expected {expected % 1440 // 60:02}:{expected % 60:02}")
    events = [m for m in history(cid)["messages"] if m["role"] == "event"]
    check("a divider before the raid's note", events[-2].get("divider") is True and events[-1]["text"].startswith("Raid on"),
          str([e["text"] for e in events[-2:]]))
    current = raid("bigmap", "CURR", 10)
    past = raid("bigmap", "PAST", 10)
    check("a raid on the other side of the clock is twelve hours apart", current is not None and past is not None
          and min((past - current) % 1440, (current - past) % 1440) in range(710, 731), f"CURR {current}, PAST {past}")

    print("\n== her own hours")
    worked = presence("work", cid, area="MedStation")
    check("at work before the night raid", worked.get("state") == "working", worked.get("error") or "")
    raid("factory4_night", "CURR", 30)
    night = presence("state", cid)
    check("home from Factory at night: 02:15, and she is already asleep", night.get("time") == "02:15" and night.get("state") == "resting",
          f"{night.get('time')} {night.get('state')}")
    check("no craft speed while she sleeps", night.get("craftArea") == -1)
    check("she remembers her work", (stored("presence") or {}).get("rhea", {}).get("resumeArea") == "MedStation")
    check("nothing starts in the night", history(cid).get("scene") is None and not history(cid).get("pendingClientMessageId"))
    morning = presence("skip", cid, kind="morning")
    check("in the morning (08:00 while she is hurt) she is up and back at the Medstation", morning.get("time") == "08:00" and morning.get("state") == "working"
          and morning.get("area") == "MedStation", f"{morning.get('time')} {morning.get('state')} {morning.get('area')}")
    late = presence("skip", cid, kind="later")
    check("a skip moves two hours", late.get("time") == "10:00")

    print("\n== the debrief")
    refused = presence("debrief", cid)
    check("nothing to tell, no debrief", refused.get("ok") is False and refused.get("code") == "nothing_to_tell" and not late.get("debriefable"))
    raid("factory4_day", "CURR", 20)
    settle(cid, history(cid))  # her word on the raid note itself

    def notes():
        return len([m for m in history(cid)["messages"] if m["role"] == "event"])

    count = notes()
    check("Therapist's and Skier's tasks done on the way home", complete(THERAPIST_TASK) and complete(SKIER_TASK))
    check("and the Workbench built", upgrade(WORKBENCH_AREA).get("err") == 0)
    time.sleep(0.5)
    check("none of it in her chat yet", notes() == count, f"{count} -> {notes()} notes")
    state = presence("state", cid)
    check("DEBRIEF is there, with three things", state.get("debriefable") is True and state.get("held") == 3, f"held {state.get('held')}")
    told = presence("debrief", cid)
    card = told.get("message") or {}
    lines = card.get("text", "").split("\n")
    print(f"  card: {lines}")
    check("one card", card.get("debrief") is True and len(lines) == 5, str(lines))
    check("the raid, the jobs by name, the hideout", lines[1] == "Factory: how it went" and "Therapist — First in Line" in lines
          and "Skier — Burning Rubber" in lines and "Hideout — Workbench built" in lines, str(lines))
    check("nothing left to tell", told.get("held") == 0 and not told.get("debriefable"))
    check("no time passed", told.get("time") == presence("state", cid).get("time"))
    log = history(cid)
    if args.mock:
        check("she answers it", bool(log.get("pendingClientMessageId")))
        settle(cid, log)
        sent = last_prompt()
        last = sent[-1]["content"]
        print(f"  the note she answers: {last[-300:]}")
        check("she hears the jobs by name", "Therapist's \"First in Line\"" in last and "Skier's \"Burning Rubber\"" in last)
        check("and the raid as she could have seen it", "went out to Factory" in last and "Gate 3" not in last and "20 min" not in last)
        check("taken as a whole", "never a list back" in last)
    stamped = [m for m in history(cid)["messages"] if m.get("storyAt") is not None]
    bar = minutes_of(presence("state", cid))
    check("her messages carry the story time", len(stamped) > 0 and stamped[-1]["storyAt"] == bar, f"{stamped[-1].get('storyAt') if stamped else None} vs {bar}")

    print("\n== what was never told comes with the next raid")
    check("Mechanic's task done", complete(MECHANIC_TASK))
    time.sleep(0.5)
    raid("factory4_day", "CURR", 10)
    events = [m for m in history(cid)["messages"] if m["role"] == "event"]
    texts = [e["text"] for e in events[-3:]]
    check("the divider, the old task, then the raid", events[-3].get("divider") is True and "Mechanic" in texts[1]
          and texts[2].startswith("Raid on"), str(texts))
    check("nothing held after it", presence("state", cid).get("held") == 0)
    resting = presence("rest", cid)
    refused = presence("debrief", cid)
    check("no debrief while she sleeps", resting.get("state") == "resting" and refused.get("ok") is False)

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
