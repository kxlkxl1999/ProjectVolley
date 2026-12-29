"""Inspect a local BCH-2V2 feedback note or its .jsonl.gz sidecar. Python 3.8+."""
import argparse
import base64
import csv
import gzip
import json
import math
from pathlib import Path
import struct
import sys


def samples(path):
    """Yield (header, frame, local transforms, inputs). Each pose has 10 floats."""
    note = None
    if path.suffix == ".json":
        note = json.loads(path.read_text(encoding="utf-8-sig"))
        path = path.with_suffix(".jsonl.gz")
        if note["trajectoryFile"] != path.name:
            raise ValueError("Unexpected sidecar name")
    with gzip.open(path, "rt", encoding="utf-8-sig") as f:
        h = json.loads(next(f))
        r = h["report"]
        if h["schema"] != "projectvolley.beach.v1" or len(h["roots"]) != 4:
            raise ValueError("Expected a beach doubles recording")
        if note and (note["telemetry"] != r or note["trialId"] != r["trialId"]):
            raise ValueError("Note and trajectory do not match")
        tick = count = 0
        for line in f:
            row = json.loads(line)
            s = row["state"]
            data = base64.b64decode(row["pose"], validate=True)
            if len(data) != len(h["names"])*40 or len(s["actors"]) != 4:
                raise ValueError("Incomplete skeleton")
            tick += len(row["inputs"])
            if tick != s["tick"] or (count == 0) != (tick == 0):
                raise ValueError("Missing inputs")
            yield h, s, tuple(struct.iter_unpack("<10f", data)), row["inputs"]
            count += 1
        if count != h["frames"]:
            raise ValueError("Truncated recording")


def xyz(v):
    return [v[k] for k in "xyz"]


def inspect(path, output):
    writer = csv.writer(output) if output else None
    if writer:
        writer.writerow(["tick", "seconds", "actor", "action", "yaw", "setLook",
                         "ballX", "ballY", "ballZ", "vx", "vy", "vz", "node", "parent", "name",
                         "x", "y", "z", "qx", "qy", "qz", "qw", "sx", "sy", "sz"])
    checked = False
    for i, (h, s, pose, inputs) in enumerate(samples(path)):
        r = h["report"]
        v = r["beachView"]
        seconds = s["tick"]/r["physicsHz"]
        if not i:
            print(r["trialId"], r["build"], r["buildId"], r["result"])
            print(r["feedbackPhase"], v["camera"], "time", round(v["time"], 5), "focus", v["focus"],
                  "eye", xyz(v["position"]), "FOV", v["fov"])
            offset = r.get("openingDraw", -1)
            if "randomSeed" in r:
                print("Match seed", r["randomSeed"], "prior draws", offset if offset >= 0 else "unknown")
            print(h["frames"], "frames,", len(pose), "transforms. Player IDs 0,1,2,3")
        hit = s.get("impact") or {}
        impact = hit.get("tick") == s["tick"] and hit.get("radius", 0) > 0
        if s["action"]:
            mark = (s["tick"] - 1 + hit["fraction"])/r["physicsHz"] if impact else seconds
            print(f'{mark:9.4f}', s["action"], s.get("actor", s["last"]))
        if i == v["frameIndex"]:
            if s["tick"] != v["tick"]:
                raise ValueError("Bookmark mismatch")
            lo = xyz(s["ball"])
            print("At bookmark lower sample", s["tick"], "actions",
                  [a["action"] for a in s["actors"]])
        if i == min(v["frameIndex"]+1, h["frames"]-1):
            hi, t = xyz(s["ball"]), v["fraction"]
            if v["nextTick"] > v["tick"]:
                knots = ([hit] if impact else []) + (s.get("brushes") or [])
                previous = 0.0
                for knot in knots:
                    tau = (s["tick"] - 1 + knot["fraction"] - v["tick"])/(s["tick"] - v["tick"])
                    if "post" in knot:
                        u = (s["tick"] - 1 + knot["startFraction"] - v["tick"])/(s["tick"] - v["tick"])
                        if previous < u < tau:
                            if t < u:
                                hi, t = xyz(knot["from"]), (t-previous)/(u-previous)
                                break
                            lo, previous = xyz(knot["from"]), u
                    if t < tau:
                        hi, t = xyz(knot["point"]), (t-previous)/(tau-previous)
                        break
                    lo, previous = xyz(knot["point"]), tau
                else:
                    t = (t-previous)/(1-previous) if previous < 1 else 0
            ball = [a+(b-a)*t for a, b in zip(lo, hi)]
            if s["tick"] != v["nextTick"] or math.dist(ball, xyz(v["ball"])) > .0001:
                raise ValueError("Ball interpolation mismatch")
            checked = True
        if writer:
            for actor, a in enumerate(s["actors"]):
                stop = h["roots"][actor+1] if actor < 3 else len(pose)
                for j in range(h["roots"][actor], stop):
                    writer.writerow([s["tick"], seconds, actor, a["action"], a["yaw"], a["setLook"],
                                     *xyz(s["ball"]), *xyz(s["velocity"]), j, h["parents"][j],
                                     h["names"][j], *pose[j]])
    if not checked:
        raise ValueError("Bookmark not found")
    print("Verified all samples and bookmark.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("note", type=Path)
    parser.add_argument("--csv", type=Path, help="New CSV file with joint-local transforms for all four players")
    args = parser.parse_args()
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    if args.csv:
        with args.csv.open("x", newline="", encoding="utf-8-sig") as output:
            inspect(args.note, output)
    else:
        inspect(args.note, None)
