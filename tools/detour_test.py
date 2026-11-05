#!/usr/bin/env python3
"""Plays the ways round scouted trouble (road.json "detour") and the roads of their own ("roads").

    python3 tools/detour_test.py --session <profileId> --server-dir <test server> [--base https://127.0.0.1:6970]

Needs travel and the road on (the defaults) and, in the test server's config.json,
    "debugRoadPerks": "scouting",
    "debugRoadEncounter": "trouble-ambush,trouble-ambush:pass,trouble-ambush:fail,quiet",
    "debugPlainRoads": true
so scouting is earned and each road brings the encounter it tests, in that order. Use a fresh profile from
tools/new_profile.py.

What it plays: from home, scouted trouble on both roads, the long way offered for each (quiet on it, 30
minutes, 10 energy and 10 hydration more); refused for want of the extra food and water while the road
itself is still open; the long way to Factory by its own road (an hour and a half, plus the half hour),
quiet, with "(the long way)" kept for the debrief and Factory not raidable from home; walking into trouble
home from Factory and slipping round it (nothing lost, the debrief says so); walking into trouble and
failing to slip round it (a red line, the slip gone, the encounter's own choices left); a quiet road, where
the long way is neither offered nor taken.
"""
import argparse
import json
import sys

import road_test as r
import travel_test as t

ORDER = "trouble-ambush,trouble-ambush:pass,trouble-ambush:fail,quiet"

check = t.check
road = r.road


def travel_roads():
    return (t.companions_data().get("travel") or {}).get("roads") or []


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    t.args = parser.parse_args()

    print("== at home, trouble scouted on every road")
    t.call("/client/game/start")
    story = t.call("/companions/bootstrap").get("activeCompanionId")
    t.call("/companions/chat/history", {"companionId": story, "limit": 500})
    r.raid("TarkovStreets", 30, 30)
    first = road()
    places = {d["key"]: d for d in first.get("destinations") or []}
    check("from home the road goes to Interchange and Factory", set(places) == {"interchange", "factory"}, str(list(places)))
    check("both are scouted as trouble", all(d.get("scouted") == "trouble" for d in places.values()), str(places))
    detours = {k: d.get("detour") for k, d in places.items()}
    if not check("each has the long way round", all(detours.values()), json.dumps(detours)[:400]):
        return 1
    check("the long way adds half an hour, 10 energy and 10 hydration, and is quiet",
          all(d["extraMinutes"] == 30 and d["energy"] == 10 and d["hydration"] == 10 and d["scouted"] == "quiet" for d in detours.values()),
          json.dumps(detours)[:400])
    check("the long way's walk is the road's and the half hour",
          detours["interchange"]["walkMinutes"] == 90 and detours["factory"]["walkMinutes"] == 120, json.dumps(detours)[:400])
    check("at 30/30 the road is open but the long way isn't (too hungry for the extra)",
          first.get("canSetOut") and all("hungry" in (d.get("reason") or "") for d in detours.values()), json.dumps(detours)[:400])
    refused = road("setout", {"to": "factory", "detour": True})
    check("setting out the long way is refused too_hungry", refused.get("ok") is False and refused.get("code") == "too_hungry", json.dumps(refused)[:200])

    r.raid("TarkovStreets", 100, 100)
    check("fed, the long way is open", all(not d["detour"].get("reason") for d in road()["destinations"]), json.dumps(road()["destinations"])[:300])

    print("\n== the long way to Factory, by its own road")
    start = r.clock()
    out = road("setout", {"to": "factory", "detour": True})
    card = out.get("road") or {}
    check("the long way is quiet, and its text names Factory", card.get("kind") == "quiet" and "Factory" in card.get("text", ""), json.dumps(card)[:300])
    check("it took the road's 25/25 and 10/10 more", r.bars() == (65, 65), str(r.bars()))
    r.finish("factory")
    r.check_clock(start, 120, "the road to Factory (1h30) the long way (+30)")
    shown = [e.get("shown") for e in travel_roads()]
    check("the debrief says it was the long way", any("(the long way)" in (s or "") and "the long way round" in (s or "") for s in shown), str(shown))
    told = [e.get("told") for e in travel_roads()]
    check("she is told about the long way", any("went the long way round" in (s or "") for s in told), str(told))
    here = road()
    check("from Factory the road goes home too", "home" in [d["key"] for d in here["destinations"]], str(here["destinations"]))

    print("\n== walking into trouble home, and slipping round it")
    out = road("setout", {"to": "home"})
    card = out.get("road") or {}
    choices = card.get("choices") or []
    check("an ambush, with a fourth choice to slip round it", card.get("kind") == "trouble" and len(choices) == 4
          and choices[-1]["index"] == 3 and "scouted" in choices[-1]["text"], json.dumps(choices)[:400])
    limbs = {k: v["Health"]["Current"] for k, v in t.pmc()["Health"]["BodyParts"].items()}
    slipped = road("choose", {"index": 3})
    after = slipped.get("road") or {}
    check("it came off: the card is over, nothing bad", after.get("over") and not any(x.get("bad") for x in after.get("results") or [])
          and after.get("results"), json.dumps(after)[:400])
    check("nothing lost", limbs == {k: v["Health"]["Current"] for k, v in t.pmc()["Health"]["BodyParts"].items()})
    r.finish("home")
    presence = next(iter((t.companions_data().get("presence") or {}).values()), {})
    shown = [e.get("shown") for e in presence.get("roads") or []]
    check("the debrief says it was slipped round", any("slipped round" in (s or "") for s in shown), str(shown))

    print("\n== walking into trouble, and failing to slip round it")
    r.raid("TarkovStreets", 100, 100)
    out = road("setout", {"to": "interchange"})
    card = out.get("road") or {}
    check("an ambush with the slip offered", card.get("kind") == "trouble" and len(card.get("choices") or []) == 4, json.dumps(card)[:300])
    spotted = road("choose", {"index": 3})
    after = spotted.get("road") or {}
    check("it didn't come off: a red line, the card still open", not after.get("over") and any(x.get("bad") for x in after.get("results") or []),
          json.dumps(after)[:400])
    check("the slip is gone, the ambush's own three choices left", len(after.get("choices") or []) == 3, json.dumps(after.get("choices"))[:300])
    again = road("choose", {"index": 3})
    check("it can't be tried twice", again.get("ok") is False and again.get("code") == "road_choice", json.dumps(again)[:200])
    back = road("choose", {"index": 2})
    check("turning back ends it", (back.get("road") or {}).get("over"), json.dumps(back)[:200])
    r.finish("home")

    print("\n== a quiet road")
    quiet = road()
    check("scouted quiet, no long way", all(d.get("scouted") == "quiet" and not d.get("detour") for d in quiet["destinations"]),
          json.dumps(quiet["destinations"])[:300])
    none = road("setout", {"to": "interchange", "detour": True})
    check("the long way is refused where there's no trouble", none.get("ok") is False and none.get("code") == "detour_none", json.dumps(none)[:200])

    print(f"\n{'All passed.' if t.failures == 0 else f'{t.failures} check(s) failed.'}")
    return 0 if t.failures == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
