#!/usr/bin/env python3
"""Exercises every /companions/* route against a running SPT server (no game needed).

    python3 tools/route_test.py --session <profileId> [--server-dir <game>/SPT_Runtime]

Use a throwaway test profile: the script creates companions named "Route Test ..." and deletes
them again (pass --keep to leave them for inspection).

Requests are zlib-compressed like the game client sends them; --plain uses the server's
uncompressed debug mode instead (requestcompressed/responsecompressed: 0).

AI steps run only when the server reports AI as configured. Useful extras:
    --memory-test 30           send 30 long messages and expect the long-term memory to update
    --expect-chat-failure TXT  expect replies to fail with an error containing TXT (bad key etc.)
"""
import argparse
import base64
import json
import os
import ssl
import struct
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)
import uuid
import zlib

args = None
failures = 0


def post(path, body=None):
    raw = json.dumps(body or {}).encode()
    headers = {"Content-Type": "application/json", "Cookie": f"PHPSESSID={args.session}"}
    if args.plain:
        headers["requestcompressed"] = "0"
        headers["responsecompressed"] = "0"
    else:
        raw = zlib.compress(raw)
    request = urllib.request.Request(args.base + path, data=raw, headers=headers, method="POST")
    with urllib.request.urlopen(request, context=ssl._create_unverified_context(), timeout=60) as response:
        data = response.read()
    if not args.plain:
        data = zlib.decompress(data)
    return json.loads(data.decode("utf-8"))


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  -- {detail}" if detail and (not ok or args.verbose) else ""))
    return ok


def section(title):
    print(f"\n== {title}")


def tiny_png():
    """A valid 2x2 red PNG."""
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    rows = b"".join(b"\x00" + b"\xff\x00\x00" * 2 for _ in range(2))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 2, 2, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b""))


def new_id():
    return uuid.uuid4().hex


def wait_for(companion_id, client_id, timeout=None):
    deadline = time.time() + (timeout or args.reply_timeout)
    while True:
        job = post("/companions/chat/poll", {"companionId": companion_id, "clientMessageId": client_id})
        if job.get("state") != "pending" or time.time() > deadline:
            return job
        time.sleep(0.5)


def history(companion_id, limit=200):
    return post("/companions/chat/history", {"companionId": companion_id, "limit": limit})


def profile_path(*parts):
    return os.path.join(args.server_dir, "user", "profiles", "companions", args.session, *parts)


def main():
    global args
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--session", required=True, help="profile id of a TEST profile")
    parser.add_argument("--base", default="https://127.0.0.1:6969")
    parser.add_argument("--server-dir", help="server folder (contains user/), to also check files on disk")
    parser.add_argument("--plain", action="store_true", help="send uncompressed JSON")
    parser.add_argument("--keep", action="store_true", help="don't delete the test companions")
    parser.add_argument("--memory-test", type=int, default=0, metavar="N")
    parser.add_argument("--expect-chat-failure", metavar="TEXT")
    parser.add_argument("--reply-timeout", type=int, default=120)
    parser.add_argument("-v", "--verbose", action="store_true")
    parser.add_argument("--mock", help="address of tools/mock_llm.py, to check that the player's profile reaches the AI")
    args = parser.parse_args()

    section("bootstrap")
    boot = post("/companions/bootstrap")
    check("bootstrap ok", boot.get("ok") is True, json.dumps(boot)[:300])
    check("mod version reported", bool(boot.get("modVersion")), boot.get("modVersion"))
    check("traits listed", len(boot.get("traits", [])) > 0, f"{len(boot.get('traits', []))} traits")
    status = boot.get("status", {})
    ai = bool(status.get("aiConfigured"))
    print(f"  player={boot.get('playerName')!r} ai={ai} provider={status.get('provider')!r} "
          f"model={status.get('model')!r} problem={status.get('problem')!r}")
    check("no apiKey field in bootstrap", '"apiKey"' not in json.dumps(boot))
    waiting = post("/companions/attention")
    check("attention ok (what the chat bubble asks)", waiting.get("ok") is True and ("from" in waiting) == ("kind" in waiting) == ("key" in waiting), json.dumps(waiting)[:200])
    before = {c["id"] for c in boot.get("companions", [])}
    had_active = boot.get("activeCompanionId")

    section("save / get")
    trait = boot["traits"][0]["id"]
    saved = post("/companions/save", {"companion": {
        "name": "Route Test Mira", "callsign": "Stitch", "tagline": "Ex-EMERCOM paramedic",
        "personality": "{{char}} is a blunt, tired paramedic who patched up {{user}} on Customs.",
        "scenario": "Back at the hideout.", "speechStyle": "Dry, short sentences.",
        "greeting": "Back already, {{user}}? It's {{char}}. Sit down, let me look at you.",
        "traits": [trait, "not-a-real-trait", trait],
    }})
    check("create ok", saved.get("ok") is True, json.dumps(saved)[:300])
    companion = saved.get("companion") or {}
    cid = companion.get("id", "")
    check("server assigned an id", len(cid) == 32, cid)
    check("unknown and duplicate traits dropped", companion.get("traits") == [trait], str(companion.get("traits")))

    boot = post("/companions/bootstrap")
    check("listed in roster", cid in {c["id"] for c in boot.get("companions", [])})
    if not had_active:
        check("first companion becomes active", boot.get("activeCompanionId") == cid)

    got = post("/companions/get", {"companionId": cid})
    check("get returns it", got.get("companion", {}).get("name") == "Route Test Mira")
    missing = post("/companions/get", {"companionId": "doesnotexist"})
    check("unknown id -> not_found", missing.get("ok") is False and missing.get("code") == "not_found", json.dumps(missing))

    companion["tagline"] = "Edited tagline"
    edited = post("/companions/save", {"companion": companion}).get("companion", {})
    check("update keeps the id", edited.get("id") == cid and edited.get("tagline") == "Edited tagline")
    check("update didn't add a companion", len(post("/companions/bootstrap")["companions"]) == len(before) + 1)

    section("portrait")
    png = tiny_png()
    set_result = post("/companions/portrait/set", {"companionId": cid, "fileName": "test.png",
                                                   "dataBase64": base64.b64encode(png).decode()})
    check("portrait/set ok", set_result.get("ok") is True and set_result.get("version") == 1, json.dumps(set_result))
    portrait = post("/companions/portrait/get", {"companionId": cid})
    check("portrait/get round-trips the bytes", base64.b64decode(portrait.get("dataBase64") or "") == png)
    bad = post("/companions/portrait/set", {"companionId": cid, "fileName": "x.txt",
                                            "dataBase64": base64.b64encode(b"just some text, not an image").decode()})
    check("non-image rejected with a message", bad.get("ok") is False and bool(bad.get("error")), json.dumps(bad))
    summary = next(c for c in post("/companions/bootstrap")["companions"] if c["id"] == cid)
    check("roster shows portrait version", summary.get("portraitVersion") == 1, str(summary))
    cleared = post("/companions/portrait/clear", {"companionId": cid})
    check("portrait/clear ok", cleared.get("ok") is True and cleared.get("version") == 2, json.dumps(cleared))
    check("portrait gone after clear", not post("/companions/portrait/get", {"companionId": cid}).get("dataBase64"))
    post("/companions/portrait/set", {"companionId": cid, "fileName": "test.png", "dataBase64": base64.b64encode(png).decode()})

    section("chat history")
    log = history(cid)
    messages = log.get("messages", [])
    check("history ok", log.get("ok") is True, json.dumps(log)[:300])
    greeting = messages[0]["text"] if messages else ""
    check("greeting opens the chat", len(messages) == 1 and messages[0]["role"] == "companion", greeting)
    check("placeholders filled in greeting",
          "{{" not in greeting and "Route Test Mira" in greeting and boot.get("playerName", "?") in greeting, greeting)
    check("greeting not duplicated on reload", len(history(cid)["messages"]) == 1)
    if had_active:
        # The story character's first meeting is a scene: what it says can't be rewritten or removed
        scripted = next((m for m in history(had_active)["messages"] if m.get("scripted")), None)
        if check("story character's first scene has scripted lines", scripted is not None):
            locked = post("/companions/chat/edit", {"companionId": had_active, "messageId": scripted["id"], "text": "Changed."})
            check("scripted line can't be edited", locked.get("code") == "locked", json.dumps(locked))
            locked = post("/companions/chat/delete", {"companionId": had_active, "messageId": scripted["id"]})
            check("scripted line can't be deleted", locked.get("code") == "locked", json.dumps(locked))

    section("chat send")
    empty = post("/companions/chat/send", {"companionId": cid, "clientMessageId": new_id(), "text": "   "})
    check("empty message rejected", empty.get("ok") is False, json.dumps(empty))
    no_id = post("/companions/chat/send", {"companionId": cid, "text": "hi"})
    check("missing message id rejected", no_id.get("ok") is False, json.dumps(no_id))

    if not ai:
        refused = post("/companions/chat/send", {"companionId": cid, "clientMessageId": new_id(), "text": "hello"})
        check("send without AI -> not_configured", refused.get("code") == "not_configured", json.dumps(refused))
        check("...and nothing was stored", len(history(cid)["messages"]) == 1)
        print("  (AI is not configured: skipping reply, regenerate and memory tests)")
    elif args.expect_chat_failure is not None:
        mid = new_id()
        post("/companions/chat/send", {"companionId": cid, "clientMessageId": mid, "text": "Are you there?"})
        job = wait_for(cid, mid)
        error = job.get("error") or ""
        print(f"  error shown to the player: {error!r}")
        check("reply failed as expected", job.get("state") == "failed", json.dumps(job)[:300])
        check("error is readable", args.expect_chat_failure.lower() in error.lower() and "Exception" not in error
              and "   at " not in error, error)
        check("player's message kept after a failure", history(cid)["messages"][-1]["role"] == "user")
    else:
        mid = new_id()
        first = post("/companions/chat/send", {"companionId": cid, "clientMessageId": mid, "text": "How was your day?"})
        check("send accepted", first.get("ok") is True and first.get("state") in ("pending", "done"), json.dumps(first)[:300])
        check("stored user message echoed", (first.get("userMessage") or {}).get("clientMessageId") == mid)
        again = post("/companions/chat/send", {"companionId": cid, "clientMessageId": mid, "text": "How was your day?"})
        check("same clientMessageId returns the same job", again.get("ok") is True and again.get("clientMessageId") == mid)
        if first.get("state") == "pending":
            busy = post("/companions/chat/send", {"companionId": cid, "clientMessageId": new_id(), "text": "Hello??"})
            if busy.get("ok") is False:
                check("second message while generating -> busy", busy.get("code") == "busy", json.dumps(busy))
            else:
                wait_for(cid, busy["clientMessageId"])
            pending = history(cid).get("pendingClientMessageId")
            check("history reports the pending reply", pending in (mid, None), str(pending))

        job = wait_for(cid, mid)
        check("reply arrived", job.get("state") == "done" and bool((job.get("reply") or {}).get("text")), json.dumps(job)[:400])
        print(f"  reply: {((job.get('reply') or {}).get('text') or '')[:200]!r}")
        messages = history(cid)["messages"]
        mine = [m for m in messages if m.get("clientMessageId") == mid]
        check("message stored exactly once", len(mine) == 1, f"{len(mine)} copies")
        check("conversation ends with the reply", messages[-1]["role"] == "companion", messages[-1]["role"])

        section("chat regenerate")
        count, old_reply = len(messages), messages[-1]
        rid = new_id()
        regen = post("/companions/chat/regenerate", {"companionId": cid, "clientMessageId": rid})
        check("regenerate accepted", regen.get("ok") is True, json.dumps(regen)[:300])
        job = wait_for(cid, rid)
        check("regenerated reply arrived", job.get("state") == "done", json.dumps(job)[:400])
        messages = history(cid)["messages"]
        check("old reply replaced, not appended", len(messages) == count and messages[-1]["id"] != old_reply["id"],
              f"{count} -> {len(messages)} messages")
        lost = post("/companions/chat/poll", {"companionId": cid, "clientMessageId": new_id()})
        check("polling an unknown id fails readably", lost.get("state") == "failed" and bool(lost.get("error")), json.dumps(lost))

        section("chat edit and delete")
        mine = next(m for m in reversed(messages) if m["role"] == "user")
        edited = post("/companions/chat/edit", {"companionId": cid, "messageId": mine["id"], "text": "  How was your night?  "})
        check("player's message edited", edited.get("ok") is True and (edited.get("message") or {}).get("text") == "How was your night?",
              json.dumps(edited)[:300])
        theirs = messages[-1]
        edited = post("/companions/chat/edit", {"companionId": cid, "messageId": theirs["id"], "text": "*Shrugs.* \"Quiet.\""})
        check("her reply edited", edited.get("ok") is True, json.dumps(edited)[:300])
        after = {m["id"]: m for m in history(cid)["messages"]}
        check("edits stored", after[mine["id"]]["text"] == "How was your night?" and after[theirs["id"]]["text"] == "*Shrugs.* \"Quiet.\"")
        empty = post("/companions/chat/edit", {"companionId": cid, "messageId": mine["id"], "text": "   "})
        check("empty edit refused", empty.get("ok") is False, json.dumps(empty))
        unknown = post("/companions/chat/delete", {"companionId": cid, "messageId": new_id()})
        check("unknown message -> not_found", unknown.get("code") == "not_found", json.dumps(unknown))
        count = len(after)
        deleted = post("/companions/chat/delete", {"companionId": cid, "messageId": mine["id"]})
        check("player's message deleted", deleted.get("ok") is True, json.dumps(deleted))
        left = history(cid)["messages"]
        check("one message fewer, the rest in order", len(left) == count - 1 and all(m["id"] != mine["id"] for m in left),
              f"{count} -> {len(left)} messages")

        if args.memory_test:
            section(f"long-term memory ({args.memory_test} long messages)")
            filler = "I ran Customs again and want to tell you every detail of it. " * 25
            for i in range(args.memory_test):
                mid = new_id()
                post("/companions/chat/send", {"companionId": cid, "clientMessageId": mid, "text": f"Story {i + 1}: {filler}"})
                job = wait_for(cid, mid)
                if job.get("state") != "done":
                    check(f"message {i + 1} answered", False, json.dumps(job)[:300])
                    break
            deadline = time.time() + args.reply_timeout
            while True:
                current = post("/companions/get", {"companionId": cid})["companion"]
                if current.get("memorizedMessageCount", 0) > 0 or time.time() > deadline:
                    break
                time.sleep(1)
            total = len(history(cid, 500)["messages"])
            check("memory written", bool(current.get("memory")), (current.get("memory") or "")[:200])
            check("memorizedMessageCount advanced", 0 < current.get("memorizedMessageCount", 0) < total,
                  f"{current.get('memorizedMessageCount')} of {total} messages folded")
            print(f"  memory: {(current.get('memory') or '')[:300]!r}")
            folded = current.get("memorizedMessageCount", 0)
            if folded > 0:
                old = history(cid, 500)["messages"][0]
                post("/companions/chat/delete", {"companionId": cid, "messageId": old["id"]})
                current = post("/companions/get", {"companionId": cid})["companion"]
                check("deleting a remembered message moves the memory line back",
                      current.get("memorizedMessageCount") == folded - 1, f"{folded} -> {current.get('memorizedMessageCount')}")

    section("chat reset")
    reset = post("/companions/chat/reset", {"companionId": cid, "clearMemory": True})
    check("reset ok", reset.get("ok") is True, json.dumps(reset))
    messages = history(cid)["messages"]
    check("conversation starts over with the greeting", len(messages) == 1 and messages[0]["role"] == "companion",
          f"{len(messages)} messages")
    current = post("/companions/get", {"companionId": cid})["companion"]
    check("memory cleared", current.get("memory") == "" and current.get("memorizedMessageCount") == 0)

    if args.server_dir:
        section("files on disk")
        for label, path in (("companions.json", profile_path("companions.json")),
                            ("chat log", profile_path("chat", f"{cid}.json")),
                            ("portrait", profile_path("portraits", f"{cid}.png"))):
            check(f"{label} exists", os.path.isfile(path), path)
        stored = open(profile_path("companions.json"), encoding="utf-8").read()
        check("companions.json is valid JSON with our companion", cid in {c["id"] for c in json.loads(stored)["companions"]})

    section("player profile")
    nickname = post("/companions/bootstrap").get("nickname")
    check("with no profile she knows the player by their PMC's name", boot.get("playerName") == nickname and bool(nickname), f"{boot.get('playerName')} / {nickname}")
    profile = {"name": "Kat", "gender": "woman", "pronouns": "she/her", "age": "31",
               "appearance": "Short, broad shoulders, a burn scar on the left hand.", "background": "Ex-firefighter from Norvinsk.\nCame back for her brother."}
    saved = post("/companions/player/save", {"player": dict(profile, name="  Kat  ", age="31" * 20)})
    check("the profile saves, trimmed and kept to its limits", saved.get("ok") is True and saved["player"]["name"] == "Kat" and len(saved["player"]["age"]) == 20
          and saved["player"]["background"] == profile["background"] and saved.get("playerName") == "Kat", json.dumps(saved)[:200])
    again = post("/companions/bootstrap")
    check("bootstrap gives it back, with the name she now uses", again.get("playerName") == "Kat" and again.get("nickname") == nickname
          and again.get("player", {}).get("pronouns") == "she/her", json.dumps(again.get("player"))[:160])
    if args.mock:
        client_id = new_id()
        post("/companions/chat/send", {"companionId": cid, "clientMessageId": client_id, "text": "Do you remember my name?"})
        wait_for(cid, client_id)
        with urllib.request.urlopen(args.mock + "/last-chat", timeout=10) as response:
            sent = json.load(response)["messages"]
        system = sent[0]["content"]
        check("the AI is told who the player is, under the name they gave", "## Kat, as Kat describes themselves" in system
              and "- Looks: Short, broad shoulders" in system and "- Pronouns: she/her" in system)
        check("and which pronouns to use", "Kat's pronouns are she/her" in system)
        check("and calls them by that name, not the PMC's", "Kat is a " in system and f"{nickname} is a " not in system)
    cleared = post("/companions/player/save", {"player": {}})
    check("an empty profile goes back to the PMC's name", cleared.get("playerName") == nickname and post("/companions/bootstrap").get("playerName") == nickname)

    section("setActive / delete")
    other = post("/companions/save", {"companion": {"name": "Route Test Second"}})["companion"]["id"]
    check("setActive ok", post("/companions/setActive", {"companionId": other}).get("ok") is True)
    check("but the story character stays the active one", post("/companions/bootstrap").get("activeCompanionId") == had_active and had_active is not None)
    check("setActive unknown id -> not_found", post("/companions/setActive", {"companionId": "nope"}).get("code") == "not_found")
    if args.keep:
        print("  (--keep: leaving the test companions in place)")
    else:
        check("delete active companion ok", post("/companions/delete", {"companionId": other}).get("ok") is True)
        boot = post("/companions/bootstrap")
        check("active falls back to a remaining companion", boot.get("activeCompanionId") in {c["id"] for c in boot["companions"]})
        check("delete ok", post("/companions/delete", {"companionId": cid}).get("ok") is True)
        check("gone after delete", post("/companions/get", {"companionId": cid}).get("code") == "not_found")
        check("roster back to where it started", {c["id"] for c in post("/companions/bootstrap")["companions"]} == before)
        check("deleting again -> not_found", post("/companions/delete", {"companionId": cid}).get("code") == "not_found")
        if args.server_dir:
            check("chat log removed", not os.path.exists(profile_path("chat", f"{cid}.json")))
            check("portrait removed", not os.path.exists(profile_path("portraits", f"{cid}.png")))

    print(f"\n{'ALL PASSED' if failures == 0 else f'{failures} CHECK(S) FAILED'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
