#!/usr/bin/env python3
"""AoQ Mod Manager v2 fixture server (WP8, DESIGN.md 11.3). Python stdlib only, bound to 127.0.0.1 only.

Started and stopped by the job's tools/dev.sh (`dev.sh fixture X start <scenario> | stop | log | url`); port
18700 + index of the instance letter (A=18700 ... F=18705, H=18706). Run by hand:

    python3 -I tests/fixture_server.py --scenario basic --port 18799 [--log FILE]

Serves
  /<file>                tests/fixtures/<scenario>/<file> (registry.json, registry2.json, registry-pcvr.json, ...).
                         In .json files the placeholder __BASE__ is replaced by http://127.0.0.1:<port>.
  /a/<file>              tests/fixtures/_artifacts/<file> (DLLs, zips, img/*.png)
  ETag (sha1 of the served bytes) + Last-Modified, If-None-Match / If-Modified-Since -> 304; GET and HEAD.
Failure routes (a prefix in front of any path above, e.g. /flaky/registry.json or /badhash/a/MMFixtureA-1.1.0.dll)
  /slow/[<secs>/]<path>  waits <secs> (default --slow-delay 2) before the headers, then sends the body throttled
                         to --slow-bps bytes/s (default 1024)
  /truncate/<path>       full Content-Length, half the body, then the connection is closed
  /flaky/[<n>/]<path>    HTTP 500 for the first <n> requests (default --flaky-n 2) of that path, then normal
  /badhash/<path>        same size, different bytes (one byte flipped): SHA-256 mismatch
  /redirect/<path>       302 to /<path> on this server (an allowed redirect)
  /redirect-http/<path>  302 to http://redirect-target.invalid/<path> (plain-http, non-loopback: must be refused)
  /404/<path>            404
Registry services (like the Worker in server/src): GET /dl/<id>/<version>[/<platform>[/<n>]][?r=...] -> 302 to the artifact
  URL in this scenario's registry.json (404 if unknown); POST /telemetry -> 204, the JSON body is logged on the next
  log line as "    body=<compact json>"; POST /404/telemetry -> 404.
Control
  /_health               {"ok":true,"scenario":...,"port":...}
  /_reset                resets the /flaky/ counters
Every request is appended to --log as one line:
  <iso time> <method> <path> <status> <bytes> inm=<0|1> ims=<0|1> ua="<user agent>"
"""
import argparse
import email.utils
import hashlib
import json
import os
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import unquote, urlsplit

HERE = os.path.dirname(os.path.abspath(__file__))
FIXTURES = os.path.join(HERE, "fixtures")
ARTIFACTS = os.path.join(FIXTURES, "_artifacts")
PLACEHOLDER = b"__BASE__"
CTYPES = {".json": "application/json; charset=utf-8", ".png": "image/png", ".jpg": "image/jpeg", ".txt": "text/plain; charset=utf-8",
          ".md": "text/markdown; charset=utf-8", ".zip": "application/zip"}


class State:
    def __init__(self, args):
        self.args = args
        self.scenario_dir = os.path.join(FIXTURES, args.scenario)
        self.base = ("http://127.0.0.1:%d" % args.port).encode()
        self.flaky = {}
        self.lock = threading.Lock()
        self.log = open(args.log, "a", buffering=1, encoding="utf-8") if args.log else None

    def write_log(self, line):
        if self.log:
            with self.lock:
                self.log.write(line + "\n")
        if self.args.verbose:
            sys.stderr.write(line + "\n")


def safe_join(root, rel):
    """Path under root or None (no .., no absolute paths, no hidden files)."""
    parts = [p for p in rel.split("/") if p not in ("",)]
    if not parts or any(p in (".", "..") or p.startswith(".") or "\\" in p or "\x00" in p for p in parts):
        return None
    full = os.path.realpath(os.path.join(root, *parts))
    root_r = os.path.realpath(root)
    if not full.startswith(root_r + os.sep) or not os.path.isfile(full):
        return None
    return full


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    server_version = "AoQMMFixture/1.0"
    st = None  # State, set in main

    def log_message(self, fmt, *args):  # silence the default stderr log
        pass

    # ---- helpers ----
    def _log(self, status, nbytes):
        st = self.st
        ua = (self.headers.get("User-Agent") or "").replace('"', "'")
        st.write_log('%s %s %s %d %d inm=%d ims=%d ua="%s"' % (
            time.strftime("%Y-%m-%dT%H:%M:%S"), self.command, self.path, status, nbytes,
            1 if self.headers.get("If-None-Match") else 0, 1 if self.headers.get("If-Modified-Since") else 0, ua))

    def _simple(self, status, body=b"", ctype="text/plain; charset=utf-8", extra=None):
        if isinstance(body, str):
            body = body.encode()
        self.send_response(status)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        for k, v in (extra or {}).items():
            self.send_header(k, v)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)
        self._log(status, 0 if self.command == "HEAD" else len(body))

    def _resolve(self, rel):
        """-> (bytes, mtime, ctype) or None."""
        if rel.startswith("a/"):
            p = safe_join(ARTIFACTS, rel[2:])
        else:
            p = safe_join(self.st.scenario_dir, rel)
        if not p:
            return None
        with open(p, "rb") as f:
            data = f.read()
        ext = os.path.splitext(p)[1].lower()
        if ext == ".json":
            data = data.replace(PLACEHOLDER, self.st.base)
        return data, os.path.getmtime(p), CTYPES.get(ext, "application/octet-stream")

    # ---- methods ----
    def do_HEAD(self):
        self._serve()

    def do_GET(self):
        self._serve()

    def _not_allowed(self):
        self._simple(405, "method not allowed\n", extra={"Allow": "GET, HEAD"})

    do_PUT = do_DELETE = do_PATCH = do_OPTIONS = _not_allowed

    def do_POST(self):
        """POST /telemetry (and /404/telemetry): the Mod Manager's usage stats. The body is logged on the request line."""
        try:
            path = unquote(urlsplit(self.path).path)
        except Exception:
            return self._simple(400, "bad request\n")
        n = int(self.headers.get("Content-Length") or "0")
        body = self.rfile.read(n) if 0 < n <= 16384 else b""
        if path not in ("/telemetry", "/404/telemetry"):
            return self._not_allowed()
        status = 404 if path.startswith("/404/") else (413 if n > 16384 else 204)
        if status == 204 and not (self.headers.get("Content-Type") or "").startswith("application/json"):
            status = 415
        self.send_response(status)
        self.send_header("Content-Length", "0")
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        try:
            compact = json.dumps(json.loads(body.decode("utf-8")), separators=(",", ":"), sort_keys=True)
        except Exception:
            compact = "<not json: %d bytes>" % len(body)
        self._log(status, 0)
        self.st.write_log("    body=" + compact)

    def _download_counter(self, rel):
        """dl/<id>/<version>[/<platform>[/<n>]] -> 302 to that artifact's URL in this scenario's registry.json (like the Worker)."""
        parts = rel[3:].split("/")
        if len(parts) < 2 or len(parts) > 4:
            return self._simple(404, "not found\n")
        mid, ver = parts[0], parts[1]
        plat = parts[2] if len(parts) > 2 else "pcvr"
        idx = int(parts[3]) if len(parts) > 3 and parts[3].isdigit() else 0
        try:
            reg = json.loads(self._resolve("registry.json")[0].decode("utf-8"))
            mod = next(m for m in reg["mods"] if m["id"].lower() == mid.lower())
            r = next(x for x in mod["releases"] if x["version"] == ver)
            url = r["platforms"][plat]["artifacts"][idx]["url"]
        except Exception:
            return self._simple(404, "not found\n")
        return self._simple(302, "", extra={"Location": url})

    def _serve(self):
        st = self.st
        try:
            path = unquote(urlsplit(self.path).path)
        except Exception:
            return self._simple(400, "bad request\n")
        rel = path.lstrip("/")
        if rel == "_health":
            return self._simple(200, json.dumps({"ok": True, "scenario": st.args.scenario, "port": st.args.port}) + "\n",
                                "application/json; charset=utf-8")
        if rel == "_reset":
            with st.lock:
                st.flaky.clear()
            return self._simple(200, "reset\n")

        route, arg = None, None
        head, _, rest = rel.partition("/")
        if head in ("slow", "truncate", "flaky", "badhash", "redirect", "redirect-http", "404"):
            route, rel = head, rest
            if route in ("slow", "flaky"):
                n, _, rest2 = rel.partition("/")
                if n.isdigit() and rest2:
                    arg, rel = int(n), rest2
        if route == "404":
            return self._simple(404, "not found (fixture 404 route)\n")
        if route is None and rel.startswith("dl/"):
            return self._download_counter(rel)
        if route == "redirect":
            return self._simple(302, "", extra={"Location": "/" + rel})
        if route == "redirect-http":
            return self._simple(302, "", extra={"Location": "http://redirect-target.invalid/" + rel})
        if route == "flaky":
            limit = st.args.flaky_n if arg is None else arg
            with st.lock:
                n = st.flaky.get(rel, 0) + 1
                st.flaky[rel] = n
            if n <= limit:
                return self._simple(500, "fixture flaky route: failure %d of %d\n" % (n, limit))

        found = self._resolve(rel)
        if not found:
            return self._simple(404, "not found\n")
        data, mtime, ctype = found
        if route == "badhash" and data:
            b = bytearray(data)
            b[len(b) // 2] ^= 0xFF
            data = bytes(b)
        etag = '"%s"' % hashlib.sha1(data).hexdigest()
        lastmod = email.utils.formatdate(mtime, usegmt=True)

        if route is None:
            inm = self.headers.get("If-None-Match")
            ims = self.headers.get("If-Modified-Since")
            fresh = False
            if inm is not None:
                fresh = etag in [t.strip() for t in inm.split(",")] or inm.strip() == "*"
            elif ims is not None:
                try:
                    fresh = int(mtime) <= email.utils.parsedate_to_datetime(ims).timestamp()
                except Exception:
                    fresh = False
            if fresh:
                self.send_response(304)
                self.send_header("ETag", etag)
                self.send_header("Last-Modified", lastmod)
                self.send_header("Content-Length", "0")
                self.end_headers()
                return self._log(304, 0)

        if route == "slow":
            time.sleep(st.args.slow_delay if arg is None else arg)
        self.send_response(200)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(data)))
        self.send_header("ETag", etag)
        self.send_header("Last-Modified", lastmod)
        self.send_header("Cache-Control", "no-cache")
        if route == "truncate":
            self.send_header("Connection", "close")
        self.end_headers()
        if self.command == "HEAD":
            return self._log(200, 0)
        sent = 0
        try:
            if route == "truncate":
                half = data[: len(data) // 2]
                self.wfile.write(half)
                self.wfile.flush()
                sent = len(half)
                self.close_connection = True
                try:
                    self.connection.shutdown(2)
                except OSError:
                    pass
            elif route == "slow":
                step = max(1, st.args.slow_bps // 8)
                for i in range(0, len(data), step):
                    self.wfile.write(data[i:i + step])
                    self.wfile.flush()
                    sent += len(data[i:i + step])
                    time.sleep(step / float(st.args.slow_bps))
            else:
                self.wfile.write(data)
                sent = len(data)
        except (BrokenPipeError, ConnectionResetError):
            self.close_connection = True
        self._log(200, sent)


def main():
    ap = argparse.ArgumentParser(description="AoQ Mod Manager v2 fixture server (127.0.0.1 only)")
    ap.add_argument("--scenario", required=True)
    ap.add_argument("--port", type=int, required=True)
    ap.add_argument("--log", default=None, help="request log file (appended)")
    ap.add_argument("--pidfile", default=None)
    ap.add_argument("--flaky-n", type=int, default=2)
    ap.add_argument("--slow-bps", type=int, default=1024)
    ap.add_argument("--slow-delay", type=float, default=2.0)
    ap.add_argument("-v", "--verbose", action="store_true")
    args = ap.parse_args()
    if not os.path.isdir(os.path.join(FIXTURES, args.scenario)) or args.scenario.startswith(("_", ".")) or "/" in args.scenario:
        names = sorted(d for d in os.listdir(FIXTURES) if not d.startswith(("_", ".")) and os.path.isdir(os.path.join(FIXTURES, d)))
        sys.exit("unknown scenario %r (have: %s)" % (args.scenario, " ".join(names)))
    if not 1024 <= args.port <= 65535:
        sys.exit("bad port")
    Handler.st = State(args)
    srv = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    srv.daemon_threads = True
    if args.pidfile:
        with open(args.pidfile, "w") as f:
            f.write("%d\n" % os.getpid())
    Handler.st.write_log("%s START scenario=%s port=%d" % (time.strftime("%Y-%m-%dT%H:%M:%S"), args.scenario, args.port))
    try:
        srv.serve_forever(poll_interval=0.5)
    except KeyboardInterrupt:
        pass
    finally:
        srv.server_close()


if __name__ == "__main__":
    main()
