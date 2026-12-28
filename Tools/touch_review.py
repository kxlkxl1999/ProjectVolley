"""Measure the visible hand and arm gaps around a recorded volleyball touch.

    python Tools/touch_review.py motion/tracks --csv touch.csv --strict
    python Tools/touch_review.py motion/tracks --filter ATK SET --all
    python Tools/touch_review.py feedback.json --json hand.json

Signed millimetres: positive is clearance, negative is overlap. A finger
uses tapered segments; palms, forearms and tape use sampled sections from
HandRig and AthleteUniform. Mesh skinning and ball compression are omitted.
The default 20 mm review limit is a heuristic for this rig. A small overlap
on a cushioned touch can be intentional. The tool reports both hands so that
it can catch the ball hitting one hand and passing through the other.
"""
import argparse
from collections import Counter
import csv
import json
import math
from pathlib import Path
import sys

if __package__:
    from . import anatomy_review as rig
else:
    import anatomy_review as rig

BALL_MM = 105.0
SIDES = "LR"
# Height along the forearm, width radius, depth radius, in millimetres.
FOREARM = (
    (0, 47, 50), (11, 47, 50), (38, 49, 52), (69, 52, 53), (93, 51, 52),
    (118, 48, 49), (161, 43, 44), (209, 37, 39), (252, 31, 35), (255, 34, 38),
    (261, 35, 39), (262, 36, 40), (270, 35, 40), (280, 35, 39), (284, 35, 39),
    (303, 32, 36), (306, 33, 37), (311, 32, 37), (316, 31, 35), (323, 25, 26),
    (338, 16, 18), (341, 1, 1),
)
PALM = (
    (-18, 1, 1, 0), (-9, 27, 21, 0), (2, 30, 23, 0), (12, 33, 22, 2),
    (25, 37, 21, 6), (38, 41, 18, 9), (51, 43, 16, 8), (63, 43, 15, 5),
    (73, 42, 13, 2), (83, 41, 12, 0),
)
RADII = (.013, .0106, .0109, .0103, .009)
FIELDS = ("source", "track", "mode", "state", "action", "part", "passed", "tick",
          "tail", "timing", "finger_mm", "digit", "palm_mm", "hand_mm", "forearm_mm",
          "arm_or_hand_mm", "proxy_mm", "min_before", "min_after", "peak_at",
          "min_forearm_after", "worst_mm", "worst_part", "worst_tick")


def mix(a, b, u):
    return rig.add(a, rig.mul(rig.sub(b, a), u))


def nearest(a, b, point):
    axis = rig.sub(b, a)
    t = rig.dot(rig.sub(point, a), axis) / max(1e-10, rig.dot(axis, axis))
    return max(0, min(1, t))


def forearm(point, elbow, wrist, rotation):
    x, y, z = rig.mul(rig.rotate(rig.inverse(rotation), rig.sub(point, elbow)), 1000)
    scale = math.dist(elbow, wrist) / .32
    previous, best = None, math.inf
    for height, width, depth in FOREARM:
        angle = math.atan2(width*z, depth*x)
        ring = (width*math.cos(angle), height*scale, depth*math.sin(angle))
        if previous is not None:
            u = nearest(previous, ring, (x, y, z))
            best = min(best, math.dist((x, y, z), mix(previous, ring, u)))
        previous = ring
    return best - BALL_MM


def finger(ball, points, side):
    best = (math.inf, "")
    for (digit, extent), radius in zip(rig.DIGITS, RADII):
        k = side + digit
        end = points[k+"Tip"]
        pad = mix(points[k], end, 1-.007/extent)
        sections = ((points[k+"Base"], 1.06), (points[k+"Mid"], .985),
                    (points[k], .86), (pad, .775), (end, 0))
        for j, ((a, ra), (b, rb)) in enumerate(zip(sections, sections[1:])):
            u = nearest(a, b, ball)
            gap = math.dist(ball, mix(a, b, u)) - radius*(ra+(rb-ra)*u)
            best = min(best, (1000*gap - BALL_MM, k+str(j)))
    return best


def palm_points(side):
    for z, width, depth, pad in PALM:
        for j in range(32):
            u = 2*abs(1-j/16)-1
            across = u*side
            edge = math.sqrt(max(0, 1-u**4))
            belly = math.exp(-10*(across+.57)**2)+.6*math.exp(-14*(across-.64)**2)
            arc = depth if j < 16 else -(depth+pad*belly)
            sweep = max(0, across)*max(0, z-51)*.24
            yield width*u-side*pad*.29, edge*arc, z-sweep


PALMS = {s: list(palm_points(-1 if s == "L" else 1)) for s in SIDES}


def metrics(points, pose, ball):
    def palm(side):
        hand = side+"hand"
        q = rig.rotate(rig.inverse(pose[hand]), rig.sub(ball, points[hand]))
        point = rig.mul(q, 1000)
        return min(math.dist(point, pt) for pt in PALMS[side])-BALL_MM, side+"palm"

    fingers, digit = min(finger(ball, points, s) for s in SIDES)
    pad, pad_name = min(map(palm, SIDES))
    arm, arm_name = min((forearm(ball, points[s+"fore"], points[s+"hand"],
                                 pose[s+"fore"]), s+"forearm") for s in SIDES)
    hand = min(fingers, pad)
    nearest_part = min((fingers, digit), (pad, pad_name), (arm, arm_name))[1]
    proxy = min(math.dist(ball, points[s+"proxy"]) for s in SIDES)
    return dict(finger_mm=round(fingers, 1), digit=digit, palm_mm=round(pad, 1),
                hand_mm=round(hand, 1), forearm_mm=round(arm, 1),
                arm_or_hand_mm=round(min(hand, arm), 1), proxy_mm=round(1000*proxy-BALL_MM, 1),
                nearest_part=nearest_part)


def rotation(a, b, weight):
    if sum(x*y for x, y in zip(a, b)) < 0:
        b = [-x for x in b]
    q = tuple(x+(y-x)*weight for x, y in zip(a, b))
    size = math.sqrt(sum(x*x for x in q))
    return tuple(x/size for x in q)


def remainder(rows, report, ball, tick, hz):
    # Older takes lack a sub-tick marker. Infer a fraction of one incoming
    # step from the recorded contact point. This estimate assumes free flight.
    seconds = report.get("contactTailSeconds", 0)
    if seconds > 0:
        if not 0 <= seconds*hz <= 1.00001:
            raise ValueError("Invalid sub-tick touch time")
        return min(1, seconds*hz), "recorded"
    velocity = rig.vec(report["incoming"])
    start = rig.vec(rows[tick-1]["state"]["ball"])
    v = rig.add(velocity, (0, 4.905/hz, 0))
    elapsed = rig.dot(rig.sub(ball, start), v) / max(.001, rig.dot(v, v))
    return max(0, min(1, 1-elapsed*hz)), "estimated"


def check(path, threshold=20):
    h, rows, report = rig.read_take(path)
    rig.validate(h, rows)
    n = h["contact"]
    part = report.get("bodyPart", "")
    result = dict(source=str(path), track=path.name.rsplit(".json", 1)[0],
                  mode=report.get("mode"), action=report.get("action"), part=part,
                  tick=n, passed=bool(report.get("passed")))
    if n < 0 or not report.get("contacted"):
        return dict(result, state="no-hit")
    if n == 0:
        return dict(result, state="incomplete")
    if "手" not in part and "臂" not in part:
        return dict(result, state="other-body")
    model = rig.Rig(h)
    ball = rig.vec(report["contactPoint"])
    tail, timing = remainder(rows, report, ball, n, h["hz"])
    before, old = model.project(rows[n-1])
    current, new = model.project(rows[n])
    points = {k: mix(v, before[k], tail) for k, v in current.items()}
    pose = {k: rotation(v, old[k], tail) for k, v in new.items()}
    first = metrics(points, pose, ball)
    active_part = first.pop("nearest_part")
    samples = []
    for i in range(max(n-3, 0), min(n+8, len(rows))):
        points, pose = model.project(rows[i])
        row = metrics(points, pose, rig.vec(rows[i]["state"]["ball"]))
        samples.append((i, row))
    after = [(i, row) for i, row in samples if i >= n]
    min_before = min(row["hand_mm"] for i, row in samples if i < n)
    min_after, tick = min((row["hand_mm"], i) for i, row in after)
    arm_after = min(row["forearm_mm"] for _, row in after)
    worst, joint, frame = min([(first["arm_or_hand_mm"], active_part, n)]
                               + [(row["arm_or_hand_mm"], row["nearest_part"], i) for i, row in samples])
    # An arm strike can be far from the fingertips. A hand strike needs
    # the hand to reach the ball even if the wrist tape passes very close.
    gap = first["arm_or_hand_mm" if "臂" in part else "hand_mm"]
    state = "overlap" if worst < -threshold else "gap" if gap > threshold else "ok"
    return dict(result, state=state, tail=round(tail, 4), timing=timing, **first,
                min_before=min_before, min_after=min_after, peak_at=tick-n,
                min_forearm_after=arm_after, worst_mm=worst, worst_part=joint, worst_tick=frame)


def selections(source):
    if source.is_file():
        yield source
        return
    # Directory input means tracks. Use an explicit feedback JSON file
    # to avoid mistaking unrelated JSON files for trajectory archives.
    for folder in (source, source/"tracks", source/"motion"/"tracks"):
        paths = sorted(folder.glob("*.jsonl.gz"))
        if paths:
            yield from paths
            return
    raise ValueError(f"No replay tracks in {source}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sources", nargs="+", type=Path)
    parser.add_argument("--filter", nargs="+", default=[""], help="Replay filename prefixes")
    parser.add_argument("--csv", type=Path)
    parser.add_argument("--json", type=Path)
    parser.add_argument("--limit-mm", type=float, default=20)
    parser.add_argument("--strict", action="store_true", help="Exit 1 for flagged gaps or overlaps")
    parser.add_argument("--all", action="store_true", help="Also list passing and non-hand takes")
    args = parser.parse_args()
    if not math.isfinite(args.limit_mm) or args.limit_mm <= 0:
        parser.error("--limit-mm must be positive")
    results = []
    for source in args.sources:
        for path in selections(source):
            if not path.name.startswith(tuple(args.filter)):
                continue
            try:
                result = check(path, args.limit_mm)
            except (ValueError, KeyError, OSError, IndexError, TypeError, EOFError) as error:
                raise ValueError(f"{path}: {error}") from error
            results.append(result)
            if args.all or result["state"] in ("gap", "overlap"):
                line = f"{result['track']} {result['mode']} t={result['tick']} {result['state']}"
                if "finger_mm" in result:
                    line += (f" finger={result['finger_mm']:+.1f} palm={result['palm_mm']:+.1f}"
                             f" forearm={result['forearm_mm']:+.1f} mm"
                             f" deepest={result['worst_mm']:+.1f} {result['worst_part']}"
                             f" at t={result['worst_tick']}")
                print(line)
    if not results:
        parser.error("No matching replay files")
    counts = Counter(row["state"] for row in results)
    if args.csv:
        with args.csv.open("w", newline="", encoding="utf-8-sig") as stream:
            writer = csv.DictWriter(stream, fieldnames=FIELDS)
            writer.writeheader()
            writer.writerows(results)
    if args.json:
        args.json.write_text(json.dumps(dict(limit_mm=args.limit_mm, counts=counts, trials=results),
                                        ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"{len(results)} recordings, " + ", ".join(f"{v} {k}" for k, v in sorted(counts.items())))
    return int(args.strict and (counts["gap"]+counts["overlap"] > 0))


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError) as exc:
        print(exc, file=sys.stderr)
        sys.exit(2)
