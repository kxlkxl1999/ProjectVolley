"""Check continuity and clearance for all four players in beach point recordings.

    python -B Tools/beach_pose_review.py /path/to/audit --json out.json
    python -B Tools/beach_pose_review.py note.json another.jsonl.gz --player 0

Requires NumPy. A single recording may combine 60 Hz and 120 Hz intervals.
Velocity changes are normalized to one physics step using the two actual
sample intervals. Peaks are prompts for inspection, not medical limits or
mesh-accurate collisions. Recorded joint positions are never smoothed.
"""
import argparse
import json
from pathlib import Path

import numpy as np

if __package__:
    from .anatomy_review import DIGITS, PROFILES
    from .beach_feedback import samples
else:
    from anatomy_review import DIGITS, PROFILES
    from beach_feedback import samples


def rotation(q):
    """Convert Unity xyzw rotations to matrices with local axes as columns."""
    x, y, z, w = np.moveaxis(q, -1, 0)
    return np.stack((
        1-2*(y*y+z*z), 2*(x*y-w*z), 2*(x*z+w*y),
        2*(x*y+w*z), 1-2*(x*x+z*z), 2*(y*z-w*x),
        2*(x*z-w*y), 2*(y*z+w*x), 1-2*(x*x+y*y),
    ), axis=-1).reshape(q.shape[:-1]+(3, 3))


def resolve(h, data):
    """Reconstruct the four complete skeletons, including the fingers."""
    if h["roots"] != [0, 49, 98, 147] or len(h["names"]) != 196:
        raise ValueError("Unexpected beach rig")
    for root in h["roots"]:
        names = h["names"][root:root+49]
        if [names[j] for j in (1, 2, 4, 7, 11, 29, 33)] != [
            "Shorts", "Beach jersey", "Head", "Bare foot", "Left hand", "Bare foot", "Right hand"
        ]:
            raise ValueError("Unexpected joint layout")
    local = np.asarray(data).reshape(len(data), 4, 49, 10)
    if not np.isfinite(local).all():
        raise ValueError("Non-finite joint transform")
    xyz = local[..., :3].copy()
    axes = rotation(local[..., 3:7])
    scaled = axes * local[..., None, 7:]
    for j in range(1, 49):
        parent = h["parents"][j]
        basis = scaled[:, :, parent]
        xyz[:, :, j] = xyz[:, :, parent] + np.einsum("...ij,...j->...i", basis, xyz[:, :, j])
        scaled[:, :, j] = basis @ scaled[:, :, j]
        axes[:, :, j] = axes[:, :, parent] @ axes[:, :, j]
    return xyz, axes, scaled


def section_depth(landmarks, centre, axes, profile):
    """Estimate penetration of hand and forearm centrelines into body profiles."""
    local = 1000*np.einsum("...ni,...ij->...nj", landmarks-centre[:, :, None], axes)
    x, y, z = np.moveaxis(local, -1, 0)
    heights, width, depth, shift = np.array(profile).T
    w, d, origin = (np.interp(y, heights, f) for f in (width, depth, shift))
    offset = np.hypot(x/w, (z-origin)/d)
    extent = np.minimum(y-heights[0], heights[-1]-y)
    return np.maximum(0, np.minimum((1-offset)*np.minimum(w, d), extent)).max(axis=2)


def measure(path, player=None):
    states, data = [], []
    for h, state, joints, inputs in samples(path):
        states.append(state)
        data.append(joints)
    ticks = np.array([s["tick"] for s in states])
    hz = h["report"]["physicsHz"]
    step = np.diff(ticks)
    if len(ticks) < 3 or np.any(step <= 0):
        raise ValueError("Insufficient or unordered samples")
    xyz, axes, scaled = resolve(h, data)
    metrics = {}

    def record(key, values, limit, offset=0):
        v = values if player is None else values[:, player:player+1]
        frame, actor = np.unravel_index(v.argmax(), v.shape)
        i = frame+offset
        actor = int(actor) if player is None else player
        state = states[i]["actors"][actor]
        metrics[key] = dict(peak=round(float(v.max()), 4), over=int((v > limit).sum()),
                            threshold=limit, actor=actor, tick=int(ticks[i]),
                            action=state["action"], age=round(state["age"], 4))

    def motion(title, points, limit):
        velocity = np.diff(points, axis=0)*(hz/step)[:, None, None]
        dv = 2*np.linalg.norm(np.diff(velocity, axis=0), axis=-1)/(step[1:]+step[:-1])[:, None]
        record(title+"_dv", dv, limit, 2)
        if title.endswith("_wrist"):
            record(title+"_speed", np.linalg.norm(velocity, axis=-1), 18, 1)

    def angle(relative):
        cosine = (np.trace(relative, axis1=-2, axis2=-1)-1)*.5
        return np.degrees(np.arccos(np.clip(cosine, -1, 1)))

    def rate(title, joint, limit):
        relative = np.swapaxes(axes[:-1, :, joint], -1, -2) @ axes[1:, :, joint]
        record(title+"_deg_s", angle(relative)*(hz/step)[:, None], limit, 1)

    # Same marker masses as AthleteView.BodyCentre().
    centre = .25*xyz[:, :, 1]+.08*xyz[:, :, 4]
    motion("head", xyz[:, :, 4], 2.5)
    rate("head", 4, 540)
    rate("torso", 2, 750)
    neck = np.swapaxes(axes[:, :, 2], -1, -2) @ axes[:, :, 4]
    record("neck_deg", angle(neck), 78.1)
    for side, k in (("left", 0), ("right", 22)):
        wrist, elbow = xyz[:, :, k+11], xyz[:, :, k+10]
        ankle = xyz[:, :, k+6]+scaled[:, :, k+6, :, 1]
        foot = xyz[:, :, k+7]+axes[:, :, k+7, :, 1]*.097
        for node, weight in ((9, .139), (10, .022), (11, .014), (5, .05), (6, .0725), (7, .0075)):
            centre += xyz[:, :, k+node]*weight
        centre += ankle*.03
        for title, marker, limit in (("wrist", wrist, 6), ("elbow", elbow, 6),
                                     ("knee", xyz[:, :, k+6], 5), ("ankle", ankle, 5)):
            motion(side+"_"+title, marker, limit)
        rate(side+"_foot", k+7, 1250)
        rate(side+"_hand", k+11, 2200)
        for joint, name, length, tolerance in ((9, "upper", .315, 26), (10, "fore", .315, 26),
                                                (5, "thigh", .427, 3), (6, "calf", .427, 3)):
            size = np.linalg.norm(scaled[:, :, k+joint, :, 1], axis=-1)
            record(side+"_"+name+"_drift_mm", 1000*np.abs(size-length), tolerance)
        record(side+"_ankle_gap_mm", 1000*np.linalg.norm(foot-ankle, axis=-1), 1)
        arm = [elbow*(1-f)+wrist*f for f in (0, .25, .5, .75, 1)]
        tips = [xyz[:, :, j]+scaled[:, :, j, :, 2]*length
                for j, (_, length) in zip(range(k+14, k+27, 3), DIGITS)]
        points = np.concatenate((np.stack(arm+tips, axis=2), xyz[:, :, k+12:k+27]), axis=2)
        record(side+"_sand_mm", np.maximum(0, -1000*points[..., 1].min(axis=2)), 5)
        for joint, name in ((1, "hip"), (2, "chest"), (4, "head")):
            depth = section_depth(points, xyz[:, :, joint], axes[:, :, joint], PROFILES[name])
            record(side+"_inside_"+name+"_mm", depth, 5)
    motion("centre", centre, 1.5)
    return dict(file=path.name, frames=len(states), metrics=metrics)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", nargs="+", type=Path)
    parser.add_argument("--player", type=int, choices=range(4))
    parser.add_argument("--json", type=Path, help="New file for per-point peaks and counts")
    args = parser.parse_args()
    files = [p for path in args.paths for p in (sorted(path.glob("*.jsonl.gz")) if path.is_dir() else [path])]
    if not files:
        parser.error("No recordings")
    results = [measure(path, args.player) for path in files]
    print(len(files), "points,", sum(x["frames"] for x in results), "frames")
    for name in results[0]["metrics"]:
        top = max(results, key=lambda x: x["metrics"][name]["peak"])
        peak = top["metrics"][name]
        count = sum(x["metrics"][name]["over"] for x in results)
        print(f'{name:25s} {peak["peak"]:8.3f}  >{peak["threshold"]}: {count:5d}'
              f'   P{peak["actor"]} {peak["action"]} t{peak["tick"]} {top["file"]}')
    if args.json:
        with args.json.open("x", encoding="utf8") as f:
            json.dump(results, f, indent=2, ensure_ascii=False)


if __name__ == "__main__":
    main()
