"""Measure visible arm, sleeve and hand vertices entering the face or neck.

    python -B Tools/head_clearance.py tracks --jobs 3 --csv head.csv --json head.json
    python -B Tools/head_clearance.py tracks/SRV-005-0.jsonl.gz --ticks 25:38 --trace

Distances are millimetres to the nearest triangle of the base portrait or
neck. The test uses the actual ring vertices and two-bone elbow weights.
Ear shells are separate from the face. Hair, paint, trim, outlines and
skin covered by the sleeve are excluded. The neck test stops at its end
planes and omits shoulder seams inside the collar.
This is a sampled vertex test. It can miss edge-only crossings between
vertices or motion between 120 Hz ticks. A sleeve overlap is distinct from
skin overlap and from an arm axis entering the face.

The console summarizes each contiguous interval. CSV and JSON have one row
per source, target and tick. The ring and vertex count describe the worst
ring at that tick. Arm offsets are in mm from the elbow in bind pose. Sleeve
offsets are fractions along the upper arm from shoulder to elbow. Cap rows
are numbered 0-24. Head-local x, y, z describe the deepest source vertex.
The strict exit code flags a bone-axis incursion over 2 mm or skin over
15 mm. Add --fabric-limit MM to also flag deep garment intersections.
"""
import argparse
from bisect import bisect_right
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
import csv
import json
import math
from pathlib import Path
import sys

if __package__:
    from . import anatomy_review as rig, clearance_review as limbs
else:
    import anatomy_review as rig
    import clearance_review as limbs

add, sub, mul, dot = rig.add, rig.sub, rig.mul, rig.dot
rotate = rig.rotate


def triangle_sq(p, a, b, c):
    """Squared distance to a bounded triangle, including edge and corner regions."""
    u, v, w = sub(b, a), sub(c, a), sub(p, a)
    uu, uv, vv, wu, wv = dot(u, u), dot(u, v), dot(v, v), dot(w, u), dot(w, v)
    det = uu*vv-uv*uv
    s, t = wu*vv-wv*uv, wv*uu-wu*uv
    if det > 1e-15 and min(s, t) >= 0 and s+t <= det:
        return max(0, dot(w, w)-(s*wu+t*wv)/det)

    def edge(r, d):
        f = limbs.clamp(dot(r, d)/max(1e-15, dot(d, d)))
        e = sub(r, mul(d, f))
        return dot(e, e)
    return min(edge(w, u), edge(w, v), edge(sub(p, b), sub(c, b)))


def boxes(triangles):
    """Static bounding hierarchy. Only interior samples need distance queries."""
    coords = tuple(zip(*(v for triangle in triangles for v in triangle)))
    low, high = tuple(map(min, coords)), tuple(map(max, coords))
    if len(triangles) <= 8:
        return low, high, triangles, ()
    k = max(range(3), key=lambda i: high[i]-low[i])
    ordered = sorted(triangles, key=lambda tri: sum(v[k] for v in tri))
    h = len(ordered)//2
    return low, high, (), (boxes(ordered[:h]), boxes(ordered[h:]))


def nearest_sq(p, tree, best):
    lo, hi, triangles, children = tree
    x, y, z = p
    if (max(0, lo[0]-x, x-hi[0])**2 + max(0, lo[1]-y, y-hi[1])**2
            + max(0, lo[2]-z, z-hi[2])**2 >= best):
        return best
    for tri in triangles:
        best = min(best, triangle_sq(p, *tri))
    for child in children:
        best = nearest_sq(p, child, best)
    return best


class Portrait:
    """AthletePortrait.Front and Surface. Split each quad on the rendered diagonal."""
    def __init__(self, sections, count, face=False):
        self.sections, self.count = sections, count
        self.heights = tuple(s[0] for s in sections)
        self.rows = []
        for y, width, depth, offset in sections:
            row = []
            for i in range(count):
                angle = math.tau*i/count-math.pi/2
                x, z = width*math.sin(angle), depth*math.cos(angle)
                if face and z > 0:
                    peak = limbs.clamp(min((y+48)/13, (13-y)/48))
                    z = z*(1+.20*(x/width)**2)+15*peak*max(0, 1-abs(x)/13)**1.65
                row.append((x, y, z+offset))
            self.rows.append(row+[row[0]])
        triangles = []
        for lower, upper in zip(self.rows, self.rows[1:]):
            for i in range(count):
                a, b, c, d = lower[i], lower[i+1], upper[i], upper[i+1]
                triangles.extend(((a, b, c), (b, d, c)))
        self.tree = boxes(triangles)

    def depth(self, p, floor=0):
        x, y, z = p
        if not self.heights[0] < y < self.heights[-1]:
            return 0
        k = bisect_right(self.heights, y)
        low, high = self.sections[k-1], self.sections[k]
        t = (y-low[0])/(high[0]-low[0])
        width = low[1]+t*(high[1]-low[1])
        if abs(x) >= width:
            return 0
        n = self.count
        i = min(n//2-1, int(n*(.25+math.asin(x/width)/math.tau)))

        def boundary(j):
            a, b = self.rows[k-1][j:j+2]
            c, d = self.rows[k][j:j+2]
            # Horizontal slice meets the shared b-c diagonal between
            # the two meridians. Front runs left-to-right, back reverses.
            mid = add(b, mul(sub(c, b), t))
            if (x < mid[0]) == (j < n//2):
                left, right = add(a, mul(sub(c, a), t)), mid
            else:
                left, right = mid, add(b, mul(sub(d, b), t))
            width = right[0]-left[0]
            return left[2]+(right[2]-left[2])*(x-left[0])/width if abs(width) > 1e-10 else mid[2]

        front, back = boundary(i), boundary(n-1-i)
        if not back < z < front:
            return 0
        bound = min(front-z, z-back)
        # The horizontal ray is an upper bound. An interior vertex that
        # cannot win still contributes to the exact inside count.
        if bound <= floor:
            return bound
        return math.sqrt(nearest_sq(p, self.tree, bound**2))


FACE = Portrait(sorted(rig.PROFILES["head"]+((-122, 17, 28, 63), (-39, 92, 100, 13))), 96, True)
EAR = Portrait([(-33*math.cos(j*math.pi/10), 19*max(.001, math.sin(j*math.pi/10)),
                 18*max(.001, math.sin(j*math.pi/10)), 0) for j in range(11)], 20)
NECK = ((-.27, 77), (.12, 72), (.54, 59), (.87, 59), (1.31, 66))


def ear_depth(p):
    x, y, z = p
    if abs(abs(x)-100) > 24 or abs(y+24) > 35 or abs(z+3) > 19:
        return 0
    theta = math.radians(16)
    a, b = abs(x)-100, y+24
    return EAR.depth((a*math.cos(theta)-b*math.sin(theta), a*math.sin(theta)+b*math.cos(theta), z+3))


def neck_depth(p, length):
    """The four neck frusta share a regular 20-sided cross-section."""
    x, y, z = p
    f = y/length
    if not -.27 < f < 1.31:
        return 0
    i = bisect_right(NECK, (f, math.inf))
    (a, ra), (b, rb) = NECK[i-1:i+1]
    radius = ra+(rb-ra)*(f-a)/(b-a)
    angle = math.floor(math.atan2(z, x)*10/math.pi)*math.pi/10
    normal = angle+math.pi/20
    if x*math.cos(normal)+z*math.sin(normal) >= radius*math.cos(math.pi/20):
        return 0
    # Rotational symmetry restricts the nearest side to this angular sector.
    def edge(t, r):
        return [(r*math.cos(u), t*length, r*math.sin(u)) for u in (angle, angle+math.pi/10)]
    best = min(y+.27*length, 1.31*length-y)**2
    a, b = edge(*NECK[0])
    for section in NECK[1:]:
        c, d = edge(*section)
        best = min(best, triangle_sq(p, a, b, c), triangle_sq(p, b, d, c))
        a, b = c, d
    return math.sqrt(best)


# AthleteUniform.BuildBareArm, BuildSleeve and BuildCap. The cuff and shoulder
# may enter a head even while all forearm and upper-arm axes remain outside.
BARE = ((-244, 52, 55, 0), (-208, 57, 60, 0), (-165, 59, 62, 2)) + limbs.ARM_RINGS + (
        (283, 28, 33, 0), (309, 26, 31, 0), (323, 25, 26, 0), (338, 16, 18, 0), (341, 1, 1, 0))
SLEEVE = ((-.203, 7, 7), (-.154, 50, 50), (-.092, 74, 75), (.014, 86, 85), (.101, 86, 86),
          (.193, 84, 84), (.287, 77, 80), (.341, 81, 82), (.38, 78, 79), (.411, 80, 82),
          (.493, 77, 78), (.5, 70, 71))
CAP = ((-75, 44, 44), (-49, 78, 71), (6, 99, 91), (33, 94, 88),
       (58, 74, 67), (77, 41, 46), (83, 21, 24), (85, .1, .1))


def cap_rings(sign):
    for i in range(25):
        v = i/24
        y = -75+160*v
        j = min(len(CAP)-1, bisect_right(CAP, (y, math.inf)))
        (a, w, d), (b, u, f) = CAP[j-1:j+1]
        t = (y-a)/(b-a)
        ring = []
        for k in range(36):
            angle = k*math.tau/36
            x = (w+(u-w)*t)*math.sin(angle)-sign*(26+26*v)
            ring.append((x, y-.14*sign*x, (d+(f-d)*t)*math.cos(angle)))
        yield i, ring


CAPS = {s: list(cap_rings(-1 if s == "L" else 1)) for s in "LR"}


def near_head(centre, r):
    """Conservative bounds for the lower jaw, face including ears and crown."""
    x, y, z = centre
    if abs(x) > 125+r or abs(z) > 132+r or y < -125-r or y > 161+r:
        return False
    for y0, y1, w, back, front in ((-125, -84, 67, 51, 108), (-84, -58, 86, 83, 117),
                                    (-58, 90, 125, 114, 132), (90, 161, 100, 111, 106)):
        if (max(0, abs(x)-w)**2+max(0, y0-y, y-y1)**2+max(0, -back-z, z-front)**2 <= r*r):
            return True
    return False


def arm_rings(p, q, side):
    a, b, c = (p[side+k] for k in ("upper", "fore", "hand"))
    upper, fore = q[side+"upper"], q[side+"fore"]
    ex, ez = (1, 0, 0), (0, 0, 1)
    first = sub(b, a), rotate(upper, ex), rotate(upper, ez)
    second = sub(c, b), rotate(fore, ex), rotate(fore, ez)
    for at, w, d in SLEEVE:
        yield "sleeve", at, add(a, mul(first[0], at)), first[1], first[2], w, d
    for at, w, d, shift in BARE:
        t = limbs.clamp((at+49)/98)
        f = t*t*(3-2*t)
        if f == 0 or f == 1:
            axis, x, z = first if f == 0 else second
        else:
            axis, x, z = (add(mul(u, 1-f), mul(v, f)) for u, v in zip(first, second))
        mid = add(add(b, mul(axis, at/320)), mul(z, shift))
        yield "upper" if at < 0 else "fore", at, mid, x, z, w, d


def hand_points(p, q, side):
    for label, a, u, b, v, f in limbs.hand_bind(side):
        pt = add(p[a], rotate(q[a], u))
        if f:
            pt = add(mul(pt, 1-f), mul(add(p[b], rotate(q[b], v)), f))
        yield label, pt


def classify(part, skin, axis):
    if axis > 2:
        return "axis"
    if part in ("sleeve", "cap"):
        return "fabric" if skin > 4 else "touch"
    return "deep" if skin > 15 else "skin" if skin > 2 else "touch"


def inspect(points, rotations, neck_length):
    """All coordinates below are in the skull's local frame, in millimetres."""
    origin = points["head"]
    inv = rig.inverse(rotations["head"])
    p = {k: mul(rotate(inv, sub(v, origin)), 1000) for k, v in points.items()}
    q = {k: rig.product(inv, v) for k, v in rotations.items()}
    neck = p["neck"]
    neck_inv = rig.inverse(q["neck"])
    n = rotate(q["neck"], (0, neck_length, 0))
    line = limbs.Segment(add(neck, mul(n, -.27)), add(neck, mul(n, 1.31)))
    chest_inv = rig.inverse(q["chest"])
    results = {}

    def visible(pt):
        # The shoulder yoke deliberately continues underneath the jersey.
        rel = mul(rotate(chest_inv, sub(pt, p["chest"])), .001)
        return rig.inside_profile([rel], (0, 0, 0), (0, 0, 0, 1), limbs.JERSEY) <= 2

    def record(part, ring, vertices, axis=None, check_neck=True):
        hits = {}
        floor = results.get((side+part, "head"), {}).get("skin_mm", 0)
        for j, pt in enumerate(vertices):
            x, y, z = pt
            if not check_neck and (abs(x) > 125 or not -125 < y < 161 or not -115 < z < 132):
                continue
            if abs(x) <= 104 and -115 < z < 132:
                depth = FACE.depth(pt, floor)
                if depth and (part not in ("cap", "sleeve") or visible(pt)):
                    hits.setdefault("head", []).append((depth, j, pt))
                    floor = max(floor, depth)
            if abs(x) > 75:
                depth = ear_depth(pt)
                if depth:
                    hits.setdefault("ear", []).append((depth, j, pt))
            if check_neck:
                depth = neck_depth(rotate(neck_inv, sub(pt, neck)), neck_length)
                if depth and (part != "sleeve" or visible(pt)):
                    hits.setdefault("neck", []).append((depth, j, pt))
        for target in ("head", "ear", "neck"):
            core = 0
            if axis is not None:
                if target == "neck" and check_neck:
                    core = neck_depth(rotate(neck_inv, sub(axis, neck)), neck_length)
                elif target == "head":
                    core = FACE.depth(axis)
                elif target == "ear":
                    core = ear_depth(axis)
            if not core and target not in hits:
                continue
            entry = results.setdefault((side+part, target),
                                       dict(source=side+part, target=target, skin_mm=0, axis_mm=0))
            if core > entry["axis_mm"]:
                entry.update(axis_mm=core, axis_ring=ring)
            if target in hits:
                deepest, j, at = max(hits[target])
                if deepest > entry["skin_mm"]:
                    entry.update(skin_mm=deepest, ring=ring, vertex=j, inside=len(hits[target]),
                                 total=len(vertices), x_mm=at[0], y_mm=at[1], z_mm=at[2])
            entry["level"] = classify(part, entry["skin_mm"], entry["axis_mm"])

    for side in "LR":
        for part, at, mid, x, z, w, d in arm_rings(p, q, side):
            r = max(w, d)
            head_near = dot(mid, mid) < (166+r)**2 and near_head(mid, r)
            # Never mask a bare arm touching the neck. Disregard only the
            # proximal sleeve seam and yoke where the collar joins the shirt.
            neck_near = (part != "sleeve" or at >= .1) and line.near(mid, 78+r)
            if not head_near and not neck_near:
                continue
            # The sleeve ends at 50% of the upper arm. The first three bare
            # rings lie completely inside it. Still test their centreline.
            vertices = [] if part == "upper" and at <= -160 else [
                add(mid, add(mul(x, u*w), mul(z, v*d))) for u, v in limbs.RING_POINTS]
            record(part, at, vertices, mid if part != "sleeve" and at <= 320 else None, neck_near)
        key = side+"cap"
        shift = (40 if side == "L" else -40, 5, 0)
        if near_head(add(p[key], rotate(q[key], shift)), 111):
            for i, ring in CAPS[side]:
                centre = mul(add(ring[0], ring[18]), .5)
                if not near_head(add(p[key], rotate(q[key], centre)), 1.02*math.dist(centre, ring[9])):
                    continue
                record("cap", i, [add(p[key], rotate(q[key], v)) for v in ring], check_neck=False)
        markers = [p[side+"hand"], p[side+"palm"]]
        markers += [p[side+d+k] for d, _ in rig.DIGITS for k in ("Base", "Mid", "", "Tip")]
        if any((dot(pt, pt) < 211**2 and near_head(pt, 45)) or line.near(pt, 123) for pt in markers):
            groups = {}
            for feature, pt in hand_points(p, q, side):
                groups.setdefault(feature, []).append(pt)
            for feature, vertices in groups.items():
                record("hand", feature, vertices)
    return list(results.values())


def scan(job):
    path, label, start, end = job
    try:
        h, rows, report = rig.read_take(path)
        rig.validate(h, rows)
        skeleton = rig.Rig(h)
        for key, name in (("neck", "Neck"), ("Lcap", "Left shoulder"), ("Rcap", "Right shoulder")):
            skeleton.index[key] = h["nodes"].index(name)
        events = []
        for tick in range(start, min(len(rows), end+1)):
            row = rows[tick]
            length = 1000*row["local"][skeleton.index["neck"]]["scale"]["y"]
            if not length > 0:
                raise ValueError(f"Invalid neck length at t{tick}")
            points, rotations = skeleton.project(row)
            for sample in inspect(points, rotations, length):
                sample.update(tick=tick, clock_s=row["state"]["clock"],
                              from_hit_ticks=tick-h["contact"] if h["contact"] >= 0 else None)
                events.append({k: round(x, 5) if isinstance(x, float) else x for k, x in sample.items()})
        return dict(file=label, drill=report["drill"], contact=h["contact"],
                    ticks=max(0, min(len(rows), end+1)-start), events=events)
    except (OSError, EOFError, KeyError, IndexError, ValueError, TypeError, StopIteration) as exc:
        raise ValueError(f"{label}: {exc}") from exc


def display(trial, trace):
    groups = {}
    for e in trial["events"]:
        key = e["source"], e["target"], e["level"]
        entries = groups.setdefault(key, [])
        if trace or not entries or entries[-1][-1]["tick"] != e["tick"]-1:
            entries.append([])
        entries[-1].append(e)
    if not groups:
        print(trial["file"], "clear")
    for (source, target, level), intervals in groups.items():
        for group in intervals:
            peak = max(group, key=lambda x: x["skin_mm"])
            first, last = group[0]["tick"], group[-1]["tick"]
            axis = max(e["axis_mm"] for e in group)
            print(f"{trial['file']} {level} {source}/{target} t{first}-{last} "
                  f"({len(group)*1000/120:.1f} ms), peak t{peak['tick']} {peak['skin_mm']:.2f} mm "
                  f"ring {peak.get('ring', '-')} {peak.get('inside', 0)}/{peak.get('total', 0)}, "
                  f"max axis {axis:.2f} mm")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", type=Path, nargs="+")
    parser.add_argument("--ticks", type=lambda s: rig.tick_range(s if ":" in s else s+":"+s),
                        default=(0, 1439), help="Inclusive START:END or a single tick")
    parser.add_argument("--jobs", type=int, default=1, help="Worker processes")
    parser.add_argument("--trace", action="store_true", help="Show each intersecting tick")
    parser.add_argument("--summary", action="store_true", help="Print counts only")
    parser.add_argument("--strict", action="store_true", help="Exit 1 for axis or deep skin events, 2 on errors")
    parser.add_argument("--fabric-limit", type=float, help="Also include cloth over this depth in --strict (mm)")
    parser.add_argument("--csv", type=Path)
    parser.add_argument("--json", type=Path)
    args = parser.parse_args()
    paths = list(rig.inputs(args.paths))
    protected = set()
    for path in paths:
        note = path if path.suffix.lower() == ".json" else path.with_suffix("").with_suffix(".json")
        protected.update((path.resolve(), note.resolve(), note.with_suffix(".jsonl.gz").resolve()))
    outputs = [p.resolve() for p in (args.json, args.csv) if p]
    if len(set(outputs)) != len(outputs) or protected.intersection(outputs):
        parser.error("Outputs must be distinct from each other and the inputs")
    if not paths or args.jobs < 1:
        parser.error("Specify at least one trial and a positive worker count")
    if args.fabric_limit is not None and not (0 < args.fabric_limit < math.inf):
        parser.error("--fabric-limit must be positive and finite")
    names = Counter(p.name for p in paths)
    jobs = [(p, p.name if names[p.name] == 1 else "/".join(p.parts[-4:]), *args.ticks) for p in paths]
    try:
        if args.jobs > 1:
            with ProcessPoolExecutor(max_workers=args.jobs) as pool:
                trials = list(pool.map(scan, jobs))
        else:
            trials = list(map(scan, jobs))
        trials = [t for t in trials if t["ticks"]]
        if not trials:
            parser.error("No matching ticks")
        counts = Counter(e["level"] for t in trials for e in t["events"])
        cloth = sum(1 for t in trials for e in t["events"] if args.fabric_limit is not None
                    and e["source"][1:] in ("cap", "sleeve") and e["skin_mm"] > args.fabric_limit)
        if not args.summary:
            for trial in trials:
                display(trial, args.trace)
        if args.json:
            result = dict(format="ProjectVolley/head-clearance-1", hz=120, counts=dict(counts),
                          fabric_limit_mm=args.fabric_limit, above_fabric_limit=cloth, trials=trials)
            args.json.write_text(json.dumps(result, ensure_ascii=False, indent=2, allow_nan=False)+"\n",
                                 encoding="utf-8")
        if args.csv:
            fields = ("file", "drill", "tick", "clock_s", "from_hit_ticks", "source", "target", "level",
                      "skin_mm", "axis_mm", "axis_ring", "ring", "vertex", "inside", "total",
                      "x_mm", "y_mm", "z_mm")
            with args.csv.open("w", encoding="utf-8-sig", newline="") as stream:
                writer = csv.DictWriter(stream, fieldnames=fields)
                writer.writeheader()
                for trial in trials:
                    for event in trial["events"]:
                        writer.writerow(dict(file=trial["file"], drill=trial["drill"], **event))
        print(f"Reviewed {len(trials)} trials.", " ".join(f"{k}={v}" for k, v in sorted(counts.items())))
        if args.fabric_limit is not None:
            print(f"Fabric above {args.fabric_limit:g} mm: {cloth} samples.")
        return int(args.strict and counts["axis"]+counts["deep"]+cloth > 0)
    except (OSError, ValueError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    sys.exit(main())
