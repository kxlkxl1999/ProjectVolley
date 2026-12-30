"""Reconstruct both hand/forearm surfaces from a beach recording (0.10.6+).

    python -B Tools/beach_touch_review.py folder --csv impulses.csv

Compare the detected probe to the actual recorded bones. Report clearance
from other pads at first touch and the closest post-contact sample. These
are diagnostics, not proof of a foul or soft tissue deformation. A rigid
plane translating at the midpoint velocity along Δv would exactly conserve
translational energy in its own frame. Compare this speed with the struck
pad, and with an intentionally generous upper bound over nearby pads and
adjacent steps. Positive shortfalls flag cases to inspect, not automatic
failures. This model omits spin, tissue elasticity and contact duration.
"""
import argparse
import base64
from collections import Counter, defaultdict
import csv
import gzip
import json
from pathlib import Path

import numpy as np

if __package__:
    from .beach_pose_review import resolve
    from .contact_review import BALL, FINGERS, surface_fit
else:
    from beach_pose_review import resolve
    from contact_review import BALL, FINGERS, surface_fit


def hands(xyz, axes):
    # arrays [time, actor, node, xyz] + world rotation axes as columns
    for palm in (11, 33):
        p = xyz[:, :, palm]
        basis = axes[:, :, palm]
        f, x, y = (basis[..., i] for i in (2, 0, 1))
        for i, r in enumerate((20, 21, 20, 20, 20, 20, 17, 17, 17, 13, 13, 13)):
            j, k = divmod(i, 3)
            pad = p + f*(.004+.022*j) + x*((k-1)*(.012+.004*j)) - y*(.002*abs(k-1))
            yield "palm", pad, r*.001
        for d, (name, tip, radii) in enumerate(FINGERS):
            first = palm+1+3*d
            for j, radius in enumerate(radii):
                node = first+min(2, j)
                pos = xyz[:, :, node]
                if j == 3:
                    pos = pos + axes[:, :, node, :, 2]*(.001*tip)
                yield name+str(j), pos, radius*.001
        for j, r in enumerate((33, 38, 36, 38, 42, 46, 50, 53, 51, 49)):
            yield "wrist" if j < 2 else "forearm", p+(xyz[:, :, palm-1]-p)*(j/9), .001*r


def vec(v):
    return np.array([v[c] for c in "xyz"])


def restore_sweep(hit, start, end, shoulder, k, hz):
    """Return the pre-recoil sweep and its error against the recorded rig.

    The keyframe is after the impulse. Check the struck pad against the
    independently recorded release velocity. For neighbouring pads the
    twist about the shoulder-to-pad axis is unknown, so approximate with
    the shortest rigid rotation. Never change the post-contact samples.
    """
    finish = vec(hit["surfaceTo"])
    err = np.linalg.norm(vec(hit["surfaceFrom"]) - start[k])
    if k < 42 or not hit.get("controlled") or not hit.get("releaseSurfaceVelocity"):
        return end, max(err, np.linalg.norm(finish - end[k]))
    speed = vec(hit["surfaceVelocity"])
    release = vec(hit["releaseSurfaceVelocity"])
    if np.array_equal(speed, release):
        return end, max(err, np.linalg.norm(finish - end[k]))

    left = (1 - hit["fraction"]) / hz
    expected = finish + (release - speed) * left
    err = max(err, np.linalg.norm(end[k] - expected),
              np.linalg.norm(start[k] + speed / hz - finish))
    u, v = end[k] - shoulder, finish - shoulder
    err = max(err, abs(np.linalg.norm(u) - np.linalg.norm(v)))
    u, v = u / np.linalg.norm(u), v / np.linalg.norm(v)
    axis = np.cross(u, v)
    if u @ v < .97:  # recoil rotation is limited to 0.21 rad
        raise ValueError("Invalid strike rotation")
    arm = end[42:] - shoulder
    cross = np.cross(axis, arm)
    sweep = end.copy()
    sweep[42:] += cross + np.cross(axis, cross) / (1 + u @ v)
    return sweep, err


def inspect(path):
    # Preserve precision at contact while skipping distant frames on long rallies.
    with gzip.open(path, "rt", encoding="utf-8-sig") as src:
        h = json.loads(next(src))
        if h["schema"] != "projectvolley.beach.v1":
            return
        hz = h["report"]["physicsHz"]
        keep = {i for m in h["marks"] for i in range(m-3, m+17)}
        offsets, states, bones = {}, [], []
        for i, line in enumerate(src):
            if i not in keep:
                continue
            offsets[i] = len(states)
            row = json.loads(line)
            states.append(row["state"])
            bones.append(np.frombuffer(base64.b64decode(row["pose"]), dtype="<f4").astype(float))
    if not states:
        return
    xyz, axes, _ = resolve(h, bones)
    names, pads, radii = zip(*hands(xyz, axes))
    pads = np.stack(pads, axis=2)
    radii = np.array(radii)
    for m in h["marks"]:
        i = offsets[m]
        s = states[i]
        hit = s.get("impact") or {}
        hand = hit.get("hand", -1)
        if hand < 0 or not hit.get("radius"):
            continue
        actor, step, t = s["actor"], s["tick"], hit["fraction"]
        assert (states[i-1]["tick"] == step-1 and hit["tick"] == step and hit["player"] == actor)
        a, b = pads[i-1, actor], pads[i, actor]
        k = hit["probe"]+42*hand
        b, err = restore_sweep(hit, a, b, xyz[i, actor, 31], k, hz)
        ball = vec(hit["point"])
        delta = ball-(a+t*(b-a))
        dist = np.linalg.norm(delta, axis=1)
        gap = 1000*(dist-radii-BALL)
        if err > .0002 or abs(radii[k]-hit["radius"]) > .00001 or gap[k] > .2:
            raise ValueError(f"{path.name} t{step} probe {k} mismatch {err*1000:.4f} mm")
        # These are free, moving contacts. The direction of the impulse
        # need not coincide with any single spherical sample's normal.
        impulse = vec(hit["outgoing"])-vec(hit["incoming"])
        norm = impulse/max(np.linalg.norm(impulse), 1e-8)
        alignment = np.clip(delta@norm/np.maximum(1e-8, dist), -1, 1)
        required = float((vec(hit["outgoing"])+vec(hit["incoming"])) @ norm)*.5
        speed = (b-a)*hz
        contact_speed = float(speed[k] @ norm)
        exit_velocity = vec(hit["releaseSurfaceVelocity"]) if hit.get("releaseSurfaceVelocity") else speed[k]
        post_exit = float((vec(hit["outgoing"])-exit_velocity) @ (delta[k]/max(dist[k], 1e-8)))
        neighbourhood = pads[max(0, i-3):i+3, actor][:, gap <= 40]
        best = float(np.max(np.diff(neighbourhood, axis=0)*hz @ norm))
        close = gap <= 12
        angle = np.degrees(np.arccos(np.max(alignment[close])))
        supports = surface_fit(ball, vec(hit['incoming']), vec(hit['outgoing']),
                               vec(hit['spinOut'])-vec(hit['spinIn']),
                               zip(.001*gap, a+t*(b-a), (b-a)*hz))
        # Surface fit is an estimate from a band of potentially supporting
        # pads. Track the absence of a solution instead of reporting zero.
        post = []
        palm_post, platform_post = [], []
        for j in range(i, min(i+17, len(states))):
            sample = states[j]
            if sample["hits"] != s["hits"] or sample["tick"] > step+round(.1*hz):
                break
            g = np.linalg.norm(pads[j, actor]-vec(sample["ball"]), axis=1)-radii-BALL
            post.append((1000*g.min(), sample["tick"]))
            palm_post.append(1000*g.reshape(2, 42)[:, :12].min())
            platform_post.append(1000*g.reshape(2, 42)[:, 34:40].min())
        after, when = min(post)
        matrix = gap.reshape(2, 42)
        yield dict(file=path.stem.split('.')[0], tick=step, actor=actor, action=s["action"],
                   part=names[k], side="LR"[hand], probe=hit["probe"], gap_mm=gap[k],
                   endpoint_error_mm=err*1000, left_mm=matrix[0].min(), right_mm=matrix[1].min(),
                   palm_mm=matrix[:, :12].min(), platform_mm=matrix[:, 34:40].min(),
                   nearest_degrees=angle, support12=int(close.sum()), post_mm=after, post_tick=when,
                   post_palm_mm=min(palm_post), post_platform_mm=min(platform_post),
                   fit12=supports.get("fit_deg_12", float("nan")),
                   fit22=supports.get("fit_deg_22", float("nan")),
                   lever12=supports.get("lever_mm_12", float("nan")),
                   lever22=supports.get("lever_mm_22", float("nan")), fit_note=supports.get("fit_note", ""),
                   min_drive=required, seen_drive=contact_speed, drive_gap=required-contact_speed,
                   broad_gap=required-best, exit_speed=post_exit,
                   t=(step-1+t)/hz, speed_in=np.linalg.norm(vec(hit["incoming"])),
                   speed_out=np.linalg.norm(vec(hit["outgoing"])), action_age=s["actors"][actor]["age"])


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("source", type=Path)
    ap.add_argument("--csv", type=Path)
    args = ap.parse_args()
    files = sorted(args.source.glob("*.jsonl.gz")) if args.source.is_dir() else [args.source]
    rows = [r for f in files for r in inspect(f)]
    if not files:
        raise SystemExit("No recordings")
    print(len(files), "rallies,", len(rows), "arm contacts")
    by_action = defaultdict(list)
    for row in rows:
        by_action[row["action"]].append(row)
    for label, group in by_action.items():
        def med(key):
            return np.median([r[key] for r in group])
        worst = min(group, key=lambda r: r["post_mm"])
        print(label, len(group), dict(Counter(r["part"] for r in group)),
              f"palm {med('palm_mm'):.1f} mm, platform {med('platform_mm'):.1f} mm,",
              f"support 12/22 mm {med('fit12'):.1f}/{med('fit22'):.1f} deg,",
              f"drive short >0.5 m/s {sum(r['broad_gap'] > .5 for r in group)},",
              f"post min {worst['post_mm']:.1f} mm {worst['file']} t{worst['post_tick']}")
    if rows and args.csv:
        with args.csv.open("w", encoding="utf-8-sig", newline="") as f:
            out = csv.DictWriter(f, fieldnames=list(rows[0]))
            out.writeheader()
            out.writerows(rows)


if __name__ == "__main__":
    main()
