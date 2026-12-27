"""The request format of an SPT 5.0 server, for the test tools: import this and urllib.request.urlopen speaks it.

SPT 5.0 wants request bodies framed and shuffled on every route but the launcher's and a few others (the game does it
in SPT's own client code). Answers are asked for plain, and zipped again for the tools that unzip them.
"""
import io, struct, urllib.request, urllib.parse, zlib
_open = urllib.request.urlopen
OPEN = ("/launcher", "/client/metadata", "/v2/shop", "/files")
def entry(i): return ((1624453 * (417645 + i) + 1023920427) & (2**64 - 1)) % 2396496269
def shuffle(payload):
    f = bytearray(struct.pack("<i", len(payload)) + payload + b"\0" * 8)
    s = len(f) % 2731
    for i in range(len(f) - 1, 0, -1):
        j = entry(i + s) % i
        f[i], f[j] = f[j], f[i]
    return bytes(f)
class Answer:
    def __init__(self, r, pack): self.r, self.pack = r, pack
    def read(self, *a):
        d = self.r.read(*a); return zlib.compress(d, 1) if self.pack else d
    def __enter__(self): return self
    def __exit__(self, *a): self.r.close()
    def __getattr__(self, n): return getattr(self.r, n)
def urlopen(req, *a, **k):
    if isinstance(req, str): req = urllib.request.Request(req)
    u = urllib.parse.urlparse(req.full_url)
    if u.scheme != "https" or any(u.path.startswith(p) for p in OPEN): return _open(req, *a, **k)
    pack = req.get_header("Responsecompressed") != "0"
    req.add_header("Responsecompressed", "0")
    if req.data: 
        req.remove_header("Content-length"); req.data = shuffle(req.data)
    return Answer(_open(req, *a, **k), pack)
urllib.request.urlopen = urlopen
