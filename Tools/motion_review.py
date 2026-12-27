"""Find frames worth watching in a Unity -auditMotion joints.csv (world metres)."""
import argparse
import csv
import math
from itertools import groupby
from pathlib import Path

HZ = 120


def difference(a, b, scale=1):
    return tuple((x-y)*scale for x, y in zip(a, b))


def centre(r):
    """Coarse visual mass proxy. Never use for ball or player collisions."""
    terms = [(.08, point(r, "head")), (.25, point(r, "pelvis"))]
    for side in "LR":
        # Pairwise midpoints for the four long bones and half of the trunk.
        terms.append((.125, point(r, side+"shoulder")))
        for mass, a, b in ((.028, "shoulder", "elbow"),
                           (.016, "elbow", "wrist"), (.006, "wrist", "palm"),
                           (.1, "hip", "knee"), (.045, "knee", "ankle"),
                           (.015, "ankle", "shoe")):
            terms.extend(((mass/2, point(r, side+a)), (mass/2, point(r, side+b))))
    return tuple(sum(m*p[i] for m, p in terms) for i in range(3))


def roll_support(samples):
    # Landmarks measure geometry, not the forces passing through a joint.
    def clearance(r):
        a, b = point(r, "head"), point(r, "pelvis")
        return math.hypot(a[0]-b[0], a[2]-b[2])
    crest = max(samples, key=lambda r: float(r["pelvis_y"]))
    closest = min(samples, key=clearance)
    shoulder = min(float(closest[s+"shoulder_y"]) for s in "LR")
    print(f"    peak pelvis {float(crest['pelvis_y']):.3f} m @f{crest['frame']}, "
          f"min plan head/hip separation {clearance(closest):.3f} m @f{closest['frame']}, "
          f"lower shoulder then {shoulder:.3f} m")
    for s in "LR":
        # Longest continuous palm sweep near the floor. A hand moving
        # through the air and replanting elsewhere should not count as slip.
        distance = longest = 0
        for a, b in zip(samples, samples[1:]):
            p, q = point(a, s+"palm"), point(b, s+"palm")
            if max(p[1], q[1]) < .06:
                distance += math.hypot(p[0]-q[0], p[2]-q[2])
                longest = max(longest, distance)
            else:
                distance = 0
        print(f"    {s} palm path continuously below 6 cm: {longest:.3f} m")


def platform(row):
    ball = point(row, "ball")
    for s in "LR":
        w, e = point(row, s+"wrist"), point(row, s+"elbow")
        axis = difference(e, w)
        length = math.dist(w, e)
        along = sum(x*y for x, y in zip(difference(ball, w), axis))/max(1e-8, length)
        fraction = max(0, min(1, along/max(length, 1e-8)))
        nearest = tuple(x+fraction*y for x, y in zip(w, axis))
        print(f"    {s} ball projection from wrist toward elbow {along*100:.1f} cm, "
              f"centre to forearm axis {100*math.dist(ball, nearest):.1f} cm")


def physics(rows, check=False):
    # Split at every real change of support. Ignore acceleration estimates
    # spanning a phase boundary. The skeleton can rotate around a ballistic
    # centre, so check the controller and the visible estimate separately.
    for phase, group in groupby(rows, key=lambda r: r.get("phase")):
        samples = list(group)
        if phase in (None, "stance") or len(samples) < 3:
            continue
        start, end = samples[0], samples[-1]
        first, last = start["frame"], end["frame"]
        span = f"{phase} f{first}-{last}"
        root = [point(r, "root") for r in samples]
        velocity = [difference(b, a, HZ) for a, b in zip(root, root[1:])]
        h = [math.hypot(v[0], v[2]) for v in velocity]
        print(f"  {span} horizontal {h[0]:.2f} -> {h[-1]:.2f} m/s", end="")
        if phase == "flight":
            errors = [math.dist(difference(v, u), (0, -9.81/HZ, 0))
                      for u, v in zip(velocity, velocity[1:])]
            print(f", max unexplained root dv {max(errors):.4f} m/s", end="")
            # Six decimal places in metres give at most 0.00042 m/s of
            # rounding error on a second difference, plus float integration.
            if check and max(errors) > .005:
                i = errors.index(max(errors))+1
                raise ValueError(f"Non-ballistic jump at {samples[i]['cut']} tick {samples[i]['tick']}")
        print()
        if phase not in ("flight", "roll", "slide", "rise", "reach"):
            continue
        visible = [centre(r) for r in samples]
        travel = difference(root[-1], root[0])
        direction = math.hypot(travel[0], travel[2])
        if direction > .065 and len(samples) > 6:
            trend = []
            for j in range(6, len(samples)):
                v = difference(visible[j], visible[j-6], HZ/6)
                along = (v[0]*travel[0]+v[2]*travel[2])/direction
                trend.append((along, int(samples[j-3]["frame"])))
            if trend:
                low, f = min(trend)
                print(f"    visual centre along travel (50ms) {low:.2f} @f{f} .. {max(trend)[0]:.2f} m/s")
        if phase == "roll":
            roll_support(samples)
            low = min(samples, key=lambda r: float(r["head_y"]))
            shoulder = min(float(low[side+"shoulder_y"]) for side in "LR")
            print(f"    lowest head centre {float(low['head_y']):.3f} m @f{low['frame']}, "
                  f"lower shoulder then {shoulder:.3f} m")
    touched = next((i for i, r in enumerate(rows) if int(r["contact"])), None)
    if touched is None or touched < 6 or "ball_vx" not in rows[0]:
        return
    print("  ball velocity just before/at contact (m/s)",
          *(tuple(round(float(rows[k]["ball_v"+a]), 2) for a in "xyz") for k in (touched-1, touched)))
    if rows[0]["cut"].startswith("REC-005-"):
        platform(rows[touched])
        length, side, at = max((math.dist(point(row, s+"hip"), point(row, s+"ankle")),
                                s, int(row["frame"])) for row in rows for s in "LR")
        print(f"    peak hip-ankle distance {length:.3f} m ({side}) @f{at}")
    def speed(k, name):
        return math.dist(point(rows[k], name), point(rows[k-2], name))*HZ/2
    print("  palm speed at -33, 0, +33, +67, +100, +150 ms (m/s)")
    for name in ("Lpalm", "Rpalm"):
        print("   ", name, " ".join(f"{speed(touched+k, name):.2f}"
                                    for k in (-4, 0, 4, 8, 12, 18) if touched+k < len(rows)))


def point(row, joint):
    return tuple(float(row[f"{joint}_{a}"]) for a in "xyz")


def cuts(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        for key, rows in groupby(csv.DictReader(f), key=lambda row: row["cut"]):
            rows = list(rows)
            if not all(int(b["tick"]) == int(a["tick"])+1 for a, b in zip(rows, rows[1:])):
                raise ValueError(f"Missing or repeated ticks in {key}")
            if any(not math.isfinite(float(v)) for row in rows for k, v in row.items() if k not in ("cut", "phase")):
                raise ValueError(f"Non-finite pose in {key}")
            yield key, rows


def review(rows):
    # Rank large one-tick changes of direction, in mm of displacement difference.
    # No smoothing and no pass/fail threshold: impact and landing are expected peaks.
    for group, bones in (("arm", ("elbow", "wrist")), ("leg", ("knee", "shoe")),
                         ("body", ("head", "pelvis"))):
        candidates = []
        for prefix in ([""] if group == "body" else "LR"):
            for bone in bones:
                name = prefix + bone
                pts = [point(r, name) for r in rows]
                for r, a, b, c in zip(rows[1:], pts, pts[1:], pts[2:]):
                    change = math.dist(b, [(x+z)*.5 for x, z in zip(a, c)]) * 2000
                    candidates.append((change, name, int(r["frame"]), int(r["tick"])))
        if candidates:
            change, name, frame, tick = max(candidates)
            yield f"{group} {name} {change:.1f}mm @f{frame}/t{tick}"
    # Both soles close to the floor. Include the root motion, so feet that
    # slide together on a travelling player are visible even in a tracking shot.
    drift = []
    for a, b in zip(rows, rows[1:]):
        feet = [(point(a, s+"shoe"), point(b, s+"shoe")) for s in "LR"]
        if all(abs(p[1]) < .006 for pair in feet for p in pair):
            drift.append((min(math.hypot(p[0]-q[0], p[2]-q[2]) for p, q in feet),
                          int(b["frame"])))
    if drift:
        peak, frame = max(drift)
        yield f"both soles {peak*1000:.1f}mm/tick @f{frame}"
    contact = next((r for r in rows if int(r["contact"])), None)
    if contact == rows[0]:
        yield "contact already recorded at start"
    elif contact:
        yield f"contact f{contact['frame']}/t{contact['tick']}"
    else:
        yield "no contact in cut"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--physics", action="store_true", help="Show support phases, inertia and palm speeds")
    parser.add_argument("--check-flight", action="store_true", help="Fail on a non-ballistic free jump")
    parser.add_argument("--require-active", action="store_true",
                        help="Require a played ball in every selected drill, excluding passive rebounds")
    parser.add_argument("traces", type=Path, nargs="+")
    args = parser.parse_args()
    for trace in args.traces:
        print(trace)
        for key, samples in cuts(trace):
            print(key, " | ".join(review(samples)))
            if args.require_active and not any(row.get("active_hit") == "1" for row in samples):
                raise ValueError(f"No active hit in {key} or trace predates active_hit")
            if args.check_flight and "phase" not in samples[0]:
                raise ValueError("Need a trace with support phases")
            if args.physics or args.check_flight:
                physics(samples, args.check_flight)
