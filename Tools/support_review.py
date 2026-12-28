"""Independent floor-support and inertia audit of Project Volley 120 Hz world poses.

Run from ProjectVolley with python -B Tools/support_review.py path/to/motion --json audit.json
The path may also be a tracks directory, a trial or a directory directly above motion.
No game code or trajectory is modified. Only --json and --csv are written on request.
Requires NumPy and the project's existing Tools/anatomy_review.py and Tools/stride_review.py.
Measures real shoe mesh edges and mass-weighted body. Limb-ground clearances are conservative
landmark proxies, not contact forces. Strict mode checks known faults in the standard save trials.
Times use absolute 120 Hz ticks, including pre-feed frames. Never use header.grounded as support.
"""
import argparse, csv, json, math, sys
from pathlib import Path
import numpy as np

sys.dont_write_bytecode = True
HZ = 120.0
G = 9.81
DIVES = ("DEF-002-L", "DEF-002-R", "DEF-005", "DEF-008", "DEF-009", "DEF-010")
EXTRAS = ("REC-007-L", "REC-007-R", "REC-003-L", "REC-003-R")
SIDES = ("L", "R")


def intervals(mask, minimum=1):
    """Inclusive first and last point of each contiguous True run."""
    limits = np.flatnonzero(np.diff(np.r_[False, mask, False])).reshape(-1, 2)
    return [(int(a), int(b - 1)) for a, b in limits if b - a >= minimum]


def body(path):
    h, rows, t = ar.read_take(path)
    ar.validate(h, rows)
    rig = ar.Rig(h)
    prev = None
    com, soles, slip, knees, hands, other, shoe, center, press = ([] for _ in range(9))
    for i, row in enumerate(rows):
        pose = rig.project(row)
        p, q = pose
        com.append(ar.centre(p))
        pair = [sr.shoe(s, pose, prev) for s in SIDES]
        soles.append([r[0] for r in pair])
        slip.append([r[1] if r[1] is not None else 0.0 for r in pair])
        shoe.append([p[s + "shoe"] for s in SIDES])
        center.append([ar.add(p[s + "shoe"], ar.rotate(q[s + "shoe"], (0.0, 0.0, 0.055))) for s in SIDES])
        knees.append(min(p[s + "shin"][1] for s in SIDES) * 1000)
        hands.append(min(p[s + "palm"][1] for s in SIDES) * 1000)
        # Conservative exclusion of plausible contact by anything except a shoe.
        # Below these proxy clearances, do not claim free flight.
        other.append(
            min(
                knees[-1] - 115,
                hands[-1] - 65,
                min(p[n][1] for n in p if n.endswith("Tip")) * 1000 - 25,
                min(p[s + n][1] for s in SIDES for n in ("hand", "fore")) * 1000 - 83,
                min(p[s + "upper"][1] for s in SIDES) * 1000 - 145,
                p["head"][1] * 1000 - 185,
                p["hip"][1] * 1000 - 175,
            )
        )
        if row["state"].get("input", {}).get("Pass"):
            press.append(i)
        prev = pose
    return h, t, press, tuple(np.asarray(x) for x in (com, soles, slip, knees, hands, other, shoe, center))


def horizontal(a):
    return np.linalg.norm(a[..., [0, 2]], axis=-1)


def num(x, dec=3):
    return round(float(x), dec)


def vec(a):
    return [num(x) for x in a]


def peak_acc(v, a, b, w=12, vertical=False):
    a, b = max(1, int(a)), min(len(v) - 2, int(b))
    if b - a < w:
        return None
    acc = (v[a + w : b + 1] - v[a : b - w + 1]) * (HZ / w)
    i = int(np.argmin(acc[:, 1]) if vertical else np.argmax(horizontal(acc)))
    j = a + i
    return dict(
        span=[j, j + w],
        horizontal_mps2=num(horizontal(acc[i])),
        vertical_mps2=num(acc[i][1]),
        v0_mps=vec(v[j]),
        v1_mps=vec(v[j + w]),
    )


def ballistic(p, v, soles, knees, hands, air):
    out = []
    for a, b in intervals(air, 9):
        r = slice(a, b + 1)
        t = np.arange(b - a + 1, dtype=float) / HZ
        fit = np.polyfit(t, p[r], 2)
        accel = 2 * fit[0]
        predicted = np.column_stack([np.polyval(fit[:, i], t) for i in range(3)])
        # Motion relative to a ballistic arc that starts with the measured COM speed.
        discrepancy = p[b] - p[a] - v[a] * t[-1] + np.array([0.0, 0.5 * G * t[-1] ** 2, 0.0])
        out.append(
            dict(
                span=[a, b],
                duration_ms=num(t[-1] * 1000, 1),
                shoe_min_mm=vec(np.min(soles[r], axis=0)),
                knee_min_mm=num(np.min(knees[r]), 1),
                palm_min_mm=num(np.min(hands[r]), 1),
                accel_mps2=vec(accel),
                gravity_error_mps2=num(accel[1] + G),
                vertical_fit_rms_mm=num(1000 * np.sqrt(np.mean((p[r, 1] - predicted[:, 1]) ** 2)), 2),
                v0_mps=vec(v[a]),
                v1_mps=vec(v[b]),
                end_dy_vs_gravity_mm=num(discrepancy[1] * 1000, 1),
            )
        )
    return out


def rise(p, v, soles, slip, other, shoe, center, hit):
    # Final ascent out of a low posture, independent of the current save clip's internal timing.
    wet = np.flatnonzero((np.arange(len(p)) >= hit) & (p[:, 1] < 0.42))
    if not len(wet):
        return {}
    a = int(wet[-1])
    low = np.flatnonzero((np.arange(len(p)) >= a) & (p[:, 1] >= 0.50))
    if not len(low):
        return {}
    a = int(low[0])
    high = np.flatnonzero((np.arange(len(p)) >= a) & (p[:, 1] >= 0.94))
    b = int(high[0]) if len(high) else min(len(p) - 1, a + 120)
    end = min(b + 18, len(p) - 1)
    idx = np.arange(len(p))
    planted = soles <= 2.5
    single = (np.sum(planted, axis=1) == 1) & (other > 0) & (idx >= a) & (idx <= b)
    episodes = []
    for side, s in enumerate(SIDES):
        for i, j in intervals(single & planted[:, side], 6):
            r = slice(i, j + 1)
            lateral = center[r, side, 0] - p[r, 0]
            # Report offset to shoe centre, not the edge of the support polygon.
            episodes.append(
                dict(
                    side=s,
                    span=[i, j],
                    duration_ms=num(1000 * (j - i) / HZ, 1),
                    min_abs_lateral_offset_mm=num(1000 * np.min(abs(lateral)), 1),
                    mean_lateral_offset_mm=num(1000 * np.mean(lateral), 1),
                    com_dy_mm=num(1000 * (p[j, 1] - p[i, 1]), 1),
                    com_lateral_range_mm=num(1000 * np.ptp(p[r, 0]), 1),
                    planted_slip_mm=num(np.sum(slip[i + 1 : j + 1, side]), 1),
                    max_other_sole_gap_mm=num(np.max(soles[r, 1 - side]), 1),
                )
            )
    return dict(
        span=[a, b],
        rise_complete=bool(len(high)),
        speed_peak_mps=num(np.max(v[a : end + 1, 1])),
        slip_mm=vec(np.sum(slip[a + 1 : end + 1], axis=0)),
        single_support=episodes,
        braking_100ms=peak_acc(v, a, end, 12, True),
    )


def slide(soles, slip, end):
    out = {}
    for side, s in enumerate(SIDES):
        options = []
        for i, j in intervals(soles[: end + 1, side] <= 2.5, 2):
            a = slip[i + 1 : j + 1, side]
            options.append(
                dict(
                    span=[i, j],
                    travel_mm=num(a.sum(), 1),
                    peak_mm_per_tick=num(max(a), 2),
                    peak_tick=int(i + 1 + np.argmax(a)),
                )
            )
        if options:
            out[s] = max(options, key=lambda e: e["travel_mm"])
    return out


def audit(path, fields):
    h, t, press, arrays = body(path)
    p, soles, slip, knees, hands, other, shoe, center = arrays
    v = HZ * np.gradient(p, axis=0)
    hit = int(h["contact"] if h["contact"] >= 0 else h["landing"])
    key = t["drill"]
    if hit < 0:
        hit = len(p) - 1
    if press:
        click = next((i for i in reversed(press) if i <= hit), press[0])
    else:
        click = max(1, hit - 60)
    start = max(1, click - 1)
    idx = np.arange(len(p))
    air = (np.min(soles, axis=1) > 4.0) & (other > 0) & (idx > start) & (idx < hit)
    info = dict(
        file=path.name,
        key=key,
        build=t.get("build", ""),
        code=t.get("codeSha256", ""),
        presses=press,
        event="contact" if h["contact"] >= 0 else "floor",
        tick=hit,
        pre_contact_slide=slide(soles, slip, hit),
    )
    if key.startswith("REC-"):
        speed = horizontal(np.diff(shoe, axis=0)) * HZ
        i, side = np.unravel_index(np.argmax(speed[:hit]), speed[:hit].shape)
        info.update(
            peak_shoe_horizontal_mps=num(speed[i, side]),
            peak_shoe_tick=int(i + 1),
            peak_shoe_side=SIDES[side],
            peak_horizontal_accel_50ms=peak_acc(v, 1, hit, 6),
        )
        end = min(i + 6, hit)
        info.update(
            at_swing_shoe_spread_mm=[
                num(1000 * abs(shoe[j, 1, 0] - shoe[j, 0, 0])) for j in (max(i - 7, 0), i + 1, end)
            ],
            horizontal_speed_before_plant=[num(horizontal(v[j])) for j in (i, end)],
            forward_shoe_height_mm=[num(soles[j, side]) for j in (i, end)],
        )
    else:
        b = min(start + 30, hit)
        take = soles[start : b + 1]
        rise_data = rise(p, v, soles, slip, other, shoe, center, hit)
        follow_end = min(hit + 27, len(p) - 1)
        after_speed = horizontal(v[hit : follow_end + 1])
        info.update(
            start=start,
            xz_distance_m=num(horizontal(p[hit] - p[start])),
            click_to_event_ms=num((hit - start) * 1000 / HZ, 1),
            v_start_mps=vec(v[start]),
            launch_100ms=peak_acc(v, start - 3, b, 12),
            launch_50ms=peak_acc(v, start - 3, b, 6),
            lowering_100ms=peak_acc(v, start, b + 6, 12, True),
            shoe_liftoff=[
                next((int(j + start) for j, x in enumerate(take[:, i]) if x > 4.0), None) for i in range(2)
            ],
            shoe_max_gap_initial_mm=vec(np.max(take[:14], axis=0)),
            flights=ballistic(p, v, soles, knees, hands, air),
            follow_speed_mps=[num(after_speed[0]), num(max(after_speed)), num(after_speed[-1])],
            follow_peak_tick=int(hit + np.argmax(after_speed)),
            recovery=rise_data,
            ground_transfer=peak_acc(v, hit + 4, hit + 92, 6, True),
        )
        if key.startswith("DEF-002"):
            transfer = v[hit + 6 : hit + 43, 0] * (-1 if key.endswith("L") else 1)
            if len(transfer) > 1:
                info["shoulder_accel_mps2"] = num(max(np.diff(transfer)) * HZ)
    if fields is not None:
        for i in range(len(p)):
            fields.writerow(
                [
                    key,
                    i,
                    *vec(p[i]),
                    *vec(v[i]),
                    *vec(soles[i]),
                    *vec(slip[i]),
                    num(knees[i]),
                    num(hands[i]),
                    num(other[i]),
                    int(air[i]),
                    int(i in press),
                    int(i == hit),
                ]
            )
    return info


def show(r):
    print(r["key"], "t", r["tick"], r["event"], "build", r["build"], r["code"][:8])
    if "launch_100ms" not in r:
        print(
            "  shoe max",
            r["peak_shoe_horizontal_mps"],
            "m/s t",
            r["peak_shoe_tick"],
            "longest planted travel mm",
            *[str(k) + " " + str(v["travel_mm"]) for k, v in r["pre_contact_slide"].items()],
        )
        return
    f = r["launch_100ms"]
    if f:
        print(
            "  push100",
            f["span"],
            "a horizontal/y",
            f["horizontal_mps2"],
            f["vertical_mps2"],
            "liftoff LR",
            r["shoe_liftoff"],
            "reach",
            r["xz_distance_m"],
            "m",
        )
    for m in r["flights"]:
        print(
            "  air",
            m["span"],
            "a",
            m["accel_mps2"],
            "min soles",
            m["shoe_min_mm"],
            "dy vs g",
            m["end_dy_vs_gravity_mm"],
            "mm",
        )
    u = r["recovery"]
    if u:
        br = u["braking_100ms"] or {}
        print("  up", u["span"], "slip LR mm", u["slip_mm"], "brake100", br.get("vertical_mps2"))
        for m in u["single_support"]:
            print(
                "  one foot",
                m["side"],
                m["span"],
                "mean lateral offset",
                m["mean_lateral_offset_mm"],
                "rise",
                m["com_dy_mm"],
                "lateral range",
                m["com_lateral_range_mm"],
                "mm",
            )


def main():
    global ar, sr
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("path", type=Path)
    ap.add_argument("--tools", type=Path, default=Path(__file__).resolve().parent)
    ap.add_argument("--extras", action="store_true", help="Also include REC-003 and REC-007")
    ap.add_argument("--drill", action="append", help="Restrict to this cut, may be repeated")
    ap.add_argument("--json", type=Path)
    ap.add_argument("--csv", type=Path)
    ap.add_argument("--strict", action="store_true", help="Fail if a standard save regresses.")
    args = ap.parse_args()
    if not (args.tools / "anatomy_review.py").is_file():
        ap.error("Pass --tools path/to/ProjectVolley/Tools")
    sys.path.insert(0, str(args.tools.resolve()))
    import anatomy_review as ar, stride_review as sr

    d = args.path
    if d.is_file():
        files = [d]
    else:
        for sub in ("motion", "tracks"):
            if (d / sub).is_dir():
                d = d / sub
        keys = args.drill or (DIVES + EXTRAS if args.extras else DIVES)
        files = [f for k in keys for f in sorted(d.glob(k + "-*.jsonl.gz"))]
        absent = [k for k in keys if not any(f.name.startswith(k + "-") for f in files)]
        if absent:
            print("Missing cuts", *absent, file=sys.stderr)
    if not files:
        ap.error("No supported trajectory files found.")
    result = []
    issues = []
    stream = args.csv.open("w", encoding="utf-8", newline="") if args.csv else None
    try:
        fields = csv.writer(stream) if stream else None
        if fields:
            fields.writerow(
                "key tick com_x com_y com_z vx vy vz Lsole_mm Rsole_mm Lslide_mm Rslide_mm knee_mm palm_mm nonshoe_margin_mm candidate_air pressed event".split()
            )
        for f in files:
            r = audit(f, fields)
            result.append(r)
            show(r)
            if not args.strict or "launch_100ms" not in r:
                continue
            # The reference scripts feed a known ball from rest or a short
            # running approach. Unscripted notes have arbitrary preambles.
            sample = f.name[len(r["key"]) + 1 :].split(".")[0].split("-")[0]
            if sample != "0":
                continue

            def check(label, value, lower, upper):
                if value is None or not lower <= value <= upper:
                    issues.append(f"{f.name} {label}: {value}, expected {lower}..{upper}")

            check("launch a_xz", (r["launch_100ms"] or {}).get("horizontal_mps2"), 0, 19.0)
            up = r["recovery"]
            if not up.get("rise_complete"):
                issues.append(f"{f.name} incomplete recovery")
            if up:
                check("support slip (mm)", max(up["slip_mm"]), 0, 6)
                check("recovery a_y", (up["braking_100ms"] or {}).get("vertical_mps2"), -10.6, 0)
            check("post-hit a_y", (r["ground_transfer"] or {}).get("vertical_mps2"), -12, 5)
            if r["key"].startswith("DEF-002"):
                check("extra sideways push after roll", r.get("shoulder_accel_mps2"), -20, 6)
            if r["key"] == "DEF-009" and not r["flights"]:
                issues.append(f"{f.name} no airborne phase")
            for flight in r["flights"]:
                check("measured gravity", flight["accel_mps2"][1], -10.65, -8.97)
                check(
                    "airborne horizontal acceleration", horizontal(np.array(flight["accel_mps2"])), 0, 1.0
                )
    finally:
        if stream:
            stream.close()
    if args.json:
        args.json.write_text(
            json.dumps(
                dict(hz=120, source=str(args.path), trials=result),
                indent=2,
                ensure_ascii=False,
                allow_nan=False,
            ),
            encoding="utf-8",
        )

    if issues:
        for issue in issues:
            print(issue, file=sys.stderr)
        raise SystemExit(1)


if __name__ == "__main__":
    main()
