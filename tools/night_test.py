#!/usr/bin/env python3
"""Plays time on the road (travel): the clock, tiredness, sleeping away, and night roads by the gear worn.

    python3 tools/night_test.py --session <profileId> --server-dir <test server> [--base https://127.0.0.1:6970]

Needs travel and the road on (the defaults) and, in the test server's config.json,
    "debugRoadEncounter": "quiet,camp-rain", "debugRoadPerks": "taxi,taxi-home"
so every road is quiet, a camp brings the cold rain, and the taxi goes both ways. Use a fresh profile
from tools/new_profile.py: the raids rewrite its inventory and the road spends its money.

What it plays:
- the clock: the road's and the travel state's are her clock; a destination's arrival time is the clock
  plus the walk; a road moves the clock by exactly its walk, and the arrival page gets both ends;
- tiredness: +20 a raid, +10 a road (+5 more on a night road in the dark), walks a quarter longer once
  tired, refused at 85 with the taxi still open;
- a rough camp at Interchange (the rain): seven hours, tiredness 15 plus the rain's 15, energy and
  hydration down, the place unchanged; a bed at Ragman's: paid by loyalty, eight hours, tiredness 0;
- night gear from what is worn: a flashlight in the pockets counts for nothing, on the helmet as a light,
  night vision on the helmet as night vision; a night road with it takes no longer than a day road;
- home: exhausted, the refusal names her chat's "The next morning", which takes it all away; a death
  leaves the player rested; the camp and the bed are in the trip's roads for the debrief;
- /companions/road/nightgear lists the game's lights and goggles, and not a laser sight.
"""
import argparse
import json
import secrets

import travel_test as t

check = t.check

HELMET = "5a7c4850e899ef00150be885"     # 6B47
FLASHLIGHT = "59d790f486f77403cb06aec6"  # Armytek Predator
NVG = "57235b6f24597759bf5a30f1"         # AN/PVS-14
LASER = "5c079ed60db834001a66b372"       # TT DLP laser sight: lights nothing
RAGMAN = "5ac3b934156ae10c4430e83c"
WALK = 60
SHORT = {frozenset(("customs", "factory")): 30}   # road.json roadMinutes
TIERS = {"none": 1.3, "light": 1.1, "nvg": 1.0}


def road(path="state", body=None):
    return t.call(f"/companions/road/{path}", body)


def raid(location, gear=None, result="Survived"):
    """A raid with full energy and hydration; gear(character) may change what the player wears first."""
    started = t.call("/client/match/local/start", {"location": location, "timeVariant": "CURR", "mode": "PVE_OFFLINE",
                                                    "playerSide": "Pmc", "sptSkipLootGeneration": True})
    server_id = (started.get("data") or {}).get("serverId")
    if not check(f"raid on {location} started", bool(server_id), f"err={started.get('err')}"):
        return False
    character = t.pmc()
    stats = character["Stats"]["Eft"]
    stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
    character["Health"]["Energy"]["Current"] = character["Health"]["Energy"]["Maximum"]
    character["Health"]["Hydration"]["Current"] = character["Health"]["Hydration"]["Maximum"]
    if gear:
        gear(character)
    ended = t.call("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": result, "killerId": None, "killerAid": None,
                    "exitName": "Gate" if result == "Survived" else None,
                    "inSession": True, "favorite": False, "playTime": 20 * 60},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    return check(f"raid ended ({result})", ended.get("err") == 0, f"err={ended.get('err')} {ended.get('errmsg') or ''}")


# ---------- gear ----------

def strip(character):
    """Takes off what an earlier step put on."""
    items = character["Inventory"]["items"]
    ours = {i["_id"] for i in items if i["_tpl"] in (HELMET, FLASHLIGHT, NVG) and i["_id"].startswith("a1")}
    character["Inventory"]["items"] = [i for i in items if i["_id"] not in ours and i.get("parentId") not in ours]


def new_id():
    return "a1" + secrets.token_hex(11)


def helmet(character, mount):
    """A helmet in Headwear (if the slot is free) with a light or goggles on it."""
    strip(character)
    inventory = character["Inventory"]
    head = next((i for i in inventory["items"] if i.get("parentId") == inventory["equipment"] and i.get("slotId") == "Headwear"), None)
    if head is None:
        head = {"_id": new_id(), "_tpl": HELMET, "parentId": inventory["equipment"], "slotId": "Headwear", "upd": {}}
        inventory["items"].append(head)
    slot, tpl = mount
    inventory["items"].append({"_id": new_id(), "_tpl": tpl, "parentId": head["_id"], "slotId": slot, "upd": {}})


def flashlight_in_pockets(character):
    strip(character)
    inventory = character["Inventory"]
    pockets = next(i for i in inventory["items"] if i.get("slotId") == "Pockets" and i.get("parentId") == inventory["equipment"])
    inventory["items"].append({"_id": new_id(), "_tpl": FLASHLIGHT, "parentId": pockets["_id"], "slotId": "pocket4",
                               "location": {"x": 0, "y": 0, "r": "Horizontal"}, "upd": {}})


# ---------- the road ----------

def expected_walk(state, to):
    """What a road set out on now should take: its length, tired and the night counted (the night by the walk's middle)."""
    length = SHORT.get(frozenset((state.get("at") or "home", to)), WALK)
    minutes = length * (1.25 if state["fatigue"] >= state["tired"] else 1)
    middle = (state["clock"]["minutes"] + int(minutes / 2)) % 1440
    if middle >= 21 * 60 or middle < 5 * 60:
        minutes *= TIERS[state["nightGear"]["tier"]]
    return round(minutes)


def walk(to, title):
    """Sets out for a place, checks the clock and the tiredness on the way, and arrives."""
    before = road()
    walk_minutes = expected_walk(before, to)
    dest = next((d for d in before["destinations"] if d["key"] == to), None)
    night = bool(dest and dest.get("night"))
    check(f"{title}: the walk takes {walk_minutes} minutes", (dest or {}).get("walkMinutes") == walk_minutes,
          f"walkMinutes={(dest or {}).get('walkMinutes')} fatigue={before['fatigue']} at {before['clock']['time']} gear={before['nightGear']}")
    if dest:
        arrive = (before["clock"]["minutes"] + walk_minutes) % 1440
        check(f"{title}: it arrives at {arrive // 60:02d}:{arrive % 60:02d}", dest.get("arrive") == f"{arrive // 60:02d}:{arrive % 60:02d}",
              json.dumps(dest)[:200])
    out = road("setout", {"to": to})
    card = out.get("road") or {}
    check(f"{title}: on the road, the card says when they set out",
          card.get("setOut") == f"Set out {before['clock']['time']}", json.dumps(card)[:300])
    added = 10 + (5 if night and before["nightGear"]["tier"] == "none" else 0)
    check(f"{title}: tiredness +{added}", out.get("fatigue") == min(100, before["fatigue"] + added),
          f"{before['fatigue']} -> {out.get('fatigue')}")
    check(f"{title}: a night road says so", bool(card.get("night")) == night, f"night={night} card={card.get('night')!r}")
    done = road("finish")
    check(f"{title}: the arrival runs the clock {walk_minutes} minutes",
          done.get("departedAt") == before["clock"]["minutes"] and done.get("arrivedAt") == before["clock"]["minutes"] + walk_minutes,
          f"departed={done.get('departedAt')} arrived={done.get('arrivedAt')} before={before['clock']['minutes']}")
    check(f"{title}: her clock is where the road ended", done["clock"]["minutes"] == done.get("arrivedAt"))
    return done


def carried_money():
    character = t.pmc()
    return sum(t.stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "carried")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    t.args = parser.parse_args()

    print("== the clock at home")
    t.call("/client/game/start")
    story = t.call("/companions/bootstrap").get("activeCompanionId")
    t.call("/companions/chat/history", {"companionId": story, "limit": 500})
    first = road()
    if not check("the road is on", first.get("enabled"), json.dumps(first)[:300]):
        return 1
    bar = t.call("/companions/presence/state", {"companionId": ""})
    check("the road's clock is her clock", first["clock"]["time"] == bar["time"] and first["clock"]["day"] == bar["day"],
          f"road {first['clock']} bar {bar.get('day')} {bar.get('time')}")
    check("the travel state carries the clock too", t.state().get("clock", {}).get("minutes") == first["clock"]["minutes"])
    check("not tired at the start", first["fatigue"] == 0 and first["tired"] == 60 and first["exhausted"] == 85, json.dumps(first)[:200])
    check("no sleeping at home (her chat is the bed)", first["sleeps"] == [], str(first["sleeps"]))

    # Money in the pockets for the beds and the taxi, as road_test does
    character = t.pmc()
    money = max((i for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "stash"), key=t.stack)
    pockets = next(i for i in character["Inventory"]["items"] if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
    ok, _, detail = t.move({"Action": "Move", "item": money["_id"], "to": {"id": pockets["_id"], "container": "pocket1", "location": {"x": 0, "y": 0, "r": "Horizontal"}}})
    check("moved a stack of roubles into the pockets", ok, detail)

    print("== tiredness")
    raid("tarkovstreets")
    check("a raid tires the player: 20", road()["fatigue"] == 20, str(road()["fatigue"]))
    walk("interchange", "home to Interchange")
    walk("customs", "Interchange to Customs")
    raid("bigmap")
    now = road()
    check("still at Customs after a raid there", now.get("at") == "customs", str(now.get("at")))
    walk("interchange", "Customs to Interchange, tired")
    raid("interchange")
    now = road()
    check("still at Interchange after a raid there", now.get("at") == "interchange", str(now.get("at")))
    check("exhausted at 85 or more: no walking on", now["fatigue"] >= 85 and not now["canSetOut"]
          and "dead on your feet" in (now.get("reason") or "") and "camp" in (now.get("reason") or ""), f"{now['fatigue']} {now.get('reason')}")
    refused = road("setout", {"to": "customs"})
    check("setting out is refused as too tired", refused.get("ok") is False and refused.get("code") == "too_tired", json.dumps(refused)[:200])
    check("the taxi still goes (a car ride, no walking)", any(x["place"]["home"] for x in now["taxis"]) and not now.get("taxiReason"),
          json.dumps(now["taxis"])[:200])

    print("== sleeping away")
    kinds = {s["kind"]: s for s in now["sleeps"]}
    check("at Interchange: a camp and a bed at Ragman's", set(kinds) == {"camp", "trader"} and kinds["trader"]["label"] == "A bed at Ragman's",
          json.dumps(now["sleeps"])[:300])
    check("Ragman's bed costs 6,000 at loyalty 1", kinds["trader"]["price"] == 6000 and kinds["trader"]["open"], json.dumps(kinds["trader"]))
    energy, hydration = now["energy"], now["hydration"]
    clock = now["clock"]["minutes"]
    camp = road("sleep", {"kind": "camp"})
    card = camp.get("road") or {}
    check("making camp: a camp card, the rain", card.get("camp") and card.get("kind") == "camp" and card.get("title") == "Cold rain"
          and card.get("setOut") == f"Made camp {now['clock']['time']}", json.dumps(card)[:300])
    lines = " | ".join(r["text"] for r in card.get("results") or [])
    check("the night took food, water and rest", "Tiredness +15." in lines and "Energy -10" in lines, lines)
    woke = road("finish")
    check("the camp's morning: no arrival, slept 7 hours", woke.get("arrived") is None and woke.get("slept") == 420
          and woke.get("arrivedAt") == clock + 420 and woke["clock"]["minutes"] == clock + 420, json.dumps(woke)[:300])
    check("still at Interchange", woke.get("at") == "interchange", str(woke.get("at")))
    check("tiredness 15, and the rain's 15 on top", woke["fatigue"] == 30, str(woke["fatigue"]))
    check("energy and hydration down by the camp and the rain", woke["energy"] == energy - 20 and woke["hydration"] == hydration - 15,
          f"{energy}/{hydration} -> {woke['energy']}/{woke['hydration']}")

    carried = carried_money()
    clock = woke["clock"]["minutes"]
    bed = road("sleep", {"kind": "trader"})
    check("a bed at Ragman's: 8 hours, rested", bed.get("slept") == 480 and bed["clock"]["minutes"] == clock + 480 and bed["fatigue"] == 0,
          json.dumps(bed)[:300])
    check("paid 6,000 from what is carried", carried_money() == carried - 6000, f"{carried} -> {carried_money()}")
    nowhere = road("sleep", {"kind": "post"})
    check("no post bed off the road", nowhere.get("ok") is False and nowhere.get("code") == "no_sleep", json.dumps(nowhere)[:200])

    print("== night gear")
    raid("interchange", flashlight_in_pockets)
    check("a flashlight in the pockets counts for nothing", road()["nightGear"]["tier"] == "none", json.dumps(road()["nightGear"]))
    raid("interchange", lambda c: helmet(c, ("mod_flashlight", FLASHLIGHT)))
    check("a flashlight on the helmet is a light", road()["nightGear"]["tier"] == "light", json.dumps(road()["nightGear"]))
    raid("interchange", lambda c: helmet(c, ("mod_nvg", NVG)))
    check("night vision on the helmet", road()["nightGear"]["tier"] == "nvg", json.dumps(road()["nightGear"]))

    # Into the night: a skip to the evening and two hours on
    t.call("/companions/presence/skip", {"companionId": story, "kind": "evening"})
    t.call("/companions/presence/skip", {"companionId": story, "kind": "later"})
    now = road()
    check("it is night now", now["clock"]["night"], json.dumps(now["clock"]))
    check("the roads from here are night roads", all(d.get("night") for d in now["destinations"]), json.dumps(now["destinations"])[:300])
    walk("customs", "a night road under night vision")

    print("== home")
    taxi = road("setout", {"to": "home", "taxi": True})
    road("finish")
    check("taxi home", t.state().get("home") is True, json.dumps(taxi)[:200])
    data = t.companions_data()
    shown = [r["shown"] for p in data.get("presence", {}).values() for r in p.get("roads") or []]
    check("the camp and the bed are kept for the debrief", any(s.startswith("Camped at Interchange") for s in shown)
          and any(s.startswith("Slept at Ragman's") for s in shown), str(shown))
    while road()["fatigue"] < 85:
        raid("tarkovstreets")
    now = road()
    check("exhausted at home: sleep in your own bed", not now["canSetOut"] and "The next morning" in (now.get("reason") or ""), now.get("reason"))
    t.call("/companions/presence/skip", {"companionId": story, "kind": "morning"})
    check("the next morning takes the tiredness away", road()["fatigue"] == 0 and road()["canSetOut"], str(road()["fatigue"]))
    raid("tarkovstreets")
    raid("tarkovstreets", result="Killed")
    check("a death leaves the player rested", road()["fatigue"] == 0, str(road()["fatigue"]))

    print("== the night gear list")
    listed = {i["tpl"]: i for i in road("nightgear").get("items") or []}
    check("the list has the Armytek as a light and the PVS-14 as night vision",
          listed.get(FLASHLIGHT, {}).get("tier") == "light" and listed.get(NVG, {}).get("tier") == "nvg", f"{len(listed)} items")
    check("a laser sight is not a light", LASER not in listed)

    print(f"\n{'All passed' if t.failures == 0 else f'{t.failures} failed'}")
    return 1 if t.failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
