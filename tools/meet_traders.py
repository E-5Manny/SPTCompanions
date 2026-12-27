#!/usr/bin/env python3
"""Unlocks traders on a test character, as the game's story does one by one. TEST server only, and stopped.

    python3 tools/meet_traders.py --server-dir <stopped test server> --session <profileId> [--only tutorial]

In SPT 5.0 a new character knows only Fence; the tutorial adds Therapist and Ragman, and the story the rest.
The road, travel, perk and camp tests want them all met. `--only tutorial` leaves it at the tutorial's three.
"""
import argparse
import json
import pathlib

TUTORIAL = {"579dc571d53a0658a154fbec", "54cb57776803fa99248b456e", "5ac3b934156ae10c4430e83c"}

parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
parser.add_argument("--server-dir", required=True)
parser.add_argument("--session", required=True)
parser.add_argument("--only", choices=["tutorial"])
args = parser.parse_args()

path = pathlib.Path(args.server_dir) / "user" / "profiles" / f"{args.session}.json"
profile = json.loads(path.read_text(encoding="utf-8"))
met = 0
for trader, info in profile["characters"]["pmc"]["TradersInfo"].items():
    if not info.get("unlocked") and (args.only is None or trader in TUTORIAL):
        info["unlocked"] = True
        met += 1
path.write_text(json.dumps(profile, ensure_ascii=False), encoding="utf-8")
print(f"{met} trader(s) met")
