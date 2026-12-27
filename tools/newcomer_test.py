#!/usr/bin/env python3
"""A new SPT 5.0 player: the game's tutorial leaves no trace with Rhea, and traders the game's story
hasn't introduced yet stay out of travel while the road itself goes anywhere.

    python3 tools/newcomer_test.py --session <profileId> [--base https://127.0.0.1:6970]

ONLY use a throwaway test profile on a TEST server: a fresh one from tools/new_profile.py after
tools/meet_traders.py --only tutorial (Fence, Therapist and Ragman known, as the tutorial leaves it).
Config: "debugPlainRoads": true, "debugRoadEncounter": "quiet",
        "debugRoadPerks": "tasks,orders-1", "enableTravel": true
"""
import argparse
import json
import sys

import travel_test as t
from road_test import raid, road

check = t.check
MECHANIC = "5a7c2eca46aef81a7ca2145d"
RAGMAN = "5ac3b934156ae10c4430e83c"


def beds():
    return [s for s in road().get("sleeps") or [] if s["kind"] == "trader"]


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    t.args = parser.parse_args()

    t.call("/client/game/start")
    story = t.call("/companions/bootstrap").get("activeCompanionId")
    before = t.story_clock()
    t.play("Sandbox_start", "Survived")
    check("the tutorial took no time on her clock", t.story_clock() == before, f"{before} -> {t.story_clock()}")
    now = t.expect_at(None, 0, "after the tutorial")
    history = t.call("/companions/chat/history", {"companionId": story, "limit": 500})
    texts = [m.get("text", "") for m in history.get("messages") or []]
    check("no note about the tutorial in her chat", not any("Raid on" in x or "Ground Zero" in x for x in texts), str(texts)[:300])
    check("her first meeting still opens the chat", any(m.get("scripted") for m in history.get("messages") or []), str(texts)[:200])
    check("the tutorial map isn't one to raid", not any("start" in m for m in now["raidMaps"]), str(now["raidMaps"]))

    check("contacts reach only the traders already met", now.get("tasksOnly") == [RAGMAN], str(now.get("tasksOnly")))
    orders = t.call("/companions/order/catalogue", {})
    names = {x["id"]: x["name"] for x in orders.get("traders") or []}
    check("only traders already met take orders, by their proper name", names == {RAGMAN: "Ragman"}, str(names))
    refused = t.call("/companions/order/place", {"trader": t.SKIER, "offer": "x", "count": 1})
    check("an order from Skier is refused", refused.get("code") == "not_orderable", json.dumps(refused)[:200])

    # Interchange, where the game has already introduced its trader
    road("setout", {"to": "interchange"})
    road("finish")
    t.expect_at("interchange", 0, "on foot")
    bed = beds()
    check("Ragman, already met, has a bed", len(bed) == 1 and "Ragman" in bed[0]["label"] and "met" not in (bed[0].get("reason") or ""), str(bed))
    check("Ragman sends things home", t.state().get("sendHome") == [RAGMAN], str(t.state().get("sendHome")))

    # Customs, whose trader the player hasn't met: the road goes there all the same
    raid("Interchange", 100, 100)
    road("setout", {"to": "customs"})
    road("finish")
    there = t.expect_at("customs", 1, "a place the story hasn't opened yet")
    check("a raid can start there", "bigmap" in there["raidMaps"], str(there["raidMaps"]))
    bed = beds()
    check("no bed at Skier's before meeting him", len(bed) == 1 and not bed[0]["open"] and bed[0]["reason"] == "You haven't met Skier yet.", str(bed))
    check("a camp is still possible", any(s["kind"] == "camp" and s["open"] for s in road().get("sleeps") or []), str(road().get("sleeps")))
    check("Skier sends nothing home yet", t.state().get("sendHome") == [], str(t.state().get("sendHome")))
    sent = t.call("/companions/travel/sendable", {"trader": t.SKIER})
    check("and says why", not sent.get("sends") and sent.get("reason") == "You haven't met Skier yet.", json.dumps(sent)[:200])
    t.play("bigmap", "Survived")
    t.expect_at("customs", 2, "after a raid there")

    # The game's new maps
    t.play("bigmap", "Transit", transit_to="Shoreline")
    t.play("Shoreline", "Transit", transit_to="Icebreaker")
    t.expect_at("icebreaker", 4, "a transit to the Icebreaker")
    t.play("Icebreaker", "Survived")
    out = t.expect_at("lighthouse", 5, "off the Icebreaker")
    check("the Icebreaker can be raided from Lighthouse, but not walked to", "icebreaker" in out["raidMaps"]
          and "icebreaker" not in {d["key"] for d in road().get("destinations") or []}, str(out["raidMaps"]))
    t.play("laboratory_dark", "Survived")
    t.expect_at(None, 0, "out of the dark Lab, on Streets")

    print(f"\n{'FAILED: ' + str(t.failures) if t.failures else 'All passed.'}")
    return 1 if t.failures else 0


if __name__ == "__main__":
    sys.exit(main())
