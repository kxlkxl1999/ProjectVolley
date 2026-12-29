"""Offline beach checks. Read anonymised player exports or a feedback folder.
No game simulation or input inference from a video. Python standard library.
"""
import argparse
import gzip
import json
import math
from pathlib import Path


def angle(a):
    return (a + 180) % 360 - 180


def heading(q):
    x, y, z, w = (q[u] for u in "xyzw")
    return math.degrees(math.atan2(2*(x*z+w*y), 1-2*(x*x+y*y)))


def inspect(path):
    with gzip.open(path, "rt", encoding="utf-8-sig") as f:
        header = json.loads(next(f))
        if header.get("schema") != "projectvolley.beach.v1":
            return
        report = header["report"]
        samples = [json.loads(line) for line in f]
    decision = report["decisionTick"]
    assert len(samples) == header["frames"] and samples[-1]["state"]["tick"] == decision + 240
    end = next(r["state"] for r in samples if r["state"]["tick"] == decision)
    assert end["hits"] == samples[-1]["state"]["hits"]
    contacts = [samples[i]["state"] for i in header["marks"]]
    assert len(contacts) == end["hits"]
    previous = None
    count = 0
    for s in contacts:
        i = s["actor"]
        assert 0 <= i <= 3 and s["tick"] <= decision
        if previous is None:
            assert s["action"] == "发球" and i == report["server"]
        else:
            assert i != previous["actor"] or previous["action"] == "拦网"
            assert not (previous["action"] == "发球" and s["action"] == "拦网")
        count = 0 if previous is None else 1 if i//2 != previous["actor"]//2 else count+1
        assert count <= 3 and count == s["touches"]
        previous = s
    if contacts and report["reason"] in ("界内落地", "发球直接得分", "拦网得分", "发球未过网",
                                         "最后触球出界", "打手出界", "发球出界"):
        b = end["ball"]
        if abs(abs(b["x"])-4) > .12 and abs(abs(b["z"])-8) > .12:
            side = int((b["z"] > 0) != report["swapped"])
            loser = side if abs(b["x"]) <= 4 and abs(b["z"]) <= 8 else end["last"]//2
            assert report["winner"] == 1-loser
    control, quick, old, drift, lock, free, peaks = 0, 0, None, 0, 0, 0, []
    for row in samples:
        s = row["state"]
        a = s["actors"][0]
        yaw = heading(a["gaze"])
        if s["tick"] >= decision:
            break
        if s["last"] == 1 and s["touches"] == 1:
            peaks.append(s["ball"]["y"])
        if old:
            quick = max(quick, abs(angle(yaw-old[0]))/(s["tick"]-old[1]))
        old = (yaw, s["tick"])
        if not row["inputs"] or report["auto"]:
            continue
        move = row["inputs"][-1]["Move"]
        if s.get("follow", 0) > .01:
            lock += 1
        else:
            free += 1
        if (move["x"] or move["y"]) and s.get("cameraMode", 0) != 2:
            control += 1
            drift = max(drift, abs(angle(yaw-s.get("moveYaw", 180 if report["swapped"] else 0))))
            assert not any(s.get("assist", {}).values())
    return {"name": path.stem.split(".")[0], "winner": report["winner"], "reason": report["reason"],
            "touches": len(contacts), "moving": control, "yaw_error": round(drift, 3),
            "peak_turn_per_tick": round(quick, 3), "high_pass": round(max(peaks or [0]), 2),
            "follow_percent": round(100*lock/max(1, lock+free), 1)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--json", type=Path)
    args = parser.parse_args()
    reports = []
    for file in sorted(args.folder.glob("*.jsonl.gz")):
        try:
            item = inspect(file)
        except Exception as exc:
            raise ValueError(f"Invalid rally in {file}") from exc
        if item:
            reports.append(item)
            print(*item.values())
    if not reports:
        raise SystemExit("No beach recordings found")
    if args.json:
        args.json.write_text(json.dumps(reports, ensure_ascii=False, indent=2), encoding="utf-8")
    print("Rallies", len(reports), "touches", sum(x["touches"] for x in reports))
