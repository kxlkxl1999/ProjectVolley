"""Second-opinion tests for 120 Hz Unity trajectory captures. Requires NumPy.
Example: python -B forcecross.py path/to/motion/tracks --only RUN-04 SET-002
Coordinates are metres in court space, tick numbers start at 0.

Classifies two regression candidates separately from soft review hints. A gate
is relative to this procedural skeleton and its reference drills. It is *not*
a measurement of a real player's forces. A camera look or foot-root velocity
is never substituted for whole-body velocity.
"""
import argparse
import csv
import json
from pathlib import Path
import sys
import numpy as np

# Accept either the audit folder or Tools as the script's location.
for parent in Path(__file__).resolve().parents:
    if (parent / "Tools" / "anatomy_review.py").is_file():
        sys.path.insert(0, str(parent / "Tools"))
        break
from anatomy_review import read_take, validate, vec, rotate, Rig
from stride_review import SOLES


def norm(x):
    return np.linalg.norm(x, axis=-1)


def accel(x, k):
    return (np.roll(x, k, 0) + np.roll(x, -k, 0) - 2 * x) * (120 / k) ** 2


def vel(x, k=1):
    return (np.roll(x, -k, 0) - np.roll(x, k, 0)) * (60 / k)


def spans(mask):
    edges = np.flatnonzero(np.diff(np.r_[False, mask, False].astype(int)))
    return list(zip(edges[::2], edges[1::2]))


def load_file(path):
    h, rows, t = read_take(path)
    validate(h, rows)
    rig = Rig(h)
    p, q = zip(*(rig.project(row) for row in rows))
    keys = ["hip", "head"] + [
        s + b
        for s in "LR"
        for b in (
            "upper",
            "fore",
            "hand",
            "palm",
            "thigh",
            "shin",
            "ankle",
            "shoe",
            "thumbTip",
            "indexTip",
            "middleTip",
            "ringTip",
            "littleTip",
        )
    ]
    P = {key: np.asarray([x[key] for x in p]) for key in keys}
    P["movement"] = np.array([vec(row["state"]["movement"]) for row in rows])
    for key in ("grounded", "charging", "clock"):
        P[key] = np.array([row["state"][key] for row in rows])
    P["contact"] = h["contact"]
    P["report"] = t
    for s in "LR":
        k = s + "shoe"
        P[k + "R"] = np.array([[rotate(x[k], v) for v in np.eye(3)] for x in q]).transpose(0, 2, 1)
    return Trial(P)


class Trial:
    def __init__(self, P):
        self.p = P
        self.report = P["report"]
        self.contact = int(P["contact"])
        self.n = len(P["hip"])
        self.t = np.arange(self.n)
        gaps = []
        for s in "LR":
            # Y coordinate of the lowest transformed vertex in either sole ring.
            heights = P[s + "shoeR"][:, 1, :] @ np.array(SOLES[s]).T
            gaps.append(P[s + "shoe"][:, 1] + heights.min(axis=1))
        self.gap = np.minimum(*gaps)
        W = {"head": 0.08, "hip": 0.25}
        parts = []
        for s in "LR":
            W.update(
                {
                    s + b: w
                    for b, w in zip(
                        ("upper", "fore", "hand", "thigh", "shin", "ankle", "shoe"),
                        (0.139, 0.022, 0.014, 0.05, 0.0725, 0.03, 0.0075),
                    )
                }
            )
            for a, b, w in [
                ("upper", "fore", 0.028),
                ("fore", "hand", 0.016),
                ("thigh", "shin", 0.10),
                ("shin", "ankle", 0.045),
                ("ankle", "shoe", 0.015),
            ]:
                parts.append((P[s + a], P[s + b], w))
            parts.append((P["hip"], P[s + "upper"], 0.25))
        assert abs(sum(W.values()) - 1) < 1e-6
        C = self.C = sum(w * P[b] for b, w in W.items())
        # The game uses a point-mass estimate. Cross-check it by redistributing
        # each segment's two equal endpoint masses as a rod (I=mL²/4 -> mL²/12).
        # This leaves its COM and linear momentum identical.
        self.Hpt = sum(w * np.cross(P[b] - C, vel(P[b])) for b, w in W.items())
        self.H = self.Hpt - sum(w / 6 * np.cross(b - a, vel(b - a)) for a, b, w in parts)
        # Exclude possible hand, elbow, knee, shoulder, hip or head contact.
        points = [
            ("fore", 0.09),
            ("hand", 0.09),
            ("upper", 0.15),
            ("shin", 0.12),
            ("palm", 0.075),
            ("thigh", 0.17),
        ]
        self.other = np.min(
            [P[s + b][:, 1] - g for s in "LR" for b, g in points]
            + [P[b][:, 1] - 0.025 for b in P if b.endswith("Tip")]
            + [P["head"][:, 1] - 0.20, P["hip"][:, 1] - 0.18],
            axis=0,
        )
        self.bodyclear = self.other > 0.01
        self.air = self.bodyclear & (self.gap > 0.004)
        # Exclude separate passive impacts and the supported portion of a set.
        mask = np.ones(self.n, dtype=bool)
        if self.contact >= 0:
            mask[np.abs(self.t - self.contact) <= 4] = False
            for impact in (self.report.get("rebounds") or []) + (
                self.report.get("afterLandingRebounds") or []
            ):
                if "time" in impact:
                    mask[np.abs(P["clock"] - impact["time"]) < 0.045] = False
            release = self.report.get("releaseTime", 0.0)
            if self.report.get("supportPulses", 0) > 0 and release > P["clock"][self.contact]:
                mask[(self.t >= self.contact) & (P["clock"] < release + 0.035)] = False
        self.untouched = mask


def average(x, n):
    x = np.asarray(x)
    s = np.cumsum(np.pad(x, [(n + 1, n)] + [(0, 0)] * (x.ndim - 1), mode="edge"), axis=0)
    return (s[2 * n + 1 :] - s[: -2 * n - 1]) / (2 * n + 1)


def spin(r):
    j = r.contact
    spans0 = [(a, b) for a, b in spans(r.air) if a + 26 < j < b - 3 and b - a >= 50]
    if not spans0:
        return
    a, b = max(spans0, key=lambda x: x[1] - x[0])
    if j - a < 30:
        return
    # Limit the analysis to untouched flight. Five-sample centred mean consumes +/-3 ticks
    # including finite differences; end at j-4 to exclude the first ball contact completely.
    lo = a + 4
    hi = j - 3
    # Peak agreement must be contemporaneous and signed. A model may overestimate
    # spin when the hands shift, so use the weaker projection onto their common axis.
    u, v = average(r.H, 2)[lo:hi], average(r.Hpt, 2)[lo:hi]
    direction = (u + v) / np.maximum(norm(u + v)[:, None], 1.0e-12)
    x = np.minimum(np.sum(u * direction, axis=1), np.sum(v * direction, axis=1))
    # Compare the peak with earlier actual flight, not with a zero-momentum assumption.
    d0 = max(6, min(12, (j - a) // 3))
    ref_u, ref_v = np.mean(u[:d0], axis=0), np.mean(v[:d0], axis=0)
    z = np.minimum(np.sum((u - ref_u) * direction, axis=1), np.sum((v - ref_v) * direction, axis=1))
    # Confirm that the chest is turning with a net rotation before touch.
    # Integrate the pre-contact excess over up to 11 ticks around the peak.
    k = max(d0, len(x) - 21)
    if k >= len(x):
        return
    i = np.maximum(z[k:], 0).argmax() + k
    low = max(k, i - 5)
    high = min(len(x), i + 6)
    axis = direction[i]
    turn = (
        np.maximum(0, np.minimum((u[low:high] - ref_u) @ axis, (v[low:high] - ref_v) @ axis)).sum() / 120
    )
    shoulder = 0.5 * (r.p["Lupper"] + r.p["Rupper"]) - r.p["hip"]
    unit = shoulder / np.maximum(norm(shoulder)[:, None], 1e-8)
    before = unit[lo + low - 2]
    after = unit[min(lo + high + 1, j - 1)]
    inplane = np.degrees(np.arctan2(np.dot(np.cross(before, after), axis), np.dot(before, after)))
    return {
        "spin_t": lo + i,
        "spin_base": round(float(norm(ref_u)), 3),
        "spin_peak": round(float(x[i]), 3),
        "spin_delta": round(float(z[i]), 3),
        "spin_area": round(float(turn), 5),
        "spin_tilt": round(float(inplane), 1),
        "spin_axis": "xyz"[np.argmax(np.abs(axis))],
    }


def coast(r):
    valid = r.air & r.untouched
    best = None
    for a, b in spans(valid):
        if b - a < 12:
            continue
        # Gap to a free path with the same endpoints. Measure also the direction of
        # the residual around the maximum, excluding first/last three samples.
        c = r.C[a:b]
        n = len(c)
        u = np.arange(n) / (n - 1)
        f = c[0] + u[:, None] * (c[-1] - c[0])
        f[:, 1] += 4.905 * ((n - 1) / 120) ** 2 * u * (1 - u)
        dist = norm(c - f) * 1000
        k = np.argmax(dist[3:-3]) + 3
        d2 = accel(r.C, 4)[a + 4 : b - 4] + np.array([0, 9.81, 0])
        m = np.argmax(norm(d2))
        if not best or dist[k] > best["free_mm"]:
            best = {
                "free_a": a,
                "free_b": b - 1,
                "free_t": a + k,
                "free_mm": round(float(dist[k]), 2),
                "free_ax": round(float(norm(d2[m])), 2),
                "free_ax_t": a + 4 + m,
            }
    return best


def brake(r):
    # Use direction at onset of horizontal braking as a fixed reference.
    # Pass only clean input intervals with decreasing motor speed, on the
    # ground according to motor, outside arm-ball impact, and ample head clearance.
    p = r.p
    velocity = average(vel(r.C), 2)
    v = velocity[:, [0, 2]]
    vz = velocity[:, 1]
    x = p["movement"][:, [0, 2]]
    m = norm(x)
    dt = np.r_[0, np.diff(m)]
    mask = (dt < -0.025) & p["grounded"] & r.bodyclear
    mask[:6] = mask[-6:] = False
    best = None
    for a, b in spans(mask):
        if b - a < 13 or m[a - 1] < 2:
            continue
        if np.any(p["charging"][a:b]):
            continue
        axis = x[a - 1] / m[a - 1]
        c = x @ axis
        z = v @ axis
        if np.any(c[a:b] < -0.01):
            continue
        lo = max(a - 2, 3)
        hi = min(b + 4, r.n - 4)
        if r.contact >= lo - 7 and r.contact < b - 6:
            lo = r.contact + 7
        elif r.contact >= lo and r.contact < hi + 4:
            hi = r.contact - 4
        if hi - lo < 12:
            continue
        # Compare progression in court space with remaining movement from the controller.
        # Only report a reversal if motion actually turned back by a visible distance.
        delta = np.diff(r.C[:, [0, 2]], axis=0) @ axis
        d = z[lo:hi]
        t = int(d.argmin()) + lo
        back = max(0.0, -d.min())
        distance = 0
        for aa, bb in spans(delta[lo:hi] < 0):
            distance = max(distance, -1000 * sum(delta[aa + lo : bb + lo]))
        # A second acceleration while slowing (even if no actual reversal).
        bounce = d - np.minimum.accumulate(d)
        t1 = lo + int(bounce.argmax())
        t0 = lo + int(np.argmin(d[: t1 - lo + 1]))
        dec = accel(r.C, 6)[:, [0, 2]] @ axis
        # A centred six-tick stencil may not wrap at a short capture boundary.
        dlo = max(lo, 6)
        dhi = min(hi, r.n - 6)
        if dhi <= dlo:
            continue
        t2 = dlo + np.argmin(dec[dlo:dhi])
        # Compute the shear impulse excess under a generous hypothetical
        # friction ratio; the estimated coefficient is *not* a general pass/fail rule.
        # Use 133ms to avoid overreacting to the first toe collision.
        typ = []
        for i in range(lo, hi - 15):
            k = i + 16
            normal = max(0.05, vz[k] - vz[i] + 9.81 * (k - i) / 120)
            typ.append((z[i] - z[k] - 1.4 * normal, i))
        excess, ti = max(typ) if typ else (0.0, lo)
        metrics = {
            "brake_a": a,
            "brake_b": b - 1,
            "back_mps": round(float(back), 2),
            "back_t": t,
            "back_mm": round(distance, 1),
            "bounce_mps": round(float(bounce.max()), 2),
            "bounce_a": t0,
            "bounce_b": t1,
            "slow_mps2": round(float(-dec[t2]), 2),
            "slow_t": t2,
            "shear_mps": round(float(excess), 2),
            "shear_t": ti,
        }
        if not best or max(back / 0.5, distance / 30, bounce.max() / 1.0, excess / 1.3) > best[0]:
            best = (max(back / 0.5, distance / 30, bounce.max() / 1.0, excess / 1.3), metrics)
    return best[1] if best else None


def check(file):
    trial = load_file(file)
    row = dict(
        suite=file.parents[2].name if file.parent.name == "tracks" else file.parent.name,
        name=file.name[:-9],
        contact=trial.contact,
    )
    flags = []
    hints = []
    if trial.n >= 24:
        for f in (coast, brake, spin):
            row.update(f(trial) or {})
        if row.get("free_mm", 0) > 8 and row.get("free_ax", 0) > 4:
            flags.append("air")
        # A substantial motion reversal without a reversing motor command, or
        # strong acceleration in the original direction during continuous braking.
        if row.get("back_mm", 0) > 80 and row.get("back_mps", 0) > 0.85:
            flags.append("overshoot")
        if row.get("bounce_mps", 0) > 1.15 and row.get("shear_mps", 0) > 1.4:
            flags.append("reaccelerate")
        if row.get("slow_mps2", 0) > 30 and row.get("shear_mps", 0) > 1.25:
            hints.append("shear")
        if (
            row.get("spin_area", 0) > 0.015
            and row.get("spin_delta", 0) > 0.20
            and row.get("spin_tilt", 0) > 4
        ):
            hints.append("rotate")
    row["flags"] = ",".join(flags)
    row["hints"] = ",".join(hints)
    return row


def summary(r):
    sections = [r["suite"] + "/" + r["name"], r["flags"] or "ok", r["hints"]]
    if "free_t" in r:
        sections.append("arc t{free_a}-{free_b} {free_mm:.1f}mm {free_ax:.1f}m/s²".format(**r))
    if "brake_a" in r:
        sections.append(
            "brake t{brake_a}-{brake_b} back {back_mm:.0f}mm/{back_mps:.2f} v+{bounce_mps:.2f} t{bounce_a}-{bounce_b} shear {shear_mps:.2f}".format(
                **r
            )
        )
    if "spin_t" in r:
        sections.append(
            "spin t{spin_t}<t{contact} {spin_axis} dH {spin_delta:.3f} area {spin_area:.4f} tilt {spin_tilt:.1f}".format(
                **r
            )
        )
    return " | ".join(x for x in sections if x)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", nargs="+", type=Path, help="Track directories or .jsonl.gz files")
    parser.add_argument("--only", nargs="+", help="Case prefixes, such as RUN-04 SET-002")
    parser.add_argument("--csv", type=Path)
    parser.add_argument("--all", action="store_true", help="Print clean rows too")
    parser.add_argument("--jobs", type=int, default=1, help="Parallel readers, default 1")
    parser.add_argument(
        "--strict", action="store_true", help="Return 1 on air, overshoot or reaccelerate, not hints"
    )
    args = parser.parse_args()
    files = []
    for d in args.paths:
        paths = sorted(d.glob("*.jsonl.gz")) if d.is_dir() else [d]
        selected = [p for p in paths if (not args.only or p.name.startswith(tuple(args.only)))]
        if not selected:
            parser.error(f"No matching trajectories under {d}")
        files.extend(selected)
    if args.jobs > 1:
        from concurrent.futures import ProcessPoolExecutor

        with ProcessPoolExecutor(args.jobs) as ex:
            rows = list(ex.map(check, files))
    else:
        rows = [check(f) for f in files]
    for r in rows:
        if r["flags"] or r["hints"] or args.all or args.only:
            print(summary(r))
    if args.csv:
        keys = list(dict.fromkeys(k for r in rows for k in r))
        with args.csv.open("w", encoding="utf-8-sig", newline="") as handle:
            wr = csv.DictWriter(handle, fieldnames=keys)
            wr.writeheader()
            wr.writerows(rows)
    n = sum(bool(r["flags"]) for r in rows)
    print(
        f"{len(rows)} tracks; {n} flagged; {sum(bool(r['hints'])for r in rows)} for manual review. "
        f"Flights {sum('free_t' in r for r in rows)}, brakes {sum('brake_a' in r for r in rows)}, "
        f"pre-contact turns {sum('spin_t' in r for r in rows)}."
    )
    return int(n > 0 and args.strict)


if __name__ == "__main__":
    raise SystemExit(main())
