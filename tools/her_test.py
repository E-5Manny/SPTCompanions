#!/usr/bin/env python3
"""The road encounters that only happen with Rhea, and the choices only she brings on the others (travel on).

    python3 tools/her_test.py --session <profileId> --server-dir <test server folder> [--base https://127.0.0.1:6970]
    python3 tools/her_test.py ... --rolls 60

Every choice of every such encounter in road.json is walked once: the card's text, her line for the save's
relationship stage, money and gifts, the end of the road. ONLY on a TEST server, on a save where she is out with
the player already (asked along and away from home, or it asks her itself) and her kit is ready; a save late in her
story shows the lines of its stage. It wants in the mod's config.json:
    "debugUnlockRuns": true, "enableTravel": true, "debugPlainRoads": true, "debugRoadEncounter": "<printed by --order>"
--rolls walks that many roads as they come (no "debugRoadEncounter"): what turns up, and nothing "once" twice.
"""
import argparse
import collections
import json
import pathlib
import sys

import road_test as r
import travel_test as t

REPO = pathlib.Path(__file__).resolve().parent.parent
RULES = json.loads((REPO / "Server/Characters/rhea/road.json").read_text(encoding="utf-8"))
HERS = {"together": True}
check, call, road = t.check, t.call, r.road


def steps():
    """(encounter, index of the choice, "pass" / "fail" / None), the camp ones last."""
    found = []
    for encounter in RULES["encounters"]:
        whole = (encounter.get("needs") or {}).get("together") is True
        for i, choice in enumerate(encounter["nodes"][encounter["start"]].get("choices") or []):
            if whole or choice.get("needs") == HERS:
                found += [(encounter, i, end) for end in (("pass", "fail") if choice.get("chance") else (None,))]
    return sorted(found, key=lambda s: bool(s[0].get("camp")))


def order():
    return ",".join(e["id"] + (f":{end}" if end else "") for e, _, end in steps())


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session")
    parser.add_argument("--server-dir")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--order", action="store_true", help="print the debugRoadEncounter value and stop")
    parser.add_argument("--rolls", type=int, default=0)
    t.args = args = parser.parse_args()
    if args.order:
        return print(order())

    call("/client/game/start")
    companion = call("/companions/bootstrap")
    companion = next(c for c in companion["companions"] if c["id"] == companion["activeCompanionId"])
    stage = call("/companions/get", {"companionId": companion["id"]})["companion"].get("storyStage", 0)
    if not t.state().get("together") and not t.state().get("at"):
        call("/companions/runs/start", {"companionId": companion["id"], "type": "along"})
    print(f"== {companion['name']}, stage {stage}; the player is at {t.state().get('at') or 'home'}")
    maps = {"customs": "bigmap", "interchange": "Interchange"}

    def fed():
        """A raid where the player is: fed, unhurt, money in the pockets."""
        at = t.state().get("at")
        if at not in maps:
            call_to = road("setout", {"to": "interchange"})
            if call_to.get("ok") is False:
                sys.exit(f"The save should start at home, Customs or Interchange: {json.dumps(call_to)[:200]}")
            while not road().get("road", {}).get("over"):
                road("choose", {"index": 0})
            road("finish")
            at = t.state().get("at")
        r.raid(maps[at], 100, 100)
        return "interchange" if at == "customs" else "customs"

    character = t.pmc()
    items = character["Inventory"]["items"]
    if r.carried_money() < 100000:
        money = max((i for i in items if i["_tpl"] == t.ROUBLES and t.where(character, i) == "stash"), key=t.stack)
        pockets = next(i for i in items if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
        used = {i.get("slotId") for i in items if i.get("parentId") == pockets["_id"]}
        slot = next(f"pocket{n}" for n in range(1, 5) if f"pocket{n}" not in used)
        ok, _, detail = t.move({"Action": "Move", "item": money["_id"], "to": {"id": pockets["_id"], "container": slot, "location": {"x": 0, "y": 0, "r": "Horizontal"}}})
        check("money in the pockets", ok, detail)

    if args.rolls:
        seen = collections.Counter()
        for _ in range(args.rolls):
            to = fed()
            now = road("setout", {"to": to})
            if now.get("ok") is False:
                check("set out", False, json.dumps(now)[:200])
                break
            trip = t.companions_data()["travel"]["road"]
            seen[trip.get("encounter") or "quiet"] += 1
            for _ in range(6):
                card = now.get("road") or {}
                if card.get("over"):
                    break
                free = [c for c in card.get("choices") or [] if c.get("affordable", True) and "Turn back" not in c["text"] and "Crawl back" not in c["text"] and not c.get("ride")]
                now = road("choose", {"index": free[-1]["index"]}) if free else road("choose", {"index": card["choices"][-1]["index"]})
            road("finish")
        ids = {e["id"]: e for e in RULES["encounters"]}
        for name, count in seen.most_common():
            print(f"  {count:3}  {name}{'  (once)' if ids.get(name, {}).get('once') else ''}")
        once = {n: c for n, c in seen.items() if ids.get(n, {}).get("once")}
        check("something of hers turned up", any((ids.get(n, {}).get("needs") or {}).get("together") for n in seen))
        check("nothing that happens once happened twice", all(c == 1 for c in once.values()), str(once))
        check("and each is remembered", set(once) <= set(t.companions_data()["travel"].get("met") or []))
    else:
        for encounter, index, end in steps():
            first = encounter["nodes"][encounter["start"]]
            choice = first["choices"][index]
            print(f"\n== {encounter['title']}: {choice['text']}{f' ({end})' if end else ''}")
            to = fed()
            if encounter.get("camp"):
                now = road("sleep", {"kind": "camp", "watch": "you"})
                to = None
            else:
                now = road("setout", {"to": to})
            card = now.get("road") or {}
            check("the card", card.get("text") == first["text"], json.dumps(now)[:400])
            offered = next((c for c in card.get("choices") or [] if c["index"] == index), None)
            check("the choice is offered", offered and offered["text"] == choice["text"], json.dumps(card.get("choices"))[:300])
            before = r.carried_money()
            now = road("choose", {"index": index})
            card = now.get("road") or {}
            node = encounter["nodes"][choice["fail"] if end == "fail" else choice["next"]]
            check("where it leads", card.get("text") == node["text"], json.dumps(now)[:400])
            fits = [line for line in node.get("her") or [] if line.get("stage", 0) <= stage]
            hers = max(fits, key=lambda line: line.get("stage", 0))["text"] if fits else None
            if hers and to:
                hers = hers.replace("{{to}}", to.capitalize())
            check("her line for the stage", card.get("her") == hers, f"{card.get('her')!r} instead of {hers!r}")
            if choice.get("pay"):
                check(f"paid {choice['pay']}", before - r.carried_money() == choice["pay"], f"{before} -> {r.carried_money()}")
            if node.get("give"):
                check("something is given", bool(r.results(now)), json.dumps(card)[:300])
            if node.get("choices"):
                left = next(c for c in node["choices"] if not c.get("pay") and not c.get("turnBack"))
                now = road("choose", {"index": node["choices"].index(left)})
            check("then it is over", (now.get("road") or {}).get("over") is True, json.dumps(now)[:300])
            done = road("finish")
            check("the road goes on", done.get("ok") is not False and not done.get("road"), json.dumps(done)[:300])
            travel = t.companions_data()["travel"]
            if encounter.get("once"):
                check("remembered as had", encounter["id"] in travel.get("met", []), str(travel.get("met")))
            told = (travel.get("roads") or [{}])[-1].get("told", "")
            check("told to her", bool(told) and "{{to}}" not in told, told)
            print(f"  told: {told}")

    print(f"\n{'ALL PASSED' if t.failures == 0 else f'{t.failures} FAILED'}")
    return 1 if t.failures else 0


if __name__ == "__main__":
    sys.exit(main())
