#!/usr/bin/env python3
"""Lives through her bad days at home: what her chat bar says, "Go to her", and what happens when nobody comes.

    python3 tools/low_test.py --session <profileId> --server-dir <test server> [--base https://127.0.0.1:6970] [--mock http://127.0.0.1:8089]

ONLY use a fresh throwaway test profile on a TEST server, config "enableTravel": false. The scenes that wait for a later
stage need storyStage set in the save's companions.json first, with the server stopped, and the scene they come after in
story.rhea.done; without that this checks the first days only.

What it checks, a story day at a time:
- none on the first day; then one at a time, days apart, except one that belongs to a weekday (Day 1 is a Friday)
- she doesn't call: no chat bubble, only what she is doing, and a button; the AI is told how it looks, not why
- nobody comes: gone the next day, and offered again another time. Somebody does: played once, and over
- it can't be seen while she sleeps; a conversation started over in the middle gives it back; sent to work, it passes
"""
import argparse
import json
import pathlib
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

from story import HIDEOUT_AREAS, ROOT, load

GAP = 4
args = None
failures = 0


def post(path, body=None):
    raw = zlib.compress(json.dumps(body or {}).encode())
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    request = urllib.request.Request(args.base + path, data=raw, headers=headers, method="POST")
    with urllib.request.urlopen(request, context=ssl._create_unverified_context(), timeout=60) as response:
        return json.loads(zlib.decompress(response.read()).decode("utf-8"))


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail else ""))
    return ok


def main():
    global args
    parser = argparse.ArgumentParser()
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6969")
    parser.add_argument("--mock")
    args = parser.parse_args()

    lows = {s["id"]: s for s in (load(p) for p in sorted((ROOT / "rhea" / "scenes").glob("*.json"))) if s["trigger"]["on"] == "low"}
    post("/client/game/start")
    boot = post("/companions/bootstrap")
    her = next(c["id"] for c in boot["companions"] if (post("/companions/get", {"companionId": c["id"]}).get("companion") or {}).get("builtIn") == "rhea")
    stage = post("/companions/get", {"companionId": her})["companion"].get("storyStage", 0)
    call = lambda route, **body: post(f"/companions/{route}", {"companionId": her, **body})
    presence = lambda: call("presence/state")
    offered = lambda p: next((a["id"] for a in p.get("asks") or [] if a["id"] in lows), None)

    def reply(scene):
        while scene:
            scene = call("scene/choose", sceneId=scene["sceneId"], nodeId=scene["nodeId"], choiceId=scene["choices"][0]["id"]).get("scene")

    reply(call("chat/history", limit=50).get("scene"))
    save = pathlib.Path(args.server_dir) / "user/profiles/companions" / args.session / "companions.json"
    done = set(json.loads(save.read_text(encoding="utf-8"))["story"]["rhea"]["done"])
    print(f"== stage {stage}, the first day")
    p = presence()
    check("no bad day on the day they met", p["day"] == 1 and offered(p) is None, f"day {p['day']}")

    # Somewhere to send her to work
    post("/client/game/profile/items/moving", {"data": [{"Action": "HideoutUpgradeComplete", "areaType": HIDEOUT_AREAS["MedStation"],
                                                        "timestamp": int(time.time())}], "tm": 2, "reload": 0})
    p = call("presence/skip", kind="morning")
    check("no bad day while another scene of hers waits", p["day"] == 2 and offered(p) is None, f"day {p['day']}")
    reply(call("chat/history", limit=5).get("scene"))
    played, last, passed, tried = set(), None, set(), set()

    def expected(day):
        def fits(s):
            t = s["trigger"]
            return (s["id"] not in played and t.get("stage", 0) <= stage <= t.get("until", 99) and (not t.get("after") or t["after"] in done)
                    and (day % 7 == 0 if t.get("weekday") else last is None or day - last >= GAP))
        assert all(s["trigger"].get("weekday") in (None, "thursday") for s in lows.values()), "teach this test the other weekdays"
        usable = sorted((s for s in lows.values() if fits(s)), key=lambda s: (not s["trigger"].get("weekday"), s["trigger"].get("stage", 0), s["id"]))
        return usable[0]["id"] if usable else None

    for _ in range(30):
        call("presence/skip", kind="morning")
        reply(call("chat/history", limit=5).get("scene"))
        p = presence()
        wanted, got = expected(p["day"]), offered(p)
        if wanted is None:
            if got is not None:
                check(f"day {p['day']}: an ordinary day", False, got)
            continue
        print(f"== day {p['day']}: {wanted}")
        if not check("she is having it", got == wanted, str(got)):
            break
        last, trigger = p["day"], lows[wanted]["trigger"]
        check("her bar says how she looks", p["idleLine"] == trigger["line"] and p["asks"][0]["text"] == trigger["label"], p["idleLine"])
        check("she doesn't call", call("attention").get("key") != wanted)
        if wanted not in passed:
            passed.add(wanted)
            if args.mock:
                call("chat/send", text="Morning.", clientMessageId=f"low-{wanted}")
                for _ in range(40):
                    if not call("chat/history", limit=3).get("typing"):
                        break
                    time.sleep(0.25)
                time.sleep(1)
                with urllib.request.urlopen(f"{args.mock}/last-chat", timeout=10) as response:
                    told = response.read().decode()
                check("the AI is told how it looks", "is having a bad day" in told and json.dumps(trigger["line"], ensure_ascii=False)[1:-1] in told)
            call("presence/rest")
            check("not while she sleeps", offered(presence()) is None)
            call("presence/wake")
            check("still there when she is up", offered(presence()) == wanted)
            print("     (nobody goes to her)")
            continue
        if wanted not in tried and not trigger.get("weekday"):
            tried.add(wanted)
            area = next((a["area"] for a in p.get("areas") or [] if a.get("open")), None)
            if area:
                worked = call("presence/work", area=area)
                check("sent to work, it passes", worked["state"] == "working" and offered(worked) is None, worked["state"])
                p = presence()
                check("and she stays at it", p["state"] == "working" and offered(p) is None)
                continue
        begun = call("scene/ask", sceneId=wanted)
        said = begun.get("messages") or []
        check("your move, then hers", [m["role"] for m in said] == ["user", "companion"] and said[0]["text"] == trigger["text"], json.dumps(begun)[:200])
        if not played:
            call("chat/reset")
            check("a conversation started over gives it back", offered(presence()) == wanted, json.dumps(presence().get("asks")))
            begun = call("scene/ask", sceneId=wanted)
        before = p["day"] * 1440 + int(p["time"][:2]) * 60 + int(p["time"][3:])
        reply(begun.get("scene"))
        played.add(wanted)
        p = presence()
        now = p["day"] * 1440 + int(p["time"][:2]) * 60 + int(p["time"][3:])
        check("it took its time", now - before >= lows[wanted]["effects"]["minutes"], f"{now - before} minutes")
        check("and it is over", offered(p) is None and p.get("idleLine") != trigger["line"], str(p.get("idleLine")))
        check("not to be had twice", call("scene/ask", sceneId=wanted).get("code") == "scene_stale")

    wanted = {s["id"] for s in lows.values() if s["trigger"].get("stage", 0) <= stage <= s["trigger"].get("until", 99)
              and (not s["trigger"].get("after") or s["trigger"]["after"] in done)}
    check("every one that fits was had, once", played == wanted, f"{sorted(played)} of {sorted(wanted)}")
    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
