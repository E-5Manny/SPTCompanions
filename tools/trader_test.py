#!/usr/bin/env python3
"""Plays a story character's trader and first quest through the game's real routes.

    python3 tools/trader_test.py --session <profileId> [--base https://127.0.0.1:6969] [--mock http://127.0.0.1:8089]

ONLY use a throwaway test profile with a fresh character: this buys from the trader, hands over
items and completes her quest on it, the same as playing would.

Checks that the trader is offered to the profile with a picture and stock, that buying works, and
that her quest can be accepted, handed in and completed, with the standing reward and the note in
the story character's chat.

With --mock (tools/mock_llm.py, and the server configured to use it) it also finishes a task for
another trader and reads the prompt her comment was made from: she is told that a job was settled
and that the player was paid, not for which trader and not which task.
"""
import argparse
import json
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import zlib

ROUBLES = "5449016a4bdc2d6f028b456f"

args = None
failures = 0
CTX = ssl._create_unverified_context()


def call(path, body=None, method="POST"):
    raw = zlib.compress(json.dumps(body or {}).encode())
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    request = urllib.request.Request(args.base + path, data=raw if method == "POST" else None, headers=headers, method=method)
    with urllib.request.urlopen(request, context=CTX, timeout=120) as response:
        return json.loads(zlib.decompress(response.read()).decode("utf-8"))


def move(action):
    """One inventory/trade/quest action, the way the game client sends them."""
    return call("/client/game/profile/items/moving", {"data": [action], "tm": 2, "reload": 0})


def errors(response):
    data = response.get("data") or {}
    warnings = data.get("warnings") or []
    return response.get("err") != 0 or bool(warnings), f"err={response.get('err')} {response.get('errmsg') or ''} {warnings or ''}"


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail else ""))
    return ok


def finish_scene(companion_id, log):
    """Scripted scenes come first and close free chat, so play any waiting one through (first reply each time)."""
    scene = log.get("scene")
    played = 0
    while scene and played < 30:
        result = call("/companions/scene/choose", {"companionId": companion_id, "sceneId": scene["sceneId"],
                                                      "nodeId": scene["nodeId"], "choiceId": scene["choices"][0]["id"]})
        scene = result.get("scene")
        played += 1
    return played


def pmc():
    return next(p for p in call("/client/game/profile/list")["data"] if p.get("Info", {}).get("Side") != "Savage")


def stack(item):
    return (item.get("upd") or {}).get("StackObjectsCount", 1)


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a TEST profile")
    parser.add_argument("--base", default="https://127.0.0.1:6969")
    parser.add_argument("--trader", default="Rhea", help="the trader's nickname")
    parser.add_argument("--mock", help="address of tools/mock_llm.py, to check what the AI is told about a task for another trader")
    args = parser.parse_args()

    call("/client/game/start")
    locale = call("/client/locale/en")["data"]

    print("== trader")
    traders = call("/client/trading/api/traderSettings")["data"]
    trader = next((t for t in traders if t.get("nickname") == args.trader), None)
    if not check("trader is offered to this profile", trader is not None, f"{len(traders)} traders"):
        return 1
    tid = trader["_id"]
    check("name and description are localized", locale.get(f"{tid} Nickname") == args.trader and bool(locale.get(f"{tid} Description")),
          locale.get(f"{tid} Description", "")[:80])
    info = pmc().get("TradersInfo", {}).get(tid)
    check("profile knows the trader and she is unlocked", bool(info) and info.get("unlocked") is True, json.dumps(info))

    with urllib.request.urlopen(urllib.request.Request(args.base + trader["avatar"]), context=CTX, timeout=30) as response:
        image = response.read()
    kind = "PNG" if image[:4] == b"\x89PNG" else "JPEG" if image[:3] == b"\xff\xd8\xff" else "?"
    check("picture is served", kind != "?", f"{trader['avatar']} -> {kind}, {len(image)} bytes")

    print("\n== stock")
    assort = call(f"/client/trading/api/getTraderAssort/{tid}")["data"]
    offers = [i for i in assort["items"] if i.get("slotId") == "hideout"]
    names = [locale.get(f"{i['_tpl']} ShortName", i["_tpl"]) for i in offers]
    check("has offers", len(offers) > 0, f"{len(offers)}: {', '.join(names)}")

    offer = next(i for i in offers if assort["loyal_level_items"].get(i["_id"]) == 1)
    price = assort["barter_scheme"][offer["_id"]][0][0]["count"]
    profile = pmc()
    money = max((i for i in profile["Inventory"]["items"] if i["_tpl"] == ROUBLES), key=stack, default=None)
    before = sum(1 for i in profile["Inventory"]["items"] if i["_tpl"] == offer["_tpl"])
    if check("profile has roubles to pay with", money is not None and stack(money) >= price):
        bought = move({"Action": "TradingConfirm", "type": "buy_from_trader", "tid": tid, "item_id": offer["_id"], "count": 1,
                       "scheme_id": 0, "scheme_items": [{"id": money["_id"], "count": price}]})
        failed, detail = errors(bought)
        check(f"bought 1 {locale.get(offer['_tpl'] + ' Name', '?')} for {price} roubles", not failed, detail)
        after = sum(1 for i in pmc()["Inventory"]["items"] if i["_tpl"] == offer["_tpl"])
        check("the item arrived in the stash", after == before + 1, f"{before} -> {after}")

    # Her first-meeting scene, if it hasn't been played yet, would otherwise be in the way later
    boot = call("/companions/bootstrap")
    story = boot.get("activeCompanionId")
    if story:
        finish_scene(story, call("/companions/chat/history", {"companionId": story, "limit": 500}))

    print("\n== quest")
    quests = [q for q in call("/client/quest/list")["data"] if q.get("traderId") == tid]
    if not check("she offers a quest", len(quests) > 0, f"{len(quests)} available"):
        return 1
    quest = quests[0]
    qid = quest["_id"]
    print(f"  {locale.get(qid + ' name')!r}: {locale.get(qid + ' description', '')[:110]}...")
    conditions = quest["conditions"]["AvailableForFinish"]
    check("quest and objectives have text", bool(locale.get(f"{qid} name")) and bool(locale.get(f"{qid} description"))
          and all(locale.get(c["id"]) for c in conditions), str([locale.get(c["id"]) for c in conditions]))

    failed, detail = errors(move({"Action": "QuestAccept", "qid": qid, "type": "CONDITION"}))
    check("accepted", not failed, detail)

    for condition in conditions:
        remaining = int(condition["value"])
        items = [i for i in pmc()["Inventory"]["items"] if i["_tpl"] in condition["target"]]
        give = []
        for item in items:
            if remaining <= 0:
                break
            count = min(stack(item), remaining)
            give.append({"id": item["_id"], "count": count})
            remaining -= count
        if not check(f"has the items for '{locale.get(condition['id'])}'", remaining <= 0, f"{len(items)} matching item(s) in the profile"):
            continue
        failed, detail = errors(move({"Action": "QuestHandover", "qid": qid, "conditionId": condition["id"], "items": give}))
        check(f"handed over: {locale.get(condition['id'])}", not failed, detail)

    failed, detail = errors(move({"Action": "QuestComplete", "qid": qid, "removeExcessItems": True}))
    check("completed", not failed, detail)

    profile = pmc()
    status = next((q.get("status") for q in profile.get("Quests", []) if q.get("qid") == qid), None)
    check("quest is marked done in the profile", status in (4, "Success"), f"status={status}")
    standing = profile["TradersInfo"][tid].get("standing", 0)
    check("standing with her went up", standing > 0, f"standing={standing}")
    print(f"  she says: {locale.get(qid + ' successMessageText', '')[:120]}...")

    print("\n== story character hears about it")
    time.sleep(0.5)
    boot = call("/companions/bootstrap")
    active = boot.get("activeCompanionId")
    log = call("/companions/chat/history", {"companionId": active, "limit": 500}) if active else {"messages": []}
    notes = [m["text"] for m in log["messages"] if m["role"] == "event"]
    check("task note in the active companion's chat", any(args.trader in n and "Task completed" in n for n in notes), str(notes[-2:]))
    if log.get("scene"):
        after_note = log["messages"][-1]
        check("handing it in starts a scripted scene", after_note["role"] == "companion" and after_note.get("scripted") is True,
              after_note["text"][:90])
        played = finish_scene(active, log)
        check("the scene plays to its end", played > 0 and call("/companions/chat/history", {"companionId": active, "limit": 500}).get("scene") is None,
              f"{played} replies picked")
    elif log.get("pendingClientMessageId"):
        deadline = time.time() + 120
        while time.time() < deadline:
            job = call("/companions/chat/poll", {"companionId": active, "clientMessageId": log["pendingClientMessageId"]})
            if job.get("state") != "pending":
                break
            time.sleep(0.5)
        check("she comments on it by herself", job.get("state") == "done", json.dumps(job)[:200])

    if args.mock and active:
        print("\n== a task for another trader, as the AI is told about it")
        other, other_trader, other_name = "657315df034d76585f032e01", "Prapor", "Shooting Cans"
        failed, detail = errors(move({"Action": "QuestAccept", "qid": other, "type": "CONDITION"}))
        check(f"accepted '{other_name}' from {other_trader}", not failed, detail)
        failed, detail = errors(move({"Action": "QuestComplete", "qid": other, "removeExcessItems": True}))
        check("and completed it", not failed, detail)
        time.sleep(0.5)
        log = call("/companions/chat/history", {"companionId": active, "limit": 500})
        check("it waits for the player to be home", not any(other_name in m["text"] for m in log["messages"]))
        call("/companions/presence/skip", {"companionId": active, "kind": "later"})
        log = call("/companions/chat/history", {"companionId": active, "limit": 500})
        check("the note in her chat is the player's own, with the trader and the task", any(m["role"] == "event" and other_trader in m["text"] and other_name in m["text"] for m in log["messages"]))
        pending = log.get("pendingClientMessageId")
        check("she starts a comment of her own", bool(pending))
        deadline = time.time() + 60
        while pending and call("/companions/chat/poll", {"companionId": active, "clientMessageId": pending}).get("state") == "pending" and time.time() < deadline:
            time.sleep(0.3)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            sent = json.load(response)["messages"]
        last, everything = sent[-1]["content"], "\n".join(m["content"] for m in sent[1:])
        print(f"  the note she answers: {last[-330:]}")
        check("she is told a job was settled with one of the traders, and how little it rates", "settled a job with one of the traders" in last and "passing line" in last)
        check("not which trader, and not which task", other_name not in everything and f"for {other_trader}" not in everything and "Task completed" not in everything)
        check("her own job is hers to know about", f'delivered on the job {boot["companions"][0]["name"]} gave them' in everything)

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
