#!/usr/bin/env python3
"""Plays the evenings at home with the story character ("Spend the evening with her").

    python3 tools/evening_test.py --session <profileId> --base https://127.0.0.1:6970 [--away]

ONLY use a fresh throwaway test profile: this finishes hideout upgrades on it. Set her storyStage in the
save's companions.json to 4 or 5 first, with the server stopped (at a lower stage no evening is offered, which
is checked too). With --away (config "enableTravel": true, "debugTravelAt": "customs") it only checks that
nothing is offered or accepted away from home. Otherwise the config wants "enableTravel": false.

What it checks:
- an evening is offered only in the evening, at home, with her awake and no scene running
- each is had once, one an evening, lowest stage first, and the ones that need a room wait until it is built
- your line, hers and the replies; the time it takes; she is asleep after those that end so
- a conversation started over in the middle gives the evening back
- what she is doing in the chat bar fits what is built: no eating from a can beside a full kitchen
"""
import argparse
import json
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

from story import HIDEOUT_AREAS, ROOT, hideout_levels, idle_lines, load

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


def main():
    global args
    parser = argparse.ArgumentParser()
    parser.add_argument("--session", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6969")
    parser.add_argument("--away", action="store_true")
    args = parser.parse_args()

    folder = ROOT / "rhea"
    card = load(folder / "card.json")
    evenings = {s["id"]: s for s in (load(p) for p in sorted((folder / "scenes").glob("evening-*.json")))}
    post("/client/game/start")
    boot = post("/companions/bootstrap")
    her = next(c["id"] for c in boot["companions"] if (post("/companions/get", {"companionId": c["id"]}).get("companion") or {}).get("builtIn") == "rhea")
    stage = post("/companions/get", {"companionId": her})["companion"].get("storyStage", 0)
    presence = lambda: post("/companions/presence/state", {"companionId": her})
    history = lambda: post("/companions/chat/history", {"companionId": her, "limit": 500})
    ask = lambda scene: post("/companions/scene/ask", {"companionId": her, "sceneId": scene})
    skip = lambda kind: post("/companions/presence/skip", {"companionId": her, "kind": kind})
    pmc = lambda: next(p for p in post("/client/game/profile/list")["data"] if p.get("Info", {}).get("Side") != "Savage")
    minutes = lambda p: p["day"] * 1440 + int(p["time"][:2]) * 60 + int(p["time"][3:])

    def reply(scene, pick):
        """Answers until the scene is over, the first time with `pick`."""
        while scene:
            choice = scene["choices"][min(pick, len(scene["choices"]) - 1)]["id"]
            scene = post("/companions/scene/choose", {"companionId": her, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"], "choiceId": choice}).get("scene")

    if args.away:
        print(f"== away from home, stage {stage}")
        check("no evening is offered", presence().get("evening") is None)
        for scene_id in evenings:
            answer = ask(scene_id)
            check(f"{scene_id} is refused", answer.get("code") == "away", json.dumps(answer)[:140])
        print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
        return 1 if failures else 0

    played, seen_lines = [], set()

    def next_one(levels):
        fits = [s for s in evenings.values() if s["id"] not in played and s["trigger"].get("stage", 0) <= stage <= s["trigger"].get("until", 99)
                and levels.get(s["trigger"].get("area"), 0) >= s["trigger"].get("level", 0)]
        return min(fits, key=lambda s: (s["trigger"].get("stage", 0), s["id"]))["id"] if fits else None

    def fits_home(p, levels):
        line = p.get("idleLine")
        if line:
            seen_lines.add(line)
            allowed = idle_lines(card, stage, levels)
            if line not in allowed:
                check("what she is doing fits the hideout", False, line)

    def build(area, times):
        for _ in range(times):
            done = post("/client/game/profile/items/moving", {"data": [{"Action": "HideoutUpgradeComplete", "areaType": HIDEOUT_AREAS[area],
                                                                      "timestamp": int(time.time())}], "tm": 2, "reload": 0})
            if done.get("err"):
                check(f"{area} built", False, str(done.get("errmsg")))

    def spend_all(levels, label):
        """Evening after evening until nothing is left."""
        for _ in range(len(evenings) + 1):
            p = skip("morning")
            history_scene = history().get("scene")
            reply(history_scene, 0)
            p = presence()
            fits_home(p, levels)
            if p.get("evening") is not None:
                check("nothing in the morning", False, json.dumps(p["evening"]))
            skip("evening")
            reply(history().get("scene"), 0)
            p = presence()
            fits_home(p, levels)
            wanted, offer = next_one(levels), (p.get("evening") or {}).get("id")
            if not check(f"{label}: {wanted or 'nothing left'}", offer == wanted, f"offered {offer} on day {p['day']} at {p['time']}"):
                return
            if wanted is None:
                return
            scene = evenings[wanted]
            begun = ask(wanted)
            said = begun.get("messages") or []
            check("  your line, then hers", [m["role"] for m in said] == ["user", "companion"] and said[0]["text"] == scene["trigger"]["text"]
                  and (begun.get("scene") or {}).get("sceneId") == wanted, json.dumps(begun)[:200])
            check("  no names left to fill in", "{{" not in json.dumps(said))
            check("  not offered again meanwhile", presence().get("evening") is None and ask(wanted).get("code") == "scene_active")
            reply(begun["scene"], len(played))
            played.append(wanted)
            after, effects = presence(), scene.get("effects", {})
            check(f"  it took {effects.get('minutes', 0)} minutes", minutes(after) - minutes(p) >= effects.get("minutes", 0), f"{p['time']} to {after['time']}")
            check("  she is asleep" if effects.get("rests") else "  she is up", (after["state"] == "resting") == bool(effects.get("rests")), after["state"])
            other = next((e for e in evenings if e not in played), wanted)
            check("  one an evening", after.get("evening") is None and ask(other).get("code") == ("resting" if effects.get("rests") else "scene_stale"))

    print(f"== stage {stage}, nothing built")
    reply(history().get("scene"), 0)
    levels = hideout_levels(pmc())
    first = next_one(levels)
    p = presence()
    check(f"the first evening: {first or 'none at this stage'}", (p.get("evening") or {}).get("id") == first, f"day {p['day']} at {p['time']}")
    if first:
        check("the button's text", p["evening"].get("text") == "Spend the evening with her", json.dumps(p["evening"]))
        post("/companions/presence/rest", {"companionId": her})
        check("not while she sleeps", presence().get("evening") is None and ask(first).get("code") == "resting")
        post("/companions/presence/wake", {"companionId": her})
        ask(first)
        post("/companions/chat/reset", {"companionId": her})
        reply(history().get("scene"), 0)
        check("started over in the middle, it can be had again the same evening", (presence().get("evening") or {}).get("id") == first)
        locked = [s["id"] for s in evenings.values() if s["trigger"].get("area")]
        check("one whose room isn't built is refused", all(ask(s).get("code") == "scene_stale" for s in locked), str(locked))
    spend_all(levels, "with nothing built")

    print("\n== the rooms at level 2")
    for area in ("RestSpace", "Kitchen"):
        build(area, 2)
    levels = hideout_levels(pmc())
    check("built", levels["RestSpace"] == 2 and levels["Kitchen"] == 2, str({k: v for k, v in levels.items() if v}))
    spend_all(levels, "rooms at level 2")

    print("\n== everything at its top level")
    for area, times in (("RestSpace", 1), ("Kitchen", 1), ("Illumination", 3), ("Heating", 3), ("MedStation", 3), ("Security", 3), ("WaterCloset", 3),
                        ("Library", 1), ("Gym", 1), ("ShootingRange", 1), ("BoozeGenerator", 1), ("IntelligenceCenter", 3)):
        build(area, times)
    levels = hideout_levels(pmc())
    seen_lines.clear()
    spend_all(levels, "all built")
    for _ in range(12):
        for kind in ("morning", "later", "later", "evening", "later"):
            skip(kind)
            reply(history().get("scene"), 0)
            fits_home(presence(), levels)
    stale = [l for l in seen_lines if any(w in l for w in ("can", "flashlight", "cot", "fuel tablet")) and "can't" not in l and "because she can" not in l]
    check("no can, flashlight or cot in a finished hideout", not stale, f"{len(seen_lines)} different lines seen; {stale}")
    if stage:   # hurt, she is still on her back
        check("she uses the rooms that were built", any("sofa" in l or "kitchen" in l or "kettle" in l for l in seen_lines) , str(sorted(seen_lines))[:400])
    everything = sorted(s["id"] for s in evenings.values() if s["trigger"].get("stage", 0) <= stage <= s["trigger"].get("until", 99))
    check("every evening of this stage was had, once", sorted(played) == everything, f"{len(played)} of {len(everything)}")
    texts = [m["text"] for m in history()["messages"]]
    check("and each is in the chat once", all(texts.count(evenings[e]["trigger"]["text"]) == 1 for e in played))

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
