#!/usr/bin/env python3
"""Plays loot runs through the server: her kit, asking her to go, the run coming home when a raid ends.

    python3 tools/run_test.py --session <profileId> --server-dir <test server folder> [--base https://127.0.0.1:6970]

ONLY use a throwaway test profile on a TEST server. The server's config.json for the mod needs
    "debugUnlockRuns": true, "debugRunOutcome": "<haul|empty|hurt>"
and this tool reads which outcome is forced and checks that one. Run it once per outcome, each time
on a fresh profile (tools/new_profile.py) after restarting the server with the outcome set.

What it does: starts a game session (which adds her kit to the save), checks she refuses to go with
no kit, moves a gun, a rig, a backpack and medical, food and grenade items from the stash into her
kit the way the game client moves them, asks her to go, runs a fake raid, and then checks what the
forced outcome should have done: the report, the wear on the kit, the message in the messenger with
its items, the note in her chat, what the chat bubble is told, and for "hurt" the benching, treating
her and healing over raids.
"""
import argparse
import base64
import hashlib
import json
import pathlib
import secrets
import ssl
import sys
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

args = None
failures = 0
CTX = ssl._create_unverified_context()

# Item parents, as in the game's templates
WEAPON, MEDKIT, MEDICAL, FOOD, DRINK, GRENADE, AMMO = (
    "5422acb9af1c889c16000029", "5448f39d4bdc2d0a728b4568", "5448f3ac4bdc2dce718b4569", "5448e8d04bdc2ddf718b4569",
    "5448e8d64bdc2dce718b4568", "543be6564bdc2df4348b4568", "5485a8684bdc2da71d8b4567")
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


def raid(loot=()):
    """One survived raid. The character comes back as it went in, with `loot` (item templates) found in raid in its pockets."""
    started = call("/client/match/local/start", {"location": "bigmap", "timeVariant": "CURR", "mode": "PVE_OFFLINE", "playerSide": "Pmc",
                                                  "sptSkipLootGeneration": True})
    server_id = (started.get("data") or {}).get("serverId")
    if not server_id:
        return False
    character = pmc()
    stats = character["Stats"]["Eft"]
    stats["Victims"], stats["Aggressor"], stats["TotalSessionExperience"] = [], None, 0
    items = character["Inventory"]["items"]
    pockets = next(i for i in items if i.get("slotId") == "Pockets" and i.get("parentId") == character["Inventory"]["equipment"])
    for tpl, slot in zip(loot, ("pocket1", "pocket2", "pocket3", "pocket4")):
        items.append({"_id": secrets.token_hex(12), "_tpl": tpl, "parentId": pockets["_id"], "slotId": slot,
                      "location": {"x": 0, "y": 0, "r": "Horizontal", "isSearched": True},
                      "upd": {"StackObjectsCount": 1, "SpawnedInSession": True}})
    ended = call("/client/match/local/end", {
        "serverId": server_id,
        "results": {"profile": character, "result": "Survived", "killerId": None, "killerAid": None, "exitName": "Test extract",
                    "inSession": True, "favorite": False, "playTime": 900},
        "lostInsuredItems": [], "transferItems": {}, "locationTransit": None,
    })
    return ended.get("err") == 0


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True)
    parser.add_argument("--server-dir", required=True, help="the test server's folder (contains user/ and SPT_Data/)")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    args = parser.parse_args()

    server = pathlib.Path(args.server_dir)
    templates = json.loads((server / "SPT_Data/database/templates/items.json").read_text(encoding="utf-8"))
    config = json.loads((server / "user/mods/e4manny-rhea-companion/config.json").read_text(encoding="utf-8"))
    outcome = config.get("debugRunOutcome", "")
    if outcome not in ("haul", "empty", "hurt") or not config.get("debugUnlockRuns"):
        sys.exit("Set debugUnlockRuns and debugRunOutcome in the test server's config.json first (see --help).")

    def kind(tpl, parent):
        while tpl in templates:
            if tpl == parent:
                return True
            tpl = templates[tpl]["_parent"]
        return False

    def state():
        return call("/companions/runs/state", {"companionId": companion})

    def kit_items():
        inventory = pmc()["Inventory"]
        by_parent = {}
        for item in inventory["items"]:
            by_parent.setdefault(item.get("parentId"), []).append(item)
        found, queue = [], [equipment]
        while queue:
            for child in by_parent.get(queue.pop(), []):
                found.append(child)
                queue.append(child["_id"])
        return found

    print("== her kit")
    call("/client/game/start")
    companion = call("/companions/bootstrap")["companions"][0]["id"]
    inventory = pmc()["Inventory"]
    stand = inventory["hideoutAreaStashes"].get("9401")
    equipment = next((i["_id"] for i in inventory["items"] if i.get("parentId") == stand and i.get("slotId") == "Stand1"), None)
    check("the save has her kit container", bool(stand and equipment))
    first = state()
    check("the page is open", first.get("available") and first.get("unlocked") and first.get("kitReady"), str({k: first.get(k) for k in ("available", "unlocked", "kitReady")}))
    check("an empty kit scores next to nothing (only her empty pockets count)", first.get("score", 99) <= 2, f"score {first.get('score')}")
    check("she won't go without a weapon", "shoots" in (first.get("blocker") or ""), first.get("blocker") or "no blocker")
    refused = call("/companions/runs/start", {"companionId": companion, "type": "medical"})
    check("asking anyway gets her refusal and starts nothing", refused.get("status") == "ready" and refused.get("said") == first.get("blocker"), refused.get("said") or "")

    # Gear from the starting stash, moved the way the game client moves it
    stash = [i for i in inventory["items"] if i.get("parentId") == inventory["stash"]]
    def pick(parent, exclude=()):
        return next((i for i in stash if kind(i["_tpl"], parent) and i["_id"] not in exclude), None)

    gun, rig, backpack = pick(WEAPON), pick(VEST), pick(BACKPACK)
    moves = []
    if gun:
        pistol = templates[gun["_tpl"]]["_props"].get("weapUseType") == "secondary"
        moves.append({"Action": "Move", "item": gun["_id"], "to": {"id": equipment, "container": "Holster" if pistol else "FirstPrimaryWeapon"}})
    for item, slot in ((rig, "TacticalVest"), (backpack, "Backpack")):
        if item:
            moves.append({"Action": "Move", "item": item["_id"], "to": {"id": equipment, "container": slot}})
    response = call("/client/game/profile/items/moving", {"data": moves, "tm": 2, "reload": 0})
    check("a gun, a rig and a backpack go on her", response.get("err") == 0 and not response["data"].get("warnings") and gun and rig and backpack,
          f"err={response.get('err')} {response['data'].get('warnings') or ''}")

    second = state()
    check("with a gun and nothing medical she still won't go", "medic" in (second.get("blocker") or "").lower(), second.get("blocker") or "no blocker")

    # Small things go into the backpack's grid, one under the other
    small, row = [], 0
    for parent, count in ((MEDKIT, 1), (MEDICAL, 2), (FOOD, 1), (DRINK, 1), (GRENADE, 2)):
        taken = set(i["_id"] for i in small)
        for _ in range(count):
            item = pick(parent, taken)
            if item:
                small.append(item)
                taken.add(item["_id"])
    moves = []
    for item in small:
        height = templates[item["_tpl"]]["_props"].get("Height", 1)
        moves.append({"Action": "Move", "item": item["_id"],
                      "to": {"id": backpack["_id"], "container": "main", "location": {"x": 0, "y": row, "r": "Horizontal", "isSearched": True}}})
        row += height
    response = call("/client/game/profile/items/moving", {"data": moves, "tm": 2, "reload": 0})
    check(f"{len(small)} small items go into her backpack", response.get("err") == 0 and not response["data"].get("warnings"),
          f"err={response.get('err')} {response['data'].get('warnings') or ''}")

    ready = state()
    parts = {p["label"]: p for p in ready.get("parts", [])}
    check("the kit is scored part by part", ready.get("score", 0) > 20 and parts.get("Weapon", {}).get("points", 0) > 0 and parts.get("Medical", {}).get("points", 0) > 0,
          f"score {ready.get('score')}: " + ", ".join(f"{p['label']} {p['points']}/{p['max']} ({p['note']})" for p in ready.get("parts", [])))
    check("she will go now", ready.get("blocker") is None, ready.get("blocker") or "")
    grid = sum(g["_props"]["cellsH"] * g["_props"]["cellsV"] for g in templates[backpack["_tpl"]]["_props"]["Grids"])
    packed = sum(templates[i["_tpl"]]["_props"].get("Width", 1) * templates[i["_tpl"]]["_props"].get("Height", 1) for i in small)
    check("room for loot is the backpack's free cells plus her pockets", ready.get("freeCells") == grid - packed + 4,
          f"{ready.get('freeCells')} free: a {grid}-cell backpack with {packed} taken, and 4 pockets")
    check("her kit sets the dearest thing she brings back", ready.get("topPrice", 0) > 0, f"{ready.get('topPrice')} roubles")
    places = {pl["id"]: pl for pl in ready.get("places", [])}
    near = ready["places"][0]
    types = {c["type"]: c for c in near.get("chances", [])}
    check("four run types with chances near home, medical the safest", len(ready.get("types", [])) == 4 and types["medical"]["hurtChance"] < types["weapons"]["hurtChance"],
          ", ".join(f"{c['type']}: haul {c['haulChance']}% hurt {c['hurtChance']}%" for c in near.get("chances", [])))

    print("== where she goes")
    check("the nearest place is open and the rest wait for her to come home from more runs",
          near["open"] and all(not pl["open"] and pl["runsToOpen"] > 0 for pl in ready["places"][1:] if not pl.get("refuses")),
          ", ".join(f"{pl['name']}: " + ("open" if pl["open"] else "never" if pl.get("refuses") else f"{pl['runsToOpen']} more") for pl in ready["places"]))
    far = next(pl for pl in ready["places"] if not pl["open"] and not pl.get("refuses"))
    farther = next(c for c in far["chances"] if c["type"] == "medical")
    check("further out is more dangerous for the same kit", farther["hurtChance"] > types["medical"]["hurtChance"],
          f"{far['name']}: hurt {farther['hurtChance']}% against {types['medical']['hurtChance']}% near home")
    not_yet = call("/companions/runs/start", {"companionId": companion, "type": "medical", "place": far["id"]})
    check("she won't go that far yet", not_yet.get("status") == "ready" and "Not yet" in (not_yet.get("said") or ""), not_yet.get("said") or "")
    woods = call("/companions/runs/start", {"companionId": companion, "type": "medical", "place": "woods"})
    check("she won't go to Woods at all", "woods" in places and places["woods"].get("refuses") and woods.get("status") == "ready" and woods.get("said") == places["woods"]["refuses"],
          woods.get("said") or "")

    print("== wish list")
    found_names = call("/companions/runs/items", {"companionId": companion, "query": "aseptic band"}).get("items", [])
    check("items can be searched by name", any(i["name"] == "Aseptic bandage" for i in found_names) and all(i.get("price", 0) > 0 for i in found_names),
          ", ".join(i["name"] for i in found_names[:4]))
    check("a search too short to mean anything finds nothing", call("/companions/runs/items", {"companionId": companion, "query": "a"}).get("items") == [])
    cheap = next(i for i in found_names if i["name"] == "Aseptic bandage")
    dear = next(iter(call("/companions/runs/items", {"companionId": companion, "query": "LEDX"}).get("items", [])), None)
    more = [i["tpl"] for i in call("/companions/runs/items", {"companionId": companion, "query": "bandage"}).get("items", [])]
    wished = call("/companions/runs/wish", {"companionId": companion, "items": [cheap["tpl"], dear["tpl"], "not-an-item", cheap["tpl"]] + more})
    wanted = [w["tpl"] for w in wished.get("wanted", [])]
    check("the list keeps real items, once each, up to its limit", wanted[:2] == [cheap["tpl"], dear["tpl"]] and len(wanted) == wished.get("wishMax") == 3, f"{[w['name'] for w in wished.get('wanted', [])]}")
    wished = call("/companions/runs/wish", {"companionId": companion, "items": [cheap["tpl"], dear["tpl"]]})
    odds = {w["tpl"]: w["chance"] for w in wished["places"][0]["wishes"]}
    check("a cheap thing is likely and a dear one a long shot", odds.get(cheap["tpl"], 0) >= 40 and 1 <= odds.get(dear["tpl"], 99) <= 5,
          f"{cheap['name']} {odds.get(cheap['tpl'])}%, {dear['name']} ({dear['price']} roubles) {odds.get(dear['tpl'])}%")
    check("she finds nothing where she won't go", all(w["chance"] == 0 for w in next(pl for pl in wished["places"] if pl.get("refuses"))["wishes"]))

    print("== asking her to go")
    card_dir = pathlib.Path(__file__).resolve().parent.parent / "Server/Characters/rhea"
    geared = hashlib.md5((card_dir / "portrait-geared.jpg").read_bytes()).hexdigest()
    def portrait():
        got = call("/companions/portrait/get", {"companionId": companion})
        return got.get("version"), hashlib.md5(base64.b64decode(got.get("dataBase64") or "")).hexdigest()
    home_version, home_picture = portrait()
    before = {i["_id"]: i for i in kit_items()}
    asked = call("/companions/runs/start", {"companionId": companion, "type": "medical", "place": near["id"]})
    check("she says yes and waits for the raid", asked.get("status") == "asked" and asked.get("pending") == "medical" and asked.get("pendingPlace") == near["id"]
          and "pharmac" in (asked.get("said") or ""), asked.get("said") or "")
    out_version, out_picture = portrait()
    check("asked out, her portrait is the geared one, under a new version the page is told", out_picture == geared and out_picture != home_picture
          and out_version > home_version and asked.get("portraitVersion") == out_version, f"version {home_version} -> {out_version}")
    cancelled = call("/companions/runs/cancel", {"companionId": companion})
    check("it can be called off", cancelled.get("status") == "ready" and cancelled.get("pending") is None)
    back_version, back_picture = portrait()
    check("and then she is in her own portrait again", back_picture == home_picture and back_version > out_version)
    call("/companions/runs/start", {"companionId": companion, "type": "medical"})
    mails_before = sum(len(d.get("messages", [])) for d in call("/client/mail/dialog/list").get("data") or [])

    # A fresh save owes the first meeting, and a scene comes before anything else she has for the player
    scene = call("/companions/chat/history", {"companionId": companion, "limit": 5}).get("scene")
    for _ in range(40):
        if not scene:
            break
        scene = call("/companions/scene/choose", {"companionId": companion, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                   "choiceId": scene["choices"][0]["id"]}).get("scene")
    check("with the first meeting played, she has nothing for the player while a run is only asked for", call("/companions/attention").get("from") is None)

    print(f"== the run comes home (forced: {outcome})")
    check("a raid is played", raid())
    waiting = call("/companions/attention")
    check("the chat bubble is told she is back from a run", waiting.get("kind") == "run" and (waiting.get("from") or {}).get("id") == companion
          and (waiting.get("key") or "").startswith("run-") and not waiting.get("sceneId"), json.dumps(waiting)[:200])
    after_state = state()
    check("and no longer once her page has been opened", call("/companions/attention").get("from") is None)
    check("back from the run, she is out of her gear", portrait()[1] == home_picture and after_state.get("portraitVersion") == portrait()[0])
    report = after_state.get("last") or {}
    check("the report says how it went", report.get("outcome") == outcome and report.get("type") == "medical" and report.get("place") == near["id"] and len(report.get("line", "")) > 20,
          f"{report.get('outcome')}: {report.get('line')}")
    after = {i["_id"]: i for i in kit_items()}
    def listed(entries):
        return ", ".join(e["name"] + (f" x{e['count']}" if e["count"] > 1 else "") + (f" ({e['note']})" if e["note"] else "") for e in entries) or "nothing"
    for key in ("used", "worn", "lost", "found"):
        print(f"     {key}: {listed(report.get(key, []))}" + (f" ({report.get('value')} roubles)" if key == "found" else ""))
    check("every line of the report names an item by its template", all(e.get("tpl") in templates for key in ("used", "worn", "lost", "found") for e in report.get(key, [])))

    gun_before = before[gun["_id"]].get("upd", {}).get("Repairable", {}).get("Durability")
    gun_after = after.get(gun["_id"], {}).get("upd", {}).get("Repairable", {}).get("Durability")
    if gun["_id"] in after:
        check("the gun is still hers and a little more worn", gun_after is not None and gun_after < gun_before, f"{gun_before} to {gun_after}")
        check("the wear is in the report", any(w["tpl"] == gun["_tpl"] and " to " in w["note"] for w in report.get("worn", [])), listed(report.get("worn", [])))
    else:
        # A sidearm can be lost on a bad run; then the report has to say so
        check("the gun is gone and the report says she lost it", outcome == "hurt" and any(e["tpl"] == gun["_tpl"] for e in report.get("lost", [])), listed(report.get("lost", [])))
    gone = [i for i in before if i not in after]
    used_up = [u for u in report.get("used", []) if not u["note"] and not kind(u["tpl"], AMMO)] + report.get("lost", [])
    check("what the report calls used up or lost is gone from the kit", len(gone) >= len(used_up), f"{len(gone)} item(s) gone, {len(used_up)} reported")

    dialogs = call("/client/mail/dialog/list").get("data") or []
    hers = next((d for d in dialogs if d.get("_id") == "067805d9262a57290d3276df"), None)
    view = call("/client/mail/dialog/view", {"type": 2, "dialogId": "067805d9262a57290d3276df", "limit": 30, "time": 0}).get("data") or {}
    messages = view.get("messages") or []
    newest = messages[-1] if messages else {}
    check("she sent a message in the messenger", hers is not None and (newest.get("text") == report.get("line") or any(m.get("text") == report.get("line") for m in messages)),
          (newest.get("text") or "")[:70])
    sent = next((m for m in messages if m.get("text") == report.get("line")), {})
    attached = (sent.get("items") or {}).get("data") or []
    if outcome == "haul":
        check("the haul is attached to it", len(attached) >= len(report.get("found", [])) > 0 and report.get("value", 0) > 0,
              f"{len(attached)} item(s) attached for {len(report.get('found', []))} found")
        roots = [i for i in attached if i.get("slotId") == "main"]
        cells = sum(templates[i["_tpl"]]["_props"].get("Width", 1) * templates[i["_tpl"]]["_props"].get("Height", 1) for i in roots)
        check("it fits in the room she had", cells <= ready.get("freeCells", 0), f"{cells} cells of {ready.get('freeCells')}")
        asked_for = [f for f in report.get("found", []) if f["note"] == "asked for"]
        check("what was on her wish list came home, marked as asked for (a forced haul finds it all)",
              {f["tpl"] for f in asked_for} == {cheap["tpl"], dear["tpl"]} and all(any(i["_tpl"] == f["tpl"] for i in attached) for f in asked_for), listed(asked_for))
        check("the wish list stays as it was", [w["tpl"] for w in after_state.get("wanted", [])] == [cheap["tpl"], dear["tpl"]])
        prices = {h["Id"]: h["Price"] for h in json.loads((server / "SPT_Data/database/templates/handbook.json").read_text(encoding="utf-8"))["Items"]}
        wished_for = {cheap["tpl"], dear["tpl"]}
        dearest = max((prices.get(i["_tpl"], 0) * i.get("upd", {}).get("StackObjectsCount", 1) for i in roots if i["_tpl"] not in wished_for), default=0)
        check("nothing in it is dearer than her kit allows", dearest <= ready.get("topPrice", 0), f"dearest {dearest:.0f} of {ready.get('topPrice')}")
        check("everything found is of the kind she was sent for", all(
            any(kind(i["_tpl"], p) for p in (MEDKIT, MEDICAL, "5448f3a14bdc2d27728b4569", "5448f3a64bdc2d60728b456a", "57864c8c245977548867e7f1"))
            for i in attached if (not i.get("parentId") or i.get("slotId") == "main") and i["_tpl"] not in wished_for), listed(report.get("found", [])))
        check("she is ready to go again", after_state.get("status") == "ready")
    else:
        check("nothing is attached to it", not attached and not report.get("found"))

    notes = [m["text"] for m in call("/companions/chat/history", {"companionId": companion, "limit": 200}).get("messages", []) if m.get("role") == "event"]
    check("her chat has a note about the run", any(n.startswith(f"Loot run ({near['name']}, medical)") for n in notes), next((n for n in notes if n.startswith("Loot run")), "none"))

    if outcome == "haul":
        print("== keys")
        USEC_STASH = "5da743f586f7744014504f72"
        call("/companions/runs/wish", {"companionId": companion, "items": []})
        while state().get("runsDone", 0) < 10:
            call("/companions/runs/start", {"companionId": companion, "type": "medical", "place": near["id"]})
            if not raid():
                break
        opened = state()
        customs = next(pl for pl in opened["places"] if pl["id"] == "customs")
        check("ten runs home and Customs is open", opened.get("runsDone") == 10 and customs["open"], f"{opened.get('runsDone')} runs; open: " + ", ".join(pl["name"] for pl in opened["places"] if pl["open"]))
        check("the keys that open something there are listed, and she has none", len(customs["keys"]) == 2 and not any(k["carried"] for k in customs["keys"]),
              ", ".join(k["name"] for k in customs["keys"]))
        without = next(c for c in customs["chances"] if c["type"] == "hardware")["hurtChance"]

        # A key found in a raid, then handed to her the way the game client moves it
        raid([USEC_STASH])
        key = next(i for i in pmc()["Inventory"]["items"] if i["_tpl"] == USEC_STASH)
        hers = next(i["_id"] for i in kit_items() if i.get("slotId") == "Pockets")
        moved = call("/client/game/profile/items/moving", {"data": [{"Action": "Move", "item": key["_id"], "to": {
            "id": hers, "container": "pocket2", "location": {"x": 0, "y": 0, "r": "Horizontal", "isSearched": True}}}], "tm": 2, "reload": 0})
        keyed = state()
        customs = next(pl for pl in keyed["places"] if pl["id"] == "customs")
        mine = next(k for k in customs["keys"] if k["tpl"] == USEC_STASH)
        check("a key put in her kit counts at its place", moved.get("err") == 0 and mine["carried"] and mine["usesLeft"] == 40 and customs["keys"][0]["tpl"] == USEC_STASH,
              f"{mine['name']}, {mine['usesLeft']} uses left")
        with_key = next(c for c in customs["chances"] if c["type"] == "hardware")["hurtChance"]
        elsewhere = next(c for c in keyed["places"][0]["chances"] if c["type"] == "hardware")["hurtChance"]
        check("a run with a key to use is more dangerous, there and only there", with_key > without and elsewhere == next(c for c in opened["places"][0]["chances"] if c["type"] == "hardware")["hurtChance"],
              f"Customs {without}% to {with_key}%")
        room = keyed.get("freeCells")
        call("/companions/runs/start", {"companionId": companion, "type": "hardware", "place": "customs"})
        raid()
        last = state().get("last") or {}
        behind = [f for f in last.get("found", []) if f["note"] == "behind a locked door"]
        check("she brings back what was behind the door, on top of the haul", last.get("place") == "customs" and len(behind) > 0, f"{listed(behind)} | all of it: {listed(last.get('found', []))} ({last.get('value')} roubles, {room} cells of room)")
        spent = next((u for u in last.get("used", []) if u["tpl"] == USEC_STASH), None)
        key_now = next((i for i in kit_items() if i["_tpl"] == USEC_STASH), None)
        check("and the key has one use less", spent is not None and spent["note"] == "1 use" and (key_now or {}).get("upd", {}).get("Key", {}).get("NumberOfUsages") == 1,
              f"{(spent or {}).get('note')}; on the key: {(key_now or {}).get('upd', {}).get('Key')}")

    if outcome == "hurt":
        print("== hurt")
        injury = after_state.get("injury") or {}
        check("she is benched with an injury", after_state.get("status") == "benched" and injury.get("raidsLeft", 0) >= 1, f"{injury.get('name')}, about {injury.get('raidsLeft')} raid(s)")
        again = call("/companions/runs/start", {"companionId": companion, "type": "food"})
        check("she won't go while hurt", again.get("status") == "benched" and "benched" in (again.get("said") or "").lower(), again.get("said") or "")
        # What she can be handed: med kits in the player's stash and in her own kit, each with what it would do
        offered = call("/companions/runs/meds", {"companionId": companion})
        meds = offered.get("meds", [])
        in_stash = [m for m in meds if not m["inKit"]]
        check("the meds in the stash are offered, with what is left in each and what it would do",
              len(in_stash) > 0 and all(kind(m["tpl"], MEDKIT) and m["note"].endswith(" HP") and (m["raids"] > 0 or m["fit"] or m["raids"] == 0) for m in in_stash)
              and offered.get("raidsLeft") == injury.get("raidsLeft"),
              ", ".join(f"{m['name']} ({m['note']}, {'her kit' if m['inKit'] else 'stash'}): " + ("fit at once" if m["fit"] else f"{m['raids']} raid(s) sooner") + (", more than she can use" if m["over"] else "") for m in meds))
        check("nothing the player is wearing is offered", all(m["id"] not in {i["_id"] for i in pmc()["Inventory"]["items"] if i.get("slotId") == "SecuredContainer"} for m in meds))
        nothing = call("/companions/runs/treat", {"companionId": companion})
        check("treating her with nothing picked is refused", nothing.get("ok") is False and nothing.get("code") == "run_no_med", json.dumps(nothing)[:120])
        spare = max(in_stash, key=lambda m: m["raids"])
        kept = call("/companions/runs/treat", {"companionId": companion, "itemId": spare["id"]})
        check("an item that is still in the stash was not handed over", kept.get("ok") is False and kept.get("code") == "run_med_kept", json.dumps(kept)[:160])
        # The game client destroys the item (its own "discard"), then tells us which one it was
        removed = call("/client/game/profile/items/moving", {"data": [{"Action": "Remove", "item": spare["id"]}], "tm": 2, "reload": 0})
        check("the game destroys the med kit", removed.get("err") == 0 and all(i["_id"] != spare["id"] for i in pmc()["Inventory"]["items"]))
        treated = call("/companions/runs/treat", {"companionId": companion, "itemId": spare["id"]})
        now = (treated.get("injury") or {}).get("raidsLeft", 0)
        check("she uses it, takes it grudgingly, and the player is told what it did",
              ("Hand it over" in (treated.get("said") or "") or treated.get("injury") is None) and spare["name"] in (treated.get("notice") or "")
              and now == injury["raidsLeft"] - spare["raids"],
              f"{injury['raidsLeft']} raid(s) to {now}: {treated.get('notice')} | {treated.get('said')}")
        twice = call("/companions/runs/treat", {"companionId": companion, "itemId": spare["id"]})
        check("the same item can't be counted twice", twice.get("ok") is False or twice.get("injury") is None or "rest is time" in (twice.get("said") or ""), json.dumps(twice)[:120])
        again = call("/companions/runs/meds", {"companionId": companion}) if treated.get("injury") else {}
        if treated.get("injury") and not treated["injury"]["canTreat"]:
            check("meds have done what they can, and she says so", not again.get("meds") and "rest is time" in (again.get("said") or ""), again.get("said") or "")
        elif treated.get("injury"):
            check("meds can still do more for this one", len(again.get("meds", [])) > 0, f"{len(again.get('meds', []))} offered")
        raids = 0
        while state().get("status") == "benched" and raids < 12:
            raid()
            raids += 1
        check("she heals over the player's raids", state().get("status") == "ready", f"{raids} raid(s)")
        notes = [m["text"] for m in call("/companions/chat/history", {"companionId": companion, "limit": 200}).get("messages", []) if m.get("role") == "event"]
        check("her chat says she is fit again", any("recovered" in n for n in notes))
        check("and she can be asked again", call("/companions/runs/start", {"companionId": companion, "type": "food"}).get("status") in ("asked", "ready"))

    print("\nALL PASSED" if failures == 0 else f"\n{failures} FAILED")
    sys.exit(1 if failures else 0)


if __name__ == "__main__":
    main()
