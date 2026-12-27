#!/usr/bin/env python3
"""Plays a trip away from home through the server's real routes and checks what travel does with it.

    python3 tools/travel_test.py --session <profileId> --server-dir <test server> [--base https://127.0.0.1:6970]

Needs travel on (the default, "enableTravel" in the test server's config.json) and a fresh profile from
tools/new_profile.py. ONLY use a throwaway test profile: the raids rewrite its inventory, the trades
spend its money.

What it plays: a raid on Customs that extracts there (the player is now at Customs: only Customs can be
raided, Skier is open and Therapist and Rhea are not); a task hand-in from the pockets, refused from the
stash; trades at Skier's from what the player carries
(no money on them, then money moved into the pockets, purchases that land on the player until there is
no room, a sale paid into the pockets, Therapist refusing); transits on to Interchange and Streets and
an extract home (one homecoming for the whole trip, quiet notes for the raids away, a debrief that
tells each raid); on to a neighbouring map; a death away (home again, and where they came to), a death at home; a Scav run from home (nobody moves); out of the Lab (in
the city, so home).
"""
import argparse
import json
import os
import secrets
import ssl
import sys
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

ROUBLES = "5449016a4bdc2d6f028b456f"
SKIER = "58330581ace78e27b8b10cee"
THERAPIST = "54cb57776803fa99248b456e"
PRAPOR = "54cb50c76803fa8b248b4571"
FENCE = "579dc571d53a0658a154fbec"
RHEA = "067805d9262a57290d3276df"
FIELD_DRESSING = "178ae93c72b50cd2a3474176"
BANDAGE_CONDITION = "4a7ea660eeb19c69e90ecd23"
ASEPTIC = "544fb25a4bdc2dfb738b4567"

args = None
failures = 0
CTX = ssl._create_unverified_context()


def call(path, body=None):
    raw = zlib.compress(json.dumps(body or {}).encode())
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    request = urllib.request.Request(args.base + path, data=raw, headers=headers, method="POST")
    with urllib.request.urlopen(request, context=CTX, timeout=120) as response:
        return json.loads(zlib.decompress(response.read()).decode("utf-8"))


def move(action):
    """One inventory action. Returns (ok, warnings, detail)."""
    response = call("/client/game/profile/items/moving", {"data": [action], "tm": 2, "reload": 0})
    warnings = (response.get("data") or {}).get("warnings") or []
    return response.get("err") == 0 and not warnings, warnings, f"err={response.get('err')} {response.get('errmsg') or ''} {warnings or ''}"


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail else ""))
    return ok


def profiles():
    data = call("/client/game/profile/list")["data"]
    return (next(p for p in data if p.get("Info", {}).get("Side") != "Savage"),
            next(p for p in data if p.get("Info", {}).get("Side") == "Savage"))


def pmc():
    return profiles()[0]


def stack(item):
    return (item.get("upd") or {}).get("StackObjectsCount", 1)


def where(character, item):
    """'carried' when under the equipment, 'stash' when under the stash, else 'elsewhere'."""
    inventory = character["Inventory"]
    parents = {i["_id"]: i.get("parentId") for i in inventory["items"]}
    at = item.get("parentId")
    for _ in range(32):
        if at == inventory["equipment"]:
            return "carried"
        if at == inventory["stash"]:
            return "stash"
        at = parents.get(at)
        if at is None:
            break
    return "elsewhere"


def companions_data():
    with open(os.path.join(args.server_dir, "user", "profiles", "companions", args.session, "companions.json"), encoding="utf-8") as f:
        return json.load(f)


def state():
    return call("/companions/travel/state")


def locked_maps():
    locations = call("/client/locations")["data"]["locations"]
    return {base["Id"].lower() for base in locations.values() if base.get("Locked")}


def disabled_traders():
    return {tid for tid, info in pmc()["TradersInfo"].items() if info.get("disabled")}


def play(location, result, transit_to=None, side="Pmc", minutes=20):
    """One raid through /client/match/local/start and /end, with the profile as it stands."""
    started = call("/client/match/local/start", {"location": location, "timeVariant": "CURR", "mode": "PVE_OFFLINE",
                                                  "playerSide": side, "sptSkipLootGeneration": True})
    server_id = (started.get("data") or {}).get("serverId")
    if not check(f"{side} raid on {location} started", bool(server_id), f"err={started.get('err')} {started.get('errmsg') or ''}"):
        return False
    character = profiles()[0 if side == "Pmc" else 1]
    stats = character["Stats"]["Eft"]
    stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
    transit = None
    if transit_to:
        transit = {"hash": secrets.token_hex(8), "playersCount": 1, "ip": "", "location": transit_to, "profiles": {},
                   "transitionRaidId": secrets.token_hex(12), "raidMode": "Local", "side": side, "dayTime": "CURR"}
    ended = call("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": result, "killerId": None, "killerAid": None,
                    "exitName": "Transit" if transit_to else ("Gate" if result == "Survived" else None),
                    "inSession": True, "favorite": False, "playTime": minutes * 60},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": transit,
    })
    return check(f"raid ended ({result}{' to ' + transit_to if transit_to else ''})", ended.get("err") == 0,
                 f"err={ended.get('err')} {ended.get('errmsg') or ''}")


def story_clock():
    """Her story clock in minutes, from the presence bar's day and time."""
    now = call("/companions/presence/state", {"companionId": ""})
    hours, minutes = (int(x) for x in now["time"].split(":"))
    return now["day"] * 1440 + hours * 60 + minutes


def expect_at(place, legs, title):
    now = state()
    check(f"{title}: at {place or 'home'}, {legs} raid(s) into the trip",
          now.get("at") == place and now.get("legs") == legs and now.get("home") == (place is None),
          f"at={now.get('at')!r} home={now.get('home')} legs={now.get('legs')} raidMaps={now.get('raidMaps')}")
    return now


def chat_notes(companion_id):
    messages = call("/companions/chat/history", {"companionId": companion_id, "limit": 500}).get("messages") or []
    return [m for m in messages if m.get("role") == "event" and (m.get("text", "").startswith("Raid on") or m.get("text", "").startswith("Scav run on"))]


def offers_1x1(tid):
    """Skier's cheapest rouble offers on sale at loyalty 1 that take one cell."""
    with open(os.path.join(args.server_dir, "SPT_Data", "database", "templates", "items.json"), encoding="utf-8") as f:
        templates = json.load(f)
    assort = call(f"/client/trading/api/getTraderAssort/{tid}")["data"]
    found = []
    for offer in assort["items"]:
        if offer.get("slotId") != "hideout" or assort["loyal_level_items"].get(offer["_id"]) != 1:
            continue
        scheme = assort["barter_scheme"].get(offer["_id"], [[]])[0]
        if len(scheme) != 1 or scheme[0]["_tpl"] != ROUBLES:
            continue
        if any(i.get("parentId") == offer["_id"] for i in assort["items"]):
            continue
        props = templates.get(offer["_tpl"], {}).get("_props", {})
        if props.get("Width") == 1 and props.get("Height") == 1 and (offer.get("upd") or {}).get("BuyRestrictionMax") is None:
            found.append((scheme[0]["count"], offer))
    return [offer for _, offer in sorted(found, key=lambda x: x[0])], assort


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    args = parser.parse_args()

    print("== at home")
    call("/client/game/start")
    boot = call("/companions/bootstrap")
    story = boot.get("activeCompanionId")
    call("/companions/chat/history", {"companionId": story, "limit": 500})
    home = state()
    if not check("travel is on and the player starts at home", home.get("enabled") and home.get("home") and home.get("at") is None, json.dumps(home)):
        return 1
    check("home raids are Ground Zero and Streets, and their neighbours Interchange and the Lab",
          set(m.lower() for m in home["raidMaps"]) == {"sandbox", "sandbox_high", "tarkovstreets", "interchange", "laboratory", "laboratory_dark"}, str(home["raidMaps"]))
    baseline = locked_maps()
    check("at home the server locks no map (the client locks PMC raids)", "bigmap" not in baseline and "tarkovstreets" not in baseline, str(sorted(baseline)))
    off = disabled_traders()
    check("at home: Skier and Prapor are away, Therapist, Rhea and Fence are open",
          {SKIER, PRAPOR} <= off and not ({THERAPIST, RHEA, FENCE} & off), str(sorted(off)))
    ok, _, detail = move({"Action": "QuestAccept", "qid": FIELD_DRESSING, "type": "CONDITION"})
    check("Field Dressing accepted at home (a task to hand in away)", ok, detail)

    print("\n== a raid on Customs, extracted there")
    play("bigmap", "Survived")
    away = expect_at("customs", 1, "after the extract")
    check("Customs and its neighbours can be raided", set(m.lower() for m in away["raidMaps"]) == {"bigmap", "interchange", "factory4_day", "factory4_night", "rezervbase"},
          str(away["raidMaps"]))
    locked = locked_maps()
    check("the server's map list is as at home (the client locks PMC raids from raidMaps, which a road can change between raids)",
          locked == baseline, f"{sorted(locked)} vs {sorted(baseline)}")
    off = disabled_traders()
    check("Skier is open, Therapist and Rhea are not, Fence still is", SKIER not in off and {THERAPIST, RHEA, PRAPOR} <= off and FENCE not in off,
          str(sorted(off)))
    check("the hideout, stash, flea and Scav are home only", not any(away.get(k) for k in ("stash", "flea", "hideout", "scav")), json.dumps(away))
    notes = chat_notes(story)
    check("the raid's note is quiet: she hears about it at home", bool(notes) and notes[-1].get("quiet") is True,
          json.dumps(notes[-1] if notes else None)[:200])

    print("\n== a task hand-in away: only where the trader is (Rhea's at home), whatever the player carries")
    character = pmc()
    bandages = [i for i in character["Inventory"]["items"] if i["_tpl"] == ASEPTIC and where(character, i) == "stash"]
    if check("the new profile has aseptic bandages in its stash", len(bandages) >= 2, str(len(bandages))):
        ok, _, detail = move({"Action": "QuestHandover", "qid": FIELD_DRESSING, "conditionId": BANDAGE_CONDITION,
                              "items": [{"id": bandages[0]["_id"], "count": 1}]})
        character = pmc()
        check("a bandage in the stash can't be handed in to Rhea away", not ok and "handed in at home" in detail
              and any(i["_id"] == bandages[0]["_id"] for i in character["Inventory"]["items"]), detail[:160])
        pockets = next(i for i in character["Inventory"]["items"] if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
        ok, _, detail = move({"Action": "Move", "item": bandages[1]["_id"], "to": {"id": pockets["_id"], "container": "pocket2", "location": {"x": 0, "y": 0, "r": "Horizontal"}}})
        check("moved a bandage into the pockets", ok, detail)
        ok, _, detail = move({"Action": "QuestHandover", "qid": FIELD_DRESSING, "conditionId": BANDAGE_CONDITION,
                              "items": [{"id": bandages[1]["_id"], "count": 1}]})
        character = pmc()
        counter = (character.get("TaskConditionCounters") or {}).get(BANDAGE_CONDITION, {}).get("value")
        check("nor one the player carries: she's at home", not ok and "handed in at home" in detail and not counter
              and any(i["_id"] == bandages[1]["_id"] for i in character["Inventory"]["items"]), f"counter={counter} {detail[:120]}")

    print("\n== trading at Skier's from what the player carries")
    offers, assort = offers_1x1(SKIER)
    if not check("Skier sells one-cell items for roubles", bool(offers), f"{len(offers)} found"):
        return 1
    offer = offers[0]
    price = assort["barter_scheme"][offer["_id"]][0][0]["count"]
    character = pmc()
    in_stash = [i for i in character["Inventory"]["items"] if i["_tpl"] == ROUBLES and where(character, i) == "stash"]
    money = max(in_stash, key=stack, default=None)
    if not check("the new profile has roubles in its stash", money is not None and stack(money) >= price * 20, str(stack(money) if money else None)):
        return 1
    stash_money = sum(stack(i) for i in in_stash)

    def owned(character):
        return [i for i in character["Inventory"]["items"] if i["_tpl"] == offer["_tpl"]]

    before = len(owned(character))
    ok, warnings, detail = move({"Action": "TradingConfirm", "type": "buy_from_trader", "tid": SKIER, "item_id": offer["_id"], "count": 1,
                                 "scheme_id": 0, "scheme_items": [{"id": money["_id"], "count": price}]})
    character = pmc()
    check("with no money on the player, the stash's money can't pay", not ok and len(owned(character)) == before
          and sum(stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == ROUBLES and where(character, i) == "stash") == stash_money, detail)

    pockets = next(i for i in character["Inventory"]["items"] if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
    ok, _, detail = move({"Action": "Move", "item": money["_id"], "to": {"id": pockets["_id"], "container": "pocket1", "location": {"x": 0, "y": 0, "r": "Horizontal"}}})
    check("moved a stack of roubles into the pockets", ok, detail)
    carried_before = stack(money)
    too_many = carried_before // price + 1
    ok, _, detail = move({"Action": "TradingConfirm", "type": "buy_from_trader", "tid": SKIER, "item_id": offer["_id"], "count": too_many,
                          "scheme_id": 0, "scheme_items": [{"id": money["_id"], "count": too_many * price}]})
    character = pmc()
    check("more than the money carried covers is refused, and nothing is placed", not ok and "enough money" in detail and len(owned(character)) == before,
          detail[:160])

    bought, refused, in_stash_ever = 0, None, False
    for _ in range(40):
        ok, warnings, detail = move({"Action": "TradingConfirm", "type": "buy_from_trader", "tid": SKIER, "item_id": offer["_id"], "count": 1,
                                     "scheme_id": 0, "scheme_items": [{"id": money["_id"], "count": price}]})
        character = pmc()
        in_stash_ever |= any(where(character, i) == "stash" for i in owned(character))
        if not ok:
            refused = detail
            break
        bought += 1
    check("purchases land on the player", bought > 0 and not in_stash_ever and all(where(character, i) == "carried" for i in owned(character)),
          f"{bought} bought, {[where(character, i) for i in owned(character)]}")
    check("once there is no room, a purchase is refused", refused is not None and "room" in refused, str(refused)[:160])
    carried_money = next((stack(i) for i in character["Inventory"]["items"] if i["_id"] == money["_id"]), None)
    check("they were paid for from the pockets", carried_money == carried_before - bought * price, f"{carried_before} -> {carried_money}, {bought} x {price}")
    left_home = sum(stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == ROUBLES and where(character, i) == "stash")
    check("the stash's money wasn't touched", left_home == stash_money - carried_before, f"{stash_money - carried_before} -> {left_home}")

    item = owned(character)[0]
    ok, _, detail = move({"Action": "TradingConfirm", "type": "sell_to_trader", "tid": SKIER, "price": 777,
                          "items": [{"id": item["_id"], "count": 1, "scheme_id": 0}]})
    character = pmc()
    after_sale = next((stack(i) for i in character["Inventory"]["items"] if i["_id"] == money["_id"]), None)
    check("a sale pays into the money the player carries", ok and after_sale == carried_money + 777, f"{carried_money} -> {after_sale} {detail}")

    therapist = call(f"/client/trading/api/getTraderAssort/{THERAPIST}")["data"]
    t_offer = next(i for i in therapist["items"] if i.get("slotId") == "hideout" and therapist["loyal_level_items"].get(i["_id"]) == 1)
    ok, warnings, detail = move({"Action": "TradingConfirm", "type": "buy_from_trader", "tid": THERAPIST, "item_id": t_offer["_id"], "count": 1,
                                 "scheme_id": 0, "scheme_items": [{"id": money["_id"], "count": 1}]})
    check("Therapist, who is on Streets, refuses with the game's 'trader disabled'", not ok and any(str(w.get("code")) == "512" for w in warnings), detail[:160])

    print("\n== sending things home from Skier's")
    check("the travel state says Skier sends things home here, Fence doesn't", SKIER in (state().get("sendHome") or []) and FENCE not in (state().get("sendHome") or []),
          str(state().get("sendHome")))
    listed = call("/companions/travel/sendable", {"trader": SKIER})
    character = pmc()
    in_stash = {i["_id"] for i in character["Inventory"]["items"] if where(character, i) == "stash"}
    items = listed.get("items") or []
    check("Skier lists what the player carries in their bags, nothing from the stash, no money",
          listed.get("sends") and items and not any(i["id"] in in_stash for i in items) and not any(i["tpl"] == ROUBLES for i in items),
          json.dumps(listed)[:300])
    fence = call("/companions/travel/sendable", {"trader": FENCE})
    check("Fence doesn't send things home", fence.get("sends") is False and not fence.get("items"), json.dumps(fence)[:200])
    stash_item = next(iter(in_stash))
    refused = call("/companions/travel/sendhome", {"trader": SKIER, "items": [stash_item]})
    check("a stash item can't be sent", refused.get("ok") is False and refused.get("code") == "not_sendable", json.dumps(refused)[:200])
    refused = call("/companions/travel/sendhome", {"trader": FENCE, "items": [items[0]["id"]]})
    check("Fence refuses to send", refused.get("ok") is False and refused.get("code") == "no_send", json.dumps(refused)[:200])
    picked = items[:2]
    price = max(listed["minimum"], sum(i["price"] for i in picked))
    money_before = sum(stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == ROUBLES and where(character, i) == "carried")
    sent = call("/companions/travel/sendhome", {"trader": SKIER, "items": [i["id"] for i in picked]})
    character = pmc()
    money_after = sum(stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == ROUBLES and where(character, i) == "carried")
    gone = not any(i["_id"] in {p["id"] for p in picked} for i in character["Inventory"]["items"])
    deleted = {d["_id"] for d in ((sent.get("changes") or {}).get("items") or {}).get("del") or []}
    check("sending two items takes the BTR's price from the money carried", sent.get("ok") is not False and sent.get("paid") == price
          and money_after == money_before - price, f"price {price}, {money_before} -> {money_after} {json.dumps(sent)[:200]}")
    check("the items leave the player, and the response tells the client so", gone and {p["id"] for p in picked} <= deleted, str(deleted))
    mail = call("/client/mail/dialog/view", {"dialogId": SKIER, "limit": 50, "type": 2, "time": 0})
    messages = ((mail.get("data") or {}).get("messages") or [])
    attached = [m for m in messages if (m.get("items") or {}).get("data")]
    tpls = {i["_tpl"] for m in attached[-1:] for i in m["items"]["data"]} if attached else set()
    check("Skier's message carries them home", attached and {p["tpl"] for p in picked} <= tpls, f"{len(messages)} messages, last attached tpls {sorted(tpls)}")

    print("\n== no radio without the headsets (\"On the Net\")")
    check("the radio is shut", state().get("radio") is False, json.dumps(state())[:120])
    checkin = call("/companions/radio/checkin", {"companionId": story})
    check("a check-in is refused: she's at the hideout", checkin.get("ok") is False and checkin.get("code") == "away", json.dumps(checkin)[:160])
    sent = call("/companions/chat/send", {"companionId": story, "clientMessageId": secrets.token_hex(8), "text": "Rook, Bunker. Radio check."})
    check("a message is refused the same way (or there is no AI configured)", sent.get("ok") is False and sent.get("code") in ("away", "not_configured"),
          json.dumps(sent)[:160])

    print("\n== on to Interchange and home through Streets")
    started = story_clock()
    play("bigmap", "Transit", transit_to="Interchange")
    expect_at("interchange", 2, "after the transit")
    check("a raid started away doesn't wait for its time of day: 30 minutes and its 20", story_clock() - started == 50,
          f"moved {story_clock() - started} minutes")
    play("Interchange", "Survived")
    expect_at("interchange", 3, "after an extract at Interchange")
    play("Interchange", "Transit", transit_to="TarkovStreets")
    check("a transit onto a home map doesn't end the trip", len(companions_data()["travel"]["legs"]) == 4, str(companions_data()["travel"]))
    play("TarkovStreets", "Survived")
    expect_at(None, 0, "after the extract on Streets")
    off = disabled_traders()
    check("home again: Therapist and Rhea open, Skier away", {THERAPIST, RHEA}.isdisjoint(off) and SKIER in off, str(sorted(off)))
    notes = chat_notes(story)[-5:]
    check("five notes, the four raids away quiet and the homecoming not",
          len(notes) == 5 and all(n.get("quiet") for n in notes[:4]) and not notes[4].get("quiet"), str([n.get("quiet") for n in notes]))
    data = companions_data()
    last = data["raids"][-1]
    check("the homecoming raid knows the trip's maps", last.get("tripMaps") == ["Customs", "Customs", "Interchange", "Interchange"], str(last.get("tripMaps")))
    presence = next(iter(data["presence"].values()))
    check("her presence holds the whole trip for a debrief", len(presence.get("trip") or []) == 5, str(presence.get("trip")))
    if call("/companions/presence/state", {"companionId": ""}).get("state") == "resting":
        call("/companions/presence/wake", {"companionId": ""})
    now = call("/companions/presence/state", {"companionId": ""})
    check("a trip of several raids can be told in a debrief", now.get("debriefable") is True, json.dumps({k: now.get(k) for k in ("debriefable", "held", "state")}))
    told = call("/companions/presence/debrief", {"companionId": ""})
    lines = ((told.get("message") or {}).get("text") or "").split("\n")
    check("the debrief tells each raid", sum(1 for line in lines if line.endswith("how it went")) == 5, " | ".join(lines))

    home_send = call("/companions/travel/sendable", {"trader": SKIER})
    check("at home nothing is sent home", home_send.get("sends") is False, json.dumps(home_send)[:200])

    print("\n== a death away")
    play("bigmap", "Survived")
    expect_at("customs", 1, "out to Customs again")
    play("rezervbase", "Survived")
    reserve = expect_at("reserve", 2, "on to Reserve, a neighbour of Customs, and extracted there")
    check("Reserve and its neighbours can be raided", set(m.lower() for m in reserve["raidMaps"]) == {"rezervbase", "bigmap", "woods", "lighthouse"},
          str(reserve["raidMaps"]))
    play("rezervbase", "Killed")
    expect_at(None, 0, "after dying on Reserve")
    notes = chat_notes(story)
    last = companions_data()["raids"][-1]
    check("the note says where they came to (Therapist's clinic, she's still hurt) and isn't quiet",
          bool(notes) and notes[-1]["text"].endswith("You came to in Therapist's clinic on the Streets.") and notes[-1].get("quiet") is None,
          json.dumps(notes[-1] if notes else None)[:200])
    check("her side of it says where they came to", "Therapist's clinic" in (last.get("woke") or ""), str(last.get("woke")))
    play("TarkovStreets", "Killed")
    notes = chat_notes(story)
    check("a death at home wakes nobody anywhere", bool(notes) and "came to" not in notes[-1]["text"] and companions_data()["raids"][-1].get("woke") is None,
          notes[-1]["text"] if notes else "")

    print("\n== a Scav run from home")
    play("Woods", "Survived", side="Savage")
    expect_at(None, 0, "after a Scav run on Woods")

    print("\n== out of the Lab")
    play("laboratory", "Survived")
    expect_at(None, 0, "after the Lab straight from home (a neighbour) and out into the city")
    play("factory4_day", "Survived")
    expect_at("factory", 1, "after an extract at Factory")
    play("laboratory", "Survived")
    expect_at(None, 0, "after an extract out of the Lab (into the city)")

    print("\n== the save's trader switches")
    data = companions_data()
    off = disabled_traders()
    check("every trader the mod switched off is on its list, and nothing else", set(data["travel"]["disabled"]) == off, f"{sorted(off)} vs {sorted(data['travel']['disabled'])}")

    print(f"\n{'All passed.' if failures == 0 else f'{failures} check(s) failed.'}")
    return 0 if failures == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
