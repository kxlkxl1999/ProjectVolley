"""Screen the visible drive through an active ball contact at 120 Hz.

    python Tools/contact_review.py motion/joints.csv --csv drive.csv --strict
    python Tools/contact_review.py motion/tracks --all --check-skin --launch
    python Tools/contact_review.py motion/tracks --release --strict --csv release.csv
    python Tools/contact_review.py motion/tracks --surface-fit --all --csv support.csv

Speeds are projections in m/s along the ball's velocity change. The reference
is a lossless plane moving at (incoming + outgoing) / 2. A positive gap means
the visible arm may have supplied too little drive. This is an animation
review cue. Full tracks with a contact time also measure finger/arm surfaces
and clearance. Signed mm are gaps, negative values indicate overlap. A CSV
alone has only arm landmarks and a frame-end ball. Neither model estimates
muscle force, friction, spin transfer or elastic deformation. Tangential
slip includes recorded ball spin but ignores rotation of the contact pad
about its own centre. It is indicative only, especially on fingertip hits.

--release uses full tracks. Each t -> t+1 line measures clearance and
outward relative speed at t, before the next change in ball velocity.
Positive relative speed means separation. Remaining dv includes this step.
The worst tick is the largest gap preceding an additional impulse.

--surface-fit compares single impulses with nearby approaching pads. Angles
are the best fit from compressive normals, without friction. The offset in
mm assumes parallel impulses on a thin spherical shell and sampled spin.
Compare 12 and 22 mm clearance bands for sensitivity to skin compliance.
These are review cues only. A ball may deform or carry a friction couple.
"""
import argparse
from collections import Counter
import csv
import json
import math
from pathlib import Path
import sys

if __package__:
    from . import anatomy_review as rig, motion_review as motion
else:
    import anatomy_review as rig
    import motion_review as motion

# Empirical review thresholds in m/s. At 120 Hz, 0.55 m/s corresponds to
# about 4.6 mm per tick, well above the CSV rounding and free-flight dv.
NEAR, CHECK = .20, .55
CUSHION = 6  # PracticePlay.CushionTime, 50 ms
FOLLOW = .130  # Seconds, enough for a running player to catch up to a pass
EXTRA_DV = .15  # m/s above free flight, excludes wake drift and rounding
OPEN_MM = 15  # generous clearance for deforming skin and small probe gaps
RELEASE_FIELDS = ("release_tick", "release_gap_mm", "release_separating",
                  "release_dv", "release_remaining", "release_faults", "release_steps")
FIT_FIELDS = ("fit_count_12", "fit_deg_12", "lever_mm_12",
              "fit_count_22", "fit_deg_22", "lever_mm_22", "fit_note")
FIELDS = ("source", "cut", "tick", "frame", "state", "arm", "fraction",
          "separation_m", "vin", "vout", "reference", "u_minus1", "u0", "u_plus1", "gap",
          "tick_at", "probe", "matched", "surface_mm", "left_mm", "right_mm", "palm_mm",
          "left_arm_mm", "right_arm_mm", "nose_mm", "closing", "separating", "impact_deg", "slip_in", "slip_out",
          "platform_mm", "platform_deg", "post_arm_mm", "post_body_mm",
          "post_body_tick", "post_body_part", "flags",
          "takeoff", "h_minus6", "h_minus1", "h_edge", "h_air", "plant_peak_dv",
          "edge_dv", "vertical_reaction", "abrupt")


# Radii in mm. Probe centres are reconstructed from the saved rig rather
# than inferred from the shot label. Keep in sync with HandContact.cs.
FINGERS = (
    ("thumb", 18, (13.8, 12.8, 11.2, 10)),
    ("index", 13, (11.2, 10.4, 9.1, 8.2)),
    ("middle", 14, (11.6, 10.7, 9.4, 8.4)),
    ("ring", 13, (10.9, 10.1, 8.9, 8)),
    ("little", 10, (9.5, 8.9, 7.7, 7)),
)
BALL = .105


def mix(a, b, w):
    return rig.add(a, rig.mul(rig.sub(b, a), w))


def surfaces(p, q, modern=True):
    def local(key, xyz):
        return rig.add(p[key], rig.rotate(q[key], rig.mul(xyz, .001)))

    for s in "LR":
        palm = s+"hand"
        for i, r in enumerate((20, 21, 20, 20, 20, 20, 17, 17, 17, 13, 13, 13)):
            j, x = divmod(i, 3)
            pad = ((x-1)*(12+4*j), -2*abs(x-1), 4+22*j)
            yield f"{s}palm{i}", local(palm, pad), .001*r
        for digit, extra, radii in FINGERS:
            key = s+digit
            pos = (p[key+"Base"], p[key+"Mid"], p[key], local(key, (0, 0, extra)))
            for i, (centre, r) in enumerate(zip(pos, radii)):
                yield f"{key}{i}", centre, .001*r
        for i, r in enumerate((33, 38, 36, 38, 42, 46, 50, 53, 51, 49)):
            yield f"{s}arm{i}", mix(p[palm], p[s+"fore"], i/9), .001*r
    # BodyContact.cs. The nose is a separate rounded face contact.
    for key, spheres in (
        ("head", ((0, 31, 12, 108), (0, 57, -5, 107), (0, -66, 54, 61)) if modern else
                 ((0, 23, 7, 106), (0, 78, -3, 84), (0, -49, 41, 71))),
        ("chest", ((0, 184, 0, 126), (-57, 184, 0, 117), (57, 184, 0, 117),
                   (0, 370, 11, 132), (-86, 370, 6, 117), (86, 370, 6, 117),
                   (0, 452, 28, 108), (-106, 446, 19, 97), (106, 446, 19, 97)))):
        for i, (x, y, z, radius) in enumerate(spheres):
            yield key+str(i), local(key, (x, y, z)), radius*.001
    yield "nose", local("head", (0, -34, 107.7)), .020


def cross(u, v):
    a, b, c = u
    x, y, z = v
    return b*z-c*y, c*x-a*z, a*y-b*x


def slip(ball, surface, normal, state):
    """Tangential relative speed. The contact lies at -R*normal on the ball."""
    spin = cross(normal, rig.vec(state["spin"]))
    relative = rig.add(rig.sub(ball, surface), rig.mul(spin, BALL))
    return rig.length(rig.sub(relative, rig.mul(normal, rig.dot(relative, normal))))


def added_velocity(before, after, drag):
    """Undo one free-flight tick after a possible start-of-step impulse."""
    # VolleyBall.Advance uses linear drag and spin in rad/s. Iterating the
    # inverse twice avoids confusing gravity, drag or topspin with hand force.
    dt = 1/motion.HZ
    b = -math.expm1(-drag*dt)/drag if drag else dt
    spin = rig.vec(before["spin"]) if drag and "spin" in before else (0, 0, 0)
    end = speed = rig.vec(after["velocity"])
    for _ in range(2):
        lift = rig.mul(cross(spin, speed), .004)
        slope = rig.sub(rig.add((0, -9.81, 0), lift), rig.mul(speed, drag))
        speed = rig.sub(end, rig.mul(slope, b))
    return rig.sub(speed, rig.vec(before["velocity"]))


def release(h, frames, shell, sides):
    """Inspect every extra kick, even a lone kick missed by the buffer classifier."""
    drag = .22 if h["report"].get("feedDrag", True) else 0.
    steps = []
    for j in range(2, len(frames)-1):
        tick = frames[j]["tick"]
        before, after = frames[j]["state"], frames[j+1]["state"]
        if 0 <= h["landing"] <= tick+1 or before["netHits"] != after["netHits"]:
            break
        dv = added_velocity(before, after, drag)
        if rig.length(dv) <= EXTRA_DV:
            continue
        ball = rig.vec(before["ball"])
        # Measure the chosen pad at both t-1 and t. Differencing two nearest
        # points on different fingers can invent an apparent separation.
        gap, key, x, prev = min(
            (math.dist(ball, pos)-r-BALL, name, pos, old)
            for (_, old, _), (name, pos, r) in zip(shell[j-1], shell[j])
            if name.startswith(sides) and "arm" not in name)
        n = rig.unit(rig.sub(ball, x))
        hand = rig.dot(motion.difference(x, prev, motion.HZ), n)
        speed = rig.dot(rig.vec(before["velocity"]), n)
        steps.append(dict(tick=tick, probe=key, gap_mm=gap*1000, hand=hand, ball=speed,
                          separating=speed-hand, dv=rig.length(dv), delta=dv))
    if not steps:
        return {}
    remaining = (0, 0, 0)
    for step in reversed(steps):
        remaining = rig.add(remaining, step.pop("delta"))
        step["remaining"] = rig.length(remaining)
    worst = max(steps, key=lambda s: s["gap_mm"])
    result = {"release_"+key: worst[key] for key in ("tick", "gap_mm", "separating", "dv", "remaining")}
    result["release_faults"] = sum(s["gap_mm"] > OPEN_MM for s in steps)
    result["release_steps"] = steps
    return result


def hull_distance(points):
    """Distance from the origin to the convex hull of a small 2-D patch."""
    # When the directions do not fit in a semicircle the hull contains 0.
    # Otherwise the nearest point is on a segment, possibly a single pad.
    angles = sorted(math.atan2(y, x) for x, y in points)
    edges = zip(angles, angles[1:]+[angles[0]+2*math.pi])
    if max(b-a for a, b in edges) <= math.pi:
        return 0.
    best = min(math.hypot(x, y) for x, y in points)
    for i, (x, y) in enumerate(points):
        for u, v in points[:i]:
            dx, dy = u-x, v-y
            t = -(x*dx+y*dy)/max(1e-20, dx*dx+dy*dy)
            if 0 < t < 1:
                best = min(best, math.hypot(x+t*dx, y+t*dy))
    return best


def surface_fit(hit, incoming, outgoing, spin_change, pads):
    """Project onto the plane perpendicular to the measured impulse."""
    change = rig.sub(outgoing, incoming)
    speed = rig.length(change)
    if speed < .1:
        return {}
    axis = rig.unit(change)
    x = rig.unit(cross(axis, (0, 1, 0) if abs(axis[1]) < .9 else (1, 0, 0)))
    y = cross(axis, x)
    # For a thin shell I/m = 2R²/3. The requested transverse moment arm
    # follows from r x dv = (I/m) dw. Independent of the ball's mass.
    lever = rig.mul(cross(axis, spin_change), 2*BALL*BALL/(3*speed))
    candidates = []
    for gap, centre, velocity in pads:
        n = rig.unit(rig.sub(hit, centre))
        along = rig.dot(n, axis)
        if along <= 1e-6 or rig.dot(n, rig.sub(velocity, incoming)) <= 0:
            continue
        # Normalising the axial component makes every positive combination
        # of pad normals a convex combination of these transverse slopes.
        slopes = (rig.dot(n, x)/along, rig.dot(n, y)/along)
        residual = rig.sub(rig.mul(n, -BALL), lever)
        offsets = (rig.dot(residual, x), rig.dot(residual, y))
        candidates.append((gap, slopes, offsets))
    result = {}
    for band in (12, 22):
        active = [(a, b) for g, a, b in candidates if g*1000 <= band]
        if not active:
            return {"fit_note": "no-support"}
        slopes, offsets = zip(*active)
        result[f"fit_count_{band}"] = len(active)
        result[f"fit_deg_{band}"] = math.degrees(math.atan(hull_distance(slopes)))
        result[f"lever_mm_{band}"] = 1000*hull_distance(offsets)
        # Flag only a joint discrepancy. Neither test alone proves an error.
        if result[f"fit_deg_{band}"] > 20 and result[f"lever_mm_{band}"] > 35:
            result["fit_note"] = "sensitive" if band == 12 else "review"
    return result


def probe(h, rows, with_release=False, fit=None):
    """Reconstruct the same linear sweep as the player, including world motion."""
    i, report = h["contact"], h["report"]
    if "contactTailSeconds" not in report or i < 2 or i >= len(rows)-1:
        return {}
    tail = report["contactTailSeconds"]*motion.HZ
    if not 0 <= tail <= 1.00001:
        raise ValueError("Invalid sub-tick contact time")
    hit = rig.vec(report["contactPoint"])
    incoming, outgoing = (rig.vec(report[k]) for k in ("incoming", "outgoing"))
    if not all(math.isfinite(x) for x in hit+incoming+outgoing):
        raise ValueError("Invalid contact report")
    model = rig.Rig(h)
    # Use time since the swept hit, not the first affected frame boundary.
    frames = rows[i-2:i+1+math.floor(FOLLOW*motion.HZ-tail)]
    version = report.get("build", "").split(".")
    modern = not all(n.isdigit() for n in version) or tuple(map(int, version)) >= (0, 10, 9)
    shell = [list(surfaces(*model.project(row), modern)) for row in frames]
    centres = {name: (mix(b, a, tail), radius)
               for (_, a, _), (name, b, radius) in zip(shell[1], shell[2])}
    gaps = {name: math.dist(hit, x)-r-BALL for name, (x, r) in centres.items()}
    part = report["bodyPart"]
    body = part in ("头部", "躯干")
    # A second limb can be close without contributing to the initial hit.
    # Select the nearest surface on each side separately.
    near = {s: min((k for k in gaps if k.startswith(s)), key=gaps.get)
            for s in ("L", "R", "head", "chest", "nose")}
    # An attack and an overhead set sweep the selected hands only. A
    # wrist sphere may overlap by a millimetre before a pad makes contact.
    sides = ("L",) if part.startswith("左") else ("R",) if part.startswith("右") else ("L", "R")
    hand_only = report["passed"] and part in ("左手", "右手", "双手")
    selected = ("head", "chest", "nose") if body else sides
    name = min((k for k in gaps if k.startswith(selected) and
                not (hand_only and "arm" in k)), key=gaps.get)
    surface, _ = centres[name]
    normal = rig.unit(rig.sub(hit, surface))
    coords = [next(x for key, x, r in pose if key == name) for pose in shell[:4]]
    velocity = motion.difference(coords[2], coords[1], motion.HZ)
    drive = rig.unit(rig.sub(outgoing, incoming))
    # The same material point is used throughout. No subtraction of player
    # velocity here: the measured centre already includes run-up and slide.
    closing = rig.dot(rig.sub(velocity, incoming), normal)
    separation = rig.dot(rig.sub(outgoing, velocity), normal)

    # A ball can still hit the face after an apparently clean touch. Include
    # the actual sampled positions after the swept hit, not its linear extension.
    def closest(keys):
        return min((math.dist(rig.vec(frame["state"]["ball"]), x)-r-BALL, frame["tick"], key)
                   for frame, pose in zip(frames[2:], shell[2:]) for key, x, r in pose
                   if key.startswith(keys))

    post_body, when, post_part = closest(("head", "chest", "nose"))
    post_arm, _, _ = closest(("L", "R"))
    palm = min(gap for key, gap in gaps.items() if "palm" in key and key.startswith(sides))
    arms = [min(v for k, v in gaps.items() if k.startswith(s+"arm")) for s in "LR"]
    # A dive uses separate capsules, and old exports can lack a sub-tick
    # timestamp. Do not claim an exact reconstructed pad for a loose match.
    matched = abs(gaps[name]) < .0015
    info = dict(probe=name, tick_at=i-tail, surface_mm=gaps[name]*1000, palm_mm=palm*1000,
                left_mm=gaps[near["L"]]*1000, right_mm=gaps[near["R"]]*1000,
                left_arm_mm=arms[0]*1000, right_arm_mm=arms[1]*1000,
                nose_mm=gaps["nose"]*1000, post_arm_mm=post_arm*1000,
                post_body_mm=post_body*1000, post_body_tick=when, post_body_part=post_part,
                matched=int(matched), closing=closing, impact_deg=rig.angle(normal, drive))
    if matched and all("spin" in row["state"] for row in rows[i-1:i+1]):
        info["slip_in"] = slip(incoming, velocity, normal, rows[i-1]["state"])
        info["slip_out"] = slip(outgoing, velocity, normal, rows[i]["state"])
        if fit is not None:
            spin = rig.sub(rig.vec(rows[i]["state"]["spin"]), rig.vec(rows[i-1]["state"]["spin"]))
            pads = ((gaps[k], centres[k][0], motion.difference(b, a, motion.HZ))
                    for (_, a, _), (k, b, _) in zip(shell[1], shell[2])
                    if k.startswith(selected) and gaps[k] <= .022 and not (hand_only and "arm" in k))
            fit.update(surface_fit(hit, incoming, outgoing, spin, pads))
    if part in ("前臂", "双前臂") and max(arms) < .075:
        # Sideways offset on the platform, measured towards the right arm.
        # For a pass, compare drive to this plane as well as the first pad.
        k = min((k for k in gaps if "arm" in k), key=gaps.get)[1:]
        left, right = (centres[s+k][0] for s in "LR")
        across = rig.unit(rig.sub(right, left))
        info["platform_mm"] = 1000*rig.dot(rig.sub(hit, mix(left, right, .5)), across)
        wrists = mix(centres["Larm0"][0], centres["Rarm0"][0], .5)
        elbows = mix(centres["Larm9"][0], centres["Rarm9"][0], .5)
        plane = rig.unit(cross(across, rig.sub(elbows, wrists)))
        info["platform_deg"] = math.degrees(math.acos(min(1., abs(rig.dot(plane, drive)))))
    flags = []
    # Review values in mm. Modest indentation during a catch is plausible.
    # Large incursions into head/chest after a strike require a second check.
    if post_body < -.025:
        flags.append("body-overlap")
    if post_arm < -.035:
        flags.append("arm-overlap")
    if gaps["nose"] < -.010:
        flags.append("nose")
    if gaps[name] > .005:
        flags.append("skin-gap")
    info["flags"] = ",".join(flags)
    if with_release and report["passed"]:
        info.update(release(h, frames, shell, sides))
    return info, incoming, outgoing, coords, separation, math.dist(hit, surface)


def launch(rows, model=None):
    """Compare the final supported stride with the first airborne step.

    Estimate impulse per unit mass over 8.33 ms. Friction opposes motion only
    while there is support. A large horizontal change with little net vertical
    reaction is worth a second look. This is not a measured shoe coefficient.
    """
    def grounded(row):
        return bool(row["state"]["grounded"]) if model else bool(int(row["grounded"]))

    def upwards(row):
        return row["state"]["movement"]["y"] if model else float(row["root_vy"])

    def centre(row):
        # FlightMotion uses the same segment weights as the visual review
        # except that the entire hand is placed at the wrist.
        if model:
            p, _ = model.project(row)
            c = rig.centre(p)
            for s in "LR":
                c = rig.add(c, rig.mul(rig.sub(p[s+"hand"], p[s+"palm"]), .003))
        else:
            c = motion.centre(row)
            for s in "LR":
                c = rig.add(c, motion.difference(motion.point(row, s+"wrist"),
                                                 motion.point(row, s+"palm"), .003))
        return c

    result = {}
    for i in range(7, len(rows)-1):
        # Horizontal dives have a separate support model.
        if not grounded(rows[i-1]) or grounded(rows[i]) or upwards(rows[i]) < .5:
            continue
        points = [centre(row) for row in rows[i-7:i+2]]
        v = [motion.difference(b, a, motion.HZ) for a, b in zip(points, points[1:])]
        changes = [motion.difference(b, a) for a, b in zip(v, v[1:])]
        def flat(a):
            return math.hypot(a[0], a[2])
        jump = flat(changes[-2])
        if jump < result.get("edge_dv", -1):
            continue
        reaction = changes[-2][1] + 9.81/motion.HZ
        # Retain both sides of a one-frame discontinuity as well as the
        # earlier trend. A true jump can have a large vertical impulse.
        result = dict(takeoff=int(rows[i]["tick"]), h_minus6=flat(v[0]),
                      h_minus1=flat(v[-3]), h_edge=flat(v[-2]), h_air=flat(v[-1]),
                      plant_peak_dv=max(map(flat, changes[:-2])), edge_dv=jump,
                      vertical_reaction=reaction, abrupt=int(jump>.75 and jump>1.2*reaction))
    return result


def samples(path, with_launch=False, with_release=False, with_fit=False):
    """CSV and replay exports both record the swept forearm, in court space."""
    if path.suffix.lower() == ".csv":
        if with_fit:
            raise ValueError("--surface-fit requires full tracks with finger poses")
        if with_release:
            raise ValueError("--release requires full tracks with finger poses")
        for cut, rows in motion.cuts(path):
            yield cut, rows, launch(rows) if with_launch else {}
        return
    h, rows, _ = rig.read_take(path)
    rig.validate(h, rows)
    # Keep the filename for exports. A rerun can have a different report number.
    cut = path.name.rsplit(".json", 1)[0]
    contact, landing = h["contact"], h["landing"]
    out = []
    for i, row in enumerate(rows):
        state = row["state"]
        hit = 0 <= contact <= i
        sample = dict(tick=i, contact=int(hit), active_hit=int(hit and h["report"]["passed"]),
                      net_hits=state["netHits"], ball_landed=int(0 <= landing <= i))
        for joint, key in (("ball_", "ball"), ("ball_v", "velocity"),
                           ("Lelbow_", "leftElbow"), ("Lpalm_", "leftHand"),
                           ("Relbow_", "rightElbow"), ("Rpalm_", "rightHand")):
            for axis in "xyz":
                value = state[key][axis]
                if not math.isfinite(value):
                    raise ValueError(f"Invalid {key} at {i}")
                sample[joint+axis] = value
        out.append(sample)
    if contact >= 0:
        fit = {} if with_fit else None
        out[contact]["skin"] = probe(h, rows, with_release, fit)
        if fit:
            out[contact]["fit"] = fit
    yield cut, out, launch(rows, rig.Rig(h)) if with_launch else {}


def arm(rows, i, side):
    # At impact, project the ball centre on elbow -> palm. Carry that same
    # material point through neighbouring frames. Reprojecting each frame
    # would measure motion of the ball along the arm. Fraction > 1 indicates
    # possible finger contact, for which the palm is only a proxy.
    a = motion.point(rows[i], side+"elbow")
    axis = motion.difference(motion.point(rows[i], side+"palm"), a)
    if rig.dot(axis, axis) < 1e-8:
        raise ValueError(f"Degenerate {side} forearm at tick {rows[i]['tick']}")
    ball = motion.point(rows[i], "ball")
    fraction = rig.dot(motion.difference(ball, a), axis) / rig.dot(axis, axis)
    w = max(0, min(1, fraction))
    points = [tuple((1-w)*p+w*q for p, q in zip(motion.point(r, side+"elbow"),
                                                motion.point(r, side+"palm")))
              for r in rows[i-2:i+2]]
    return math.dist(ball, points[2]), side, fraction, points


def estimate(rows):
    # Each cut has one player/ball event. Both flags latch after first touch.
    i = next((k for k, row in enumerate(rows) if int(row["contact"])), None)
    if i is None:
        return dict(state="no-hit")
    row = rows[i]
    result = dict(tick=int(row["tick"]), frame=row.get("frame", ""))
    probe_data = row.get("skin")
    if probe_data:
        details, incoming, outgoing, coords, separation, dist = probe_data
        result.update(details)
    if not int(row["active_hit"]):
        if probe_data:
            result["separating"] = separation
            result.update(row.get("fit", {}))
        return dict(result, state="passive")
    if i < 2 or i+CUSHION >= len(rows):
        return dict(result, state="partial")

    # A net/floor collision can be a second impulse. Never classify that
    # as a buffered hand release, or mistake a net-first save for a foul.
    window = rows[i-1:i+CUSHION+1]
    if any(int(r["ball_landed"]) or int(r["net_hits"]) != int(window[0]["net_hits"])
           for r in window):
        return dict(result, state="mixed")
    velocities = [tuple(float(r["ball_v"+a]) for a in "xyz") for r in window]
    before, after = velocities[:2]
    delta = motion.difference(after, before)
    change = rig.length(delta)
    if change < .001:
        return dict(result, state="no-impulse")
    # A real buffered touch has several sizeable velocity changes leading
    # to its release. A low platform and an overhead set can share a drill.
    later = [math.dist(a, b) for a, b in zip(velocities[1:], velocities[2:])]
    if sum(dv > max(.35, .2*change) for dv in later) >= 2:
        # At first contact the report's outgoing value is a later target.
        result.pop("slip_out", None)
        return dict(result, state="buffered")

    # A buffered set has no single separating instant on the first tick.
    # For an identified single impact use the solver's launch velocities
    # and the material point, not the already departed frame-end ball.
    if probe_data and result["matched"]:
        before, after = incoming, outgoing
        result.update(row.get("fit", {}))
        result["separating"] = separation
        points = coords
        side, fraction = result["probe"][0], ""
    else:
        dist, side, fraction, points = min(arm(rows, i, s) for s in "LR")
    n = rig.unit(motion.difference(after, before))
    vin, vout = rig.dot(before, n), rig.dot(after, n)
    reference = (vin+vout)/2
    # u0 ends at the first changed ball velocity. Allow a one-tick offset
    # for swept contact and the sampling boundary. Keep all three in CSV.
    speeds = [rig.dot(motion.difference(b, a, motion.HZ), n) for a, b in zip(points, points[1:])]
    gap = reference-max(speeds)
    state = "check" if gap > CHECK else "near" if gap > NEAR else "ok"
    return dict(result, state=state, arm=side, fraction=fraction, separation_m=dist,
                vin=vin, vout=vout, reference=reference, u_minus1=speeds[0],
                u0=speeds[1], u_plus1=speeds[2], gap=gap)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("traces", type=Path, nargs="+", help="joints.csv, feedback JSON, .jsonl.gz or tracks directory")
    parser.add_argument("--csv", type=Path, help="Write all cuts and their status")
    parser.add_argument("--all", action="store_true", help="Show unflagged and excluded cuts too")
    parser.add_argument("--launch", action="store_true", help="Review the six physics ticks before take-off")
    parser.add_argument("--release", action="store_true",
                        help=f"Inspect extra impulses on full tracks. With --strict fail above {OPEN_MM} mm of clearance")
    parser.add_argument("--surface-fit", action="store_true",
                        help="Review nearby contact normals and spin on full tracks. Does not affect --strict")
    parser.add_argument("--check-skin", action="store_true",
                        help="Require full-track probes, fail on >25 mm body or >35 mm arm overlap")
    parser.add_argument("--strict", action="store_true",
                        help="Exit 1 for checks, missing impulse or no scored touch, 2 for input errors")
    args = parser.parse_args()
    records = []
    path = args.traces[0]
    try:
        for path in rig.inputs(args.traces):
            if args.csv and (path.resolve() == args.csv.resolve() or
                             path.suffix.lower() == ".json" and path.with_suffix(".jsonl.gz").resolve() == args.csv.resolve()):
                parser.error("Output CSV would overwrite input")
            for cut, rows, plant in samples(path, args.launch, args.release, args.surface_fit):
                records.append(dict(source=str(path), cut=cut, **estimate(rows), **plant))
        if not records:
            parser.error("No cuts found")
        if args.csv:
            path = args.csv
            with args.csv.open("w", encoding="utf-8", newline="") as stream:
                columns = FIELDS+(RELEASE_FIELDS if args.release else ())+(FIT_FIELDS if args.surface_fit else ())
                writer = csv.DictWriter(stream, fieldnames=columns)
                writer.writeheader()
                for r in records:
                    if "release_steps" in r:
                        r = dict(r, release_steps=json.dumps(r["release_steps"], separators=(",", ":")))
                    writer.writerow(r)
    except (OSError, EOFError, KeyError, ValueError, TypeError, IndexError, csv.Error, StopIteration) as exc:
        parser.error(f"Cannot review {path}: {exc}")

    counts = Counter(r["state"] for r in records)
    for r in records:
        if (args.all or r["state"] == "check" or r.get("flags") or r.get("abrupt")
                or r.get("release_steps") or r.get("fit_note")):
            label = f"{r['source']} {r['cut']} t{r.get('tick', '-')} {r['state']}"
            if "gap" in r:
                label += (" {arm} reference {reference:.2f}, arm -1/0/+1 "
                          "{u_minus1:.2f}/{u0:.2f}/{u_plus1:.2f}, gap {gap:.2f} m/s").format(**r)
            if r.get("probe"):
                label += " {probe} at {tick_at:.2f}, gap {surface_mm:.1f} mm {flags}".format(**r)
            if "fit_deg_22" in r:
                label += (" fit 12/22 mm: {fit_deg_12:.1f}/{fit_deg_22:.1f} deg, "
                          "lever offset {lever_mm_12:.1f}/{lever_mm_22:.1f} mm").format(**r)
            if r.get("fit_note"):
                label += " "+r["fit_note"]
            if r.get("takeoff") is not None:
                label += (" jump t{takeoff}, horizontal -6/-1/0/+1 "
                          "{h_minus6:.2f}/{h_minus1:.2f}/{h_edge:.2f}/{h_air:.2f}, "
                          "edge dv {edge_dv:.2f}, support {vertical_reaction:.2f} m/s").format(**r)
            print(label)
            for step in r.get("release_steps", ()):
                tag = " worst" if step["tick"] == r["release_tick"] else ""
                if step["gap_mm"] > OPEN_MM:
                    tag += " detached"
                print(("  t{tick}->{next} {probe} gap {gap_mm:+.1f} mm, hand {hand:+.2f}, "
                       "ball {ball:+.2f}, separating {separating:+.2f}, added {dv:.2f}, "
                       "remaining {remaining:.2f} m/s").format(next=step["tick"]+1, **step)+tag)
    scored = counts["ok"]+counts["near"]+counts["check"]
    print(f"{scored} single impulses / {len(records)} cuts", dict(counts))
    probed = sum("probe" in r for r in records)
    severe = sum("overlap" in r.get("flags", "") for r in records)
    if probed:
        print(f"{probed} surface probes, {severe} deep overlaps")
    if args.launch:
        leaps = [r for r in records if "takeoff" in r]
        print(f"{len(leaps)} jumping cuts, {sum(r['abrupt'] for r in leaps)} abrupt horizontal transitions")
    if args.surface_fit:
        fitted = [r for r in records if "fit_deg_22" in r]
        notes = Counter(r["fit_note"] for r in records if r.get("fit_note"))
        print(f"{len(fitted)} contact patches, review cues {dict(notes)}")
    measured = scored
    failed = counts["check"] > 0 or counts["no-impulse"] > 0
    if args.release:
        releases = [r for r in records if r.get("release_steps")]
        bad = sum(r["release_faults"] > 0 for r in releases)
        print(f"{len(releases)} releases, {bad} with impulses after separation (>{OPEN_MM} mm)")
        if releases:
            worst = max(releases, key=lambda r: r["release_gap_mm"])
            print(("Worst release {source} t{release_tick} {release_gap_mm:+.1f} mm, "
                   "remaining {release_remaining:.2f} m/s").format(**worst))
        # Reviewing a buffered set by itself is a valid strict release test.
        measured += len(releases)
        failed |= bad > 0
    return int((args.strict and (failed or not measured)) or (args.check_skin and (not probed or severe > 0)))


if __name__ == "__main__":
    sys.exit(main())
