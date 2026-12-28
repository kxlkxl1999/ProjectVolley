"""Review angular momentum about the athlete's centre of mass during jumps.

    python -B Tools/air_review.py motion/tracks --csv air.csv --json air.json
    python -B Tools/air_review.py motion/tracks --drill SRV-005 --number 0 --ticks 152:205 --trace
    python -B Tools/air_review.py feedback.json --axis facing --radius 1

Units are m, degrees and m^2/s. H is angular momentum per unit body mass,
sum(weight * (position - COM) cross (velocity - COM velocity)). Point masses
match anatomy_review.centre. Segment spin, ball momentum, joint torques and
external impulses are omitted. The visible rig, mass distribution and finite
differences are approximations. Watch for drift during unsupported motion,
then inspect the poses. A change across ball contact can be physical.

court_x/y/z are world H. pitch/yaw/roll project H on fixed takeoff right,
up and forward axes. Positive pitch rotates up toward forward, positive yaw
rotates forward toward right, positive roll rotates right toward up. Forward
uses the first airborne horizontal motor velocity, falling back to facing
below 0.05 m/s. --axis facing always uses the first airborne yaw. Segment
contributions share this frame and COM. *_r/u/f positions are in this frame
relative to the hip, except hip_from_com_* which is relative to the COM.
Shoulder angle is positive when the right shoulder leads the left. Lean is
the hip-to-head angle forward from vertical. Shoe points are rig origins.

Flights use state.grounded, independent of ball launch and landing. This
includes airborne dives and can miss brief unsupported running strides.
The recorded ball-touch interval includes support pulses. Velocity uses
t +/- radius samples at 120 Hz. Pre/post estimates never cross contact or
ground. Edge estimates shorten the window, and a single isolated sample has
no estimate. Contact ticks use the enclosing flight for context. Summaries
only include full, noncontact windows. Tick filters apply after differencing.
CSV exports every selected airborne sample. JSON contains ranges with ticks.
"""
import argparse
import csv
import json
import math
from pathlib import Path

if __package__:
    from . import anatomy_review as rig, continuity_review as continuity
else:
    import anatomy_review as rig
    import continuity_review as continuity


GROUPS = {
    "trunk": ("head", "hip", "Lupper", "Rupper"),
    "arms": tuple(s+k for s in "LR" for k in ("fore", "hand", "palm")),
    "legs": tuple(s+k for s in "LR" for k in ("thigh", "shin", "ankle", "shoe")),
}
# Recover each coefficient of the linear COM estimator without copying weights.
POINTS = sum(GROUPS.values(), ())
WEIGHT = {k: rig.centre({p: (float(p == k), 0, 0) for p in POINTS})[0] for k in POINTS}
AXES = ("pitch", "yaw", "roll")


def cross(a, b):
    return (a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0])


def project(axes, vector):
    return tuple(rig.dot(axis, vector) for axis in axes)


def frame(state, mode):
    x, _, z = rig.vec(state["movement"])
    if mode == "travel" and math.hypot(x, z) >= .05:
        forward = rig.unit((x, 0, z))
    else:
        angle = math.radians(state["yaw"])
        forward = (math.sin(angle), 0, math.cos(angle))
        mode = "facing"
    return (cross(rig.UP, forward), rig.UP, forward), mode


def flights(rows):
    start = None
    for i, row in enumerate(rows):
        if not row["state"]["grounded"]:
            if start is None:
                start = i
        elif start is not None:
            yield start, i-1
            start = None
    if start is not None:
        yield start, len(rows)-1


def phase_window(j, start, end, hit, release):
    if hit < 0:
        return "free", start, end
    if j < hit:
        return "pre", start, min(end, hit-1)
    if j > release:
        return "post", max(start, release+1), end
    return "contact", start, end


def momentum(positions, centres, j, a, b, hz, axes):
    """Subtract centre velocity so each group's contribution is translation invariant."""
    parts = {}
    for group, keys in GROUPS.items():
        total = (0., 0., 0.)
        if a != b:
            dc = rig.sub(centres[b], centres[a])
            for key in keys:
                arm = rig.sub(positions[j][key], centres[j])
                step = rig.sub(rig.sub(positions[b][key], positions[a][key]), dc)
                total = rig.add(total, rig.mul(cross(arm, step), WEIGHT[key]*hz/(b-a)))
        parts[group] = total
    world = tuple(map(math.fsum, zip(*parts.values())))
    values = dict(zip(("court_x", "court_y", "court_z"), world))
    values.update(zip(AXES, project(axes, world)))
    for group, h in parts.items():
        values.update((group+"_"+k, v) for k, v in zip(AXES, project(axes, h)))
    return values if a != b else dict.fromkeys(values)


def pose(p, centre, axes):
    out = dict(zip(("com_x", "com_y", "com_z"), centre))
    for name, point, origin in (
            ("hip_from_com", "hip", centre), ("head", "head", p["hip"]),
            ("Lshoulder", "Lupper", p["hip"]), ("Rshoulder", "Rupper", p["hip"]),
            ("Lshoe", "Lshoe", p["hip"]), ("Rshoe", "Rshoe", p["hip"])):
        local = project(axes, rig.sub(p[point], origin))
        out.update((name+"_"+k, x) for k, x in zip("ruf", local))
    right, _, forward = project(axes, rig.sub(p["Rupper"], p["Lupper"]))
    out["shoulder_deg"] = math.degrees(math.atan2(forward, right))
    out["lean_deg"] = math.degrees(math.atan2(out["head_f"], out["head_u"]))
    return out


def samples(rows, skeleton, axes, hz, start, end, hit, release, ticks, radius):
    first, last = max(start, ticks[0]), min(end, ticks[1])
    span = range(max(start, first-radius), min(end, last+radius)+1)
    positions = {i: skeleton.project(rows[i])[0] for i in span}
    centres = {i: rig.centre(p) for i, p in positions.items()}
    for j in range(first, last+1):
        phase, left, right = phase_window(j, start, end, hit, release)
        a, b = max(j-radius, left), min(j+radius, right)
        values = dict(tick=j, phase=phase, window_start=a, window_end=b,
                      full_window=b-a == 2*radius, clock=rows[j]["state"]["clock"])
        values.update(momentum(positions, centres, j, a, b, hz, axes))
        values.update(pose(positions[j], centres[j], axes))
        yield {k: round(v, 7) if isinstance(v, float) else v for k, v in values.items()}


def summary(data):
    result = {}
    for phase in ("free", "pre", "post"):
        clean = [r for r in data if r["phase"] == phase and r["full_window"]]
        if not clean:
            continue
        block = dict(start=clean[0]["tick"], end=clean[-1]["tick"], count=len(clean))
        for key in AXES:
            lo = min(clean, key=lambda r: r[key])
            hi = max(clean, key=lambda r: r[key])
            block[key] = dict(min=lo[key], min_tick=lo["tick"], max=hi[key], max_tick=hi["tick"],
                              span=round(hi[key]-lo[key], 7))
        result[phase] = block
    return result


def review(path, label, args):
    header, rows, report = rig.read_take(path)
    drill = path.name[:6] if path.name.startswith("RUN-") else report["drill"]
    if ((args.drill and drill not in args.drill)
            or (args.number and report.get("number") not in args.number)):
        return
    rig.validate(header, rows)
    skeleton = rig.Rig(header)
    hit = header["contact"]
    release, source = continuity.release_tick(header, rows)
    for start, end in flights(rows):
        if end < args.ticks[0] or start > args.ticks[1]:
            continue
        axes, mode = frame(rows[start]["state"], args.axis)
        info = dict(file=label, drill=drill, number=report.get("number"), build=report.get("buildId"),
                    commit=report.get("sourceCommit"), first_air=start, last_air=end,
                    contact=hit, release=release, release_source=source, axis=mode,
                    forward_x=axes[2][0], forward_z=axes[2][2])
        data = list(samples(rows, skeleton, axes, header["hz"], start, end, hit, release,
                            args.ticks, args.radius))
        yield info, data


def show(info, data, ranges, trace):
    touch = "no touch" if info["contact"] < 0 else "touch {contact} to {release}".format(**info)
    print(f"{info['file']} airborne {info['first_air']}-{info['last_air']}, {touch}, axis "
          f"{info['axis']} (x={info['forward_x']:+.3f}, z={info['forward_z']:+.3f})")
    for phase, block in ranges.items():
        print(f"  {phase} t{block['start']}-{block['end']}", *(
            f"{k} {block[k]['min']:+.3f}@{block[k]['min_tick']}..{block[k]['max']:+.3f}@{block[k]['max_tick']}"
            for k in AXES))
    if not ranges:
        print("  No full noncontact windows in selection.")
    if trace:
        fields = ("court_x", "court_y", "court_z", *AXES, "trunk_pitch", "arms_pitch", "legs_pitch",
                  "lean_deg", "shoulder_deg", "hip_from_com_f", "Lshoe_f", "Rshoe_f")
        print("  tick phase window", *fields)
        for row in data:
            print(" ", row["tick"], row["phase"], f"{row['window_start']}-{row['window_end']}",
                  *("-" if row[k] is None else f"{row[k]:+.3f}" for k in fields))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="+", type=Path, help="Track directories, .jsonl.gz or feedback JSON")
    parser.add_argument("--drill", action="append", help="Drill ID or RUN cut. Repeat to include several")
    parser.add_argument("--number", type=int, action="append", help="Report number. May be repeated")
    parser.add_argument("--ticks", type=rig.tick_range, default=(0, 1439), help="Inclusive START:END")
    parser.add_argument("--axis", choices=("travel", "facing"), default="travel")
    parser.add_argument("--radius", type=int, default=3, help="Velocity half-window in ticks (default 3)")
    parser.add_argument("--trace", action="store_true", help="Print per-tick values alongside ranges")
    parser.add_argument("--csv", type=Path, help="Write every selected airborne tick")
    parser.add_argument("--json", type=Path, help="Write per-flight ranges and source information")
    args = parser.parse_args()
    if args.radius < 1:
        parser.error("--radius must be positive")
    files = list(continuity.inputs(args.paths))
    protected = set()
    for path, _ in files:
        note = path if path.suffix.lower() == ".json" else path.with_suffix("").with_suffix(".json")
        protected.update((path.resolve(), note.resolve(), note.with_suffix(".jsonl.gz").resolve()))
    outputs = [p.resolve() for p in (args.csv, args.json) if p]
    if len(outputs) != len(set(outputs)) or protected.intersection(outputs):
        parser.error("Outputs must be distinct from each other and the inputs")
    trials, table = [], []
    try:
        for path, label in files:
            for info, data in review(path, label, args):
                ranges = summary(data)
                show(info, data, ranges, args.trace)
                trials.append(dict(info, ranges=ranges))
                if args.csv:
                    table.extend(dict(info, **row) for row in data)
    except (OSError, EOFError, ValueError, KeyError, IndexError, TypeError) as exc:
        parser.error(f"{path}: {exc}")
    if not trials:
        parser.error("No matching airborne ticks")
    try:
        if args.csv:
            with args.csv.open("w", newline="", encoding="utf-8-sig") as stream:
                writer = csv.DictWriter(stream, fieldnames=list(table[0]))
                writer.writeheader()
                writer.writerows(table)
        if args.json:
            result = dict(format="ProjectVolley/air-1", hz=120, units="m^2/s", radius=args.radius,
                          axis=args.axis, ticks=args.ticks, trials=trials)
            args.json.write_text(json.dumps(result, indent=2, ensure_ascii=False, allow_nan=False)+"\n",
                                 encoding="utf-8")
    except (OSError, ValueError, csv.Error) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
