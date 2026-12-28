"""Review running and foot support in Project Volley replay data.

    python -B Tools/stride_review.py motion/tracks --core --json stride.json
    python -B Tools/stride_review.py easy pro early late --runs --strict --json runs.json
    python -B Tools/stride_review.py motion/tracks --drill REC-005-R --ticks 196:254
    python -B Tools/stride_review.py motion/tracks --drill SRV-005 --plants
    python -B Tools/stride_review.py motion/tracks --drill ATK-003 --ticks 96:112 --slides
    python -B Tools/stride_review.py feedback.json --csv samples.csv

The six core cuts are RUN-01 through RUN-06. The full --runs suite includes
turns and jumps through RUN-09. The scripted cuts use REC-001 internally,
so cut IDs come from the export name. Direct feedback uses its report.
Time is measured in physics ticks. Distance and acceleration use metres, except
for shoe heights and movement, which are in millimetres.

Short flight covers 5 to 27 consecutive 120 Hz samples with both soles above
4 mm and no jump command or airborne jump. Each coordinate of the estimated
body centre is fit independently to a quadratic in time. The acceleration is
twice the coefficient of t squared. Heel lift, a hard stop and clips ending
mid-stride can bias very short fits. Use the intervals to locate replay frames.
Arm coordination uses the signed separation of opposite wrists versus knees
along the pelvis forward axis, while moving at least 1 m/s. For planted feet,
compare the same material point across both frames to allow a heel-to-toe roll.
The support summary uses the steadier foot in double support. The independent
left/right measurements include the other shoe. Each slide counts consecutive
steps at or above --slip in mm per tick and sums the horizontal distance.
Tick t measures the change from t-1, including the first tick in a range.

Plants list the final 300 ms on the ground before each observed jump. Time
is relative to the first airborne frame. The labels use the actual shoe mesh
within 2.5 mm of the court and may include unsupported gaps. Velocities are
signed centre-of-mass speeds along the motor's mean approach direction, using
the pelvis forward axis for standing jumps. Each segment includes a linear
least-squares speed fit and its first and last single-tick speeds in m/s.
The two sides are kept separate at takeoff. The knee reaches 180 degrees
when straight. Wrist height is measured above the same-side hip in mm.

Run continuity reports the largest change in velocity over one physics tick
for the body centre and each ankle. Knee changes at takeoff compare the final
supported angular step to the first airborne step, in degrees per tick.
Landing flexion measures the next knee bend after first contact.
In the stationary turn the supporting foot is compared to the projected
body centre while the other sole is at least 20 mm clear of the court.
The shoe reference is the centre of its 288 mm outline along the long axis.
--runs --strict checks each directory, mode, timing and build independently.
Exit 1 flags a missing cut, missing or reversed arm swing on the six moving
cuts, a missed jump or landing, or a value outside the regression limits.
These thresholds help select 120 Hz replays for review. JSON and CSV are
written before exit.
"""

import argparse
import csv
import json
import math
from pathlib import Path
import statistics

if __package__:
    from . import anatomy_review as rig
else:
    import anatomy_review as rig


CORE = tuple(f"RUN-{i:02d}" for i in range(1, 7))
RUNS = CORE + ("RUN-07", "RUN-08", "RUN-09")
GROUPS = ("RUN-", "REC-", "BLK-")
SUPPORT_MM = 2.5
RUN_LIMITS = dict(centre_dv_mps=1.2, ankle_dv_mps=6., launch_knee_delta_deg=8., landing_flex_deg=15.,
                  knee_deg=170., turn_offset_mm=160., gravity_error=2., horizontal=2.)
# AthleteUniform.ShoeSections in mm, from heel to toe. Each section has
# a longitudinal position, half-width and underside height.
SECTIONS = ((-88, 7, 14), (-84, 31, 5), (-64, 54, 1), (-39, 61, 0), (6, 62, 0),
            (46, 59, 8), (74, 61, 4), (106, 67, 0), (135, 68, 0), (161, 60, 4),
            (183, 43, 11), (196, 19, 18), (198, 1, 24))


def sole_edge(side):
    """Rebuild the two rings used by AthleteUniform.SoleHeight."""
    for i in range(64):
        angle = i*math.tau/64
        z = 55+144*math.sin(angle)
        j = next((k for k in range(1, len(SECTIONS)) if SECTIONS[k][0] >= z), len(SECTIONS)-1)
        z0, w0, h0 = SECTIONS[j-1]
        z1, w1, h1 = SECTIONS[j]
        t = max(0., min(1., (z-z0)/(z1-z0)))
        c = math.cos(angle)
        width = min(w0+(w1-w0)*t+4, 141*abs(c))
        base = h0+(h1-h0)*t
        for scale, lift in ((.915, 0), (1, 9)):
            x = -.15*side*max(0, z-98)+math.copysign(scale*width, c)
            yield (x*.001, (base+lift)*.001, z*.001)


SOLES = {s: tuple(sole_edge(i*2-1)) for i, s in enumerate("LR")}


def shoe(side, pose, previous):
    key = side+"shoe"
    p, q = pose
    up = rig.rotate(rig.inverse(q[key]), rig.UP)
    point = min(SOLES[side], key=lambda u: rig.dot(u, up))
    here = rig.add(p[key], rig.rotate(q[key], point))
    slip = None
    if previous and 1000*here[1] <= SUPPORT_MM:
        a, b = previous
        then = rig.add(a[key], rig.rotate(b[key], point))
        if 1000*then[1] <= SUPPORT_MM:
            slip = 1000*math.hypot(here[0]-then[0], here[2]-then[2])
    return 1000*here[1], slip


def sample(row, pose, previous):
    p, q = pose
    state = row["state"]
    centre = rig.centre(p)
    # Match AthleteView.BodyCentre's wrist mass. The general anatomy tool
    # assigns a small fraction to the visible palm for other diagnostics.
    for s in "LR":
        centre = rig.add(centre, rig.mul(rig.sub(p[s+"hand"], p[s+"palm"]), .003))
    axis = rig.rotate(q["hip"], rig.FORWARD)
    motion = state["movement"]
    out = dict(tick=row["tick"], clock=state["clock"], speed=math.hypot(motion["x"], motion["z"]),
               motor_x=motion["x"], motor_y=motion["y"], motor_z=motion["z"],
               forward_x=axis[0], forward_z=axis[2],
               grounded=state["grounded"], charging=state["charging"],
               x=centre[0], y=centre[1], z=centre[2],
               knee=rig.dot(axis, rig.sub(p["Lshin"], p["Rshin"])),
               wrist=rig.dot(axis, rig.sub(p["Rhand"], p["Lhand"])),
               shoulder=rig.dot(axis, rig.sub(p["Rupper"], p["Lupper"])))
    for s in "LR":
        out[s+"sole_mm"], out[s+"slip_mm"] = shoe(s, pose, previous)
        sole = rig.add(p[s+"shoe"], rig.rotate(q[s+"shoe"], (0., 0., .055)))
        out[s+"offset_mm"] = 1000*math.hypot(centre[0]-sole[0], centre[2]-sole[2])
        hip, knee, ankle = (p[s+k] for k in ("thigh", "shin", "ankle"))
        out[s+"knee_deg"] = rig.angle(rig.sub(hip, knee), rig.sub(ankle, knee))
        for axis, value in zip("xyz", ankle):
            out[s+"ankle_"+axis] = value
        out[s+"wrist_hip_mm"] = 1000*(p[s+"hand"][1]-hip[1])
    shifts = [out[s+"slip_mm"] for s in "LR" if out[s+"slip_mm"] is not None]
    out["support_mm"] = min(shifts, default=None)
    out["plant"] = "".join(s for s in "LR" if out[s+"sole_mm"] <= SUPPORT_MM) or "none"
    return out


def accelerations(rows, hz):
    # A centred, equally spaced grid makes (t² - mean(t²)) orthogonal to
    # both constant and linear terms. Only one coefficient needs solving.
    x2 = [(i-.5*(len(rows)-1))**2 for i in range(len(rows))]
    avg = statistics.fmean(x2)
    weights = [x-avg for x in x2]
    factor = 2*hz*hz/sum(w*w for w in weights)
    return [factor*math.fsum(w*r[k] for r, w in zip(rows, weights)) for k in "xyz"]


def flights(samples, hz):
    span = []
    for r in samples+[None]:
        if (r and r["grounded"] and not r["charging"] and
                min(r["Lsole_mm"], r["Rsole_mm"]) > 4):
            span.append(r)
            continue
        if 5 <= len(span) <= 27:
            x, y, z = accelerations(span, hz)
            yield dict(start=span[0]["tick"], end=span[-1]["tick"], ax=x, ay=y, az=z,
                       gravity_error=abs(y+9.81), horizontal=math.hypot(x, z))
        span.clear()


def correlation(rows, name):
    if len(rows) < 5:
        return None

    def centred(key):
        mean = statistics.fmean(r[key] for r in rows)
        return [r[key]-mean for r in rows]

    x, y = centred("knee"), centred(name)
    amplitude = math.sqrt(sum(a*a for a in x)*sum(b*b for b in y))
    if amplitude > 1e-7:
        return sum(a*b for a, b in zip(x, y))/amplitude
    return None


def aggregate(spans):
    report = dict(count=len(spans))
    for key in ("gravity_error", "horizontal"):
        if spans:
            values = [s[key] for s in spans]
            report[key+"_median"] = statistics.median(values)
            report[key+"_max"] = max(values)
    return report


def continuity(rows, hz):
    """Track independent velocity steps at both ankles and the mass centre."""
    peaks = {}

    def record(key, value, tick):
        if key not in peaks or value > peaks[key]["value"]:
            peaks[key] = dict(value=value, tick=tick)

    for i, row in enumerate(rows):
        tick = row["tick"]
        for side in "LR":
            record(side+"knee_deg", row[side+"knee_deg"], tick)
        if i < 2:
            continue
        b, a = rows[i-1], rows[i-2]

        def change(k):
            return row[k]-2*b[k]+a[k]

        for name, prefix in (("centre", ""), ("Lankle", "Lankle_"), ("Rankle", "Rankle_")):
            record(name+"_dv_mps", hz*math.sqrt(sum(change(prefix+k)**2 for k in "xyz")), tick)
        if b["grounded"] and not row["grounded"] and row["motor_y"] > 0:
            for side in "LR":
                record(side+"launch_knee_delta_deg", abs(change(side+"knee_deg")), tick)
        if not a["grounded"] and b["grounded"] and row["grounded"]:
            for side in "LR":
                k = side+"knee_deg"
                record(side+"landing_flex_deg", max(0., b[k]-row[k]), tick)
    return peaks


def run_suites(reports, slip):
    """Compare complete run suites without pooling different builds or inputs."""
    groups = {}
    for r in reports:
        source = Path(r["source"])
        parts = source.name.split(".", 1)[0].split("-", 3)
        timing = parts[3] if len(parts) == 4 else "normal"
        key = str(source.parent), r["mode"], timing, r["build_id"]
        groups.setdefault(key, []).append(r)
    for (directory, mode, timing, build), trials in groups.items():
        missing = sorted(set(RUNS)-{r["drill"] for r in trials})
        flags = ["missing "+k for k in missing]
        peaks = {}

        def compare(name, value, tick, side=""):
            if value is None or (name in peaks and value <= peaks[name]["value"]):
                return
            peaks[name] = dict(value=value, tick=tick, drill=r["drill"], side=side)

        for r in trials:
            if r["drill"] in CORE and (r["opposite_wrist"] is None or r["opposite_wrist"] <= 0):
                flags.append(r["drill"]+" missing or reversed arm swing")
            if r["drill"] == "RUN-07":
                turn = r["turn"]
                if turn["rise_mm"] < 20:
                    flags.append("RUN-07 body centre moves under 20 mm vertically")
                for side, peak in turn["support"].items():
                    if peak:
                        compare("turn_offset_mm", peak["offset_mm"], peak["tick"], side)
                    else:
                        flags.append("RUN-07 no transfer to "+side)
            if r["drill"] in ("RUN-08", "RUN-09") and not (r["plants"] and r["landings"]):
                flags.append(r["drill"]+" missing jump or landing")
            for side, foot in r["feet"].items():
                compare("slip_mm", foot["peak_mm"], foot["peak_tick"], side)
            for key, peak in r["continuity"].items():
                side = key[0] if key[0] in "LR" else ""
                compare(key[len(side):], peak["value"], peak["tick"], side)
            for span in r["flights"]:
                for key in ("gravity_error", "horizontal"):
                    compare(key, span[key], span["start"])
        limits = dict(RUN_LIMITS, slip_mm=slip)
        for key, p in peaks.items():
            if p["value"] > limits[key]:
                where = (p["drill"]+" "+p["side"]).strip()
                flags.append(f"{where} t{p['tick']} {key} {p['value']:.3f} > {limits[key]:.3f}")
        yield dict(directory=directory, mode=mode, timing=timing, build_id=build,
                   trials=len(trials), ticks=sum(r["end"]-r["start"]+1 for r in trials),
                   flights=sum(r["count"] for r in trials), limits=limits, peaks=peaks, flags=flags)


def turn_balance(rows):
    support = {}
    for side, free in (("L", "R"), ("R", "L")):
        loading = [r for r in rows if r[side+"sole_mm"] <= SUPPORT_MM and r[free+"sole_mm"] >= 20]
        support[side] = None
        if loading:
            peak = max(loading, key=lambda r: r[side+"offset_mm"])
            support[side] = dict(ticks=len(loading), tick=peak["tick"], offset_mm=peak[side+"offset_mm"])
    height = [r["y"] for r in rows]
    return dict(rise_mm=1000*(max(height)-min(height)), support=support)


def shoe_trace(rows, side, hz, threshold):
    """Keep one foot's support history, even when the other stays planted."""
    key = side+"slip_mm"
    contacts = [r for r in rows if r[key] is not None]
    peak = max(contacts, key=lambda r: r[key], default=None)
    events = []
    for row in contacts:
        mm, tick = row[key], row["tick"]
        if mm < threshold:
            continue
        if not events or events[-1]["end"]+1 != tick:
            events.append(dict(start=tick, end=tick, peak_tick=tick, peak_mm=mm, total_mm=0.))
        event = events[-1]
        event["end"] = tick
        event["total_mm"] += mm
        event["duration_ms"] = (tick-event["start"]+1)*1000/hz
        if mm > event["peak_mm"]:
            event.update(peak_tick=tick, peak_mm=mm)
    return dict(support_ticks=len(contacts), total_mm=math.fsum(r[key] for r in contacts),
                peak_mm=peak[key] if peak else None, peak_tick=peak["tick"] if peak else None,
                slides=events)


def plants(rows, hz):
    """Group the actual contact spans ending at each motor takeoff."""
    start = 1
    for i, airborne in enumerate(rows):
        if airborne["grounded"]:
            continue
        first = max(start, i-round(.30*hz))
        start = i+2
        if first >= i or airborne["motor_y"] <= 0:
            continue
        x, z = [statistics.fmean(r[k] for r in rows[first:i]) for k in ("motor_x", "motor_z")]
        source = "approach"
        if math.hypot(x, z) < .1:
            source = "pelvis"
            x, z = rows[i-1]["forward_x"], rows[i-1]["forward_z"]
        length = max(1e-9, math.hypot(x, z))
        x, z = x/length, z/length

        def at(t):
            return x*rows[t]["x"]+z*rows[t]["z"]

        def speed(t):
            return hz*(at(t)-at(t-1))

        segments = []
        t = first
        while t < i:
            end = t
            while end+1 < i and rows[end+1]["plant"] == rows[t]["plant"]:
                end += 1
            centre = (t-1+end)/2
            points = range(t-1, end+1)
            fit = hz*math.fsum((k-centre)*at(k) for k in points)/sum((k-centre)**2 for k in points)
            def peak(key):
                return max((r[key] for r in rows[t:end+1] if r[key] is not None), default=None)

            segments.append(dict(foot=rows[t]["plant"], start=rows[t]["tick"], end=rows[end]["tick"],
                                 start_ms=1000*(t-i)/hz, duration_ms=1000*(end+1-t)/hz,
                                 first_mps=speed(t), last_mps=speed(end), fit_mps=fit,
                                 peak_support_mm=peak("support_mm"),
                                 peak_L_mm=peak("Lslip_mm"), peak_R_mm=peak("Rslip_mm")))
            t = end+1
        pose_keys = ("tick", "plant", "Lknee_deg", "Rknee_deg", "Lwrist_hip_mm", "Rwrist_hip_mm")
        takeoff_pose = [{k: r[k] for k in pose_keys} for r in rows[i-1:i+1]]
        yield dict(takeoff=airborne["tick"], axis_source=source, forward=[x, z], pose=takeoff_pose,
                   airborne_mps=speed(i), segments=segments)


def summary(samples, hz, threshold=2.5):
    running = [r for r in samples if r["grounded"] and not r["charging"] and r["speed"] >= 1]
    planted = [r for r in samples if r["support_mm"] is not None]
    top = max(planted, key=lambda r: r["support_mm"], default=None)
    spans = list(flights(samples, hz))
    return dict(start=samples[0]["tick"], end=samples[-1]["tick"], run_ticks=len(running),
                opposite_wrist=correlation(running, "wrist"), opposite_shoulder=correlation(running, "shoulder"),
                support_ticks=len(planted), support_total_mm=sum(r["support_mm"] for r in planted),
                support_peak_mm=top["support_mm"] if top else None, support_tick=top["tick"] if top else None,
                slip_threshold_mm=threshold, feet={s: shoe_trace(samples, s, hz, threshold) for s in "LR"},
                continuity=continuity(samples, hz),
                landings=[b["tick"] for a, b in zip(samples, samples[1:]) if not a["grounded"] and b["grounded"]],
                flights=spans, plants=list(plants(samples, hz)), **aggregate(spans))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", type=Path, nargs="+", help="Feedback JSON, raw .jsonl.gz or directory")
    parser.add_argument("--drill", action="append", help="Keep this ID, including RUN cuts. May be repeated")
    parser.add_argument("--ticks", type=rig.tick_range, default=(0, 1439), help="Inclusive START:END ticks")
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--core", action="store_true", help="Only RUN-01 to RUN-06")
    group.add_argument("--runs", action="store_true", help="Review RUN-01 to RUN-09 by build, mode and timing")
    group.add_argument("--all", action="store_true", help="In directories include drills outside RUN, REC and BLK")
    parser.add_argument("--strict", action="store_true", help="With --runs, exit 1 for regression flags")
    parser.add_argument("--csv", type=Path, help="Per-tick kinematics and support")
    parser.add_argument("--json", type=Path, help="Intervals, metrics and source IDs")
    parser.add_argument("--plants", action="store_true",
                        help="Show support and speed before each jump, including serves and attacks")
    parser.add_argument("--slides", action="store_true",
                        help="Show independent sole motion and sliding intervals for each foot")
    parser.add_argument("--slip", type=float, default=2.5,
                        help="Minimum per-tick horizontal travel for a slide in mm (default 2.5)")
    args = parser.parse_args()
    if args.strict and not args.runs:
        parser.error("--strict requires --runs")
    if args.runs and (args.drill or args.ticks != (0, 1439)):
        parser.error("--runs checks complete trials, omit --drill and --ticks")
    if not math.isfinite(args.slip) or args.slip < 0:
        parser.error("--slip must be a finite, nonnegative distance")
    paths = list(rig.inputs(args.paths))
    if args.runs:
        roots = [p.resolve() for p in paths if p.name[:6] in RUNS]
        for p in args.paths:
            if p.is_dir() and not any(p.resolve() in r.parents for r in roots):
                parser.error(f"No RUN cuts in {p}")
    protected = set()
    for path in paths:
        note = path if path.suffix.lower() == ".json" else path.with_suffix("").with_suffix(".json")
        protected.update((path.resolve(), note.resolve(), note.with_suffix(".jsonl.gz").resolve()))
    outputs = [p.resolve() for p in (args.csv, args.json) if p]
    if len(set(outputs)) != len(outputs) or protected.intersection(outputs):
        parser.error("Output files must be distinct from each other and from the inputs")
    start, stop = args.ticks
    reports, table = [], []
    try:
        for path in paths:
            if args.core and path.name[:6] not in CORE:
                continue
            if args.runs and path.name[:6] not in RUNS:
                continue
            header, rows, report = rig.read_take(path)
            key = path.name[:6] if path.name.startswith("RUN-") else report["drill"]
            if args.drill and key not in args.drill:
                continue
            if not (path in args.paths or args.all or args.drill or args.plants or args.slides or key.startswith(GROUPS)):
                continue
            rig.validate(header, rows)
            if start >= len(rows):
                continue
            if (args.plants and not args.all and not args.drill and not args.runs and path not in args.paths
                    and not any(not r["state"]["grounded"] for r in rows[start:stop+1])):
                continue
            skeleton = rig.Rig(header)
            previous = skeleton.project(rows[start-1]) if start else None
            data = []
            for row in rows[start:stop+1]:
                pose = skeleton.project(row)
                data.append(sample(row, pose, previous))
                previous = pose
            meta = dict(source=str(path), drill=key, mode=report.get("mode"), number=report.get("number"),
                        build_id=report.get("buildId"),
                        source_commit=report.get("sourceCommit"), hz=header["hz"])
            if args.csv:
                table.extend(dict(meta, **r) for r in data)
            s = summary(data, header["hz"], args.slip)
            if key == "RUN-07":
                s["turn"] = turn_balance(data)
            reports.append(dict(meta, **s))
            arm = f"{s['opposite_wrist']:.3f}" if s["opposite_wrist"] is not None else "-"
            support = f"{s['support_peak_mm']:.2f} mm" if s["support_ticks"] else "-"
            print(f"{path.name} t{s['start']}-{s['end']} flights {s['count']} "
                  f"opposite wrist r {arm} peak support motion {support}")
            if args.slides:
                for side, foot in s["feet"].items():
                    if not foot["support_ticks"]:
                        print(f"  {side} no shared contact")
                        continue
                    print(f"  {side} " + "{support_ticks} support steps, peak {peak_mm:.2f} mm "
                          "at t{peak_tick}, total {total_mm:.2f} mm".format(**foot))
                    for slide in foot["slides"]:
                        print(f"    {side} " + "slide t{start}-{end} ({duration_ms:.1f} ms), peak "
                              "{peak_mm:.2f} mm at t{peak_tick}, total {total_mm:.2f} mm".format(**slide))
            if args.plants:
                for jump in s["plants"]:
                    print("  Takeoff t{takeoff} along {axis_source}, first airborne {airborne_mps:.2f} m/s"
                          .format(**jump))
                    for pose in jump["pose"]:
                        print("  t{tick} support {plant}, knees L/R {Lknee_deg:.1f}/{Rknee_deg:.1f} deg, "
                              "wrists above hips L/R {Lwrist_hip_mm:.0f}/{Rwrist_hip_mm:.0f} mm".format(**pose))
                    for part in jump["segments"]:
                        peaks = [part["peak_"+s+"_mm"] for s in "LR"]
                        support = "/".join(f"{mm:.2f}" if mm is not None else "-" for mm in peaks)
                        print("  {start_ms:6.1f} ms for {duration_ms:5.1f} ms  {foot:4s}  "
                              "{first_mps:5.2f} to {last_mps:5.2f} m/s, fit {fit_mps:5.2f}, "
                              "peak L/R {peak} mm".format(peak=support, **part))

        if not reports:
            parser.error("No matching trials or ticks")
        combined = aggregate([f for r in reports for f in r["flights"]])
        if args.runs:
            combined["runs"] = list(run_suites(reports, args.slip))
            for suite in combined["runs"]:
                print("{directory}  {mode} {timing}  {trials} trials, {ticks} ticks, {flights} flights".format(**suite))
                print("  " + "  ".join(f"{k} {p['value']:.3f}" for k, p in suite["peaks"].items()))
                for flag in suite["flags"]:
                    print("  REVIEW "+flag)
        if args.csv:
            path = args.csv
            with path.open("w", encoding="utf-8-sig", newline="") as stream:
                writer = csv.DictWriter(stream, fieldnames=list(table[0]))
                writer.writeheader()
                writer.writerows(table)
        if args.json:
            path = args.json
            path.write_text(json.dumps(dict(summary=combined, trials=reports),
                                       ensure_ascii=False, indent=2, allow_nan=False)+"\n", encoding="utf-8")
        if combined["count"]:
            print("{count} short flights, median absolute gravity error {gravity_error_median:.3f} m/s^2, "
                  "median horizontal acceleration {horizontal_median:.3f} m/s^2".format(**combined))
        if args.strict and any(s["flags"] for s in combined["runs"]):
            raise SystemExit(1)
    except (OSError, EOFError, ValueError, KeyError, IndexError, TypeError, csv.Error) as exc:
        parser.error(f"Cannot review {path}: {exc}")


if __name__ == "__main__":
    main()
