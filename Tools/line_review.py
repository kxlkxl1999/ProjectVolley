"""Read-only check of exported Project Volley 120 Hz clips, no Unity session needed.

python -B Tools/line_review.py path/to/motion path/to/tracks --csv checks.csv
python -B Tools/line_review.py path/to/tracks --only ATK-003 ATK-005 COL SRV
No project imports. Python 3.8+ and numpy. All lengths in metres internally.
Distances are court geometry diagnostics, not official game adjudications.
Only explicit --csv creates output.
"""
from pathlib import Path
import argparse, csv, gzip, json, math, sys
import numpy as np

N = lambda v: np.linalg.norm(v, axis=-1)
D = lambda p: [p["x"], p["y"], p["z"]]
DEG = 180 / math.pi


def load(path):
    with gzip.open(path, "rt", encoding="utf-8-sig") as fh:
        h = json.loads(fh.readline())
        rows = [json.loads(fh.readline()) for _ in range(h["count"])]
        if json.loads(fh.readline()).get("complete") != len(rows) or h["hz"] != 120:
            raise ValueError("incomplete or wrong sample rate: " + str(path))
    if any(i != r["tick"] for i, r in enumerate(rows)):
        raise ValueError("discontinuous ticks")
    return h, rows


def skeleton(h, r):
    # Transform all marker bones through every scaled parent. Last column is
    # the centreline of the palm and phalanges. Positions are court space.
    pose = np.asarray(
        [
            [D(t["position"]) + D(t["scale"]) + D(t["rotation"]) + [t["rotation"]["w"]] for t in a["local"]]
            for a in r
        ]
    )
    p = pose[:, :, :3].copy()
    x, y, z, w = np.moveaxis(pose[:, :, 6:] / N(pose[:, :, 6:])[:, :, None], -1, 0)
    M = np.stack(
        [
            1 - 2 * y * y - 2 * z * z,
            2 * (x * y - w * z),
            2 * (x * z + w * y),
            2 * (x * y + w * z),
            1 - 2 * x * x - 2 * z * z,
            2 * (y * z - w * x),
            2 * (x * z - w * y),
            2 * (y * z + w * x),
            1 - 2 * x * x - 2 * y * y,
        ],
        axis=-1,
    )
    M = M.reshape((*p.shape, 3)) * pose[:, :, None, 3:6]
    for i, a in enumerate(h["parents"]):
        if a < 0:
            continue
        p[:, i] = p[:, a] + np.einsum("ijk,ik->ij", M[:, a], p[:, i])
        M[:, i] = M[:, a] @ M[:, i]
    names = h["nodes"]
    g = {"chest": p[:, names.index("Raglan jersey")], "head": p[:, names.index("Head")]}
    shoes = {}
    for idx, (s, full) in enumerate((("L", "Left"), ("R", "Right"))):
        i = [a for a, b in enumerate(names) if b == "Court shoe"][idx]
        shoes[s] = (p[:, i], M[:, i])
        for label, bone in (("shoulder", "upper arm"), ("elbow", "forearm"), ("wrist", "hand")):
            i = names.index(full + " " + bone)
            g[s + label] = p[:, i]
        g[s + "palm"] = p[:, i] + 0.065 * M[:, i, :, 2]
        for finger, length in (
            ("thumb", 0.025),
            ("index", 0.020),
            ("middle", 0.021),
            ("ring", 0.020),
            ("little", 0.017),
        ):
            key = s + finger
            i = names.index(full + " " + finger + " 3")
            g[key + "Tip"] = p[:, i] + length * M[:, i, :, 2]
            g[key + "Dist"] = p[:, i]
            g[key + "Mid"] = p[:, h["parents"][i]]
            g[key + "Base"] = p[:, h["parents"][h["parents"][i]]]
    return g, shoes


def shoe(side):
    # AthleteUniform.ShoeSections, SolePoint, SoleEdges, 64 samples per edge
    sec = (
        np.array(
            [
                [-88, 7, 14],
                [-84, 31, 5],
                [-64, 54, 1],
                [-39, 61, 0],
                [6, 62, 0],
                [46, 59, 8],
                [74, 61, 4],
                [106, 67, 0],
                [135, 68, 0],
                [161, 60, 4],
                [183, 43, 11],
                [196, 19, 18],
                [198, 1, 24],
            ]
        )
        * 0.001
    )
    t = np.arange(64) * math.pi / 32
    z = 0.055 + 0.144 * np.sin(t)
    x = -0.15 * side * np.maximum(0, z - 0.098)
    dx = np.minimum(np.interp(z, sec[:, 0], sec[:, 1]) + 0.004, 0.141 * np.abs(np.cos(t))) * np.sign(
        np.cos(t)
    )
    y = np.interp(z, sec[:, 0], sec[:, 2])
    return np.vstack([np.stack([x + dx * w, y + lift, z], axis=1) for w, lift in ((0.915, 0), (1, 0.009))])


def spans(ids):
    ids = np.unique(ids)
    return ",".join(
        str(a[0]) + "-" + str(a[-1]) for a in np.split(ids, np.flatnonzero(np.diff(ids) > 1) + 1) if len(a)
    )


def angle(a, b):
    return np.arccos(np.clip((a * b).sum(-1) / np.maximum(1e-8, N(a) * N(b)), -1, 1)) * DEG


def run(path):
    h, r = load(path)
    t = h["report"]
    k = t["drill"]
    c = h["contact"]
    F = h["hz"]
    m = len(r)
    g, shoes = skeleton(h, r)
    ball = np.array([D(j["state"]["ball"]) for j in r])
    v = np.array([D(j["state"]["velocity"]) for j in r])
    grounded = np.array([j["state"]["grounded"] for j in r], bool)
    off = np.flatnonzero(~grounded[1:] & grounded[:-1]) + 1
    off = off[(off >= h["launch"]) & ((off <= c) if c >= 0 else True)]
    fly = int(off[-1]) if len(off) else -1
    flags = []
    row = dict(
        suite=path.parents[2].name,
        clip=path.name.split(".")[0],
        mode=t["mode"],
        contact=c,
        passed=t["passed"],
        takeoff=fly,
        passive=t["passiveTouches"],
    )
    # Check both bevels, retain ground contact vertices only. The higher toes
    # often project further than the support patch. Include the painted line.
    end = c if c >= 0 else min(m - 1, h["launch"] + 280)
    line = -3.0 if k == "ATK-003" else (-9.0 if k.startswith("SRV") else None)
    support_max = -math.inf
    for s in "LR":
        foot, rot = shoes[s]
        sole = foot[:, None, :] + shoe(-1 if s == "L" else 1) @ rot.transpose(0, 2, 1)
        support = sole[:, :, 1] <= 0.0021
        at = np.arange(m)
        if line is not None:
            stop = fly if fly >= 0 else end
            start = max(0, stop - 22) if k == "ATK-003" else max(0, h["launch"])
            ok = support & grounded[:, None] & (at[:, None] >= start) & (at[:, None] <= stop)
            if ok.any():
                i, j = np.unravel_index(np.where(ok, sole[:, :, 2], -np.inf).argmax(), ok.shape)
                margin = sole[i, j, 2] - line
                if margin > support_max:
                    support_max = margin
                    row.update(line_mm=round(margin * 1000, 2), line_tick=i, line_foot=s, line_vertex=j)
                if margin >= 0:
                    flags.append(s + "-line:" + spans(np.where(ok & (sole[:, :, 2] >= line))[0]))
        over = np.where(support & (sole[:, :, 2] >= 0) & (abs(sole[:, :, 0]) <= 4.5))[0]
        if len(over):
            flags.append(s + "-center:" + spans(over))
    if not k.startswith("COL"):
        # A positive depth on the sheet is an incursion candidate. Tape hits
        # additionally test the real two-sided white band rather than Z=0.
        keys = [key for key in g if key[0] in "LR"]
        x, y, z = np.moveaxis(np.stack([g[key] for key in keys], axis=1), -1, 0)
        sheet = (y >= 1.43) & (y <= 2.43) & (abs(x) < 4.8)
        tape = sheet & ((y >= 2.36) | (y <= 1.48))
        depth = z + np.where(tape, np.where(y >= 2.36, 0.011, 0.009), 0)
        if sheet.any():
            i, j = np.unravel_index(np.where(sheet, depth, -np.inf).argmax(), sheet.shape)
            row.update(
                net_mm=round(1000 * depth[i, j], 2), net_tick=i, net_marker=keys[j], net_y=round(y[i, j], 3)
            )
        for s in "LR":
            ids = np.where(sheet & (depth >= 0) & np.array([k.startswith(s) for k in keys])[None, :])[0]
            if len(ids):
                flags.append(s + "-sheet:" + spans(ids))
        direct = tape & (abs(z) <= np.where(y >= 2.36, 0.011, 0.009))
        if direct.any():
            i, j = np.where(direct)
            row.update(tape_ticks=spans(i), tape_pts=",".join(sorted(set(keys[a] for a in j))))
            flags.append("tape:" + spans(i))
    if k.startswith("COL") and c >= 0:
        stop = min(h["landing"] if h["landing"] > c else m, c + F)
        # Independent rebound candidates from delta-v. A centreline near the
        # ball supports a hand attribution, not an exact contact label.
        dv = N(v[1:] - v[:-1] + [0, 9.81 / F, 0])
        hits = np.flatnonzero(dv > 0.4) + 1
        hits = hits[(hits >= c) & (hits < stop)]
        keys = [key for key in g if key[0] in "LR" and not key.endswith(("shoulder", "elbow"))]
        dist = N(np.stack([g[key] for key in keys], axis=1) - ball[:, None, :])
        details = []
        for i in hits:
            patch = dist[max(0, i - 1) : min(m, i + 2)]
            a, j = np.unravel_index(patch.argmin(), patch.shape)
            ds = patch[a, j]
            details.append(
                str(i) + (("/" + keys[j] + "/" + str(round(1000 * ds))) if ds < 0.14 else "/body")
            )
        row.update(rebounds=",".join(details), hand_rebounds=sum("/body" not in x for x in details))
        if row["hand_rebounds"] >= 2:
            flags.append("repeat-hands")
        a = slice(max(0, c - 1), min(m, c + 49))
        for s in "LR":
            wrist = g[s + "wrist"]
            arm = g[s + "elbow"]
            e = angle(wrist - arm, g[s + "shoulder"] - arm)
            row[s + "thumb_exc_mm"] = round(
                1000 * N(g[s + "thumbTip"][a] - g[s + "thumbTip"][c - 1]).max(), 2
            )
            row[s + "elbow_delta"] = round(np.ptp(e[a]), 2)
    if k.startswith(("ATK", "SRV")) and 4 < c < m - 50:
        speed = N(np.gradient(g["Rpalm"] - g["chest"], axis=0)) * F
        elbow = angle(g["Rshoulder"] - g["Relbow"], g["Rwrist"] - g["Relbow"])
        i = c + 2 + np.argmin(speed[c + 2 : c + 12])
        j = i + 1 + np.argmax(speed[i + 1 : c + 33])
        row.update(
            palm_v_hit=round(speed[c], 2),
            min_v=round(speed[i], 2),
            min_v_tick=i,
            later_v=round(speed[j], 2),
            later_v_tick=j,
            elbow_min=round(elbow[c + 12 : c + 46].min(), 1),
        )
        if speed[i] < 2 and speed[j] > 5 and row["elbow_min"] < 65:
            flags.append("curl")
    row["flags"] = " ".join(flags)
    return row


def files(arg):
    p = Path(arg)
    if p.is_file():
        return [p]
    for d in [p / "motion" / "tracks", p / "tracks", p]:
        f = sorted(d.glob("*.jsonl.gz"))
        if f:
            return f
    raise FileNotFoundError(str(p))


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("suites", nargs="+")
    ap.add_argument("--only", nargs="+", default=["ATK", "BLK", "SRV", "COL"])
    ap.add_argument("--csv", default="")
    ap.add_argument("--all", action="store_true")
    ap.add_argument(
        "--strict", action="store_true", help="Fail if selected takes have geometric or motion alerts"
    )
    opts = ap.parse_args()
    rows = []
    for suite in opts.suites:
        paths = [p for p in files(suite) if p.name.startswith(tuple(opts.only))]
        if not paths:
            raise ValueError("No selected traces in " + str(suite))
        for p in paths:
            row = run(p)
            rows.append(row)
            if row["flags"] or opts.all:
                print(
                    row["suite"],
                    row["clip"],
                    row["flags"],
                    "line_mm",
                    row.get("line_mm", "-"),
                    "net_mm",
                    row.get("net_mm", "-"),
                    row.get("rebounds", ""),
                    flush=True,
                )
    print(len(rows), "traces,", sum(bool(r["flags"]) for r in rows), "flagged")
    if opts.csv:
        out = Path(opts.csv)
        if out.suffix.lower() != ".csv":
            raise ValueError("Only .csv results can be saved")
        with out.open("w", encoding="utf-8-sig", newline="") as fh:
            writer = csv.DictWriter(fh, fieldnames=list(dict.fromkeys(k for row in rows for k in row)))
            writer.writeheader()
            writer.writerows(rows)
        print(out)
    if opts.strict and any(row["flags"] for row in rows):
        raise SystemExit(1)


if __name__ == "__main__":
    main()
