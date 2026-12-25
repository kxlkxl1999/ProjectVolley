"""Read one Project Volley feedback file locally using only the standard library."""
import argparse
import csv
import gzip
import hashlib
import json
import math
import sys
from pathlib import Path


def load(path):
    note = json.loads(path.read_text(encoding="utf-8-sig"))
    sidecar = path.with_suffix(".jsonl.gz")
    if not note.get("trajectoryFile"):
        return note, None, []
    if note["trajectoryFile"] != sidecar.name:
        raise ValueError("Wrong sidecar name")
    with gzip.open(sidecar, "rt", encoding="utf-8") as stream:
        h = json.loads(next(stream))
        if (h["format"] != "ProjectVolley/1" or h["trialId"] != note["trialId"]
                or not 0 < h["count"] <= 1440):
            raise ValueError("Wrong trial or format")
        t = note["telemetry"]
        for key in ("build", "buildId", "codeSha256", "sourceCommit", "profileSha256", "drill", "randomSeed"):
            if key in t and t[key] != h["report"].get(key):
                raise ValueError("Mismatched note/trajectory field: " + key)
        if t.get("profileSha256") and hashlib.sha256(h["athleteJson"].encode()).hexdigest() != t["profileSha256"]:
            raise ValueError("Wrong athlete parameters")
        rows = []
        for tick in range(h["count"]):
            row = json.loads(next(stream))
            if row["tick"] != tick or len(row["local"]) != len(h["nodes"]):
                raise ValueError("Missing tick or joint")
            rows.append(row)
        if json.loads(next(stream)) != {"complete": len(rows)} or stream.read():
            raise ValueError("Bad trajectory footer")
    return note, h, rows


def flatten(data, prefix=""):
    for k, v in data.items():
        if isinstance(v, dict):
            yield from flatten(v, prefix + k + ".")
        else:
            yield prefix+k, v


def measures(row):
    out = dict(tick=row["tick"])
    out.update(flatten(row["state"]))
    for i, transform in enumerate(row["local"]):
        out.update(flatten(transform, f"node{i}."))
    return out


def report(path, csv_path=None):
    note, h, rows = load(path)
    t = note["telemetry"]
    result = dict(trialId=note["trialId"], drill=t["drill"], build=t.get("build"),
                  release={k:t.get(k) for k in ("buildId", "sourceCommit", "modified", "codeSha256", "profileSha256")},
                  mode=t["mode"], outcome=t["result"], origin=t["feedOrigin"],
                  velocity=t["feedVelocity"], contactSeconds=t.get("contactTime"),
                  apex=t.get("passApex"), frameCount=len(rows))
    if not rows:
        result["status"] = "legacy snapshot only"
        return result
    result.update({k: h[k] for k in ("hz", "launch", "contact", "landing", "bookmark")})
    result["commands"] = [
        dict(tick=r["tick"], seconds=round(r["state"]["clock"], 5), command=key)
        for r in rows for key in ("JumpDown", "JumpUp", "Pass", "RightClick")
        if r["state"]["input"][key]]
    result["peakFeetHeight"] = max(r["state"]["feet"]["y"] for r in rows)
    result["maxHorizontalSpeed"] = max(math.hypot(r["state"]["movement"]["x"],
                                                  r["state"]["movement"]["z"]) for r in rows)
    for name in ("leftHand", "rightHand"):
        distances = [(math.dist([r["state"][name][k] for k in "xyz"],
                                [r["state"]["ball"][k] for k in "xyz"]), r["tick"])
                     for r in rows if h["launch"] >= 0 and h["launch"] <= r["tick"] and
                     (h["landing"] < 0 or r["tick"] <= h["landing"])]
        if distances:
            value, tick = min(distances)
            result[name] = dict(closestHandToBallCenter=value, tick=tick)
    if csv_path:
        with csv_path.open("x", encoding="utf-8-sig", newline="") as stream:
            writer = csv.DictWriter(stream, list(measures(rows[0])))
            writer.writeheader()
            writer.writerows(measures(row) for row in rows)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("note", type=Path, help="Path to one saved feedback .json")
    parser.add_argument("--csv", type=Path, help="Write all commands and poses to a NEW file")
    args = parser.parse_args()
    if not sys.stdout.isatty():
        sys.stdout.reconfigure(encoding='utf-8')
    print(json.dumps(report(args.note, args.csv), ensure_ascii=False, indent=2))
