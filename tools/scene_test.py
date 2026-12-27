#!/usr/bin/env python3
"""Plays the story character's scripted scenes through the server and checks the rules around them.

    python3 tools/scene_test.py --session <profileId> [--base https://127.0.0.1:6969] [--choices 2,0,2]

Use a throwaway test profile with a fresh character whose chat with the story character is still
empty (a new profile, or press "New conversation" before the first scene was finished).

Checks that she asks for the player while a scene is waiting (what the chat bubble shows), that the
first meeting opens as a scene with written replies, that free chat and regenerate
are closed while it runs, that a stale click is refused, and that picking replies walks the scene
to its end and opens free chat. --choices picks which reply to take at each step (default: the
first each time); --transcript prints the conversation.
"""
import argparse
import json
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import uuid
import zlib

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


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a TEST profile")
    parser.add_argument("--base", default="https://127.0.0.1:6969")
    parser.add_argument("--character", default="rhea")
    parser.add_argument("--choices", default="", help="comma-separated reply numbers to pick, e.g. 2,0,1")
    parser.add_argument("--transcript", action="store_true")
    args = parser.parse_args()
    picks = [int(p) for p in args.choices.split(",") if p.strip() != ""]

    boot = post("/companions/bootstrap")
    ai = bool(boot.get("status", {}).get("aiConfigured"))
    cid = next((c["id"] for c in boot.get("companions", [])
                if (post("/companions/get", {"companionId": c["id"]}).get("companion") or {}).get("builtIn") == args.character), None)
    if cid is None:
        print("The story character is not in this profile.")
        return 1

    print("== she lets the player know (what the chat bubble asks)")
    waiting = post("/companions/attention")
    check("she is waiting before her chat was ever opened", (waiting.get("from") or {}).get("id") == cid and bool(waiting.get("sceneId")),
          json.dumps(waiting)[:200])

    print("\n== the first meeting is a scene")
    log = history(cid)
    scene = log.get("scene")
    if not check("a scene is waiting with written replies", bool(scene) and len(scene.get("choices", [])) >= 2, json.dumps(scene)[:200]):
        print("  (is this chat already past its first scene? Use a fresh profile.)")
        return 1
    opening = [m for m in log["messages"] if m["role"] == "companion"]
    check("she opens it, and the line is marked as scripted", len(opening) == 1 and opening[0].get("scripted") is True)
    check("it is the scene she was waiting with, and asking had not started it", waiting.get("sceneId") == scene["sceneId"])
    check("she keeps waiting while a reply is owed", post("/companions/attention").get("sceneId") == scene["sceneId"])
    check("no AI reply was started for it", not log.get("pendingClientMessageId"))
    check("opening the chat again doesn't restart it", len(history(cid)["messages"]) == len(log["messages"]))

    print("\n== free chat is closed while she waits")
    typed = post("/companions/chat/send", {"companionId": cid, "clientMessageId": uuid.uuid4().hex, "text": "I ignore her and leave the bunker."})
    check("typed message refused", typed.get("ok") is False and typed.get("code") == "scene_active", json.dumps(typed))
    regen = post("/companions/chat/regenerate", {"companionId": cid, "clientMessageId": uuid.uuid4().hex})
    check("regenerate refused", regen.get("ok") is False and regen.get("code") == "scene_active", json.dumps(regen))
    stale = post("/companions/scene/choose", {"companionId": cid, "sceneId": scene["sceneId"], "nodeId": "not-the-current-node", "choiceId": "0"})
    check("a click meant for another moment is refused", stale.get("code") == "scene_stale", json.dumps(stale))
    check("nothing was posted by any of that", len(history(cid)["messages"]) == len(log["messages"]))

    print("\n== picking replies walks the scene")
    transcript = [("her", opening[0]["text"])] if opening else []
    steps = 0
    while scene and steps < 30:
        pick = picks[steps] if steps < len(picks) else 0
        pick = min(pick, len(scene["choices"]) - 1)
        result = post("/companions/scene/choose", {"companionId": cid, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                   "choiceId": scene["choices"][pick]["id"]})
        if not result.get("ok"):
            check(f"step {steps + 1} accepted", False, json.dumps(result))
            break
        messages = result["messages"]
        ok = (len(messages) >= 2 and messages[0]["role"] == "user" and messages[0]["text"] == scene["choices"][pick]["text"].replace("{{user}}", boot.get("playerName", ""))
              and all(m["role"] == "companion" for m in messages[1:]) and all(m.get("scripted") for m in messages))
        check(f"step {steps + 1}: my reply posted, then {len(messages) - 1} line(s) from her", ok,
              f"picked {pick + 1} of {len(scene['choices'])}")
        transcript += [("me" if m["role"] == "user" else "her", m["text"]) for m in messages]
        scene = result.get("scene")
        steps += 1
    check("the scene came to an end", scene is None and steps > 0, f"{steps} replies picked")

    final = history(cid)
    check("no scene is waiting any more", final.get("scene") is None)
    after = post("/companions/attention")
    check("and she no longer asks for the player", after.get("ok") is True and after.get("from") is None, json.dumps(after)[:200])
    check("placeholders were filled in", not any("{{" in m["text"] for m in final["messages"]))

    print("\n== free chat opens afterwards")
    regen = post("/companions/chat/regenerate", {"companionId": cid, "clientMessageId": uuid.uuid4().hex})
    check("her scripted line can't be rerolled", regen.get("ok") is False and regen.get("code") != "scene_active", json.dumps(regen))
    mid = uuid.uuid4().hex
    sent = post("/companions/chat/send", {"companionId": cid, "clientMessageId": mid, "text": "Pull, then push. Got it."})
    if ai:
        check("typed message accepted", sent.get("ok") is True, json.dumps(sent)[:200])
        deadline = time.time() + 120
        while time.time() < deadline:
            job = post("/companions/chat/poll", {"companionId": cid, "clientMessageId": mid})
            if job.get("state") != "pending":
                break
            time.sleep(0.5)
        check("she answers freely", job.get("state") == "done", json.dumps(job)[:200])
    else:
        check("without AI there is simply no free chat", sent.get("code") == "not_configured", json.dumps(sent))

    if args.transcript:
        print("\n== transcript")
        for who, text in transcript:
            print(f"\n[{who}] {text}")

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
