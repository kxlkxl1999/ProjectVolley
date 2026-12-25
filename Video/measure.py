"""Measure projected knee/elbow angles at annotated times, never infer 3-D forces."""
import csv
import json
import math
from pathlib import Path

BASE = Path(__file__).resolve().parent


def angle(joints, a, b, c):
    if min(joints[i][2] for i in (a,b,c)) < .45:
        return None
    def bearing(i):
        return math.atan2((joints[i][1]-joints[b][1])*9, (joints[i][0]-joints[b][0])*16)
    return round(math.degrees(math.acos(math.cos(bearing(a)-bearing(c)))), 1)


def sample(item):
    name = item["id"]
    path = BASE / "Poses" / item["group"] / (name+".json")
    data = json.loads(path.read_text(encoding="utf-8"))
    assert item == data["sample"], name
    rows = data["rows"]
    t = float(item["second"])
    near = min(rows, key=lambda row: abs(row["source_sec"]-t))
    p = near["pose"]
    result = dict(id=name, anchor_s=round(t-data["start_frame"]/data["video_fps"],4),
                  valid_samples=sum(r["pose"] is not None for r in rows), samples=len(rows))
    # A defender dropping below a standing team-mate is a frequent source of identity swaps.
    x, y = (float(item[c])/100 for c in ("x_pct", "y_pct"))
    certain = (p and p["score"] >= .45 and abs(p["x"]-x)<.08 and abs(p["y"]-y)<.09)
    for key, a in [("knee_l",11),("knee_r",12),("elbow_l",5),("elbow_r",6)]:
        result[key] = angle(p["joints"],a,a+2,a+4) if certain else None
    return result


if __name__ == "__main__":
    with (BASE / "selection.csv").open(encoding="utf-8-sig") as stream:
        items = list(csv.DictReader(stream))
        results = [sample(item) for item in items]
    with (BASE / "measurements.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, list(results[0]), lineterminator="\n")
        writer.writeheader()
        writer.writerows(results)
    # file:// pages cannot fetch local JSON reliably. Embed only the index.
    (BASE / "index.js").write_text("const samples = " + json.dumps(
        [dict(item, **result) for item, result in zip(items,results)], ensure_ascii=False,
        indent=2) + ";\n", encoding="utf-8")
    print(len(results), "clips,", sum(r["samples"] for r in results), "samples,",
          sum(r["valid_samples"] for r in results), "candidates")
