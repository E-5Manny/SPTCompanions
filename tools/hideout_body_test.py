#!/usr/bin/env python3
"""Checks what the game client is told about Rhea's body in the hideout (she stands there, F opens her chat).

    python3 tools/hideout_body_test.py --session <profileId> --base https://127.0.0.1:6970 \\
        --server-dir <test server> [--laid-up] [--follow 60]

Use a throwaway test profile with travel off and the story at stage 1 or later ("storyStage" in companions.json);
with --laid-up, one at stage 0, where she isn't to be seen yet. --follow skips time at least that many times (up to twelve times as often, until every place has come up) and checks she is where her line in the
chat bar says she is; on a save with everything built that visits every place.
"""
import argparse
import json
import pathlib
import ssl
import sys
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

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


# The numbers the save has for the areas she can have a place in
AREAS = {0: "Vents", 1: "Security", 2: "WaterCloset", 3: "Stash", 4: "Generator", 5: "Heating", 7: "MedStation", 8: "Kitchen", 9: "RestSpace",
         10: "Workbench", 11: "IntelligenceCenter", 12: "ShootingRange", 13: "Library", 23: "Gym", 26: "EquipmentPresetsStand"}
PLACE = ("x", "y", "z", "facing", "pose", "holds", "clears", "chair", "asleep")


def same(stand, place):
    """What the server says against the card's entry, which leaves out what isn't so."""
    return stand is not None and place is not None and all((stand.get(k) or None) == (place.get(k) or None) for k in PLACE)


def fitting(card):
    """The card's places that this hideout is built for."""
    areas = post("/client/game/profile/list")["data"][0]["Hideout"]["Areas"]
    built = {AREAS[a["type"]]: a["level"] for a in areas if a["type"] in AREAS}
    return [s for s in card["work"]["stands"] if s.get("area") and s.get("level", 0) <= built.get(s["area"], 0) <= s.get("until", 99)]


def body():
    return post("/companions/presence/state", {"companionId": ""}).get("body")


def main():
    global args
    parser = argparse.ArgumentParser()
    parser.add_argument("--session", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--laid-up", action="store_true")
    parser.add_argument("--follow", type=int, default=0)
    args = parser.parse_args()

    card = json.loads((pathlib.Path(__file__).parent.parent / "Server/Characters/rhea/card.json").read_text(encoding="utf-8"))
    table = json.loads((pathlib.Path(args.server_dir) / "SPT_Data/database/templates/customization.json").read_text(encoding="utf-8"))
    look = card["appearance"]
    post("/client/game/start")
    companion = post("/companions/bootstrap")["companions"][0]["id"]

    if args.laid_up:
        check("still laid up (stage 0): she isn't standing in the hideout", body() is None, body())
        return 1 if failures else 0

    state = post("/companions/presence/state", {"companionId": ""})
    if state["state"] == "resting":
        post("/companions/presence/wake", {"companionId": companion})
    seen = body()
    check("awake at home: she is there", seen is not None)
    if seen is None:
        return 1
    check("F opens her chat", seen["companionId"] == companion and seen["trader"] == card["traderId"], f"{seen['companionId']} {seen['trader']}")
    mod = pathlib.Path(args.server_dir) / "user/mods/e4manny-rhea-companion"
    own = (mod / "bundles/heads/mw4_valen_default_head_eft_head.bundle").is_file()
    check("her body, hands and feet are the game's own", all(seen[part] in table for part in ("body", "hands", "feet")), seen)
    if own:
        known = post("/client/customization")["data"]
        check("her own head, and nothing over it", seen["head"] == look["head"] and not seen.get("faceCover") and not seen.get("headwear"), seen["head"])
        check("the game is told where that head's model is", known.get(look["head"], {}).get("_props", {}).get("Prefab", {}).get("path", "").endswith("mw4_valen_default_head_eft_head.bundle"),
              known.get(look["head"]))
        bundles = post("/singleplayer/bundles")
        check("and the model is offered to the game", "mw4_valen_default_head_eft_head.bundle" in json.dumps(bundles))
    else:
        check("without her own head's model, the stand-in under its mask and cap",
              look["head"] not in table and {k: seen[k] for k in look["standIn"]} == look["standIn"], seen["head"])

    tops = {(s["_props"].get("Body"), s["_props"].get("Hands")): s for s in table.values() if s.get("_props", {}).get("Hands")}
    check("a top of the game's on her, with the hands that go with it", (seen["body"], seen["hands"]) in tops, seen["body"])

    # Every place she can be in follows from what her bar says
    stands = card["work"]["stands"]
    usual = next(s for s in stands if not s.get("area"))
    stand = seen["stand"]
    check("she has a place", any(same(stand, s) for s in stands if not s.get("asleep")), stand)
    post("/companions/runs/cancel", {"companionId": companion})  # asked out on a run she takes no work
    sent = post("/companions/presence/work", {"companionId": companion, "area": "MedStation"})
    working = post("/companions/presence/state", {"companionId": ""})
    if working["state"] == "working":
        own = next((s for s in fitting(card) if s["area"] == "MedStation"), usual)
        check("at work she is at the Medstation's place (the usual one while it has none)",
              same(working["body"]["stand"], own), working["body"]["stand"])
        post("/companions/presence/stop", {"companionId": companion})
        seen = body()
    else:
        print(f"  [SKIP] her place at work: she can't work at the Medstation on this save -- {sent.get('error') or sent}"[:400])

    post("/companions/presence/rest", {"companionId": companion})
    bed, resting = next((s for s in fitting(card) if s.get("asleep")), None), body()
    if bed:
        check("asleep: she is in her bed, and F still opens her chat", resting is not None and same(resting["stand"], bed)
              and resting["companionId"] == companion, resting)
    else:
        check("asleep, with no bed we know: she isn't there", resting is None, resting)
    post("/companions/presence/wake", {"companionId": companion})
    again = body()
    check("woken: there again, looking the same",
          again is not None and {**again, "stand": None} == {**seen, "stand": None}, again)
    if args.follow:
        follow(card, companion)
    return 1 if failures else 0


def follow(card, companion):
    fits = [s for s in fitting(card) if not s.get("asleep")]
    usual = next(s for s in card["work"]["stands"] if not s.get("area"))
    name = lambda s: f"{s.get('area') or 'the usual place'}, {s['pose']}" + (f" at {s['x']:g}, {s['z']:g}" if s.get("area") else "")
    seen, wrong = {}, []
    skips = 0
    # A line has a chance of about one in eight a day, so go on (to a point) until each place has had its turn
    while skips < args.follow or (skips < args.follow * 12 and {name(s) for s in fits} - set(seen)):
        skips += 1
        post("/companions/presence/skip", {"companionId": companion, "kind": "later"})
        if post("/companions/presence/state", {"companionId": ""})["state"] == "resting":
            post("/companions/presence/wake", {"companionId": companion})
        state = post("/companions/presence/state", {"companionId": ""})
        line, stand = state.get("idleLine"), (state.get("body") or {}).get("stand")
        if stand is None:
            wrong.append((line, "not there"))
            continue
        about = [h["area"] for h in card["work"]["home"] if any(line in l for l in h["lines"].values())]
        want = (next((s for s in fits if line in s.get("lines", [])), None)
                or next((s for s in fits if s["area"] in about), usual))
        if not same(stand, want):
            wrong.append((line, name(stand), name(want)))
        seen.setdefault(name(stand), set()).add(line)
    for place, lines in seen.items():
        print(f"    {place}: {'; '.join(sorted(lines))}")
    check(f"{skips} times later: she is where her line says", not wrong, wrong[:5])
    missed = {name(s) for s in fits} - set(seen)
    check("every place that fits this hideout was used", not missed, sorted(missed))


if __name__ == "__main__":
    sys.exit(main())
