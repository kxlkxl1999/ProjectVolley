"""Check Project Volley replays for discontinuities at individual physics ticks.

    python -B Tools/continuity_review.py tracks --jobs 3 --summary --csv out.csv --json out.json
    python -B Tools/continuity_review.py tracks/ATK-002-27.jsonl.gz --ticks 361:366 --joint Lelbow --trace
    python -B Tools/continuity_review.py tracks --context impact --hit-window 1:2

Positions use the visible rig in court space. At 120 Hz, step is p[t]-p[t-1]
and dv is the magnitude of the change in velocity over two such steps. A
large step alone can be a smooth swing. Review thresholds use dv. COM is
the segment mass estimate from anatomy_review.centre. Chest rotation change
compares two world-space quaternion increments, including changes of axis.

The elbow or knee pole runs from the shoulder-wrist or hip-ankle line to the
joint. Transport the previous pole along the shortest turn of that line.
Measure signed rotation about the new proximal-to-distal axis. For a change
of rotation d, pole_dv approximates the tangential velocity change as
2*r*120*abs(sin(d/2)), using the smallest pole radius over three ticks.
Ignore ambiguous poles near extension or an antiparallel turn. A reversal
requires opposite signed turns of at least one degree each. Positive hinge
speed is extension. All differences are assigned to the latest tick.

Impact marks the recorded hitting arm(s) near contact, or the chest for a
torso hit. It is a timing label, not proof of the cause. The window spans
first touch through the last support pulse, with 1 tick before and 2 after
by default. Older recordings infer support from the quadratic ball-speed
transition used by ReleaseOverhead. Knees, COM and the opposite arm stay in
motion. Impact findings remain visible, separate from the motion counts
used by --strict. Limits are review heuristics for this rig. CSV and console
show flagged joint-ticks unless --trace is set. JSON retains flagged ticks
and per-joint peaks in either mode. All velocity components are in m/s.
"""
import argparse
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
import csv
import json
import math
from pathlib import Path
import sys

if __package__:
    from . import anatomy_review as rig
else:
    import anatomy_review as rig


# (review, snap). Velocity differences are in m/s per tick. Angular changes
# are in degrees per tick squared. Direction changes count at constant speed.
LIMITS = {
    "dv_mps": {"wrist": (6, 9), "elbow": (6, 9), "shoulder": (3, 6), "knee": (5, 8),
               "ankle": (5, 8), "chest": (3, 5), "com": (1.5, 2.5)},
    "pole_dv_mps": {"elbow": (5, 8), "knee": (4, 7)},
    "hinge_change_deg_tick2": {"elbow": (14, 26), "knee": (12, 22)},
    "rotation_change_deg_tick2": {"chest": (3.5, 8)},
}
JOINTS = {"chest": "chest", "com": "com"}
for side in "LR":
    for name, marker in (("shoulder", "upper"), ("elbow", "fore"), ("wrist", "hand"),
                         ("knee", "shin"), ("ankle", "ankle")):
        JOINTS[side+name] = side+marker
FIELDS = ("file", "drill", "number", "tick", "time_s", "clock_s", "support", "from_hit_ticks", "release",
          "context", "joint", "level", "flags", "step_mm", "dv_mps", "prev_vx", "prev_vy",
          "prev_vz", "vx", "vy", "vz", "hinge_deg", "hinge_speed_deg_tick", "hinge_change_deg_tick2",
          "radius_mm", "prev_pole_deg_tick", "pole_deg_tick", "pole_change_deg_tick2", "reversed",
          "pole_dv_mps", "prev_rotation_deg_tick", "rotation_deg_tick", "rotation_change_deg_tick2")


def impact_joints(report):
    """Use the anatomical label first, then the surface for unnamed sides."""
    part = report.get("bodyPart") or ""
    surface = report.get("contactSurface") or ""
    if "躯干" in (part+surface):
        return {"chest"}
    if part.startswith("双"):
        sides = "LR"
    else:
        sides = next((s for label in (part, surface) for s, prefix in (("L", "左"), ("R", "右"))
                      if label.startswith(prefix)), "")
    return {s+k for s in sides for k in ("wrist", "elbow", "shoulder")}


def release_tick(h, rows):
    """Prefer recorded pressure pulses. Older ProjectVolley/1 takes lack this field."""
    hit, report = h["contact"], h["report"]
    if hit < 0:
        return -1, "none"
    pulses = report.get("supportPulses")
    if isinstance(pulses, int) and pulses >= 0:
        return min(len(rows)-1, hit+pulses), "supportPulses"
    if "incoming" not in report or "outgoing" not in report:
        return hit, "instant"
    start = rig.mul(rig.vec(report["incoming"]), .22)
    change = rig.sub(rig.vec(report["outgoing"]), start)
    if rig.length(change) < 1:
        return hit, "instant"
    # The first five outgoing steps follow u^2. The sixth starts free flight.
    # Allow for the gravity/drag already applied to each saved ball velocity.
    last = hit
    for t in range(hit, min(len(rows), hit+7)):
        expected = rig.add(start, rig.mul(change, ((t-hit)/6)**2))
        if math.dist(rig.vec(rows[t]["state"]["velocity"]), expected) > .3:
            break
        last = t
    return (last, "quadratic") if last > hit else (hit, "instant")


def signed_pole_turn(previous, current):
    """Shortest transport of the old bend direction to the new joint axis."""
    _, a, u = previous
    _, b, v = current
    denom = 1+rig.dot(a, b)
    if min(rig.length(u), rig.length(v)) < .025 or denom < .001 or min(rig.dot(a, a), rig.dot(b, b)) < .99:
        return None
    carried = rig.sub(u, rig.mul(rig.add(a, b), rig.dot(u, b)/denom))
    x, y, z = carried
    cross = (y*v[2]-z*v[1], z*v[0]-x*v[2], x*v[1]-y*v[0])
    return math.degrees(math.atan2(rig.dot(b, cross), rig.dot(carried, v)))


def hinge_metrics(a, b, c, previous, older):
    hinge = rig.hinge(a, b, c)
    angle, axis, pole = hinge
    radius = rig.length(pole)
    data = dict(hinge_deg=angle, radius_mm=1000*radius)
    speed = turn = None
    if previous:
        prev, old_speed, old_turn = previous
        speed = angle-prev[0]
        turn = signed_pole_turn(prev, hinge)
        data.update(hinge_speed_deg_tick=speed, pole_deg_tick=turn, prev_pole_deg_tick=old_turn)
        if old_speed is not None:
            data["hinge_change_deg_tick2"] = speed-old_speed
        if turn is not None and old_turn is not None:
            change = (turn-old_turn+180) % 360-180
            r = min(radius, rig.length(prev[2]), rig.length(older[0][2]))
            data.update(pole_change_deg_tick2=change,
                        reversed=turn*old_turn < 0 and min(abs(turn), abs(old_turn)) >= 1,
                        pole_dv_mps=240*r*abs(math.sin(math.radians(change)*.5)))
    return data, (hinge, speed, turn)


def chest_metrics(q, previous):
    data = {}
    delta = None
    if previous:
        last, old_delta = previous
        delta = rig.product(q, rig.inverse(last))
        data["rotation_deg_tick"] = rig.turn(delta)
        if old_delta:
            data.update(prev_rotation_deg_tick=rig.turn(old_delta),
                        rotation_change_deg_tick2=rig.turn(rig.relative(old_delta, delta)))
    return data, (q, delta)


def support(grounded, before):
    if before is not None and before != grounded:
        return "landing" if grounded else "takeoff"
    return "ground" if grounded else "air"


def ticks(h, rows, start, end, joints, window, release):
    skeleton = rig.Rig(h)
    hit = h["contact"]
    hitting = impact_joints(h["report"])
    previous, older = {}, {}
    last_ground = None
    for tick in range(max(0, start-2), min(len(rows), end+1)):
        row = rows[tick]
        state = row["state"]
        p, q = skeleton.project(row)
        if "com" in joints:
            p["com"] = rig.centre(p)
        ground = bool(state["grounded"])
        phase = support(ground, last_ground)
        last_ground = ground
        offset = tick-hit if hit >= 0 else None
        near = offset is not None and hit-window[0] <= tick <= release+window[1]
        current = {}
        for joint in joints:
            point = p[JOINTS[joint]]
            last, old_velocity, old_detail = previous.get(joint, (None, None, None))
            role = joint[1:] if joint[0] in "LR" else joint
            extra, detail = {}, None
            if role in ("elbow", "knee"):
                s = joint[0]
                a, c = ("upper", "hand") if role == "elbow" else ("thigh", "ankle")
                extra, detail = hinge_metrics(p[s+a], point, p[s+c], old_detail,
                                              older[joint][2] if joint in older else None)
            elif joint == "chest":
                extra, detail = chest_metrics(q["chest"], old_detail)
            velocity = rig.mul(rig.sub(point, last), h["hz"]) if last else None
            current[joint] = point, velocity, detail
            if tick < start or old_velocity is None:
                continue
            yield dict(tick=tick, time_s=tick/h["hz"], clock_s=state["clock"], support=phase,
                       from_hit_ticks=offset, release=release, context="impact" if near and joint in hitting else "motion",
                       joint=joint, step_mm=1000*rig.length(velocity)/h["hz"],
                       dv_mps=math.dist(velocity, old_velocity),
                       prev_vx=old_velocity[0], prev_vy=old_velocity[1], prev_vz=old_velocity[2],
                       vx=velocity[0], vy=velocity[1], vz=velocity[2], **extra)
        older, previous = previous, current


def assess(sample, peaks):
    joint = sample["joint"]
    role = joint[1:] if joint[0] in "LR" else joint
    metrics = peaks.setdefault(sample["context"], {}).setdefault(joint, {})
    flags, severity = [], 0
    for key, thresholds in LIMITS.items():
        value = sample.get(key)
        if value is None:
            continue
        if not math.isfinite(value):
            raise ValueError(f"Non-finite {joint} {key} at tick {sample['tick']}")
        if key not in metrics or abs(value) > abs(metrics[key]["value"]):
            metrics[key] = dict(value=value, tick=sample["tick"])
        review, snap = thresholds[role]
        if abs(value) > review:
            flags.append(key)
            severity = max(severity, 2 if abs(value) > snap else 1)
    sample["flags"] = ",".join(flags)
    sample["level"] = ("clear", "review", "snap")[severity]
    return severity


def rounded(sample):
    return {key: round(x, 6) if isinstance(x, float) else x for key, x in sample.items()}


def scan(job):
    path, label, args = job
    try:
        h, rows, report = rig.read_take(path)
        start, end = args.ticks
        if ((args.drill and report["drill"] not in args.drill)
                or (args.number and report.get("number") not in args.number)
                or start >= len(rows)):
            return None
        rig.validate(h, rows)
        release, release_source = release_tick(h, rows)
        events, trace, peaks, counts = [], [], {}, Counter()
        for sample in ticks(h, rows, start, end, args.joint or JOINTS, args.hit_window, release):
            context = sample["context"]
            if args.context not in ("all", context):
                continue
            flag = assess(sample, peaks)
            if flag or args.trace:
                record = rounded(sample)
                if flag:
                    events.append(record)
                    counts[context+"_"+record["level"]] += 1
                if args.trace:
                    trace.append(record)
        trial = dict(file=label, drill=report["drill"], number=report.get("number"),
                     contact=h["contact"], release=release, release_source=release_source,
                     hit_joints=sorted(impact_joints(report)) if h["contact"] >= 0 else [],
                     start=start, end=min(end, len(rows)-1), peaks=peaks, counts=dict(counts), events=events)
        return trial, trace
    except (OSError, EOFError, ValueError, TypeError, IndexError, KeyError, StopIteration, AttributeError) as exc:
        raise ValueError(f"{label}: {exc}") from exc


def show(trial, records, summary):
    counts = trial["counts"]
    print(trial["file"], " ".join(f"{k}={v}" for k, v in sorted(counts.items())) or "clear")
    if summary:
        return
    for e in records:
        detail = f"step {e['step_mm']:.1f} mm, dv {e['dv_mps']:.2f} m/s"
        if e.get("pole_dv_mps") is not None:
            detail += (f", pole {e['prev_pole_deg_tick']:+.2f} -> {e['pole_deg_tick']:+.2f} deg/tick"
                       f" ({e['pole_dv_mps']:.2f} m/s)")
        if "hinge_change_deg_tick2" in e:
            detail += f", hinge change {e['hinge_change_deg_tick2']:+.2f} deg/tick^2"
        if "rotation_change_deg_tick2" in e:
            detail += f", rotation change {e['rotation_change_deg_tick2']:.2f} deg/tick^2"
        if e["joint"] == "com":
            detail += f", vy {e['prev_vy']:+.2f} -> {e['vy']:+.2f} m/s"
        print(f"  t{e['tick']} {e['context']} {e['level']} {e['support']} {e['joint']} {detail}")


def window(s):
    try:
        before, after = (int(x) for x in s.split(":"))
        if min(before, after) >= 0:
            return before, after
    except ValueError:
        pass
    raise argparse.ArgumentTypeError("Expected nonnegative BEFORE:AFTER ticks")


def inputs(paths):
    """Disambiguate clips from multiple takes without exporting absolute paths."""
    files = list(rig.inputs(paths))
    parts = {p: p.resolve().parts for p in files}
    names = Counter(p.name for p in files)
    for p in files:
        if names[p.name] == 1:
            yield p, p.name
        else:
            for n in range(2, len(parts[p])+1):
                if all(q == p or parts[q][-n:] != parts[p][-n:] for q in files):
                    break
            yield p, "/".join(parts[p][-n:])


def review(args, jobs, writer):
    trials, counts = [], Counter()
    pool = ProcessPoolExecutor(max_workers=args.jobs) if args.jobs > 1 else None
    try:
        for result in (pool.map(scan, jobs) if pool else map(scan, jobs)):
            if result is None:
                continue
            trial, trace = result
            records = trace if args.trace else trial["events"]
            show(trial, records, args.summary)
            if writer:
                info = {k: trial[k] for k in ("file", "drill", "number")}
                for event in records:
                    writer.writerow({**info, **event})
            counts.update(trial["counts"])
            trials.append(trial)
    finally:
        if pool:
            pool.shutdown()
    if not trials:
        raise ValueError("No matching trials or ticks")
    if args.json:
        result = dict(format="ProjectVolley/continuity-1", hz=120, limits=LIMITS,
                      hit_window=args.hit_window, context=args.context, counts=dict(counts), trials=trials)
        args.json.write_text(json.dumps(result, ensure_ascii=False, indent=2, allow_nan=False)+"\n",
                             encoding="utf-8")
    print(f"Reviewed {len(trials)} trials.", " ".join(f"{k}={v}" for k, v in sorted(counts.items())))
    return int(args.strict and counts["motion_snap"] > 0)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="+", type=Path, help="Feedback JSON, .jsonl.gz, or track directories")
    parser.add_argument("--drill", action="append", help="Filter by drill ID. May be repeated")
    parser.add_argument("--number", type=int, action="append", help="Filter by report number. May be repeated")
    parser.add_argument("--ticks", type=lambda s: rig.tick_range(s if ":" in s else s+":"+s),
                        default=(0, 1439), help="Inclusive START:END or one tick. Differences begin at t2")
    parser.add_argument("--joint", action="append", choices=JOINTS, help="Joint to inspect. May be repeated")
    parser.add_argument("--context", choices=("all", "motion", "impact"), default="all")
    parser.add_argument("--hit-window", type=window, default=(1, 2), help="Ticks before touch and after release (1:2)")
    parser.add_argument("--jobs", type=int, default=1, help="Worker processes for multiple trials")
    parser.add_argument("--csv", type=Path, help="One row per flagged joint and tick")
    parser.add_argument("--json", type=Path, help="Windows, limits, peaks and flagged ticks")
    parser.add_argument("--trace", action="store_true", help="Include unflagged samples in CSV and console")
    parser.add_argument("--summary", action="store_true", help="Print counts only")
    parser.add_argument("--strict", action="store_true", help="Exit 1 for motion snaps. Errors exit 2")
    args = parser.parse_args()
    if args.jobs < 1:
        parser.error("--jobs must be positive")
    if args.joint:
        args.joint = list(dict.fromkeys(args.joint))
    jobs = [(p, label, args) for p, label in inputs(args.paths)]
    protected = set()
    for p, _, _ in jobs:
        note = p if p.suffix.lower() == ".json" else p.with_suffix("").with_suffix(".json")
        protected.update((p.resolve(), note.resolve(), note.with_suffix(".jsonl.gz").resolve()))
    outputs = [p.resolve() for p in (args.json, args.csv) if p]
    if not jobs or args.ticks[1] < 2:
        parser.error("Need at least one trial and a tick at or after t2")
    if len(set(outputs)) != len(outputs) or protected.intersection(outputs):
        parser.error("Outputs must be distinct from the inputs and each other")
    try:
        if args.csv:
            with args.csv.open("w", newline="", encoding="utf-8-sig") as stream:
                writer = csv.DictWriter(stream, fieldnames=FIELDS)
                writer.writeheader()
                return review(args, jobs, writer)
        return review(args, jobs, None)
    except (ValueError, OSError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    sys.exit(main())
