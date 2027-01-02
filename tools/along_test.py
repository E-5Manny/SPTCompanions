#!/usr/bin/env python3
"""Plays "take her along" through the server: asking her, her bot profile at raid start, the game's
report on her at raid end applied to her kit, her part in the raid's note, and her going down.

    python3 tools/along_test.py --session <profileId> --server-dir <test server folder> [--base https://127.0.0.1:6970]
                                [--mock http://127.0.0.1:8089]

ONLY use a throwaway test profile (tools/new_profile.py) on a TEST server. The test server needs, in
user/mods: WTT-ServerCommonLib and FemalePMCVoice, and the mod itself: with its bundles folder and bundles.json
she wears her own head, without them one of the game's under a mask. And the mod's config.json with
    "debugUnlockRuns": true, "enableTravel": false
With --mock (tools/mock_llm.py, and "apiBaseUrl": "http://127.0.0.1:8089/v1", "model": "mock" in that
config) it also checks what the AI is told about a raid she was on.
That part wants "raidsInContext": 4 there too: it plays four raids within a second or two, and with the usual three
which of them the AI is told about is a matter of luck.

What it does: starts a game session, checks the page offers her coming along, that she refuses with no
kit, kits her out from the starting stash the way the game client moves items, asks her along, checks
she stays home for a Scav run and for Woods, then plays three raids:
  1. she comes, the game reports her using a med and rounds and wearing her gun, and walking out;
  2. she comes, and the game never reports on her (her kit stays as it went);
  3. she comes and goes down (withdrew): benched, as after a hurt run.
For each it checks her bot profile (her name, her look from card.json, her kit's items under fresh
ids), her kit afterwards (her own ids back, what was used gone), the page's last report, and her part
in the raid's note.
"""
import argparse
import json
import pathlib
import secrets
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

args = None
failures = 0
CTX = ssl._create_unverified_context()

WEAPON, MEDKIT, MEDICAL, AMMO = ("5422acb9af1c889c16000029", "5448f39d4bdc2d0a728b4568", "5448f3ac4bdc2dce718b4569", "5485a8684bdc2da71d8b4567")
VEST, BACKPACK = "5448e5284bdc2dcb718b4567", "5448e53e4bdc2d60728b4567"


def call(path, body=None):
    raw = zlib.compress(json.dumps(body or {}).encode())
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    request = urllib.request.Request(args.base + path, data=raw, headers=headers, method="POST")
    with urllib.request.urlopen(request, context=CTX, timeout=120) as response:
        return json.loads(zlib.decompress(response.read()).decode("utf-8"))


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail else ""))
    return ok


def pmc():
    return next(p for p in call("/client/game/profile/list")["data"] if p.get("Info", {}).get("Side") != "Savage")


def under(items, root):
    """Everything under `root`, at any depth."""
    by_parent = {}
    for item in items:
        by_parent.setdefault(item.get("parentId"), []).append(item)
    found, queue = [], [root]
    while queue:
        for child in by_parent.get(queue.pop(), []):
            found.append(child)
            queue.append(child["_id"])
    return found


def home_at_night(minutes):
    """Whether a raid that started just now would come home while she sleeps (her hours, from the server)."""
    path = pathlib.Path(args.server_dir) / "user" / "profiles" / "companions" / args.session / "companions.json"
    at = next(iter(json.loads(path.read_text(encoding="utf-8")).get("presence", {}).values()), {}).get("raidAt")
    state = call("/companions/presence/state", {"companionId": ""})
    to_minutes = lambda text: int(text[:2]) * 60 + int(text[3:5])
    start, end = to_minutes(state.get("sleepFrom") or "00:30"), to_minutes(state.get("sleepUntil") or "06:30")
    home = (at + minutes + 45) % 1440 if at is not None else None
    return home is not None and ((start <= home < end) if start <= end else (home >= start or home < end))


def start_raid(location="bigmap", side="Pmc", minutes=20):
    """Starts a raid on the side of the clock that brings the player home by day (she answers then)."""
    for variant in ("CURR", "PAST"):
        started = call("/client/match/local/start", {"location": location, "timeVariant": variant, "mode": "PVE_OFFLINE",
                                                     "playerSide": side, "sptSkipLootGeneration": True})
        if not home_at_night(minutes):
            break
    return (started.get("data") or {}).get("serverId")


def end_raid(server_id, minutes=20, result="Survived"):
    character = pmc()
    stats = character["Stats"]["Eft"]
    stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
    ended = call("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": result, "killerId": None, "killerAid": None, "exitName": "Test extract",
                    "inSession": True, "favorite": False, "playTime": minutes * 60},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    return ended.get("err") == 0


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True, help="the test server's folder (contains user/ and SPT_Data/)")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--mock", help="address of tools/mock_llm.py, to check what the AI is told")
    parser.add_argument("--dump", help="write her first bot profile (what the game client parses) to this file")
    args = parser.parse_args()

    server = pathlib.Path(args.server_dir)
    templates = json.loads((server / "SPT_Data/database/templates/items.json").read_text(encoding="utf-8"))
    config = json.loads((server / "user/mods/e4manny-rhea-companion/config.json").read_text(encoding="utf-8"))
    if not config.get("debugUnlockRuns") or config.get("enableTravel", True):
        sys.exit("Set \"debugUnlockRuns\": true and \"enableTravel\": false in the test server's config.json first (see --help).")
    root = pathlib.Path(__file__).resolve().parent.parent / "Server" / "Characters" / "rhea"
    look = json.loads((root / "card.json").read_text(encoding="utf-8"))["appearance"]
    along_rules = json.loads((root / "runs.json").read_text(encoding="utf-8"))["along"]

    def kind(tpl, parent):
        while tpl in templates:
            if tpl == parent:
                return True
            tpl = templates[tpl]["_parent"]
        return False

    def state():
        return call("/companions/runs/state", {"companionId": companion})

    def kit():
        return under(pmc()["Inventory"]["items"], equipment)

    def play_scenes():
        """Plays out whatever scene she has waiting, first reply each time, so she can answer a raid's note."""
        scene = call("/companions/chat/history", {"companionId": companion, "limit": 5}).get("scene")
        for _ in range(40):
            if not scene:
                break
            scene = call("/companions/scene/choose", {"companionId": companion, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                       "choiceId": scene["choices"][0]["id"]}).get("scene")

    print("== asking her along")
    call("/client/game/start")
    companion = call("/companions/bootstrap")["companions"][0]["id"]
    inventory = pmc()["Inventory"]
    stand = inventory["hideoutAreaStashes"].get("9401")
    equipment = next((i["_id"] for i in inventory["items"] if i.get("parentId") == stand and i.get("slotId") == "Stand1"), None)
    first = state()
    view = first.get("along") or {}
    check("the page offers taking her along", view.get("open") and view.get("name") == along_rules["name"],
          json.dumps(view))
    refused = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("with no kit she refuses, and nothing is asked", refused.get("status") == "ready" and refused.get("said") == first.get("blocker"),
          refused.get("said") or "")

    # A gun, a rig, a backpack, and medical in the backpack, moved the way the game client moves them
    stash = [i for i in inventory["items"] if i.get("parentId") == inventory["stash"]]
    pick = lambda parent, taken=(): next((i for i in stash if kind(i["_tpl"], parent) and i["_id"] not in taken), None)
    gun, rig, backpack = pick(WEAPON), pick(VEST), pick(BACKPACK)
    pistol = templates[gun["_tpl"]]["_props"].get("weapUseType") == "secondary"
    moves = [{"Action": "Move", "item": gun["_id"], "to": {"id": equipment, "container": "Holster" if pistol else "FirstPrimaryWeapon"}},
             {"Action": "Move", "item": rig["_id"], "to": {"id": equipment, "container": "TacticalVest"}},
             {"Action": "Move", "item": backpack["_id"], "to": {"id": equipment, "container": "Backpack"}}]
    medkit = pick(MEDKIT)
    meds = [m for m in (medkit, pick(MEDICAL), pick(MEDICAL, [s["_id"] for s in stash if kind(s["_tpl"], MEDICAL)][:1])) if m]
    row = 0
    for item in meds:
        moves.append({"Action": "Move", "item": item["_id"],
                      "to": {"id": backpack["_id"], "container": "main", "location": {"x": 0, "y": row, "r": "Horizontal", "isSearched": True}}})
        row += templates[item["_tpl"]]["_props"].get("Height", 1)
    moved = call("/client/game/profile/items/moving", {"data": moves, "tm": 2, "reload": 0})
    check("her kit: a gun, a rig, a backpack and medical", moved.get("err") == 0 and not moved["data"].get("warnings") and len(meds) >= 2,
          f"{len(meds)} med item(s) {moved['data'].get('warnings') or ''}")

    asked = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("asked along she says yes, and is asked", asked.get("status") == "asked" and asked.get("pending") == "along"
          and asked.get("said") in along_rules["ask"] and asked.get("pendingPlace") is None, f"{asked.get('status')} {asked.get('said')}")

    scav = call("/companions/along/profile", {"location": "bigmap", "scav": True})
    check("she doesn't come on a Scav run", scav.get("ok") and not scav.get("along") and "Scav" in (scav.get("reason") or ""), scav.get("reason") or "")
    woods = call("/companions/along/profile", {"location": "woods", "scav": False})
    check("she doesn't come to Woods, and says so as on her runs", not woods.get("along") and "Woods" in (woods.get("reason") or ""), woods.get("reason") or "")
    check("and she is still asked for the next raid", state().get("pending") == "along")

    # ---------- 1. she comes, uses things, walks out ----------
    print("\n== raid 1: she comes, and walks out")
    kit_before = kit()
    kit_ids = {i["_id"] for i in kit_before}
    server_id = start_raid()
    got = call("/companions/along/profile", {"location": "bigmap", "scav": False})
    bot = got.get("profile") or {}
    if args.dump:
        pathlib.Path(args.dump).write_text(json.dumps(bot), encoding="utf-8")
    check("raid start: she comes, with a bot profile", got.get("along") and bot.get("_id") == got.get("botId"), got.get("reason") or "")
    info, custom = bot.get("Info", {}), bot.get("Customization", {})
    check("a USEC PMC named Rhea", info.get("Nickname") == "Rhea" and info.get("Side") == "Usec" and info.get("Settings", {}).get("Role") == "pmcUSEC",
          f"{info.get('Nickname')} {info.get('Side')} {info.get('Settings', {}).get('Role')}")
    stand_in = look.pop("standIn", None) or {}
    masked = not (pathlib.Path(args.server_dir) / "user/mods/e4manny-rhea-companion/bundles/heads/mw4_valen_default_head_eft_head.bundle").is_file()
    expected = {**look, "head": stand_in.get("head")} if masked else look
    check(f"her look from card.json: head{' (the stand-in, masked)' if masked else ''}, body, hands, feet, voice",
          all(custom.get(k.capitalize()) == v for k, v in expected.items()), json.dumps({k: custom.get(k.capitalize()) for k in expected}))
    rules = json.loads((root / "runs.json").read_text(encoding="utf-8")).get("along", {})
    limb_health = rules.get("limbHealth", 0)
    head_health = rules.get("headHealth", 0)
    if limb_health:
        parts = {k: v.get("Health", {}) for k, v in bot.get("Health", {}).get("BodyParts", {}).items()}
        head = parts.get("Head", {})
        check(f"every limb but the head at {limb_health}, the head at {head_health or 'the game’s own'}",
              len(parts) == 7 and all(h.get("Current") == h.get("Maximum") == limb_health for k, h in parts.items() if k != "Head")
              and (head.get("Current") == head.get("Maximum") == head_health if head_health else head.get("Maximum") not in (None, limb_health)),
              json.dumps({k: h.get("Maximum") for k, h in parts.items()}))
    bot_items = bot.get("Inventory", {}).get("items", [])
    bot_eq = bot.get("Inventory", {}).get("equipment")
    worn = under(bot_items, bot_eq)
    player_ids = {i["_id"] for i in pmc()["Inventory"]["items"]}
    covered = {i["slotId"] for i in kit_before if i.get("parentId") == equipment}
    mask = {slot: stand_in[key] for slot, key in (("FaceCover", "faceCover"), ("Headwear", "headwear")) if masked and slot not in covered and stand_in.get(key)}
    check("she wears her kit, item for item" + (", and what covers the stand-in head" if mask else ""),
          sorted(i["_tpl"] for i in worn) == sorted([i["_tpl"] for i in kit_before] + list(mask.values()))
          and all(any(i["_tpl"] == tpl and i.get("slotId") == slot and i.get("parentId") == bot_eq for i in worn) for slot, tpl in mask.items()),
          f"{len(worn)} on the bot, {len(kit_before)} in her kit, {len(mask)} over her face")
    check("every item under a fresh id (none of the player's profile)", not ({i["_id"] for i in worn} & player_ids))

    # What the game would report: a med used up, rounds fired, the gun worn
    report = [dict(i) for i in [*(x for x in bot_items if x["_id"] == bot_eq), *worn]]
    by_tpl = lambda parent: next((i for i in report if kind(i["_tpl"], parent)), None)
    used_med = next((i for i in report if kind(i["_tpl"], MEDICAL)), None)
    report = [i for i in report if i is not used_med]
    gun_copy = next(i for i in report if i["_tpl"] == gun["_tpl"])
    gun_max = templates[gun["_tpl"]]["_props"].get("MaxDurability", 100)
    gun_copy["upd"] = {**(gun_copy.get("upd") or {}), "Repairable": {"Durability": gun_max - 7, "MaxDurability": gun_max}}
    rounds = by_tpl(AMMO)
    if rounds and (rounds.get("upd") or {}).get("StackObjectsCount", 1) > 5:
        rounds["upd"] = {**rounds["upd"], "StackObjectsCount": rounds["upd"]["StackObjectsCount"] - 5}
    split = None
    if rounds:
        # A reload leaves a stack under an id of the game's own making
        split = {**rounds, "_id": secrets.token_hex(12), "upd": {**(rounds.get("upd") or {}), "StackObjectsCount": 1}}
        report.append(split)
    # Something she searched out (or was handed) lies loose in her bag: two of something she didn't have
    bag = by_tpl(BACKPACK) or by_tpl(VEST)
    looted = None
    if bag:
        loot_tpl = next(t for t in ("57347d7224597744596b4e72", "5448fee04bdc2dbc018b4567", "5673de654bdc2d180f8b456d")
                        if all(i["_tpl"] != t for i in kit_before))  # beef stew, water, sardines: anything not in her kit
        looted = {"_id": secrets.token_hex(12), "_tpl": loot_tpl, "parentId": bag["_id"],
                  "slotId": "main" if kind(bag["_tpl"], BACKPACK) else next(iter(templates[bag["_tpl"]]["_props"]["Grids"]))["_name"],
                  "location": {"x": 0, "y": 0, "r": "Horizontal"}, "upd": {"StackObjectsCount": 1}}
        looted2 = {**looted, "_id": secrets.token_hex(12), "location": {"x": 1, "y": 0, "r": "Horizontal"}}
        report += [looted, looted2]
    limbs = [{"part": p, "current": 50, "max": 50} for p in ("Head", "Chest", "Stomach", "LeftArm", "RightArm", "LeftLeg", "RightLeg")]
    posted = call("/companions/along/report", {"botId": got.get("botId"), "outcome": "out", "items": report, "limbs": limbs, "kills": 2})
    check("the game's report on her is taken", posted.get("ok"), json.dumps(posted))
    check("raid end accepted by the server", end_raid(server_id))

    after = kit()
    after_ids = {i["_id"] for i in after}
    lost_id = next(k for k, v in zip([i["_id"] for i in kit_before], kit_before) if v["_tpl"] == used_med["_tpl"] and v["_id"] not in after_ids) if used_med else None
    check("her kit is back under her own ids, less the med she used", after_ids - kit_ids <= ({split["_id"]} if split else set()) | ({looted["_id"], looted2["_id"]} if looted else set())
          and kit_ids - after_ids == ({lost_id} if lost_id else set()), f"{len(kit_ids)} before, {len(after_ids)} after")
    kit_gun = next(i for i in after if i["_id"] == gun["_id"])
    check("her gun came back worn", (kit_gun.get("upd") or {}).get("Repairable", {}).get("Durability") == gun_max - 7, json.dumps(kit_gun.get("upd")))
    check("nothing of it is found in raid", not any((i.get("upd") or {}).get("SpawnedInSession") for i in after if i["_id"] not in kit_ids))
    page = state()
    last = page.get("last") or {}
    if mask:
        check("what covered her face isn't in her kit, nor in the report", not any(i["_tpl"] in mask.values() for i in after)
              and not any(f["tpl"] in mask.values() for key in ("found", "used", "lost") for f in last.get(key) or []))
    check("she is home and ready, the report says she came along and walked out",
          page.get("status") == "ready" and page.get("pending") is None and last.get("type") == "along" and last.get("outcome") == "out"
          and last.get("line") in along_rules["lines"]["out"], f"{page.get('status')} {last.get('type')} {last.get('outcome')}: {last.get('line')}")
    check("the report lists the med used and the gun worn", any(u["tpl"] == used_med["_tpl"] for u in last.get("used", []))
          and any(w["tpl"] == gun["_tpl"] for w in last.get("worn", [])), json.dumps({k: last.get(k) for k in ("used", "worn")}))
    if looted:
        check("what she brought home in her bag is listed as found", any(f["tpl"] == looted["_tpl"] and f.get("count") == 2 for f in last.get("found", [])),
              json.dumps(last.get("found")))
    check("no 'back from a run' bubble: she came home with the player", call("/companions/attention").get("kind") != "run")

    # A scene owed on a fresh save (the first meeting) is played out, so the raid's note can be answered
    play_scenes()
    notes = [m for m in call("/companions/chat/history", {"companionId": companion, "limit": 200})["messages"] if m["role"] == "event" and not m.get("divider")]
    raid_note = next((m for m in reversed(notes) if m["text"].startswith("Raid on Customs")), {})
    print(f"  note: {raid_note.get('text')}")
    check("her part is in the raid's own note", "Rhea walked out with you. She put down 2 herself." in raid_note.get("text", "")
          and "Used from her kit" in raid_note.get("text", "") and not raid_note.get("quiet"))
    if looted:
        check("the note says what she brought home", "Brought home in her kit" in raid_note.get("text", ""))

    # ---------- 2. she comes, and nothing is reported ----------
    print("\n== raid 2: she comes, and the game never reports on her")
    call("/companions/runs/start", {"companionId": companion, "type": "along"})
    before2 = sorted((i["_id"], json.dumps(i.get("upd"), sort_keys=True)) for i in kit())
    server_id = start_raid()
    got = call("/companions/along/profile", {"location": "bigmap", "scav": False})
    check("she comes", got.get("along"))
    check("raid end accepted by the server", end_raid(server_id))
    check("her kit is exactly as she left with it", sorted((i["_id"], json.dumps(i.get("upd"), sort_keys=True)) for i in kit()) == before2)
    page = state()
    check("she is home and ready", page.get("status") == "ready" and (page.get("last") or {}).get("type") == "along", page.get("status"))

    # ---------- a raid that never ends ----------
    print("\n== the game is closed in a raid with her; the next raid is a Scav run without her")
    last_before = page.get("last")
    call("/companions/runs/start", {"companionId": companion, "type": "along"})
    start_raid()
    got = call("/companions/along/profile", {"location": "bigmap", "scav": False})
    check("she comes", got.get("along"))
    call("/client/game/start")
    check("the game started again: she is still asked along", state().get("pending") == "along")
    server_id = start_raid(side="Savage")
    scav = call("/companions/along/profile", {"location": "bigmap", "scav": True})
    check("she isn't on the Scav run", not scav.get("along"))
    check("raid end accepted by the server", end_raid(server_id))
    page = state()
    check("the Scav run's end doesn't count her as having been on it", page.get("pending") == "along" and page.get("last") == last_before,
          f"pending {page.get('pending')}, last report at {(page.get('last') or {}).get('at')}")
    check("her kit is still as she left with it", sorted((i["_id"], json.dumps(i.get("upd"), sort_keys=True)) for i in kit()) == before2)
    call("/companions/runs/cancel", {"companionId": companion})
    play_scenes()  # her first Scav run lines up the scene about Fence's man

    # ---------- 3. she goes down ----------
    print("\n== raid 3: she goes down and pulls out")
    call("/companions/runs/start", {"companionId": companion, "type": "along"})
    server_id = start_raid()
    got = call("/companions/along/profile", {"location": "bigmap", "scav": False})
    bot = got.get("profile") or {}
    items = bot.get("Inventory", {}).get("items", [])
    eq = bot.get("Inventory", {}).get("equipment")
    report = [i for i in items if i["_id"] == eq] + under(items, eq)
    hurt = [{"part": p, "current": 0 if p == "Chest" else 10, "max": 80} for p in ("Head", "Chest", "Stomach", "LeftArm", "RightArm", "LeftLeg", "RightLeg")]
    call("/companions/along/report", {"botId": got.get("botId"), "outcome": "withdrew", "items": report, "limbs": hurt, "kills": 0})
    check("raid end accepted by the server", end_raid(server_id))
    page = state()
    last = page.get("last") or {}
    check("she is benched, as after a hurt run", page.get("status") == "benched" and (page.get("injury") or {}).get("raidsLeft", 0) > 0,
          f"{page.get('status')}, {json.dumps(page.get('injury'))}")
    if mask:
        check("nothing of the mask after going down either", not any(i["_tpl"] in mask.values() for i in kit()))
    check("the report says she went down, with her line for it", last.get("outcome") == "withdrew" and last.get("injury")
          and last.get("line") in along_rules["lines"]["withdrew"], f"{last.get('outcome')} {last.get('injury')}: {last.get('line')}")
    benched = call("/companions/runs/start", {"companionId": companion, "type": "along"})
    check("benched, she won't come", benched.get("status") == "benched" and benched.get("said") == page.get("blocker"), benched.get("said") or "")
    notes = [m for m in call("/companions/chat/history", {"companionId": companion, "limit": 200})["messages"] if m["role"] == "event" and not m.get("divider")]
    raid_note = next((m for m in reversed(notes) if m["text"].startswith("Raid on Customs")), {})
    print(f"  note: {raid_note.get('text')}")
    check("the raid's note says she went down and is benched", "Rhea went down out there and pulled out" in raid_note.get("text", "")
          and "benched" in raid_note.get("text", ""))
    check("the note's raids benched match the page (the raid she went down on heals nothing)",
          f"benched for about {(page.get('injury') or {}).get('raidsLeft')} raids" in raid_note.get("text", ""))

    if args.mock:
        print("\n== what the AI is told")
        opened = call("/companions/chat/history", {"companionId": companion, "limit": 5})
        pending = opened.get("pendingClientMessageId")
        check("she starts a comment of her own on the raid", bool(pending))
        deadline = time.time() + 60
        while pending and call("/companions/chat/poll", {"companionId": companion, "clientMessageId": pending}).get("state") == "pending" and time.time() < deadline:
            time.sleep(0.3)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            sent = json.load(response)["messages"]
        system, last_note, everything = sent[0]["content"], sent[-1]["content"], "\n".join(m["content"] for m in sent)
        seen = [line for line in system.splitlines() if "went out to Customs with" in line]
        for line in seen:
            print(f"  {line}")
        print(f"  the note she answers: {last_note[-500:]}")
        check("the raids she was on are told as raids she was on", len(seen) == 3, f"{len(seen)} line(s)")
        check("her kills are hers to know", any("put 2 down herself" in line for line in seen))
        check("going down: hit, pulled out, made her own way home", any("went down;" in line and "made her own way back to the bunker" in line for line in seen))
        check("the note she answers is the raid she was on, with one way of taking it",
              "went out to Customs with" in last_note and ("This time " in last_note or "This is the first" in last_note) and "Raid on Customs" not in last_note)
        check("what her runs section says about the last time", "went with" in system and "on their raid to Customs" in system)
        check("no exit name reaches her", "Test extract" not in everything)

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
