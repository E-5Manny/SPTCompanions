#!/usr/bin/env python3
"""Plays the road between places (travel) through the server's real routes and checks what it does.

    python3 tools/road_test.py --session <profileId> --server-dir <test server> [--base https://127.0.0.1:6970]

Needs travel and the road on (the defaults) and, in the test server's config.json,
    "debugRoadEncounter": "post-crossroads,btr-driver,pmc-friendly,trouble-toll,trouble-wounded,quiet,trouble-roadblock",
    "debugPlainRoads": true
so each road brings the encounter it tests, in that order. Use a fresh profile from tools/new_profile.py:
the raids rewrite its inventory and the road spends its money.

What it plays: a raid that leaves the player too hungry to walk (refused); a raid home tired and thirsty;
a road from home to Interchange with a Fence post on it (its trader open only there, a purchase onto the
player, a rest that fills energy and hydration, paid from the pockets); roads one after another with no
raid between them, each taking 25 energy and 25 hydration; the BTR driver's ride two roads on to Reserve
(paid once); friendly PMCs' gifts; a toll turned back from; a wounded man, helped only with a bandage the player carries, and his
thanks; a road from 0 refused;
a quiet road; a roadblock; the road home, which is a homecoming with every road kept for the debrief.
"""
import argparse
import json
import secrets
import sys

import travel_test as t

POST = "50e8c6dd86be5c022e376602"
RAGMAN = "5ac3b934156ae10c4430e83c"
WATER = "5448fee04bdc2dbc018b4567"
CRACKERS = "5448ff904bdc2d6f028b456e"
BANDAGES = ("544fb25a4bdc2dfb738b4567", "5751a25924597722c463c472")
ORDER = "post-crossroads,btr-driver,pmc-friendly,trouble-toll,trouble-wounded,quiet,trouble-roadblock"

check = t.check


def road(path="state", body=None):
    return t.call(f"/companions/road/{path}", body)


def carried_money(character=None):
    character = character or t.pmc()
    return sum(t.stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "carried")


def raid(location, energy, hydration, result="Survived"):
    """A raid like travel_test's play(), with the player coming back at this energy and hydration."""
    started = t.call("/client/match/local/start", {"location": location, "timeVariant": "CURR", "mode": "PVE_OFFLINE",
                                                    "playerSide": "Pmc", "sptSkipLootGeneration": True})
    server_id = (started.get("data") or {}).get("serverId")
    if not check(f"raid on {location} started", bool(server_id), f"err={started.get('err')}"):
        return False
    character = t.pmc()
    stats = character["Stats"]["Eft"]
    stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
    character["Health"]["Energy"]["Current"] = energy
    character["Health"]["Hydration"]["Current"] = hydration
    ended = t.call("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": result, "killerId": None, "killerAid": None, "exitName": "Gate",
                    "inSession": True, "favorite": False, "playTime": 20 * 60},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    return check(f"raid ended ({result})", ended.get("err") == 0, f"err={ended.get('err')} {ended.get('errmsg') or ''}")


def bars():
    health = t.pmc()["Health"]
    return health["Energy"]["Current"], health["Hydration"]["Current"]


def clock():
    """Her story clock in minutes, from the presence bar's day and time."""
    now = t.call("/companions/presence/state", {"companionId": ""})
    hours, minutes = (int(x) for x in now["time"].split(":"))
    return now["day"] * 1440 + hours * 60 + minutes


def check_clock(start, minutes, what):
    moved = clock() - start
    check(f"{what}: her clock moved {minutes // 60}h{minutes % 60:02d}", moved == minutes, f"moved {moved} minutes")


def post_open():
    info = t.pmc()["TradersInfo"].get(POST) or {}
    return info.get("disabled") is not True


def set_out(to, kind):
    now = road("setout", {"to": to})
    card = now.get("road") or {}
    check(f"set out for {to}: {kind} on the road", now.get("ok") is not False and card.get("kind") == kind,
          json.dumps(now)[:300])
    check(f"the card to {to} names its maps", bool(card.get("to", {}).get("maps")), json.dumps(card.get("to"))[:200])
    if card.get("picture"):
        check(f"the card's picture '{card['picture']}' is served", bool(road("picture", {"name": card["picture"]}).get("dataBase64")))
    return now


def results(answer):
    """The card's result lines as one string, losses marked."""
    return " | ".join(f"{r['text']}{' (bad)' if r.get('bad') else ''}" for r in ((answer.get("road") or {}).get("results") or []))


def finish(expect_at):
    done = road("finish")
    arrived = done.get("arrived") or {}
    check(f"arrived at {expect_at}", arrived.get("key") == expect_at and t.state().get("at") == (None if expect_at == "home" else expect_at),
          json.dumps(done)[:300])
    return done


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    t.args = parser.parse_args()

    print("== at home")
    t.call("/client/game/start")
    story = t.call("/companions/bootstrap").get("activeCompanionId")
    t.call("/companions/chat/history", {"companionId": story, "limit": 500})
    first = road()
    if not check("the road is on and a road can be set out on", first.get("enabled") and first.get("canSetOut"), json.dumps(first)[:300]):
        return 1
    check("from home the road goes to Interchange, and to Factory by a road of its own",
          [d["key"] for d in first["destinations"]] == ["interchange", "factory"], str(first["destinations"]))
    check("the road names the maps of each place (for the map select)",
          [d.get("maps") for d in first["destinations"]] == [["interchange"], ["factory4_day", "factory4_night"]]
          and set(first.get("here", {}).get("maps") or []) == {"sandbox", "sandbox_high", "tarkovstreets"}, json.dumps(first)[:400])
    walks = {d["key"]: d.get("walkMinutes") for d in first["destinations"]}
    check("Interchange is an hour's walk, Factory an hour and a half", walks == {"interchange": 60, "factory": 90}, str(walks))
    check("a road of its own doesn't make a raid neighbour: Factory can't be raided from home",
          not {"factory4_day", "factory4_night"} & {m.lower() for m in t.state()["raidMaps"]}, str(t.state()["raidMaps"]))
    check("no picture is shipped under a made-up name", not road("picture", {"name": "nothing-here"}).get("dataBase64"))
    check("the roadside post is shut while the player isn't at one", not post_open())
    check("the travel state names the post trader", t.state().get("postTrader") == POST, json.dumps(t.state())[:200])

    # Money in the pockets, as travel_test does
    character = t.pmc()
    money = max((i for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "stash"), key=t.stack)
    pockets = next(i for i in character["Inventory"]["items"] if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
    ok, _, detail = t.move({"Action": "Move", "item": money["_id"], "to": {"id": pockets["_id"], "container": "pocket1", "location": {"x": 0, "y": 0, "r": "Horizontal"}}})
    check("moved a stack of roubles into the pockets", ok, detail)

    raid("TarkovStreets", 20, 20)
    hungry = road()
    check("too hungry and thirsty to walk: the road says so, and still lists where it goes",
          not hungry.get("canSetOut") and "hungry and thirsty" in (hungry.get("reason") or "") and hungry.get("destinations"), json.dumps(hungry)[:300])
    refused = road("setout", {"to": "interchange"})
    check("setting out is refused", refused.get("ok") is False and refused.get("code") == "too_hungry", json.dumps(refused)[:200])

    raid("TarkovStreets", 60, 55)
    t.expect_at(None, 0, "home after a raid on Streets")

    print("\n== a Fence post on the road to Interchange")
    started = clock()
    now = set_out("interchange", "post")
    check("setting out took 25 energy and 25 hydration, and the response says so", bars() == (35, 30)
          and now.get("health") and now.get("energy") == 35 and now.get("hydration") == 30, f"{bars()} {json.dumps({k: now.get(k) for k in ('health', 'energy', 'hydration')})}")
    card = now.get("road") or {}
    check("the card offers a rest with a price", (card.get("post") or {}).get("restPrice", 0) > 0 and card["post"]["trader"] == POST, json.dumps(card.get("post")))
    check("the post's trader is open, and the response tells the client so",
          post_open() and ((now.get("changes") or {}).get("traderRelations") or {}).get(POST, {}).get("disabled") is False,
          json.dumps((now.get("changes") or {}).get("traderRelations", {}).get(POST)))
    again = road("setout", {"to": "interchange"})
    check("no second road while one is under way", again.get("ok") is False and again.get("code") == "on_road", json.dumps(again)[:160])

    assort = t.call(f"/client/trading/api/getTraderAssort/{POST}")["data"]
    offer = next(o for o in assort["items"] if o["_tpl"] == WATER)
    price = assort["barter_scheme"][offer["_id"]][0][0]["count"]
    before = carried_money()
    ok, _, detail = t.move({"Action": "TradingConfirm", "type": "buy_from_trader", "tid": POST, "item_id": offer["_id"], "count": 1,
                            "scheme_id": 0, "scheme_items": [{"id": money["_id"], "count": price}]})
    character = t.pmc()
    waters = [i for i in character["Inventory"]["items"] if i["_tpl"] == WATER and t.where(character, i) == "carried"]
    check("a bottle of water bought at the post lands on the player, paid from the pockets",
          ok and waters and carried_money(character) == before - price, f"{detail[:120]} money {before} -> {carried_money(character)}")

    before = carried_money()
    rest_price = card["post"]["restPrice"]
    rested = road("rest")
    character = t.pmc()
    changes = (rested.get("changes") or {}).get("items") or {}
    check("a rest fills energy and hydration", rested.get("health") and character["Health"]["Energy"]["Current"] == character["Health"]["Energy"]["Maximum"]
          and character["Health"]["Hydration"]["Current"] == character["Health"]["Hydration"]["Maximum"]
          and rested.get("energy") == character["Health"]["Energy"]["Maximum"], json.dumps(rested)[:300])
    check("and is paid from what the player carries, with the money's change sent back", carried_money(character) == before - rest_price
          and (changes.get("change") or changes.get("del")), f"{before} -> {carried_money(character)} (price {rest_price}) {json.dumps(changes)[:200]}")
    full = road("rest")
    check("a second rest costs nothing", full.get("notice") and not full.get("health"), json.dumps(full)[:200])

    moved = road("choose", {"index": 0})
    check("moving on ends the encounter and shuts the post", (moved.get("road") or {}).get("over") and not post_open(), json.dumps(moved)[:200])
    ok, warnings, detail = t.move({"Action": "TradingConfirm", "type": "buy_from_trader", "tid": POST, "item_id": offer["_id"], "count": 1,
                                   "scheme_id": 0, "scheme_items": [{"id": money["_id"], "count": price}]})
    check("away from the post its trader refuses with the game's 'trader disabled'", not ok and any(str(w.get("code")) == "512" for w in warnings), detail[:160])
    done = finish("interchange")
    check_clock(started, 60 + 45, "the walk and a rest at the post")
    check("arriving opens Ragman, and the response says so",
          RAGMAN not in t.disabled_traders() and (done.get("changes") or {}).get("traderRelations", {}).get(RAGMAN, {}).get("disabled") is False)
    after = road()
    check("the next road can be set out on at once, no raid needed", after.get("canSetOut") is True and after.get("destinations"), json.dumps(after)[:200])
    check("Interchange and its neighbours can be raided now", {"interchange", "tarkovstreets", "bigmap"} <= {m.lower() for m in t.state()["raidMaps"]},
          str(t.state()["raidMaps"]))

    print("\n== the BTR driver, straight on from Interchange")
    started = clock()
    now = set_out("customs", "btr")
    check("the walk took another 25 and 25", bars() == (75, 75), str(bars()))
    ride = next(c for c in now["road"]["choices"] if c.get("ride"))
    places = [p["key"] for p in ride["ride"]]
    check("the ride goes up to two roads on, never to the Lab", "reserve" in places and "factory" in places and "labs" not in places and "interchange" not in places,
          str(places))
    wrong = road("choose", {"index": ride["index"], "place": "lighthouse"})
    check("a ride can't go further", wrong.get("ok") is False and wrong.get("code") == "road_ride", json.dumps(wrong)[:160])
    before = carried_money()
    rode = road("choose", {"index": ride["index"], "place": "reserve"})
    check("the ride is paid from the pockets", carried_money() == before - ride["pay"], f"{before} -> {carried_money()}")
    check("and takes the road to Reserve", (rode.get("road") or {}).get("to", {}).get("key") == "reserve",
          json.dumps(rode.get("road"))[:200])
    check("the ride's last words end the encounter", rode["road"]["over"] is True and rode["road"]["text"], json.dumps(rode.get("road"))[:200])
    finish("reserve")
    check_clock(started, 60, "a road that ended in a ride")
    check("the ride cost no more food and water than the road set out on", bars() == (75, 75), str(bars()))

    print("\n== friendly PMCs")
    now = set_out("woods", "pmc")
    before = t.pmc()
    count = lambda c, tpl: sum(1 for i in c["Inventory"]["items"] if i["_tpl"] == tpl and t.where(c, i) == "carried")
    sat = road("choose", {"index": 1})
    after = t.pmc()
    new = ((sat.get("changes") or {}).get("items") or {}).get("new") or []
    check("sitting with them gives water and crackers, onto the player",
          count(after, WATER) == count(before, WATER) + 1 and count(after, CRACKERS) == count(before, CRACKERS) + 1 and len(new) >= 2,
          f"{results(sat)} new={len(new)}")
    check("the card says what was given", "Got" in results(sat) and "bad" not in results(sat), results(sat))
    finish("woods")

    print("\n== a toll, turned back from")
    now = set_out("reserve", "trouble")
    back = next(c for c in now["road"]["choices"] if "Turn back" in c["text"])
    road("choose", {"index": back["index"]})
    finish("woods")
    check("turning back still cost the walk", bars() == (25, 25), str(bars()))

    print("\n== a wounded man")
    character = t.pmc()
    for item in [i for i in character["Inventory"]["items"] if i["_tpl"] in BANDAGES and t.where(character, i) == "carried"]:
        ok, _, detail = t.move({"Action": "Remove", "item": item["_id"]})
        check("threw away a bandage the new character carries", ok, detail)
    now = set_out("factory", "local")
    help_him = now["road"]["choices"][0]
    check("without a bandage on the player, helping him is greyed and says what it needs",
          help_him.get("affordable") is False and help_him.get("wants") == "bandage", json.dumps(help_him))
    refused = road("choose", {"index": 0})
    check("and is refused", refused.get("ok") is False and refused.get("code") == "road_take", json.dumps(refused)[:160])
    character = t.pmc()
    bandage = next(i for i in character["Inventory"]["items"] if i["_tpl"] == t.ASEPTIC and t.where(character, i) == "stash")
    ok, _, detail = t.move({"Action": "Move", "item": bandage["_id"], "to": {"id": pockets["_id"], "container": "pocket2", "location": {"x": 0, "y": 0, "r": "Horizontal"}}})
    check("moved a bandage into the pockets", ok, detail)
    before = carried_money()
    helped = road("choose", {"index": 0})
    check("helping him is thanked in roubles, into the pockets", carried_money() == before + 8000, f"{before} -> {carried_money()} {results(helped)}")
    check("and used the bandage", not any(i["_id"] == bandage["_id"] for i in t.pmc()["Inventory"]["items"])
          and bandage["_id"] in [d["_id"] for d in ((helped.get("changes") or {}).get("items") or {}).get("del") or []], results(helped))
    finish("factory")
    check("down to nothing", bars() == (0, 0), str(bars()))
    refused = road("setout", {"to": "customs"})
    check("from 0 the next road is refused", refused.get("ok") is False and refused.get("code") == "too_hungry", json.dumps(refused)[:200])

    print("\n== a quiet road, after a raid that came home fed")
    raid("factory4_day", 100, 100)
    t.expect_at("factory", 1, "after an extract at Factory")
    started = clock()
    now = set_out("customs", "quiet")
    check("a quiet road is over at once", now["road"]["over"] and now["road"]["text"], json.dumps(now["road"])[:200])
    finish("customs")
    check_clock(started, 30, "a quiet road (Factory to Customs, next door)")

    print("\n== the road home")
    started = clock()
    set_out("interchange", "trouble")
    waited = road("choose", {"index": 0})
    check("waiting for dark ends the encounter", waited["road"]["over"] is True, json.dumps(waited.get("road"))[:200])
    finish("interchange")
    check_clock(started, 60 + 90, "the walk and an hour and a half waiting for dark")
    now = road()
    check("from Interchange the road goes home", "home" in [d["key"] for d in now["destinations"]], str(now["destinations"]))
    road("setout", {"to": "home"})
    road("choose", {"index": 0})
    finish("home")
    check("three roads since the raid: 25 and 25 left", bars() == (25, 25), str(bars()))
    data = t.companions_data()
    travel = data["travel"]
    check("home ends the trip", not travel["legs"] and not travel["roads"] and travel.get("tripStartedAt") is None, json.dumps(travel)[:300])
    presence = next(iter(data["presence"].values()))
    check("every road of the trip is kept for the debrief", len(presence.get("roads") or []) == 8, str(len(presence.get("roads") or [])))
    messages = t.call("/companions/chat/history", {"companionId": story, "limit": 500}).get("messages") or []
    walked = [m for m in messages if m.get("role") == "event" and m.get("text", "").startswith("You walked home")]
    check("her chat says the player walked in, and she answers it", walked and not walked[-1].get("quiet"), json.dumps(walked[-1] if walked else None)[:200])
    if t.call("/companions/presence/state", {"companionId": ""}).get("state") == "resting":
        t.call("/companions/presence/wake", {"companionId": ""})
    told = t.call("/companions/presence/debrief", {"companionId": ""})
    lines = ((told.get("message") or {}).get("text") or "").split("\n")
    about = (told.get("message") or {}).get("about") or ""
    check("the debrief lists each road", sum(1 for line in lines if line.startswith("On the road to")) == 8, " | ".join(lines))
    check("and tells her what happened on them", "On the road between places" in about and "Fence" in about and "{{to}}" not in about, about[:300])
    check("the post is shut at home", not post_open())

    print(f"\n{'All passed.' if t.failures == 0 else f'{t.failures} check(s) failed.'}")
    return 0 if t.failures == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
