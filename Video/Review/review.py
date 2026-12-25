"""Project Volley reference viewer. Python 3.8+, loopback only, no network dependency for local clips."""
import argparse
import datetime
import hashlib
import json
import math
import os
from pathlib import Path
import re
import secrets
import sys
import threading
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlsplit, unquote

ROOT = Path(__file__).resolve().parent
DATA = Path.home() / "AppData/LocalLow/ProjectVolley/ProjectVolley/ReferenceLabels"
ASSETS = {"index.html": "text/html", "review.js": "text/javascript", "style.css": "text/css"}
LABELS = ("good", "maybe", "no", "")
LOCK = threading.Lock()


def encoded(value):
    return json.dumps(value, ensure_ascii=False, allow_nan=False).encode("utf-8")


def load(name):
    return json.loads((ROOT / name).read_text(encoding="utf-8-sig"))


def catalog():
    items = load("skills.json")
    descriptors = load("media.json") if (ROOT / "media.json").is_file() else {}
    groups = {s["id"]: [] for s in items}
    clips, media, index = {}, {}, {}
    for f in sorted(ROOT.glob("*.json")):
        if f.name not in ("rec.json", "def.json", "atk.json", "match.json", "web.json", "extra.json"):
            continue
        for row in load(f.name):
            key = row["id"]
            if key in clips or "|" in key or urlsplit(row["url"]).scheme not in ("https", "http"):
                raise ValueError("Invalid/duplicate source: " + key)
            clips[key] = row
            path = row.get("file")
            if path:
                file = (ROOT / "media" / path).resolve()
                if (ROOT / "media").resolve() not in file.parents or file.suffix.lower() != ".mp4":
                    raise ValueError(path)
                row["available"] = file.is_file()
                descriptor = descriptors.get(path, {})
                row["fps"] = descriptor.get("fps", 30)
                row["mediaHash"] = descriptor.get("sha256")
                if row["available"]:
                    media["/media/" + path] = file
            for skill in row["skills"]:
                name = skill + "|" + key
                if name in index:
                    raise ValueError("Duplicate assignment " + name)
                index[name] = row
                groups[skill].append(key)
    for s in items:
        s["clips"] = sorted(groups[s["id"]], key=lambda k: (
            not clips[k].get("available", False), bool(clips[k].get("limited")), bool(clips[k].get("uncertain"))))
    return {"skills": items, "clips": clips}, media, index


def history(folder):
    records = {}
    path = folder / "marks.jsonl"
    if path.exists():
        with path.open("rb") as handle:
            for line in handle:
                try:
                    row = json.loads(line)
                    records[row["key"]] = row
                except (ValueError, KeyError, TypeError):
                    continue
    return records


def selected(folder, index):
    return [r for k, r in history(folder).items() if k in index
            and r["label"] == "good" and r["url"] == index[k]["url"]
            and r.get("mediaHash") == index[k].get("mediaHash")]


def mark(data, folder, index, edition):
    key = data["key"]
    row = index[key]
    label, note, cue = data["label"], data["note"], data.get("cue")
    if label not in LABELS or not isinstance(note, str) or len(note) > 800:
        raise ValueError("invalid label")
    if cue is not None and (not isinstance(cue, (float, int)) or not math.isfinite(cue) or not 0 <= cue < 86400):
        raise ValueError("invalid cue")
    tags = data.get("tags", [])
    if not isinstance(tags, list) or len(tags) > 10 or any(not isinstance(t, str) or len(t) > 20 for t in tags):
        raise ValueError("invalid tags")
    record = dict(key=key, skill=key.split("|")[0], clip=row["id"], label=label, note=note,
                  tags=tags, cue=cue, catalog=edition, file=row.get("file"), url=row["url"],
                  sourceTime=row.get("at"), referenceCue=row.get("cue"),
                  utc=datetime.datetime.now(datetime.timezone.utc).isoformat())
    if row.get("file") and row.get("at") is not None:
        record["markedSourceTime"] = round(row["at"] + cue - row["cue"], 4) if cue is not None else row["at"]
    else:
        record["markedSourceTime"] = cue if cue is not None else row.get("at")
    record["source"] = row["source"]
    record["candidate"] = row["note"]
    record["mediaHash"] = row.get("mediaHash")
    with LOCK:
        folder.mkdir(parents=True, exist_ok=True)
        with (folder / "marks.jsonl").open("ab+") as out:
            if out.tell():
                out.seek(-1, os.SEEK_END)
                if out.read(1) != b"\n":
                    out.write(b"\n")
            out.write(encoded(record) + b"\n")
            out.flush()
            os.fsync(out.fileno())
    return record


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self, body, mime="application/json"):
        self.send_response(200)
        self.send_header("Content-Type", mime + "; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Content-Security-Policy", "default-src 'self'; frame-src https://www.youtube-nocookie.com https://player.bilibili.com; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def video(self, path):
        size = path.stat().st_size
        start, end = 0, size - 1
        header = self.headers.get("Range")
        if header:
            m = re.fullmatch(r"bytes=(\d+)-(\d*)", header)
            if not m or int(m[1]) >= size or m[2] and int(m[2]) < int(m[1]):
                self.send_error(416)
                return
            start, end = int(m[1]), min(end, int(m[2] or end))
        self.send_response(206 if header else 200)
        self.send_header("Content-Type", "video/mp4")
        self.send_header("Accept-Ranges", "bytes")
        if header:
            self.send_header("Content-Range", f"bytes {start}-{end}/{size}")
        self.send_header("Content-Length", str(end-start+1))
        self.end_headers()
        with path.open("rb") as f:
            f.seek(start)
            while start <= end:
                buf = f.read(min(128*1024, end-start+1))
                if not buf:
                    break
                self.wfile.write(buf)
                start += len(buf)

    def do_GET(self):
        s = self.server
        if self.headers.get("Host") != s.host:
            return self.send_error(403)
        path = unquote(urlsplit(self.path).path)
        try:
            if path == "/api/catalog":
                with LOCK:
                    records = history(s.folder)
                return self.reply(encoded(dict(**s.catalog, token=s.token, labels=records, edition=s.edition)))
            if path in s.media:
                return self.video(s.media[path])
            asset = "index.html" if path == "/" else path[1:]
            if asset in ASSETS:
                return self.reply((ROOT / asset).read_bytes(), ASSETS[asset])
            self.send_error(404)
        except (ConnectionError, BrokenPipeError):
            pass

    def do_POST(self):
        s = self.server
        if (self.path != "/api/mark" or self.headers.get("Host") != s.host
                or self.headers.get("Origin") != "http://" + s.host
                or self.headers.get("X-Review") != s.token):
            return self.send_error(403)
        try:
            length = int(self.headers.get("Content-Length", -1))
            if not 0 < length <= 16384:
                raise ValueError("length")
            data = json.loads(self.rfile.read(length))
            self.reply(encoded(mark(data, s.folder, s.index, s.edition)))
        except (TypeError, ValueError, KeyError):
            self.send_error(400)
        except OSError:
            self.send_error(500)


def serve(folder, port):
    server = ThreadingHTTPServer(("127.0.0.1", port), Handler)
    server.catalog, server.media, server.index = catalog()
    server.edition = hashlib.sha256(encoded(server.catalog)).hexdigest()[:16]
    server.folder, server.token = folder, secrets.token_hex(24)
    server.host = "127.0.0.1:" + str(server.server_port)
    return server


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--data", type=Path, default=DATA)
    p.add_argument("--port", type=int, default=0)
    p.add_argument("--no-open", action="store_true")
    p.add_argument("--selected", action="store_true")
    args = p.parse_args()
    if args.selected:
        approved = selected(args.data, catalog()[2])
        sys.stdout.buffer.write(encoded(approved) + b"\n")
    else:
        server = serve(args.data, args.port)
        url = "http://" + server.host + "/"
        print("Project Volley  |  "+url+"\nClose this window to stop the local viewer.", flush=True)
        if not args.no_open:
            webbrowser.open(url)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass
        finally:
            server.server_close()
