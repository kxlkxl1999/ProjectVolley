"""Audit the same beach serve with different reception controls.

Run on the reception directory of a -beachScout session. Verify the actual
frame stream independently of the test driver's CSV and on-screen prompts.
"""
import argparse
import csv
import gzip
import json
import math
from pathlib import Path


def check(folder):
    with (folder / "compare.csv").open(encoding="utf-8-sig") as f:
        rows = list(csv.DictReader(f))
    assert len(rows) == 14
    history = {}
    build = None
    baseline = None
    for row in rows:
        key = row["mode"], row["test"]
        mode, test = key
        path = folder / f"{mode}-{test}.jsonl.gz"
        arc, steps, clicks = [], [], []
        x = y = 0
        with gzip.open(path, "rt", encoding="utf-8-sig") as f:
            h = json.loads(next(f))
            r = h["report"]
            build = build or r["buildId"]
            assert r["buildId"] == build and r["mode"].lower() == mode
            assert r["physicsHz"] == 120 and not r["auto"] and r["server"] == 2
            for i, line in enumerate(f):
                frame = json.loads(line)
                st = frame["state"]
                assert st["tick"] == i and len(frame["inputs"]) == int(i > 0)
                steps.append(st)
                if i:
                    inp = frame["inputs"][0]
                    if inp["Pass"]:
                        clicks.append(i)
                    x += inp["Mouse"]["x"]
                    y += inp["Mouse"]["y"]
                    if any(inp["Move"].values()) and i < r["decisionTick"]:
                        assert not any(st["assist"].values()), (key, i, st["assist"])
                if i < h["marks"][1]:
                    arc.append(st["ball"])
        assert len(steps) == r["decisionTick"] + 241
        assert clicks == [int(row["press"])]
        if baseline is None:
            baseline = arc
        assert len(arc) >= 310
        assert all(math.dist(a.values(), b.values()) < .0001 for a, b in zip(arc, baseline)), key
        touch = steps[h["marks"][1]]
        assert touch["tick"] == int(row["touch"]) and touch["actor"] == 0
        assert touch["action"] == row["action"]
        assert abs(touch["trim"] - (x / 370 if mode == "pro" else 0)) < .0001
        assert abs(touch["passDrive"] - (y / 285 if mode == "pro" else 0)) < .0001
        impact = touch["impact"]
        assert impact["tick"] == touch["tick"]
        assert 0 <= impact["fraction"] <= 1
        seconds = (touch["tick"] - clicks[0] + impact["fraction"]) / 120
        after = steps[touch["tick"]:h["marks"][2] if len(h["marks"]) > 2 else r["decisionTick"]]
        peak = max(s["ball"]["y"] for s in after)
        vx, vy, vz = impact["outgoing"].values()
        result = "active" if impact["controlled"] else "passive"
        print(f"{mode:4} {test:5} {seconds*1000:6.1f} ms   {result}   "
              f"v=({vx:5.2f}, {vy:5.2f}, {vz:5.2f}) m/s   observed peak={peak:4.2f} m")
        assert key not in history
        history[key] = vx, vy, vz, peak
    for i in (1, 3):
        assert history["pro", "soft"][i] < history["pro", "level"][i] < history["pro", "lift"][i]
    assert history["pro", "left"][0] < history["pro", "level"][0] < history["pro", "right"][0]
    print(f"{len(history)} complete sequences, one incoming trajectory, build {build}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    check(parser.parse_args().folder)
