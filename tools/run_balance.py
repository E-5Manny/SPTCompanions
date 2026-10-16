#!/usr/bin/env python3
"""What her loot runs are worth, per place and kind of run, at a few kit levels and points in the story.

    python3 tools/run_balance.py [runs.json] [--perks]

Reads the rules in Server/Characters/rhea/runs.json and prints, for every place she goes, the chance
she comes back hurt, the chance of a haul, what a haul is worth, and what a run is worth per raid of
the player's once the raids she sits out when hurt are counted. Compare that with what the player's
own raids bring home (lootValue of the raids in their companions.json).

The formulas copy RunService.Chances, the haul budget in RunService.Resolve and RunService.TopPrice.
Change them here when they change there. With --perks every perk in the rules counts as earned
(their danger and recovery factors; RunService.Effective applies them in the game). Not counted: a haul is also capped by the room in her bag
and by what the place's containers hold, keys add what is behind a door, and the kit wears.
"""
import json
import pathlib
import sys

args = [a for a in sys.argv[1:] if not a.startswith("--")]
path = pathlib.Path(args[0]) if args else pathlib.Path(__file__).resolve().parent.parent / "Server/Characters/rhea/runs.json"
rules = json.loads(path.read_text(encoding="utf-8"))
odds, recovery = rules["odds"], rules["recovery"]
types = [t for t in rules["types"]]
if "--perks" in sys.argv:
    danger = recovery_factor = 1.0
    for perk in rules.get("perks", []):
        danger *= perk.get("danger", 1)
        recovery_factor *= perk.get("recovery", 1)
    types = [dict(t, danger=t["danger"] * danger) for t in types]
    recovery = dict(recovery, perRaid=recovery["perRaid"] * recovery_factor)
    print(f"With every perk: danger x{danger:.2f}, healing x{recovery_factor:.2f}")
places = sorted([p for p in rules["places"] if not p.get("refuses")], key=lambda p: p.get("opensAfter", 0))
injuries = recovery["injuries"]
average_injury = sum(i["points"] * i["weight"] for i in injuries) / sum(i["weight"] for i in injuries)


def chances(place, run_type, kit, loyalty, stages_past_unlock):
    experience = odds["perLoyalty"] * (loyalty - 1) + odds["perStage"] * stages_past_unlock
    hurt = run_type["danger"] * place.get("danger", 1) * (1 - odds["kitShare"] * kit) * (1 - experience)
    empty = odds["emptyBase"] + (odds["emptyBare"] - odds["emptyBase"]) * (1 - kit)
    hurt, empty = min(max(hurt, 0), 1), min(max(empty, 0), 1)
    return hurt, (1 - hurt) * (1 - empty)


def budget(place, run_type, kit, loyalty):
    return (run_type["budget"] * place.get("value", 1) * place.get("focus", {}).get(run_type["id"], 1)
            * (odds["haulBare"] + (odds["haulFull"] - odds["haulBare"]) * kit) * (1 + odds["haulPerLoyalty"] * (loyalty - 1)))


def top_price(kit, loyalty):
    prices = odds["maxItemPrice"]
    return prices[min(max(loyalty, 1), len(prices)) - 1] * (odds["priceBare"] + (odds["priceFull"] - odds["priceBare"]) * kit)


# Runs open at the end of Act II (stage 2); loyalty and the hideout grow with the story
moments = [("When runs open: loyalty 2, stage 2, no Medstation or Rest space", 2, 0, 1.0),
           ("Act III-IV: loyalty 3, stage 3, Medstation and Rest space at 2", 3, 1, 1 + 2 * recovery["perMedstationLevel"] + 2 * recovery["perRestSpaceLevel"]),
           ("After the ending: loyalty 4, stage 4, both at 3", 4, 2, 1 + 3 * recovery["perMedstationLevel"] + 3 * recovery["perRestSpaceLevel"])]
kits = [("kit 30 (a pistol and meds)", 0.30), ("kit 60 (a decent rifle, class 4)", 0.60), ("kit 90 (top gear)", 0.90)]

for title, loyalty, past, hideout in moments:
    benched = average_injury / (recovery["perRaid"] * hideout)
    print(f"\n### {title} (a hurt run benches her about {benched:.1f} raids)")
    for label, kit in kits:
        print(f"  {label}: dearest single find {top_price(kit, loyalty):,.0f}")
        for place in places:
            cells = []
            for run_type in types:
                hurt, haul = chances(place, run_type, kit, loyalty, past)
                worth = budget(place, run_type, kit, loyalty)
                per_raid = haul * worth / (1 + hurt * benched)
                cells.append(f"{run_type['id'][:4]} hurt {hurt * 100:2.0f}% haul {haul * 100:2.0f}% {worth / 1000:3.0f}k = {per_raid / 1000:3.0f}k/raid")
            print(f"    {place.get('opensAfter', 0):>2} {place['id']:<13} " + " | ".join(cells))
