#!/usr/bin/env python3
"""Plays what road encounters can do to the player (travel) through the server's real routes and checks it.

    python3 tools/encounter_test.py --session <profileId> --server-dir <test server> [--base https://127.0.0.1:6970]

Needs travel and the road on (the defaults) and, in the test server's config.json,
    "debugRoadEncounter": "trouble-minefield:fail,trader-runner,local-barter,find-spring,pmc-medic,local-shortcut,trouble-ambush:pass,trouble-robbers,trouble-robbers,quiet",
    "debugPlainRoads": true
so each road brings the encounter it tests, in that order (":fail" and ":pass" decide its gamble). Use a
fresh profile from tools/new_profile.py.

What it plays: a mine on a gamble that fails (a leg hurt, never below 1 HP, the client told every limb); a
trader's runner given water (the water gone, standing with Skier, {{trader}} filled in); a barter refused
without a bandage and taken with one; a spring (hydration up to the most there is); a medic (every limb
back, no fracture); a shortcut (an hour off her clock); an ambush on a gamble that comes off (nothing lost);
robbers paid in money (half the carried roubles, the stash untouched) and robbers who take a thing from the
bag (one loose item, nothing worn, nothing in the secure container); the road home, and the debrief telling
her about the mine.
"""
import argparse
import json
import sys

import road_test as r
import travel_test as t

SKIER = "58330581ace78e27b8b10cee"
WATER = "5448fee04bdc2dbc018b4567"
BANDAGES = ("544fb25a4bdc2dfb738b4567", "5751a25924597722c463c472")
ORDER = ("trouble-minefield:fail,trader-runner,local-barter,find-spring,pmc-medic,local-shortcut,"
         "trouble-ambush:pass,trouble-robbers,trouble-robbers,quiet")
LEGS = ("LeftLeg", "RightLeg")

check = t.check
road = r.road


def limbs(character=None):
    character = character or t.pmc()
    return {name: part["Health"]["Current"] for name, part in character["Health"]["BodyParts"].items()}


def fractures(character=None):
    character = character or t.pmc()
    return {name for name, part in character["Health"]["BodyParts"].items() if "Fracture" in (part.get("Effects") or {})}


def loose(character=None):
    """The ids of loose things in the pockets, rig and backpack (not money)."""
    character = character or t.pmc()
    items = character["Inventory"]["items"]
    equipment = character["Inventory"]["equipment"]
    bags = {i["_id"] for i in items if i.get("parentId") == equipment and i.get("slotId") in ("Pockets", "TacticalVest", "Backpack")}
    return {i["_id"] for i in items if i.get("parentId") in bags and i["_tpl"] != t.ROUBLES}


def to_pocket(tpl, pocket, what, slot="Pockets"):
    """Moves one of tpl from the stash into a grid of something worn (a pocket, or the secure container's "main")."""
    character = t.pmc()
    item = next(i for i in character["Inventory"]["items"] if i["_tpl"] == tpl and t.where(character, i) == "stash")
    worn = next(i for i in character["Inventory"]["items"] if i.get("slotId") == slot and i.get("parentId") == character["Inventory"]["equipment"])
    ok, _, detail = t.move({"Action": "Move", "item": item["_id"], "to": {"id": worn["_id"], "container": pocket, "location": {"x": 0, "y": 0, "r": "Horizontal"}}})
    check(f"moved {what} onto the player", ok, detail)
    return item


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    t.args = parser.parse_args()

    t.call("/client/game/start")
    story = t.call("/companions/bootstrap").get("activeCompanionId")
    t.call("/companions/chat/history", {"companionId": story, "limit": 500})
    if not check("the road is on", road().get("enabled")):
        return 1
    money = to_pocket(t.ROUBLES, "pocket1", "a stack of roubles")
    water = to_pocket(WATER, "main", "a bottle of water (into the secure container: it doesn't fit a pocket)", "SecuredContainer")

    print("\n== a mine, and the gamble fails")
    before = limbs()
    now = r.set_out("interchange", "trouble")
    walk = next(c for c in now["road"]["choices"] if "path" in c["text"])
    hurt = road("choose", {"index": walk["index"]})
    after = limbs()
    lost = {p: before[p] - after[p] for p in before if after[p] < before[p]}
    check("one leg is hurt, by 35 to 50 or down to 1, and nothing else", len(lost) == 1 and set(lost) <= set(LEGS)
          and all(35 <= v <= 50 or after[p] == 1 for p, v in lost.items()), f"{lost} {r.results(hurt)}")
    check("never below 1 HP", min(after.values()) >= 1, str(after))
    sent = {l["part"]: l for l in hurt.get("limbs") or []}
    check("the response tells the client every limb as the server has it", hurt.get("health") and len(sent) == 7
          and all(sent[p]["current"] == after[p] for p in after) and {p for p, l in sent.items() if l["fracture"]} == fractures(),
          json.dumps(hurt.get("limbs"))[:300])
    check("the card says so, as a loss", any(x.get("bad") and "Hurt" in x["text"] for x in hurt["road"].get("results") or []), r.results(hurt))
    r.finish("interchange")

    print("\n== a trader's runner")
    now = r.set_out("customs", "trader")
    check("the card names Skier, the trader at Customs, and has his portrait", "Skier" in now["road"]["text"] and now["road"].get("trader") == SKIER,
          f"{now['road'].get('trader')} {now['road']['text'][:160]}")
    standing = t.pmc()["TradersInfo"][SKIER].get("standing") or 0
    gave = road("choose", {"index": 0})
    character = t.pmc()
    check("the water is handed over", not any(i["_id"] == water["_id"] for i in character["Inventory"]["items"]), r.results(gave))
    check("standing with Skier goes up, and the client is told", abs((character["TradersInfo"][SKIER].get("standing") or 0) - standing - 0.02) < 1e-6
          and SKIER in ((gave.get("changes") or {}).get("traderRelations") or {}), r.results(gave))
    r.finish("customs")

    print("\n== a barter, with nothing to trade and then with a bandage")
    character = t.pmc()
    for item in [i for i in character["Inventory"]["items"] if i["_tpl"] in BANDAGES and t.where(character, i) == "carried"]:
        ok, _, detail = t.move({"Action": "Remove", "item": item["_id"]})
        check("threw away a bandage the new character carries", ok, detail)
    now = r.set_out("interchange", "local")
    trade = now["road"]["choices"][0]
    check("without a bandage the trade is greyed, and says what it wants", trade.get("affordable") is False and trade.get("wants") == "bandage", json.dumps(trade))
    check("and is refused", road("choose", {"index": 0}).get("code") == "road_take")
    bandage = to_pocket(t.ASEPTIC, "pocket2", "a bandage")
    before = loose()
    traded = road("choose", {"index": 0})
    after = loose()
    check("the bandage goes, something better comes", bandage["_id"] not in after and len(after - before) == 1, r.results(traded))
    r.finish("interchange")
    r.raid("Interchange", 60, 100)

    print("\n== a spring")
    now = r.set_out("customs", "find")
    drank = road("choose", {"index": 0})
    character = t.pmc()
    check("hydration goes up, but no further than the most there is", character["Health"]["Hydration"]["Current"] == character["Health"]["Hydration"]["Maximum"]
          and drank.get("health") and drank.get("hydration") == character["Health"]["Hydration"]["Maximum"], r.results(drank))
    check("energy isn't touched", character["Health"]["Energy"]["Current"] == 35, str(character["Health"]["Energy"]))
    r.finish("customs")

    print("\n== a medic")
    r.set_out("interchange", "pmc")
    patched = road("choose", {"index": 0})
    character = t.pmc()
    check("every limb is back to full and nothing is broken", all(p["Health"]["Current"] == p["Health"]["Maximum"] for p in character["Health"]["BodyParts"].values())
          and not fractures(character), r.results(patched))
    check("and the client is told", patched.get("health") and all(l["current"] == l["max"] and not l["fracture"] for l in patched.get("limbs") or []),
          json.dumps(patched.get("limbs"))[:200])
    r.finish("interchange")
    r.raid("Interchange", 100, 100)

    print("\n== a shortcut")
    started = r.clock()
    r.set_out("customs", "local")
    road("choose", {"index": 0})
    r.finish("customs")
    r.check_clock(started, 60 - 30, "a road half an hour shorter")
    check("the short way gave back a little food and water", r.bars() == (80, 80), str(r.bars()))

    print("\n== an ambush, and the gamble comes off")
    before = limbs()
    r.set_out("interchange", "trouble")
    through = road("choose", {"index": 0})
    check("nothing is lost", limbs() == before and not any(x.get("bad") for x in through["road"].get("results") or []) and not through.get("health"),
          r.results(through))
    r.finish("interchange")

    print("\n== robbers, paid in money")
    character = t.pmc()
    stash = sum(t.stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "stash")
    carried = r.carried_money(character)
    r.set_out("customs", "trouble")
    paid = road("choose", {"index": 0})
    character = t.pmc()
    check("half the carried roubles go, at most 40,000", r.carried_money(character) == carried - min(carried // 2, 40000), f"{carried} -> {r.carried_money(character)} {r.results(paid)}")
    check("the stash isn't touched", sum(t.stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "stash") == stash)
    r.finish("customs")

    print("\n== robbers, through the bag")
    character = t.pmc()
    before = loose(character)
    worn = {i["_id"] for i in character["Inventory"]["items"] if i.get("parentId") == character["Inventory"]["equipment"]}
    r.set_out("interchange", "trouble")
    picked = road("choose", {"index": 1})
    character = t.pmc()
    after = loose(character)
    check("one loose thing goes", len(before - after) == 1 and not after - before, f"{len(before)} -> {len(after)} {r.results(picked)}")
    check("nothing worn goes", worn <= {i["_id"] for i in character["Inventory"]["items"]})
    r.finish("interchange")
    r.raid("Interchange", 100, 100)

    print("\n== home, and the debrief")
    road("setout", {"to": "home"})
    r.finish("home")
    if t.call("/companions/presence/state", {"companionId": ""}).get("state") == "resting":
        t.call("/companions/presence/wake", {"companionId": ""})
    told = t.call("/companions/presence/debrief", {"companionId": ""})
    about = (told.get("message") or {}).get("about") or ""
    check("she is told what came of the mine", "stepped on an old mine" in about and "{{" not in about.replace("{{user}}", "").replace("{{char}}", ""), about[:600])
    check("and of the robbers", "robbed" in about and "paid them off" in about, about[:600])

    print(f"\n{'All passed.' if t.failures == 0 else f'{t.failures} check(s) failed.'}")
    return 0 if t.failures == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
