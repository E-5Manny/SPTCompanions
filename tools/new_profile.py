#!/usr/bin/env python3
"""Creates a fresh character on a TEST server and prints its profile id.

    python3 tools/new_profile.py --server-dir <test server folder> [--base https://127.0.0.1:6970] [--side Usec]

Registers an account with a random name, creates a Standard-edition character on it and prints the
profile id, ready for --session in the other tools. The server has no route that returns the id, so
it is read from the new file in <server>/user/profiles/. Never point this at the server you play on.
"""
import argparse
import glob
import json
import os
import secrets
import ssl
import sys
import time
import urllib.request
import wire  # noqa: F401  (SPT 5.0 request format)

CTX = ssl._create_unverified_context()


def call(base, path, body, session=None):
    headers = {"Content-Type": "application/json", "requestcompressed": "0", "responsecompressed": "0"}
    if session:
        headers["Cookie"] = f"PHPSESSID={session}"
    request = urllib.request.Request(base + path, data=json.dumps(body).encode(), headers=headers, method="POST")
    with urllib.request.urlopen(request, context=CTX, timeout=60) as response:
        raw = response.read().decode()
    try:
        return json.loads(raw)
    except ValueError:
        return raw


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--server-dir", required=True, help="the test server's folder (contains user/)")
    parser.add_argument("--base", default="https://127.0.0.1:6970")
    parser.add_argument("--side", default="Usec", choices=["Usec", "Bear"])
    args = parser.parse_args()

    name = "test" + secrets.token_hex(3)
    call(args.base, "/launcher/v2/register", {"username": name, "password": "test", "edition": "Standard"})
    profile_id = None
    for _ in range(40):
        for path in glob.glob(os.path.join(args.server_dir, "user", "profiles", "*.json")):
            with open(path, encoding="utf-8") as f:
                if json.load(f).get("info", {}).get("username") == name:
                    profile_id = os.path.basename(path)[:-5]
        if profile_id:
            break
        time.sleep(0.25)
    if not profile_id:
        sys.exit("The account was registered but its profile file never appeared.")

    # Leave out sptForcePrestigeLevel: sending it makes the create fail
    created = call(args.base, "/client/game/profile/create",
                   {"side": args.side, "nickname": name, "headId": "5cde96047d6c8b20b577f016", "voiceId": "5fc1221a95572123ae7384a2"},
                   profile_id)
    if not isinstance(created, dict) or created.get("err") != 0:
        sys.exit(f"Creating the character failed: {str(created)[:200]}")
    print(profile_id)
    return 0


if __name__ == "__main__":
    sys.exit(main())
