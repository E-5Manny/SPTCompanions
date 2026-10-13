#!/usr/bin/env python3
"""Tiny OpenAI-compatible mock for testing the Companions server mod without an API key.

    python3 tools/mock_llm.py [--port 8089]

Point the mod at it in config.json (local endpoints need no key), then restart the server:

    "apiBaseUrl": "http://127.0.0.1:8089/v1",
    "model": "mock"

Switch behavior while it runs:

    curl -s -X POST http://127.0.0.1:8089/control -d '{"mode": "401"}'

Modes: ok (default), 401, 402, 404, 500, 429-once (one 429, then ok), empty, length, garbage,
error200. Add "delay": <seconds> to make every reply slow. GET /last returns the last request body
the mod sent, which is handy for reading the exact prompt. GET /last-chat returns the last one that
was a chat reply (a memory update can follow a reply at once and would otherwise hide it).
"""
import argparse
import json
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

state = {"mode": "ok", "delay": 0.0, "count": 0, "last": None, "lastChat": None}
lock = threading.Lock()


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        pass

    def _send(self, status, payload, raw=False):
        body = payload.encode() if raw else json.dumps(payload).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.path == "/last":
            self._send(200, state["last"] or {})
        elif self.path == "/last-chat":
            self._send(200, state["lastChat"] or {})
        else:
            self._send(200, {"mode": state["mode"], "delay": state["delay"], "count": state["count"]})

    def do_POST(self):
        length = int(self.headers.get("Content-Length") or 0)
        body = json.loads(self.rfile.read(length) or b"{}")

        if self.path == "/control":
            with lock:
                state["mode"] = str(body.get("mode", state["mode"]))
                state["delay"] = float(body.get("delay", 0))
            self._send(200, {"mode": state["mode"], "delay": state["delay"]})
            return

        if not self.path.endswith("/chat/completions"):
            self._send(404, {"error": {"message": f"No such endpoint: {self.path}"}})
            return

        with lock:
            state["count"] += 1
            state["last"] = body
            system = next((m.get("content", "") for m in body.get("messages", []) if m.get("role") == "system"), "")
            if not system.startswith("You maintain the long-term memory"):
                state["lastChat"] = body
            count, mode, delay = state["count"], state["mode"], state["delay"]
            if mode == "429-once":
                state["mode"] = "ok"

        print(f"#{count} mode={mode} model={body.get('model')} messages={len(body.get('messages', []))} "
              f"auth={'yes' if self.headers.get('Authorization') else 'no'}", flush=True)
        if delay:
            time.sleep(delay)

        errors = {
            "401": (401, "No auth credentials found"),
            "402": (402, "Insufficient credits"),
            "404": (404, "No endpoints found for this model"),
            "500": (500, "Upstream exploded"),
            "429-once": (429, "Rate limit exceeded"),
        }
        if mode in errors:
            status, message = errors[mode]
            self._send(status, {"error": {"message": message, "code": status}})
            return
        if mode == "garbage":
            self._send(200, "<html>not json</html>", raw=True)
            return
        if mode == "error200":
            self._send(200, {"error": {"message": "Provider returned error"}})
            return

        messages = body.get("messages", [])
        system = messages[0]["content"] if messages else ""
        last_user = next((m["content"] for m in reversed(messages) if m["role"] == "user"), "")
        if mode in ("empty", "length"):
            content, finish = "", ("length" if mode == "length" else "stop")
        elif system.startswith("You maintain the long-term memory"):
            content, finish = f"- Mock memory #{count}: they talked a lot.\n- The player likes Customs.", "stop"
        else:
            content, finish = f"Mock reply #{count} to: {last_user[:60]}", "stop"

        self._send(200, {
            "id": f"mock-{count}",
            "object": "chat.completion",
            "model": body.get("model"),
            "choices": [{"index": 0, "message": {"role": "assistant", "content": content}, "finish_reason": finish}],
        })


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--port", type=int, default=8089)
    args = parser.parse_args()
    print(f"Mock LLM listening on http://127.0.0.1:{args.port}/v1", flush=True)
    ThreadingHTTPServer(("127.0.0.1", args.port), Handler).serve_forever()
