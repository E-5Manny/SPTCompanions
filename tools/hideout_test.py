#!/usr/bin/env python3
"""Checks the built-in story character and her reactions to hideout upgrades.

    python3 tools/hideout_test.py --session <profileId> [--base https://127.0.0.1:6969]

ONLY use a throwaway test profile with a created character: this completes hideout upgrades on it
through the game's real route (/client/game/profile/items/moving), without paying for them.

Checks that the shipped character exists and can't be dismissed, that finishing an upgrade posts a
note in her chat once the player is home (here: a time skip), that she comments on it by herself the
next time her chat is opened (when the server has AI configured), and that an area she has a
scripted scene for starts that scene instead.
"""
import argparse
import json
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

WATER_COLLECTOR, GENERATOR, MEDSTATION, HEATING = 6, 4, 7, 5

args = None
failures = 0


def post(path, body=None):
    raw = zlib.compress(json.dumps(body or {}).encode())
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    request = urllib.request.Request(args.base + path, data=raw, headers=headers, method="POST")
    with urllib.request.urlopen(request, context=ssl._create_unverified_context(), timeout=60) as response:
        return json.loads(zlib.decompress(response.read()).decode("utf-8"))


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail else ""))
    return ok


def history(companion_id):
    return post("/companions/chat/history", {"companionId": companion_id, "limit": 500})


def complete_upgrade(area):
    return post("/client/game/profile/items/moving", {
        "data": [{"Action": "HideoutUpgradeComplete", "areaType": area, "timestamp": int(time.time())}],
        "tm": 2, "reload": 0,
    })


def come_home(companion_id):
    """News of the hideout waits for the player to be home: a time skip brings it (to a morning, when she is up)."""
    return post("/companions/presence/skip", {"companionId": companion_id, "kind": "morning"})


def finish_scene(companion_id, log):
    """Scripted scenes come first and close free chat, so play any waiting one through (first reply each time)."""
    scene = log.get("scene")
    played = 0
    while scene and played < 30:
        result = post("/companions/scene/choose", {"companionId": companion_id, "sceneId": scene["sceneId"],
                                                      "nodeId": scene["nodeId"], "choiceId": scene["choices"][0]["id"]})
        scene = result.get("scene")
        played += 1
    return played


def wait_for(companion_id, client_id):
    deadline = time.time() + args.reply_timeout
    while True:
        job = post("/companions/chat/poll", {"companionId": companion_id, "clientMessageId": client_id})
        if job.get("state") != "pending" or time.time() > deadline:
            return job
        time.sleep(0.5)


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a TEST profile")
    parser.add_argument("--base", default="https://127.0.0.1:6969")
    parser.add_argument("--character", default="rhea", help="id of the shipped character card")
    parser.add_argument("--reply-timeout", type=int, default=120)
    args = parser.parse_args()

    print("== built-in character")
    boot = post("/companions/bootstrap")
    ai = bool(boot.get("status", {}).get("aiConfigured"))
    companion = None
    for summary in boot.get("companions", []):
        full = post("/companions/get", {"companionId": summary["id"]}).get("companion") or {}
        if full.get("builtIn") == args.character:
            companion = full
    if not check("shipped character is in the roster", companion is not None, f"{len(boot.get('companions', []))} companions"):
        return 1
    cid = companion["id"]
    print(f"  {companion['name']} ({companion.get('callsign')}), card v{companion.get('cardVersion')}, story stage {companion.get('storyStage')}")
    check("card text applied", "How she and {{user}} met" in companion.get("personality", ""))
    refused = post("/companions/delete", {"companionId": cid})
    check("can't be dismissed", refused.get("ok") is False and refused.get("code") == "built_in", json.dumps(refused))
    if boot.get("activeCompanionId") != cid:
        post("/companions/setActive", {"companionId": cid})
        print("  (made her the active companion so she receives the notes)")

    print("\n== hideout upgrade notes")
    first = history(cid)
    if finish_scene(cid, first):
        print("  (played through a waiting scripted scene first)")
        first = history(cid)
    if first.get("pendingClientMessageId"):
        wait_for(cid, first["pendingClientMessageId"])  # an older note she is still answering
    before = history(cid)["messages"]

    done = complete_upgrade(WATER_COLLECTOR)
    check("upgrade accepted by the server", done.get("err") == 0, f"err={done.get('err')} {done.get('errmsg') or ''}")
    time.sleep(0.5)
    check("the note waits for the player to be home", len(history(cid)["messages"]) == len(before))
    come_home(cid)

    log = history(cid)
    notes = [m["text"] for m in log["messages"][len(before):] if m["role"] == "event"]
    print(f"  notes: {notes}")
    check("a note for the time passing, then the upgrade", len(notes) == 2 and "Water collector" in notes[1], str(notes))
    check("an area without a scene starts none", log.get("scene") is None)

    print("\n== she brings it up herself")
    if not ai:
        check("no reply attempted without AI", not log.get("pendingClientMessageId"))
        print("  (AI is not configured: the notes still appear, she just doesn't comment)")
    else:
        pending = log.get("pendingClientMessageId")
        if check("opening the chat starts a reply", bool(pending), json.dumps({k: v for k, v in log.items() if k != 'messages'})):
            job = wait_for(cid, pending)
            check("reply arrived", job.get("state") == "done" and bool((job.get("reply") or {}).get("text")), json.dumps(job)[:300])
            print(f"  reply: {((job.get('reply') or {}).get('text') or '')[:300]!r}")
            after = history(cid)
            check("reply follows the note", after["messages"][-1]["role"] == "companion")
            check("opening the chat again doesn't repeat it", not after.get("pendingClientMessageId")
                  and len(history(cid)["messages"]) == len(after["messages"]))

    print("\n== areas she has a scene for")
    before = history(cid)["messages"]
    for area in (GENERATOR, MEDSTATION):
        done = complete_upgrade(area)
        check("upgrade accepted by the server", done.get("err") == 0, f"err={done.get('err')} {done.get('errmsg') or ''}")
        time.sleep(0.5)
    check("no scene before the player is home", history(cid).get("scene") is None and post("/companions/attention").get("from") is None)
    come_home(cid)
    for expected in ("hideout-generator", "hideout-medstation"):
        waiting = post("/companions/attention")
        check(f"she asks for the player with '{expected}'", (waiting.get("from") or {}).get("id") == cid and waiting.get("sceneId") == expected,
              json.dumps(waiting)[:160])
        log = history(cid)
        scene = log.get("scene") or {}
        check(f"opening the chat starts '{expected}'", scene.get("sceneId") == expected and log["messages"][-1].get("scripted") is True,
              json.dumps(scene)[:120])
        check("no AI reply is started over a scene", not log.get("pendingClientMessageId"))
        finish_scene(cid, log)
    log = history(cid)
    notes = [m["text"] for m in log["messages"][len(before):] if m["role"] == "event"]
    check("both notes were posted too", len(notes) == 3 and "Generator" in notes[1] and "Medstation" in notes[2], str(notes))
    check("both scenes are over", log.get("scene") is None)
    check("and she no longer asks for the player", post("/companions/attention").get("from") is None)
    complete_upgrade(GENERATOR)
    time.sleep(0.5)
    come_home(cid)
    check("a later level without a scene of its own starts none", history(cid).get("scene") is None)

    print("\n== a scene belongs to one level")
    complete_upgrade(MEDSTATION)
    time.sleep(0.5)
    come_home(cid)
    log = history(cid)
    check("level 2 starts the scene written for level 2", (log.get("scene") or {}).get("sceneId") == "hideout-medstation-2",
          json.dumps(log.get("scene"))[:120])
    finish_scene(cid, log)
    complete_upgrade(HEATING)
    complete_upgrade(HEATING)
    time.sleep(0.5)
    come_home(cid)
    log = history(cid)
    check("two levels while out: only the level it stands at has its scene", (log.get("scene") or {}).get("sceneId") == "hideout-heating-2",
          json.dumps(log.get("scene"))[:120])
    finish_scene(cid, log)
    check("and the other is not played", history(cid).get("scene") is None)

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
