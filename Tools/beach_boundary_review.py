"""Check the scripted boundary situations separately from ordinary matches."""
import argparse
import gzip
import json
import math
from pathlib import Path


def net_clearance(p, radius):
    """Signed probe clearance from the three net boxes in VolleyBall.NetEntry.

    The static block fixture can reach the lower tape from below. Its probe
    centre can be below 1.43 m while the curved surface touches a tape edge.
    """
    def gap(low, high, half_depth):
        dy = max(low - p["y"], 0, p["y"] - high)
        dz = max(0, abs(p["z"]) - half_depth)
        dx = max(0, abs(p["x"]) - 4)
        return math.hypot(dx, dy, dz) - radius

    return min(gap(1.43, 1.48, .009), gap(1.48, 2.36, .004), gap(2.36, 2.43, .011))


def samples():
    for team in "01":
        for wing in "LR":
            for time in ("125", "162", "197"):
                yield f"external{team}{wing}{time}"
            for height in "012":
                yield f"pole{team}{wing}{height}"
    yield "blockNear"
    yield "blockClear"
    yield "blockMatch"


def read(path, stamp):
    with gzip.open(path, "rt", encoding="utf-8-sig") as src:
        header = json.loads(next(src))
        if header.get("schema") != "projectvolley.beach.v1":
            raise ValueError("unexpected beach capture schema")
        report = header["report"]
        if any(report[k] != stamp[k] for k in ("buildId", "codeSha256", "sourceCommit")):
            raise ValueError("mixed game versions")
        states = []
        for line in src:
            item = json.loads(line)
            frame = item["state"]
            if frame["tick"] != len(states) or len(frame["actors"]) != 4:
                raise ValueError("unexpected player count or skipped physics step")
            states.append(frame)
    # BeachArchive.Write declares the frame count in its header. Read
    # through the gzip trailer so CRC errors and surplus rows fail too.
    if not states or len(states) != header["frames"]:
        raise ValueError("incomplete or oversized capture")
    return report, states


def speed(row):
    return math.sqrt(sum(x * x for x in row["velocity"].values()))


def inspect(name, report, rows):
    end = report["decisionTick"]
    decision = rows[end]
    winner = report["winner"]
    if end < 1 or len(rows) != end + 241 or report["physicsHz"] != 120:
        raise ValueError("point must include the two-second coast")
    if any(s["hits"] != decision["hits"] for s in rows[end:]):
        raise ValueError("late hit after whistle")
    detail = ""
    if name.startswith("external"):
        wing = -1 if name[9] == "L" else 1
        team = int(name[8])
        outward = [s for s in rows[:end] if s["outsideLane"] == wing]
        if not outward or outward[0]["touches"] != 1 or outward[0]["last"] // 2 != team:
            raise ValueError("first hit should remain playable on the same side")
        returned = next((s for s in rows[outward[0]["tick"] + 1:end + 1]
                         if s["outsideLane"] == 0 and s["touches"] == 2 and s["last"] // 2 == team), None)
        if returned:
            a, b = rows[returned["tick"] - 1]["ball"], returned["ball"]
            if a["z"] * b["z"] > 0 or abs(a["z"] - b["z"]) < 1e-7:
                raise ValueError("return without crossing")
            t = -a["z"] / (b["z"] - a["z"])
            x = a["x"] + t * (b["x"] - a["x"])
            if wing * x + .105 <= 4:
                raise ValueError("incorrect external return lane")
            detail = f"return x={x:.3f} t={returned['tick']}"
        elif name.endswith("125"):
            detail = "short chase, no return"
        else:
            raise ValueError("missing long chase return")
    elif name.startswith("pole"):
        team = int(name[4])
        wing = -1 if name[5] == "L" else 1
        rod = name[6] != "0"
        expected = "触标志杆" if rod else "触网柱"
        if winner != 1 - team or report["reason"] != expected:
            raise ValueError("wrong pole decision")
        prior = rows[end - 1]
        wave = decision["net"]["rod"]
        if speed(decision) >= speed(prior):
            raise ValueError("contact failed to dissipate speed")
        if rod:
            if wave["wing"] != wing or not prior["net"]["time"] <= wave["start"] <= decision["net"]["time"]:
                raise ValueError("antenna response out of sync")
            if not any(wave["rate"].values()):
                raise ValueError("no antenna deflection")
        elif wave["wing"] != 0:
            raise ValueError("post contact moved the antenna")
        reverse = decision["velocity"]["z"] * prior["velocity"]["z"] < 0
        if reverse != (name[6] != "2"):
            raise ValueError("unexpected response at this height")
        detail = f"speed {speed(prior):.2f} -> {speed(decision):.2f}"
    else:
        near = name == "blockNear"
        if near:
            m = decision.get("netTouch")
            if not m or m["tick"] != end or m["player"] or winner != 1 or m["antenna"]:
                raise ValueError("missing or wrong net fault")
            u = m["fraction"]
            p = {k: a + u * (m["to"][k] - a) for k, a in m["from"].items()}
            gap = net_clearance(p, m["radius"])
            if not (0 <= u <= 1 and abs(p["x"]) < 4 and 0 < m["radius"] and gap <= .0001):
                raise ValueError("recorded contact did not reach net")
            detail = f"hand={m['hand']} probe={m['probe']} t={end-1+u:.3f} height={p['y']:.4f} gap={gap*1000:.3f}mm"
        elif end <= 82 or any((s.get("netTouch") or {}).get("tick", 0) > 0 for s in rows[:83]):
            raise ValueError("false net fault at safe distance")
    print(name, "decision", end, "winner", winner, report["reason"], detail)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, help="CollectReview output root")
    root = parser.parse_args().root
    stamp = json.loads((root / "ProjectVolley.build.json").read_text(encoding="utf-8-sig"))
    failures = 0
    for name in samples():
        try:
            report, rows = read(root / "boundary/chase" / (name + ".jsonl.gz"), stamp)
            inspect(name, report, rows)
        except (OSError, EOFError, ValueError, KeyError, TypeError, IndexError) as exc:
            print("CHECK", name, exc)
            failures += 1
    print("Boundary fixtures", len(list(samples())), "failures", failures)
    return int(failures != 0)


if __name__ == "__main__":
    raise SystemExit(main())
