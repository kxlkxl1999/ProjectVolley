"""Review ball rotation, moving surfaces and the recorded collision envelope.

    python Tools/ball_review.py motion/tracks --jobs 2 --strict --csv ball.csv

Read full ProjectVolley/1 tracks without opening the game. Angular motion is
integrated independently on each side of a recorded impact, through the first
floor contact. Later ground and wall impulses lack timestamps. Clearance uses
the 120 Hz pose samples, including the loose ball after the first bounce.
Negative millimetres indicate compression or overlap of the proxy surfaces.
These checks do not replace a continuous sweep or inspection of the final mesh.

Energy includes rotation of a thin spherical shell in the frame of the moving
contact patch. Compare only individual impulses. A buffered set has six
potential support steps, so its input/output ratio is not a restitution test.
Run contact_review.py --release to inspect those pushes in detail.
"""
import argparse
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
import csv
import json
import math
from pathlib import Path

if __package__:
    from . import anatomy_review as rig
    from .contact_review import BALL, mix, surfaces
else:
    import anatomy_review as rig
    from contact_review import BALL, mix, surfaces

DT, DECAY = 1/120, .13
INERTIA = (2/3)*BALL**2
# Review margins for the proxy geometry in mm. Allow the largest indentation
# while a set is being cushioned. Check the hand again after the last push.
LIMITS = dict(held=8, toss=8, incoming=8, loading=15, outgoing=10, loose=10)
FIELDS = (
    "file", "drill", "mode", "build", "action", "contact", "landing", "buffered",
    "rotation_ticks", "event_ticks", "skipped_ticks", "rotation_error_deg", "rotation_tick",
    "rotation_phase", "impulse_count", "loose_contacts", "energy_ratio", "energy_phase",
    "separation_mps", "separation_phase", "closing_mps", "held_farthest_mm", "held_farthest_tick",
    *(k+"_"+s for k in LIMITS for s in ("mm", "tick", "probe")), "flags")


def body(p, q):
    """The hands, arms, face and shirt share contact_review's probes."""
    yield from surfaces(p, q)

    def local(key, xyz):
        return rig.add(p[key], rig.rotate(q[key], rig.mul(xyz, .001)))

    yield "neck", mix(local("chest", (0, 470, 0)), p["head"], .4), .062
    for k, (x, r) in enumerate(((0, 120), (-74, 102), (74, 102))):
        yield f"hip{k}", local("hip", (x, 0, 0)), r*.001
    for s in "LR":
        for name, a, b, offset, step, radii in (
            ("upper", "upper", "fore", 0, .225, (80, 75, 69, 60, 54)),
            ("thigh", "thigh", "shin", .06, .14, (108, 109, 105, 98, 83, 76, 72)),
            ("shin", "shin", "ankle", 0, .15, (78, 71, 63, 59, 51, 45, 42)),
        ):
            for k, radius in enumerate(radii):
                yield f"{s}{name}{k}", mix(p[s+a], p[s+b], offset+step*k), radius*.001
        for k, (x, y, z, radius) in enumerate((
                (0, 60, -37, 52), (0, 60, 15, 59), (0, 52, 60, 51),
                (-22, 42, 106, 41), (22, 42, 106, 41), (-24, 36, 148, 35),
                (24, 36, 148, 35), (10 if s == "L" else -10, 36, 170, 26))):
            yield f"{s}shoe{k}", local(s+"shoe", (x, y, z)), radius*.001


def clearance(h, rows, report):
    model = rig.Rig(h)
    launch, touch, floor = h["launch"], h["contact"], h["landing"]
    serve = report["drill"].startswith("SRV-")
    if launch < 0 and not serve:
        return {}
    release = touch + report.get("supportPulses", 0)
    result = {}
    for i, row in enumerate(rows):
        state = row["state"]
        ball, feet = rig.vec(state["ball"]), rig.vec(state["feet"])
        if not all(math.isfinite(x) for x in ball+feet):
            raise ValueError(f"Invalid position at tick {i}")
        held = serve and (launch < 0 or i < launch)
        if not held:
            if i < launch:
                continue
            # Reject only positions well beyond the reach of this rig.
            if ball[1]-feet[1] > 3 or math.hypot(ball[0]-feet[0], ball[2]-feet[2]) > 3:
                continue
        if held:
            part = "held"
        elif floor >= 0 and i >= floor:
            part = "loose"
        elif touch >= 0 and i >= touch:
            part = "loading" if i < release else "outgoing"
        elif serve and i-launch <= 4:
            part = "toss"
        else:
            part = "incoming"
        nearest = left = math.inf
        probe = ""
        for name, centre, radius in body(*model.project(row)):
            gap = 1000*(math.dist(ball, centre)-radius-BALL)
            if gap < nearest:
                nearest, probe = gap, name
            if held and name.startswith(("Lpalm", "Lthumb", "Lindex", "Lmiddle", "Lring", "Llittle")):
                left = min(left, gap)
        if nearest < result.get(part+"_mm", math.inf):
            result[part+"_mm"] = nearest
            result[part+"_tick"] = i
            result[part+"_probe"] = probe
        if held and left > result.get("held_farthest_mm", -math.inf):
            result.update(held_farthest_mm=left, held_farthest_tick=i)
    return result


def turn(pose, spin, dt, air=True):
    """Left-compose the integrated world rotation, in radians."""
    speed = rig.length(spin)
    if not speed or dt <= 0:
        return pose
    span = -math.expm1(-DECAY*dt)/DECAY if air else dt
    half = .5*speed*span
    return rig.product((*rig.mul(spin, math.sin(half)/speed), math.cos(half)), pose)


def rotation(state):
    q = state["rotation"]
    values = (*rig.vec(q), q["w"])
    if not .999 < sum(x*x for x in values) < 1.001:
        raise ValueError("Invalid ball quaternion")
    return values


def boundaries(i, a, b, h, report):
    """Use trial time for player contacts and the ball clock for court hits."""
    marks = []
    if i == h["contact"] and report["passed"]:
        marks.append((DT-report["contactTailSeconds"], "active", None))
    for group, label in (("rebounds", "passive"), ("afterLandingRebounds", "loose")):
        for e in report.get(group) or ():
            if a["clock"] < e["time"] <= b["clock"]:
                marks.append((DT+e["time"]-b["clock"], label, e))
    now, prev = b["net"], a["net"]
    if b["netHits"] > a["netHits"] and prev["time"] < now["recent"]["start"]:
        marks.append((DT+now["recent"]["start"]-now["time"], "net", None))
    if i == h["landing"]:
        marks.append((DT+report["landingTime"]-now["time"], "floor", None))
    if any(not -1e-5 <= time <= DT+1e-5 for time, _, _ in marks):
        raise ValueError(f"Invalid sub-tick contact time at tick {i}")
    return sorted(marks, key=lambda m: m[0])


def starting_spin(marks, j, end, air=True):
    time, _, event = marks[j]
    if event is not None:
        return rig.vec(event["spinAfter"])
    # Reconstruct the missing launch spin from the next observed velocity.
    # This also works when a second fingertip follows a primary block.
    if j+1 < len(marks):
        until, _, following = marks[j+1]
        if following is None:
            return None
        end = rig.vec(following["spinBefore"])
    else:
        until = DT
    return rig.mul(end, math.exp(DECAY*(until-time))) if air else end


def angular(h, states, report):
    count = checked = skipped = 0
    worst = stamp = 0
    label = ""
    air = report.get("feedDrag", True)
    stop = h["landing"]+1 if h["landing"] >= 0 else len(states)
    if h["launch"] >= 0:
        for i in range(max(1, h["launch"]), stop):
            a, b = states[i-1:i+1]
            pose, spin = rotation(a), rig.vec(a["spin"])
            marks = boundaries(i, a, b, h, report)
            start = 0.
            for j, (time, kind, _) in enumerate(marks):
                pose = turn(pose, spin, time-start, air)
                if kind in ("active", "passive"):
                    air = True
                spin = starting_spin(marks, j, rig.vec(b["spin"]), air)
                start = time
                if spin is None:
                    break
            if spin is None:
                skipped += 1
                continue
            pose = turn(pose, spin, DT-start, air)
            error = rig.turn(rig.relative(pose, rotation(b)))
            if not math.isfinite(error):
                raise ValueError(f"Invalid angular error at {i}")
            if error > worst:
                worst, stamp = error, i
                label = "+".join(m[1] for m in marks) or "flight"
            checked += 1
            count += bool(marks)
    return dict(rotation_ticks=checked, event_ticks=count, skipped_ticks=skipped,
                rotation_error_deg=worst, rotation_tick=stamp, rotation_phase=label)


def single_hit(h, states, report):
    """Resolve only the primary impulse. A later brush has its own budget."""
    i = h["contact"]
    if (i < 1 or not report["passed"] or report.get("supportPulses") or
            report.get("earlyRelease") or "surfaceNormal" not in report):
        return None
    a, b = states[i-1:i+1]
    marks = boundaries(i, a, b, h, report)
    index = next(k for k, (_, name, _) in enumerate(marks) if name == "active")
    after = starting_spin(marks, index, rig.vec(b["spin"]))
    if after is None:
        return None
    if index:
        prior_time, _, prior = marks[index-1]
        if prior is None:
            return None
        before = rig.mul(rig.vec(prior["spinAfter"]), math.exp(-DECAY*(marks[index][0]-prior_time)))
    elif report.get("feedDrag", True):
        before = rig.vec(a["spin"])
        before = rig.mul(before, math.exp(-DECAY*marks[index][0]))
    else:
        before = rig.vec(a["spin"])
    block = report.get("blockContacts", 0) > 0
    surface = rig.vec(report["blockVelocity" if block else "surfaceVelocity"])
    normal = rig.vec(report["blockNormal" if block else "surfaceNormal"])
    return ("block" if block else "active", rig.vec(report["incoming"]), rig.vec(report["outgoing"]),
            surface, normal, before, after)


def impulses(h, states, report):
    hit = single_hit(h, states, report)
    if hit:
        yield hit
    for group, label in (("rebounds", "passive"), ("afterLandingRebounds", "loose")):
        for event in report.get(group) or ():
            yield (label, *(rig.vec(event[k]) for k in (
                "incoming", "outgoing", "surfaceVelocity", "normal", "spinBefore", "spinAfter")))


def energy(h, states, report):
    result = dict(impulse_count=0, loose_contacts=len(report.get("afterLandingRebounds") or ()))
    for kind, vi, vo, u, n, wi, wo in impulses(h, states, report):
        if not .99 < rig.length(n) < 1.01:
            raise ValueError("Non-unit impact normal")
        incoming, outgoing = rig.sub(vi, u), rig.sub(vo, u)
        before = rig.dot(incoming, incoming)+INERTIA*rig.dot(wi, wi)
        after = rig.dot(outgoing, outgoing)+INERTIA*rig.dot(wo, wo)
        ratio = after/max(before, 1e-12)
        separation = rig.dot(outgoing, n)
        closing = -rig.dot(incoming, n)
        if kind == "block":
            # The aggregate load must also clear the first fingertip.
            first = rig.sub(vo, rig.vec(report["surfaceVelocity"]))
            separation = min(separation, rig.dot(first, rig.vec(report["surfaceNormal"])))
        if not all(math.isfinite(x) for x in (ratio, closing, separation)):
            raise ValueError("Invalid velocity at impact")
        if ratio > result.get("energy_ratio", -1):
            result.update(energy_ratio=ratio, energy_phase=kind)
        if separation < result.get("separation_mps", math.inf):
            result.update(separation_mps=separation, separation_phase=kind)
        result["closing_mps"] = min(closing, result.get("closing_mps", math.inf))
        result["impulse_count"] += 1
    return result


def issues(r):
    if r["rotation_error_deg"] > .05:
        yield "rotation"
    if r.get("energy_ratio", 0) > 1.001:
        yield "energy"
    if r.get("separation_mps", 0) < -.001 or r.get("closing_mps", 0) < -.001:
        yield "separation"
    if r.get("held_farthest_mm", 0) > 8:
        yield "unsupported"
    for key, limit in LIMITS.items():
        if r.get(key+"_mm", 0) < -limit:
            yield key+"-overlap"


def scan(path):
    try:
        h, rows, report = rig.read_take(path)
        rig.validate(h, rows)
        states = [row["state"] for row in rows]
        result = dict(file=str(path), drill=report["drill"], mode=report["mode"],
                      build=report.get("buildId", ""), action=report.get("action", ""),
                      contact=h["contact"], landing=h["landing"],
                      buffered=bool(report.get("supportPulses")))
        result.update(angular(h, states, report))
        result.update(energy(h, states, report))
        result.update(clearance(h, rows, report))
        result["flags"] = ",".join(issues(result))
        return {k: round(x, 7) if isinstance(x, float) else x for k, x in result.items()}
    except (OSError, EOFError, ValueError, KeyError, TypeError, IndexError, OverflowError, StopIteration) as exc:
        raise ValueError(f"{path}: {exc}") from exc


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", type=Path, nargs="+", help="Track directories, .jsonl.gz or feedback JSON")
    parser.add_argument("--jobs", type=int, default=1)
    parser.add_argument("--csv", type=Path)
    parser.add_argument("--json", type=Path)
    parser.add_argument("--all", action="store_true", help="List all trials, including clean ones")
    parser.add_argument("--strict", action="store_true",
                        help="Exit 1 for excess overlap, contact energy, negative separation or rotation error")
    args = parser.parse_args()
    paths = list(rig.inputs(args.paths))
    if not paths or args.jobs < 1:
        parser.error("Specify at least one full track and a positive worker count")
    protected = set()
    for path in paths:
        note = path if path.suffix.lower() == ".json" else path.with_suffix("").with_suffix(".json")
        protected.update((path.resolve(), note.resolve(), note.with_suffix(".jsonl.gz").resolve()))
    outputs = [p.resolve() for p in (args.csv, args.json) if p]
    if len(outputs) != len(set(outputs)) or protected.intersection(outputs):
        parser.error("Outputs must be distinct from each other and the inputs")
    try:
        if args.jobs > 1:
            with ProcessPoolExecutor(max_workers=args.jobs) as pool:
                trials = list(pool.map(scan, paths))
        else:
            trials = list(map(scan, paths))
        if args.csv:
            with args.csv.open("w", encoding="utf-8-sig", newline="") as stream:
                writer = csv.DictWriter(stream, fieldnames=FIELDS)
                writer.writeheader()
                writer.writerows(trials)
        if args.json:
            data = dict(format="ProjectVolley/ball-review-1", hz=120, trials=trials)
            args.json.write_text(json.dumps(data, ensure_ascii=False, allow_nan=False, indent=2)+"\n",
                                 encoding="utf-8")
    except (OSError, ValueError) as exc:
        parser.error(str(exc))
    flags = Counter()
    for trial in trials:
        if trial["flags"]:
            flags.update(trial["flags"].split(","))
        if trial["flags"] or args.all:
            print(trial["file"], trial["flags"] or "ok")
    counts = " ".join(f"{k}={sum(r[k] for r in trials)}" for k in
                      ("rotation_ticks", "event_ticks", "skipped_ticks", "impulse_count", "loose_contacts"))
    print(f"Reviewed {len(trials)} trials. {counts}")
    print(f"Peak angle error {max(t['rotation_error_deg'] for t in trials):.6f} deg.",
          f"Peak relative energy ratio {max(t.get('energy_ratio', 0) for t in trials):.5f}.")
    if flags:
        print(" ".join(f"{k}={count}" for k, count in sorted(flags.items())))
    return int(args.strict and bool(flags))


if __name__ == "__main__":
    raise SystemExit(main())
