"""Audit unplanned changes of direction in Project Volley (120 Hz).

    python -B Tools/turn_review.py --cuts
    python -B Tools/turn_review.py motion/tracks --json turns.json --csv turns.csv
    python -B Tools/turn_review.py early normal late --drill RUN-13 --strict

Use --cuts as the value of -auditMotion with -auditFull. Repeat the same
cuts with -auditBias -2, -1, 1 and 2 to vary the supporting foot and timing.
10 sprint to reverse, 11 lateral stops, 12 diagonal reverse, 13 fast turn,
14 reverse in flight, 15 look behind in flight, 16 stop and restart, 17 cuts.

Foot contact follows the mesh edges and compares the same point in world
space across consecutive ticks. Rolling slip sums 30 ticks per shoe,
including separate planted intervals. For the hip-to-foot yaw estimate a
turned toe while the heel rises can exaggerate twist. A crossover is the
distance the ankle order reverses along the pelvis right vector. A large
crossover is annotated with the fore-aft separation at that same tick.
Shoe overlap is checked separately using the sampled sole edges.
Knee lock counts consecutive samples within 0.01 degree of the gait
solver's full reach. A long plateau can lift a supporting shoe.

Flights are detected from both soles clearing 4 mm for five or more ticks,
independently of the motor. Acceleration uses a least squares parabola.
air_dv_mps compares a single tick's velocity change to gravity alone
using three unsupported samples, so the overall fit cannot mask a jolt.
Jump yaw changes are unwrapped in court space. H is vertical angular
momentum per unit mass (m^2/s) from the visible joint centres, excluding
segment spin. Takeoff summaries show how far and how long the body lowers
and pushes up. Vertical acceleration compares four-tick velocity windows
on either side. Peak load is the estimated vertical ground reaction in
units of body weight. Values and thresholds are screening signals, not
measured forces or anatomical limits. Tiny flights and heel rolls are approximate.
"""
import argparse
import csv
import json
import math
from pathlib import Path

if __package__:
    from . import anatomy_review as rig, clearance_review as clearance, stride_review as stride
else:
    import anatomy_review as rig
    import clearance_review as clearance
    import stride_review as stride


CUTS = tuple(f"RUN-{i:02}" for i in range(10, 18))
# Keep the original run checks comparable. Additional limits flag large
# transients in a single leg that the planted pair's minimum can hide.
LIMITS = dict(centre_dv_mps=1.2, knee_dv_mps=5, ankle_dv_mps=6, ankle_speed_mps=15,
              knee_lock_ticks=8,
              slip_mm=2.5, slip_250ms_mm=20, planted_twist_deg=90, shoe_overlap_mm=4,
              gravity_error=2, horizontal=2, air_dv_mps=.3, jump_yaw_H_range=.08)
# Gait.cs clamps hip-to-ankle reach. GaitMotion.HingeOffset uses equal links.
KNEE_LIMIT_DEG = 2*math.degrees(math.asin(.847/(2*.427)))


def heading(rotation):
    x, _, z = rig.rotate(rotation, rig.FORWARD)
    return math.degrees(math.atan2(x, z))


def wrap(angle):
    return (angle+180) % 360-180


def samples(header, rows):
    rig.validate(header, rows)
    hz = header["hz"]
    model = rig.Rig(header)
    previous = None
    prior_velocity = {}
    prior_radius = {}
    prior_yaw = {}
    clear_ticks = 0
    history = {"L": [], "R": []}
    locked = {"L": 0, "R": 0}
    # Match AirBalance and BodyCentre exactly, including the wrist mass.
    masses = {"hip": .25, "head": .08}
    for side in "LR":
        for joint, mass in zip(("upper", "fore", "hand", "thigh", "shin", "ankle", "shoe"),
                               (.139, .022, .014, .05, .0725, .03, .0075)):
            masses[side+joint] = mass
    for row in rows:
        p, q = pose = model.project(row)
        data = stride.sample(row, pose, previous)
        p["centre"] = tuple(data[a] for a in "xyz")
        clear_ticks = clear_ticks+1 if min(data["Lsole_mm"], data["Rsole_mm"]) > 4 else 0
        for key in ("root", "hip", "chest"):
            angle = heading(q[key])
            prior = prior_yaw.get(key, angle)
            data[key+"_yaw_deg"] = prior_yaw[key] = prior+wrap(angle-prior)
        yaw_h = 0.
        for key, weight in masses.items():
            r = rig.sub(p[key], p["centre"])
            x, _, z = prior_radius.get(key, r)
            yaw_h += hz*weight*(z*r[0]-x*r[2])
            prior_radius[key] = r
        data["yaw_H"] = yaw_h if previous else None
        for key in ("centre", "Lshin", "Rshin", "Lankle", "Rankle"):
            v = rig.mul(rig.sub(p[key], previous[0][key]), hz) if previous else None
            last = prior_velocity.get(key)
            role = key.replace("shin", "knee")
            data[role+"_speed_mps"] = rig.length(v) if v else None
            change = rig.sub(v, last) if last else None
            data[role+"_dv_mps"] = rig.length(change) if change else None
            if role == "centre":
                data["air_dv_mps"] = math.dist(change, (0., -9.81/hz, 0.)) if clear_ticks >= 3 else None
            prior_velocity[key] = v
        right = rig.rotate(q["hip"], (1., 0., 0.))
        feet = rig.sub(p["Rankle"], p["Lankle"])
        data["crossover_mm"] = max(0., -1000*rig.dot(feet, right))
        data["stagger_mm"] = abs(1000*rig.dot(feet, rig.rotate(q["hip"], rig.FORWARD)))
        data["shoe_overlap_mm"] = max((e["value"] for e in clearance.shoe_overlap(p, q)), default=0.)
        for side in "LR":
            at_limit = abs(data[side+"knee_deg"]-KNEE_LIMIT_DEG) < .01
            locked[side] = locked[side]+1 if at_limit else 0
            data[side+"knee_lock_ticks"] = locked[side]
            trace = history[side]
            trace.append(data[side+"slip_mm"] or 0.)
            data[side+"slip_250ms_mm"] = sum(trace[-30:])
            twist = wrap(heading(q[side+"shoe"])-data["hip_yaw_deg"])
            data[side+"planted_twist_deg"] = abs(twist) if side in data["plant"] else None
        previous = pose
        yield data


def flights(data, hz):
    span = []
    for row in data+[None]:
        if row and min(row["Lsole_mm"], row["Rsole_mm"]) > 4:
            span.append(row)
            continue
        if len(span) >= 5:
            x, y, z = stride.accelerations(span, hz)
            jump = any(not r["grounded"] for r in span)
            f = dict(start=span[0]["tick"], end=span[-1]["tick"], jump=jump, ax=x, ay=y, az=z,
                     gravity_error=abs(y+9.81), horizontal=math.hypot(x, z))
            if jump:
                for key in ("root", "hip", "chest"):
                    f[key+"_turn_deg"] = span[-1][key+"_yaw_deg"]-span[0][key+"_yaw_deg"]
                # Skip edge contacts. H[t] is computed between t-1 and t.
                values = [r["yaw_H"] for r in span[2:-1]]
                f["jump_yaw_H_range"] = max(values)-min(values)
            yield f
        span.clear()


def takeoffs(data, hz):
    """Summarise complete charge-to-takeoff phases in the recorded body centre."""
    start = None
    for i, row in enumerate(data):
        if row["charging"] and (i == 0 or not data[i-1]["charging"]):
            start = i
        if start is None or row["grounded"]:
            continue
        # One interval per jump. A cut may start or end mid-motion.
        low = min(range(start, i+1), key=lambda j: data[j]["y"])
        report = dict(charge=start, low=low, takeoff=i,
                      drop_mm=1000*(data[start]["y"]-data[low]["y"]),
                      rise_mm=1000*(row["y"]-data[low]["y"]),
                      push_ms=1000*(i-low)/hz)
        if i >= 2 and i+2 < len(data):
            report["launch_vy_mps"] = hz*(data[i+2]["y"]-data[i-2]["y"])/4
        values = [((data[j+4]["y"]-2*data[j]["y"]+data[j-4]["y"])*(hz/4)**2, j)
                  for j in range(max(start-3, 4), min(i, len(data)-4))]
        if values:
            report["min_ay_mps2"], report["min_ay_tick"] = min(values)
            peak, tick = max(values)
            report.update(peak_load_bw=1+peak/9.81, peak_tick=tick, support=data[tick]["plant"])
        yield report
        start = None


def summary(data, hz):
    intervals = list(flights(data, hz))
    peaks = {}
    for key in LIMITS:
        if key == "air_dv_mps":
            events = ((r[key], r["tick"], "") for s in intervals
                      for r in data[s["start"]+2:s["end"]+1])
        elif key in ("gravity_error", "horizontal", "jump_yaw_H_range"):
            events = ((s[key], s["start"], "") for s in intervals if key in s)
        else:
            sides = ("",) if key in data[0] else ("L", "R")
            events = ((d[s+key], d["tick"], s) for d in data for s in sides if d[s+key] is not None)
        worst = max(events, default=None)
        if worst:
            value, tick, side = worst
            peaks[key] = dict(value=value, tick=tick, side=side)
    flags = [key for key, p in peaks.items() if p["value"] > LIMITS[key]]
    cross = max(data, key=lambda d: d["crossover_mm"])
    peaks["crossover_mm"] = dict(value=cross["crossover_mm"], tick=cross["tick"], side="",
                                 stagger_mm=cross["stagger_mm"])
    return dict(ticks=len(data), flights=intervals, takeoffs=list(takeoffs(data, hz)),
                peaks=peaks, flags=flags)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", type=Path, nargs="*", help="RUN trajectory files or directories")
    parser.add_argument("--cuts", action="store_true", help="Print the -auditMotion argument and exit")
    parser.add_argument("--drill", action="append", help="Keep this cut only. May be repeated")
    parser.add_argument("--csv", type=Path, help="Per-tick foot contacts, heading and momentum")
    parser.add_argument("--json", type=Path, help="Flight intervals, peak values and review flags")
    parser.add_argument("--strict", action="store_true", help="Exit 1 after export for any review flag")
    args = parser.parse_args()
    if args.cuts:
        print(",".join(k+":0:0:211:2" for k in CUTS))
        return
    if not args.paths:
        parser.error("Specify at least one input or --cuts")
    paths = list(rig.inputs(args.paths))
    selected = [p for p in paths if p.name.startswith("RUN-") and
                (not args.drill or p.name[:6] in args.drill)]
    for path in args.paths:
        if not path.exists():
            parser.error(f"Input does not exist: {path}")
        if not any(path.resolve() == p.resolve() or path.resolve() in p.resolve().parents
                   for p in selected):
            parser.error(f"No matching RUN cuts in {path}")
    for key in args.drill or ():
        if not any(p.name[:6] == key for p in selected):
            parser.error(f"Missing requested cut {key}")
    outputs = [p.resolve() for p in (args.csv, args.json) if p]
    protected = {p.resolve() for p in paths}
    protected.update(p.with_suffix("").with_suffix(".json").resolve() for p in paths)
    if len(set(outputs)) != len(outputs) or protected.intersection(outputs):
        parser.error("Choose distinct inputs and outputs")
    reports, table = [], []
    try:
        for path in selected:
            key = path.name[:6]
            header, rows, report = rig.read_take(path)
            data = list(samples(header, rows))
            meta = dict(source=str(path), drill=key, mode=report.get("mode"), build_id=report.get("buildId"),
                        source_commit=report.get("sourceCommit"), hz=header["hz"])
            record = dict(meta, **summary(data, header["hz"]))
            reports.append(record)
            if args.csv:
                table.extend(dict(meta, **row) for row in data)
            print(f"{path.name} {len(data)} ticks, {len(record['flights'])} unsupported intervals")
            cross = record["peaks"]["crossover_mm"]
            if cross["value"] > 80:
                print(f"  CROSSOVER {cross['value']:.1f} mm at t{cross['tick']}, "
                      f"fore-aft separation {cross['stagger_mm']:.1f} mm")
            for flag in record["flags"]:
                event = record["peaks"][flag]
                print(f"  REVIEW {event['side']}{flag} {event['value']:.3f} at t{event['tick']}")
        if not reports:
            parser.error("No matching RUN cuts")
        if args.json:
            args.json.write_text(json.dumps(dict(limits=LIMITS, trials=reports), ensure_ascii=False,
                                            indent=2, allow_nan=False)+"\n", encoding="utf-8")
        if args.csv:
            with args.csv.open("w", newline="", encoding="utf-8-sig") as stream:
                writer = csv.DictWriter(stream, fieldnames=list(table[0]))
                writer.writeheader()
                writer.writerows(table)
        flagged = sum(bool(r["flags"]) for r in reports)
        print(f"{len(reports)} cuts, {sum(r['ticks'] for r in reports)} ticks, {flagged} flagged")
        if args.strict and flagged:
            raise SystemExit(1)
    except (OSError, EOFError, ValueError, KeyError, IndexError, TypeError, csv.Error) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
