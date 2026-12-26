#!/usr/bin/env python3
"""Traders a save has shut, while the mod's list says it shut none, open again (travel on; ONLY on a TEST server).

    python3 tools/stuck_traders_test.py --session <profileId> --server-dir <test server> --break
    (restart the test server)
    python3 tools/stuck_traders_test.py --session <profileId> --server-dir <test server> [--travel-off]

--break is run with the server STOPPED: it leaves the save as a server closed too early does. Then every trader
who should be open here must be open in the save itself, and still be after an answer from the game's own routes.
"""
import argparse
import json
import pathlib
import sys

import travel_test as t


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--break", dest="spoil", action="store_true")
    parser.add_argument("--travel-off", action="store_true")
    t.args = args = parser.parse_args()
    folder = pathlib.Path(args.server_dir) / "user/profiles"
    rules = json.loads((pathlib.Path(__file__).resolve().parent.parent / "Server/Characters/rhea/travel.json").read_text(encoding="utf-8"))
    placed = {k for k, v in rules["traders"].items() if v != "post"}
    if args.spoil:
        save, ours = folder / f"{args.session}.json", folder / "companions" / args.session / "companions.json"
        data, story = json.loads(save.read_text(encoding="utf-8")), json.loads(ours.read_text(encoding="utf-8"))
        for tid, info in data["characters"]["pmc"]["TradersInfo"].items():
            if tid in placed:
                info["disabled"] = True
        story["travel"]["disabled"] = [i for i in story["travel"]["disabled"] if i not in placed]
        save.write_text(json.dumps(data), encoding="utf-8")
        ours.write_text(json.dumps(story), encoding="utf-8")
        print(f"{len(placed)} traders shut in the save, none of them on the mod's list")
        return 0

    t.call("/client/game/start")
    state = t.state()
    should = placed if args.travel_off else set(state["traders"]) & placed
    t.check("some traders should be open here", bool(should), str(len(should)))
    t.check("they are open in the save", not should & t.disabled_traders(), str(sorted(should & t.disabled_traders())))
    item = next(i for i in t.pmc()["Inventory"]["items"] if t.where(t.pmc(), i) == "stash")
    answer = t.call("/client/game/profile/items/moving", {"data": [{"Action": "Fold", "item": item["_id"], "value": False}], "tm": 2, "reload": 0})
    changes = next(iter((answer.get("data") or {}).get("profileChanges", {}).values()), {}).get("traderRelations") or {}
    t.check("an answer about items carries the traders", bool(changes), json.dumps(answer)[:200])
    t.check("and doesn't shut them again", not [i for i in should if (changes.get(i) or {}).get("disabled")], str([i for i in should if (changes.get(i) or {}).get("disabled")]))
    if not args.travel_off:
        closed = set(state["closedTraders"]) & placed
        t.check("the others are shut and on the mod's list", closed <= t.disabled_traders() and closed <= set(t.companions_data()["travel"]["disabled"]))
    print("\nALL PASSED" if t.failures == 0 else f"\n{t.failures} FAILED")
    return 1 if t.failures else 0


if __name__ == "__main__":
    sys.exit(main())
