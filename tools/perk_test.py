#!/usr/bin/env python3
"""Plays the road perks (road.json "perks"), the taxi and scouting through the server's real routes.

    python3 tools/perk_test.py --session <profileId> --server-dir <test server> [--base https://127.0.0.1:6970] [--none]

Two ways to run it, each on a fresh profile from tools/new_profile.py:
- with, in the test server's config.json (and no debugRoadEncounter),
      "debugRoadPerks": "gym,rations-3,canteens-3,fence-friend,rook-on-the-net,scouting,taxi,taxi-home,orders-1,tasks",
      "debugOrderSeconds": 3, "debugPlainRoads": true
  every perk counts but the higher order levels. Checks the cheaper road, scouting (what it shows is what
  the road then holds), the taxi from home paid from the stash (her clock moved by the ride's minutes, the
  debrief line), the taxi home from away paid from what is carried, and an order from Prapor while home
  (paid from the stash with the fifth on top, nothing at once, his message with it once it is due,
  refused away), and the traders away open at home for tasks only (Prapor switched on, his task taken,
  buying, a hand-in and insurance with him refused; nothing tasks-only away).
- with --none, "debugPlainRoads": true and no debugRoadPerks: a fresh save has earned nothing, so the road costs the full price,
  nothing is scouted, no taxi goes anywhere and no order can be placed.
"""
import argparse
import json
import pathlib
import sys
import time

import travel_test as t
from road_test import bars, carried_money, check_clock, clock, raid, road

check = t.check


def stash_money(character=None):
    character = character or t.pmc()
    return sum(t.stack(i) for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "stash")


def walk_through(state):
    """Answers a road's card until it is over: every time the first choice that neither pays nor rides."""
    for _ in range(10):
        card = state.get("road") or {}
        if card.get("over"):
            return state
        free = [c for c in card.get("choices") or [] if not c.get("pay") and not c.get("ride")]
        if not free:
            return state
        state = road("choose", {"index": free[0]["index"]})
    return state


def none(rules):
    first = road()
    check("nothing earned on a fresh save", not any(p["earned"] for p in first.get("perks") or []), json.dumps(first.get("perks"))[:300])
    check("every perk not in a group is listed, with what it needs",
          all(p.get("needs") for p in first["perks"]) and {"gym", "scouting", "taxi", "taxi-home"} <= {p["id"] for p in first["perks"]},
          str([p["id"] for p in first["perks"]]))
    check("of a group only the first level is listed", "rations-1" in {p["id"] for p in first["perks"]}
          and "rations-2" not in {p["id"] for p in first["perks"]})
    check("the taxi needs the Scav case or Fence", "Scav case" in next(p for p in first["perks"] if p["id"] == "taxi")["needs"]
          and "Fence standing" in next(p for p in first["perks"] if p["id"] == "taxi")["needs"], json.dumps(first["perks"])[:400])
    check("the road costs its full price", first["cost"] == rules["cost"], str(first["cost"]))
    check("nothing is scouted", all(d.get("scouted") is None for d in first["destinations"]), str(first["destinations"]))
    check("no taxi goes anywhere", first.get("taxis") == [], str(first.get("taxis")))
    refused = road("setout", {"to": "customs", "taxi": True})
    check("a taxi is refused", refused.get("ok") is False and refused.get("code") == "taxi_where", json.dumps(refused)[:200])
    shut = order("catalogue")
    check("orders are shut without an intelligence center", not shut.get("open") and "intelligence center" in (shut.get("reason") or "")
          and t.state().get("orders") is False, json.dumps(shut)[:200])
    placed = order("place", {"trader": PRAPOR, "offer": "x", "count": 1})
    check("an order is refused", placed.get("code") == "no_orders", json.dumps(placed)[:200])
    tasks_at_home(False)


PRAPOR = "54cb50c76803fa8b248b4571"
DEBUT = "5936d90786f7742b1420ba5b"


def tasks_at_home(expect):
    """The "tasks" perk: at home the traders away are switched on for their tasks only."""
    state = t.state()
    prapor = t.pmc()["TradersInfo"][PRAPOR]
    if not expect:
        check("without the perk no trader is open for tasks only", not state.get("tasksOnly"), str(state.get("tasksOnly")))
        check("and Prapor stays switched off at home", prapor.get("disabled") is True and PRAPOR in state.get("closedTraders", []), str(prapor.get("disabled")))
        return
    check("at home the traders away are open for tasks only", {PRAPOR, t.SKIER} <= set(state.get("tasksOnly") or [])
          and not {t.FENCE, t.RHEA, t.THERAPIST} & set(state.get("tasksOnly") or []), str(state.get("tasksOnly")))
    check("so Prapor is switched on in the save and listed open", prapor.get("disabled") is False and PRAPOR in state.get("traders", [])
          and PRAPOR not in state.get("closedTraders", []), f"disabled={prapor.get('disabled')}")
    ok, _, detail = t.move({"Action": "QuestAccept", "qid": DEBUT, "type": "PickUp"})
    check("one of Prapor's tasks can be taken from home", ok, detail)
    character = t.pmc()
    money = next(i for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "stash")
    thing = next(i for i in character["Inventory"]["items"] if i["_tpl"] != t.ROUBLES and t.where(character, i) == "stash"
                 and i.get("parentId") == character["Inventory"]["stash"])
    offer = next(o for o in order("catalogue", {"trader": PRAPOR})["offers"] if o["currency"] == "RUB")
    ok, _, detail = t.move({"Action": "TradingConfirm", "type": "buy_from_trader", "tid": PRAPOR, "item_id": offer["offer"], "count": 1,
                            "scheme_id": 0, "scheme_items": [{"id": money["_id"], "count": offer["price"]}]})
    check("buying from him at home is refused", not ok and "isn't here" in detail, detail)
    ok, _, detail = t.move({"Action": "QuestHandover", "qid": DEBUT, "conditionId": "5936d90786f7742b1420ba5c", "items": [{"id": thing["_id"], "count": 1}]})
    check("a hand-in for him at home is refused, naming where he is", not ok and "Reserve" in detail, detail)
    ok, _, detail = t.move({"Action": "Insure", "tid": PRAPOR, "items": [thing["_id"]]})
    check("insuring with him at home is refused", not ok and "isn't here" in detail, detail)


def order(path, body=None):
    return t.call(f"/companions/order/{path}", body or {})


def prapor_messages():
    mail = t.call("/client/mail/dialog/view", {"dialogId": PRAPOR, "limit": 50, "type": 2, "time": 0})
    return [m for m in ((mail.get("data") or {}).get("messages") or []) if (m.get("items") or {}).get("data")]


def orders_at_home():
    """An order from Prapor, from home."""
    check("the travel state says orders are open", t.state().get("orders") is True, json.dumps(t.state())[:200])
    first = order("catalogue")
    traders = {x["id"]: x for x in first.get("traders") or []}
    check("orders are open at home", first.get("open"), json.dumps(first)[:200])
    check("traders away take orders; not Fence, Rhea or Therapist (at home)", t.PRAPOR in traders and t.SKIER in traders
          and not {t.FENCE, t.RHEA, t.THERAPIST} & set(traders), str({k: v["name"] for k, v in traders.items()}))
    check("orders cost a fifth on top (and take the debug wait)", first.get("minutes") == 1 and first.get("markup") == 20, f"{first.get('minutes')} min, {first.get('markup')}%")
    catalogue = order("catalogue", {"trader": PRAPOR})
    offers = [o for o in catalogue.get("offers") or [] if o["currency"] == "RUB" and (o.get("left") is None or o["left"] >= 2)]
    check("Prapor's offers are listed in roubles", catalogue.get("trader") == PRAPOR and offers, f"{len(catalogue.get('offers') or [])} offers")
    if not offers:
        return
    offer = min(offers, key=lambda o: o["price"])
    before = stash_money() + carried_money()
    messages = len(prapor_messages())
    placed = order("place", {"trader": PRAPOR, "offer": offer["offer"], "count": 2})
    check("the order is placed", placed.get("ok") is not False and placed.get("notice"), json.dumps(placed)[:300])
    paid = before - (stash_money() + carried_money())
    check(f"paid twice the price with the markup ({offer['price']} each, about)", abs(paid - 2 * offer["price"]) <= 2, f"paid {paid}")
    check("the response hands the client the money taken", ((placed.get("changes") or {}).get("items") or {}).get("change")
          or ((placed.get("changes") or {}).get("items") or {}).get("del"), json.dumps(placed.get("changes"))[:200])
    check("it is on its way", [p["name"] for p in placed.get("pending") or []] == [f"{offer['name']} ×2"], str(placed.get("pending")))
    check("nothing has come in yet", len(prapor_messages()) == messages)
    time.sleep(4)
    state = t.state()
    came = prapor_messages()
    tpls = [i["_tpl"] for m in came[-1:] for i in m["items"]["data"]]
    check("once it is due, Prapor's message brings it", len(came) == messages + 1 and offer["tpl"] in tpls, f"{len(came)} messages, {tpls}")
    check("and it is off the list", order("catalogue").get("pending") == [], str(state)[:100])
    bad = order("place", {"trader": t.FENCE, "offer": offer["offer"], "count": 1})
    check("Fence takes no orders", bad.get("code") == "not_orderable", json.dumps(bad)[:200])


def all_perks(rules):
    tasks_at_home(True)
    orders_at_home()
    first = road()
    perks = {p["id"]: p for p in first.get("perks") or []}
    check("every perk counts but the next level of orders", all(p["earned"] == (p["id"] != "orders-2") for p in perks.values()),
          str([(p["id"], p["earned"]) for p in perks.values()]))
    check("of a group only the top level is listed", "rations-3" in perks and "rations-1" not in perks, str(list(perks)))
    energy = rules["cost"]["energy"] - 5 - 8
    hydration = rules["cost"]["hydration"] - 8
    check(f"the road costs {energy} energy and {hydration} hydration", first["cost"] == {"energy": energy, "hydration": hydration}, str(first["cost"]))
    check("every destination is scouted", all(d.get("scouted") for d in first["destinations"]), str(first["destinations"]))

    taxis = {x["place"]["key"]: x for x in first.get("taxis") or []}
    check("from home a taxi goes to every place the road reaches, not the Lab",
          {"interchange", "customs", "factory", "reserve", "woods", "lighthouse", "shoreline"} == set(taxis), str(list(taxis)))
    taxi = rules["taxi"]
    check("the fare grows with the roads it covers",
          taxis["interchange"]["price"] == taxi["price"] + taxi["pricePerRoad"] and taxis["interchange"]["roads"] == 1
          and taxis["customs"]["price"] == taxi["price"] + 2 * taxi["pricePerRoad"] and taxis["shoreline"]["roads"] == 5, json.dumps(taxis)[:500])
    check("at home the taxi counts the stash's money", first["taxiMoney"] == stash_money() + carried_money(), f"{first['taxiMoney']}")

    # A raid home, fed: then the taxi from home to Customs, paid from the stash
    raid("TarkovStreets", 100, 100)
    before_stash, before_carried = stash_money(), carried_money()
    start = clock()
    energy0, hydration0 = bars()
    out = road("setout", {"to": "customs", "taxi": True})
    card = out.get("road") or {}
    check("the taxi sets out", out.get("ok") is not False and card.get("kind") == "taxi", json.dumps(out)[:300])
    check("the taxi's card has nothing to answer, and names where it goes",
          card.get("over") and not card.get("choices") and "Customs" in card.get("text", ""), json.dumps(card)[:300])
    fare = taxis["customs"]["price"]
    check(f"the fare ({fare}) came out of the stash, not the pockets",
          stash_money() == before_stash - fare and carried_money() == before_carried, f"stash {before_stash}->{stash_money()}, carried {before_carried}->{carried_money()}")
    energy1, hydration1 = bars()
    check("the ride took the taxi's energy and hydration",
          (energy0 - energy1, hydration0 - hydration1) == (taxi["cost"]["energy"], taxi["cost"]["hydration"]), f"{energy0}->{energy1}, {hydration0}->{hydration1}")
    arrived = road("finish")
    check("arrived at Customs", (arrived.get("arrived") or {}).get("key") == "customs" and t.state().get("at") == "customs", json.dumps(arrived)[:300])
    check_clock(start, taxi["minutes"] + 2 * taxi["minutesPerRoad"], "the ride")
    away = t.state()
    check("away nothing is open for tasks only, and Prapor is shut", not away.get("tasksOnly") and PRAPOR in away.get("closedTraders", []), str(away.get("tasksOnly")))

    # Scouting: what it shows is what the road holds
    here = road()
    scouted = {d["key"]: d["scouted"] for d in here["destinations"]}
    check("at Customs every road is scouted", set(scouted) == {"interchange", "factory", "reserve"} and all(scouted.values()), str(scouted))
    walk = road("setout", {"to": "interchange"})
    kind = (walk.get("road") or {}).get("kind")
    check("the road to Interchange holds what was scouted", kind == scouted["interchange"], f"scouted {scouted['interchange']}, got {kind}")
    walk = walk_through(walk)
    road("finish")
    check("at Interchange", t.state().get("at") == "interchange")
    again = road()
    check("after a road the scouting is new (the roads walked count)", all(d.get("scouted") for d in again["destinations"]), str(again["destinations"]))

    away_order = order("place", {"trader": PRAPOR, "offer": "x", "count": 1})
    check("orders aren't placed away from home", away_order.get("code") == "no_orders" and t.state().get("orders") is False, json.dumps(away_order)[:200])

    # Away: only the taxi home, paid from what is carried
    away = road()
    check("away a taxi goes home only", [x["place"]["key"] for x in away.get("taxis") or []] == ["home"], str(away.get("taxis")))
    home_fare = away["taxis"][0]["price"]
    check("the taxi home from Interchange covers one road", away["taxis"][0]["roads"] == 1, str(away["taxis"]))
    check("away the taxi counts only carried money", away["taxiMoney"] == carried_money(), f"{away['taxiMoney']} vs {carried_money()}")
    if carried_money() < home_fare:
        poor = road("setout", {"to": "home", "taxi": True})
        check("without the fare on you the taxi home is refused", poor.get("code") == "not_enough_money", json.dumps(poor)[:200])
    else:
        before_stash = stash_money()
        home = road("setout", {"to": "home", "taxi": True})
        check("the taxi home sets out", (home.get("road") or {}).get("kind") == "taxi", json.dumps(home)[:300])
        check("paid from the pockets, the stash untouched", stash_money() == before_stash)
        done = road("finish")
        check("home by taxi", (done.get("arrived") or {}).get("home") and t.state().get("at") is None, json.dumps(done)[:300])
        debrief = t.call("/companions/presence/state", {"companionId": ""})
        # The ride can land in her sleeping hours, and she isn't debriefed asleep
        check("the trip home can be told (or she is asleep)", debrief.get("debriefable") or debrief.get("state") == "resting", json.dumps(debrief)[:300])


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--none", action="store_true", help="no perks forced: a fresh save has earned none")
    t.args = parser.parse_args()
    with open(pathlib.Path(__file__).resolve().parent.parent / "Server" / "Characters" / "rhea" / "road.json", encoding="utf-8") as f:
        rules = json.load(f)
    rules.setdefault("cost", {"energy": 25, "hydration": 25})

    t.call("/client/game/start")
    story = t.call("/companions/bootstrap").get("activeCompanionId")
    t.call("/companions/chat/history", {"companionId": story, "limit": 500})

    # A stack of roubles into the pockets (paying away), the rest stays in the stash (paying at home)
    character = t.pmc()
    money = min((i for i in character["Inventory"]["items"] if i["_tpl"] == t.ROUBLES and t.where(character, i) == "stash"), key=t.stack)
    pockets = next(i for i in character["Inventory"]["items"] if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
    ok, _, detail = t.move({"Action": "Move", "item": money["_id"], "to": {"id": pockets["_id"], "container": "pocket1", "location": {"x": 0, "y": 0, "r": "Horizontal"}}})
    check("moved a stack of roubles into the pockets", ok, detail)

    if t.args.none:
        none(rules)
    else:
        all_perks(rules)
    print(f"\n{'FAILED: ' + str(t.failures) if t.failures else 'All passed.'}")
    return 1 if t.failures else 0


if __name__ == "__main__":
    sys.exit(main())
