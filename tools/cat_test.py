#!/usr/bin/env python3
"""Checks the hideout cat (Tarkin's Hideout Cat, a client mod) on a fresh TEST profile.

    python3 tools/cat_test.py --session <profileId> [--base https://127.0.0.1:6970] [--mock http://127.0.0.1:8089]

The game client says whether the cat mod is loaded (/companions/cat/report) and when the cat is
petted (/companions/cat/pet); this plays the client's part. Checks that nothing about the cat
happens without the mod, before the Nutrition unit is built, while that upgrade is still news, or
before her first meeting with the player; that her scene about the cat comes then, and the one about
petting it after the first pet; that the chat bar gets lines about the cat (and none once the mod is
gone); and, with --mock, what the AI is told. Run with "enableTravel": false in the test server's
config. Completes hideout upgrades on the profile without paying for them.
"""
import argparse
import json
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

KITCHEN = 8

args = None
failures = 0


def post(path, body=None):
    raw = zlib.compress(json.dumps(body or {}).encode())
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    request = urllib.request.Request(args.base + path, data=raw, headers=headers, method="POST")
    with urllib.request.urlopen(request, context=ssl._create_unverified_context(), timeout=120) as response:
        return json.loads(zlib.decompress(response.read()).decode("utf-8"))


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail else ""))
    return ok


def history(cid):
    return post("/companions/chat/history", {"companionId": cid, "limit": 500})


def finish_scene(cid, log, pick=0):
    scene, played = log.get("scene"), 0
    while scene and played < 30:
        choice = scene["choices"][min(pick, len(scene["choices"]) - 1)]["id"]
        scene = post("/companions/scene/choose", {"companionId": cid, "sceneId": scene["sceneId"], "nodeId": scene["nodeId"],
                                                   "choiceId": choice}).get("scene")
        played += 1
    return played


def settle(cid, log):
    pending = log.get("pendingClientMessageId")
    deadline = time.time() + 60
    while pending and time.time() < deadline:
        if post("/companions/chat/poll", {"companionId": cid, "clientMessageId": pending}).get("state") != "pending":
            return
        time.sleep(0.3)


def waiting():
    return post("/companions/attention").get("sceneId")


def report(present, coat="Orange"):
    return post("/companions/cat/report", {"present": present, "coat": coat if present else None})


def skip(cid, kind):
    return post("/companions/presence/skip", {"companionId": cid, "kind": kind})


def prompt_after(cid, text):
    sent = post("/companions/chat/send", {"companionId": cid, "clientMessageId": f"cat{time.time()}", "text": text})
    settle(cid, {"pendingClientMessageId": sent.get("clientMessageId")})
    with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
        return json.load(response)["messages"][0]["content"]


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a fresh TEST profile")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--mock", help="the mock AI's address, when the server is configured for it")
    args = parser.parse_args()

    boot = post("/companions/bootstrap")
    cid = boot["activeCompanionId"]
    card = json.load(open(__file__.rsplit("/", 2)[0] + "/Server/Characters/rhea/card.json"))["cat"]

    print("== no cat yet")
    check("the report is taken", report(True).get("ok") is True)
    check("no Nutrition unit: no scene about a cat", waiting() == "intro", str(waiting()))
    done = post("/client/game/profile/items/moving", {
        "data": [{"Action": "HideoutUpgradeComplete", "areaType": KITCHEN, "timestamp": int(time.time())}], "tm": 2, "reload": 0})
    check("Nutrition unit built", done.get("err") == 0, f"err={done.get('err')}")
    report(True)
    check("before her first meeting, the first meeting comes first", waiting() == "intro", str(waiting()))
    log = history(cid)
    finish_scene(cid, log)
    check("the Nutrition unit is still news she hasn't heard: no cat", waiting() is None, str(waiting()))
    check("no line about the cat before she has met it", post("/companions/presence/state", {"companionId": cid}).get("catLine") is None)

    print("\n== she meets the cat")
    skip(cid, "morning")
    check("home again (a skip): she has the cat's scene", waiting() == "hideout-cat", str(waiting()))
    log = history(cid)
    scene = log.get("scene") or {}
    check("opening her chat starts it", scene.get("sceneId") == "hideout-cat", json.dumps(scene)[:120])
    check("the tin, the herring", "herring" in log["messages"][-1]["text"].lower())
    finish_scene(cid, log, pick=1)
    log = history(cid)
    text = " ".join(m["text"] for m in log["messages"][-6:])
    check("she names it Herring", "Herring" in text)
    check("the scene is over and nothing else waits", log.get("scene") is None and waiting() is None)

    print("\n== petting it")
    report(True)
    check("no petting scene before a pet", waiting() is None)
    check("a pet is taken", post("/companions/cat/pet").get("ok") is True)
    check("the first pet has its scene", waiting() == "hideout-cat-petted", str(waiting()))
    finish_scene(cid, history(cid))
    post("/companions/cat/pet")
    check("only the first", waiting() is None, str(waiting()))

    print("\n== the cat beside her line")
    seen = set()
    for kind in ["evening", "morning"] * 5:
        skip(cid, kind)
        line = post("/companions/presence/state", {"companionId": cid}).get("catLine")
        if line:
            seen.add(line)
    settle(cid, history(cid))
    print(f"  lines: {sorted(seen)}")
    check("lines about the cat show up", len(seen) > 0)
    check("every one is from the card", all(l in card["lines"] + card["asleep"] for l in seen))

    if args.mock:
        print("\n== what the AI is told")
        prompt = prompt_after(cid, "How's the cat?")
        check("Herring is in the hideout section", "Herring, a ginger cat" in prompt, prompt[prompt.find("Herring") - 80:][:200])
        check("and that it lets the player pet it", "Herring lets" in prompt and "It still won't let" in prompt)

    print("\n== the mod taken out")
    report(False)
    state = post("/companions/presence/state", {"companionId": cid})
    check("no line about the cat", state.get("catLine") is None, str(state.get("catLine")))
    if args.mock:
        prompt = prompt_after(cid, "Anything new?")
        hideout = prompt[prompt.find("## The hideout right now"):]
        hideout = hideout[:hideout.find("\n## ", 5)]
        check("the AI isn't told of a cat", "Herring" not in hideout)
    post("/companions/cat/pet")
    check("nothing comes of a pet", waiting() is None)

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
