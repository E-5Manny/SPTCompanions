#!/usr/bin/env python3
"""Taking her along with travel on: asked at home, she sets out on the road with the player and comes
on the next raid away; after it she is at the hideout again and can't be asked away.

    python3 tools/along_road_test.py --session <profileId> --server-dir <test server folder> [--base https://127.0.0.1:6970]

ONLY use a throwaway test profile (tools/new_profile.py) on a TEST server, set up as for
tools/along_test.py, but with travel on and plain, quiet roads in the mod's config.json:
    "debugUnlockRuns": true, "enableTravel": true, "debugPlainRoads": true, "debugRoadEncounter": "quiet"
"""
import argparse
import json
import pathlib
import sys

import along_test as t
from along_test import call, check, pmc, under, MEDKIT, MEDICAL, WEAPON, VEST, BACKPACK


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    t.args = args = parser.parse_args()

    server = pathlib.Path(args.server_dir)
    templates = json.loads((server / "SPT_Data/database/templates/items.json").read_text(encoding="utf-8"))
    config = json.loads((server / "user/mods/e4manny-rhea-companion/config.json").read_text(encoding="utf-8"))
    if not config.get("debugUnlockRuns") or not config.get("enableTravel", True) or config.get("debugRoadEncounter") != "quiet":
        sys.exit("Set the config keys in --help in the test server's config.json first.")
    away_line = json.loads((pathlib.Path(__file__).resolve().parent.parent / "Server/Characters/rhea/runs.json")
                           .read_text(encoding="utf-8"))["along"]["away"]

    def kind(tpl, parent):
        while tpl in templates:
            if tpl == parent:
                return True
            tpl = templates[tpl]["_parent"]
        return False

    call("/client/game/start")
    companion = call("/companions/bootstrap")["companions"][0]["id"]
    state = lambda: call("/companions/runs/state", {"companionId": companion})

    # Her kit: a gun, a rig, a backpack with a med kit, as in along_test
    inventory = pmc()["Inventory"]
    stand = inventory["hideoutAreaStashes"].get("9401")
    equipment = next(i["_id"] for i in inventory["items"] if i.get("parentId") == stand and i.get("slotId") == "Stand1")
    stash = [i for i in inventory["items"] if i.get("parentId") == inventory["stash"]]
    pick = lambda parent: next((i for i in stash if kind(i["_tpl"], parent)), None)
    gun, rig, backpack, med = pick(WEAPON), pick(VEST), pick(BACKPACK), pick(MEDKIT) or pick(MEDICAL)
    pistol = templates[gun["_tpl"]]["_props"].get("weapUseType") == "secondary"
    moved = call("/client/game/profile/items/moving", {"data": [
        {"Action": "Move", "item": gun["_id"], "to": {"id": equipment, "container": "Holster" if pistol else "FirstPrimaryWeapon"}},
        {"Action": "Move", "item": rig["_id"], "to": {"id": equipment, "container": "TacticalVest"}},
        {"Action": "Move", "item": backpack["_id"], "to": {"id": equipment, "container": "Backpack"}},
        {"Action": "Move", "item": med["_id"], "to": {"id": backpack["_id"], "container": "main",
                                                      "location": {"x": 0, "y": 0, "r": "Horizontal", "isSearched": True}}},
    ], "tm": 2, "reload": 0})
    check("her kit is set", moved.get("err") == 0 and not moved["data"].get("warnings"))

    print("== asked at home, then a road")
    asked = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("asked along at home", asked.get("pending") == "along", asked.get("said") or "")
    out = call("/companions/road/setout", {"to": "interchange"})
    check("set out for Interchange", (out.get("road") or {}).get("to", {}).get("key") == "interchange", json.dumps(out)[:200])
    page = state()
    check("on the road she is still asked, and with you", page.get("pending") == "along" and (page.get("along") or {}).get("open"),
          json.dumps(page.get("along")))
    done = call("/companions/road/finish")
    check("arrived at Interchange", (done.get("arrived") or {}).get("key") == "interchange", json.dumps(done)[:200])

    print("== the raid at Interchange")
    server_id = t.start_raid("interchange")
    got = call("/companions/along/profile", {"location": "interchange", "scav": False})
    check("she comes on the raid away", got.get("along") and got.get("profile"), got.get("reason") or "")
    bot = got.get("profile") or {}
    items = bot.get("Inventory", {}).get("items", [])
    eq = bot.get("Inventory", {}).get("equipment")
    report = [i for i in items if i["_id"] == eq] + under(items, eq)
    call("/companions/along/report", {"botId": got.get("botId"), "outcome": "out", "items": report, "limbs": [], "kills": 0})
    check("raid end accepted (an extract at Interchange)", t.end_raid(server_id))

    page = state()
    view = page.get("along") or {}
    check("after it she is home, no longer asked", page.get("pending") is None and (page.get("last") or {}).get("type") == "along",
          f"{page.get('pending')} {(page.get('last') or {}).get('type')}")
    check("and away she can't be asked: she is at the hideout", not view.get("open") and "hideout" in (view.get("reason") or ""),
          json.dumps(view))
    again = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("asked away she answers her away line", again.get("said") == away_line and again.get("pending") is None, again.get("said") or "")
    refused = call("/companions/along/profile", {"location": "interchange", "scav": False})
    check("and the next raid away doesn't take her", not refused.get("along"))

    print(f"\n{'ALL PASSED' if t.failures == 0 else f'{t.failures} FAILED'}")
    sys.exit(1 if t.failures else 0)


if __name__ == "__main__":
    main()
