"""Audit Project Volley skeletons in court space, independently of the game camera.

    python Tools/anatomy_review.py Feedback --json baseline.json
    python Tools/anatomy_review.py trial.jsonl.gz --ticks 320:420 --focus hands --csv hand.csv
    python Tools/anatomy_review.py tracks --extended --json joint-detail.json --csv detail.csv
    python Tools/anatomy_review.py tracks/ATK-002-27.jsonl.gz --extended --ticks 305:325

The thresholds below are review heuristics for this rig, not medical range-of-
motion limits. Interior angles approach 180 degrees in extension. Wrist bend
is zero along the forearm. Per-tick changes belong to the later tick. The
focus labels suggest a replay view. Neither camera nor motor yaw is a joint.
With --extended, signed rotations and depth estimates are also exported.
These diagnostics do not change the existing thresholds or the exit status.
JSON trials[].extended has the signed peak of each measure by absolute value.
CSV has the corresponding time series. Rotations are in degrees per tick at
120 Hz for turn, twist and twist change. Wrist deviation is positive toward
the thumb. Positive body overlap means a hand or forearm landmark entered
the estimated section. The ankle gap measures misalignment of the shoe joint
and the shin endpoint. Confirm these estimates in both replay views.

For exported reproductions choose the filename to match the original trial.
The --number filter uses report.number, which may be a new run number.
"""
import argparse
from bisect import bisect_right
import csv
import gzip
import json
import math
from pathlib import Path
import sys

if __package__:
    from . import trajectory
else:
    import trajectory


def read_take(path):
    if path.suffix.lower() == ".json":
        note, h, rows = trajectory.load(path)
        if not h:
            raise ValueError("No trajectory attached")
        return h, rows, note["telemetry"]
    with gzip.open(path, "rt", encoding="utf-8-sig") as stream:
        h = json.loads(stream.readline())
        if h["format"] != "ProjectVolley/1" or not 0 < h["count"] <= 1440:
            raise ValueError("Unknown trajectory format or invalid frame count")
        rows = [json.loads(stream.readline()) for _ in range(h["count"])]
        if json.loads(stream.readline()) != {"complete": len(rows)} or stream.read():
            raise ValueError("Bad trajectory footer")
    return h, rows, h["report"]


def validate(h, rows):
    if h["hz"] != 120 or not 0 < len(rows) <= 1440:
        raise ValueError("Invalid or unsupported sampling rate or duration")
    for name in ("launch", "contact", "landing", "bookmark"):
        tick = h.get(name, -1)
        if not isinstance(tick, int) or not -1 <= tick < len(rows):
            raise ValueError(f"Invalid {name} tick")
    # Check the whole stream even when the user selects a small tick range.
    for tick, row in enumerate(rows):
        if row["tick"] != tick or len(row["local"]) != len(h["nodes"]):
            raise ValueError(f"Missing tick or joint at tick {tick}")


def vec(data):
    return data["x"], data["y"], data["z"]


def add(a, b):
    return a[0]+b[0], a[1]+b[1], a[2]+b[2]


def sub(a, b):
    return a[0]-b[0], a[1]-b[1], a[2]-b[2]


def mul(a, k):
    return a[0]*k, a[1]*k, a[2]*k


def dot(a, b):
    return a[0]*b[0] + a[1]*b[1] + a[2]*b[2]


def length(v):
    return math.sqrt(dot(v, v))


def unit(v):
    return mul(v, 1/max(length(v), 1e-10))


def angle(a, b):
    return math.degrees(math.acos(max(-1, min(1, dot(unit(a), unit(b))))))


def rotate(q, v):
    a, b, c, w = q
    x, y, z = v
    u, t, s = 2*(b*z-c*y), 2*(c*x-a*z), 2*(a*y-b*x)
    return x+w*u+b*s-c*t, y+w*t+c*u-a*s, z+w*s+a*t-b*u


def product(q, r):
    a, b, c, d = q
    x, y, z, w = r
    return (d*x+a*w+b*z-c*y, d*y-a*z+b*w+c*x,
            d*z+a*y-b*x+c*w, d*w-a*x-b*y-c*z)


def inverse(q):
    return -q[0], -q[1], -q[2], q[3]


def relative(q, r):
    return product(inverse(q), r)


def turn(q):
    # q and -q encode the same rotation.
    return math.degrees(2*math.atan2(length(q), abs(q[3])))


def axial(q):
    # Remove the swing of the bone before measuring twist about local +Y.
    # A 180-degree swing has no unique twist. Report the swing separately.
    return math.degrees(2*math.atan2(abs(q[1]), abs(q[3]))) if q[1]**2 + q[3]**2 > 1e-10 else 0


UP = (0, 1, 0)
FORWARD = (0, 0, 1)
SIDES = (("L", "Left"), ("R", "Right"))
DIGITS = (("thumb", .025), ("index", .020), ("middle", .021), ("ring", .020), ("little", .017))


class Rig:
    """Resolve the named bones once. Legs in the original rig have duplicate names."""
    def __init__(self, h):
        self.parents = h["parents"]
        names = h["nodes"]
        if len(self.parents) != len(names) or not names or self.parents[0] != -1 or any(
                not isinstance(p, int) or not 0 <= p < i for i, p in enumerate(self.parents[1:], 1)):
            raise ValueError("Invalid parent hierarchy")
        index = {}

        def register(key, name, side=None):
            found = [i for i, node in enumerate(names) if node == name]
            if side is not None and len(found) == 2:
                index[key] = found[side]
            elif len(found) == 1 and side is None:
                index[key] = found[0]
            else:
                raise ValueError("Missing or ambiguous bone " + name)

        for key, name in (("hip", "Shorts"), ("chest", "Raglan jersey"), ("head", "Head")):
            register(key, name)
        for i, (s, full) in enumerate(SIDES):
            for key, name in (("thigh", "Thigh"), ("shin", "Calf and knee pad"), ("shoe", "Court shoe")):
                register(s+key, name, i)
            for key, name in (("upper", "upper arm"), ("fore", "forearm"), ("hand", "hand")):
                register(s+key, full+" "+name)
            for digit, _ in DIGITS:
                register(s+digit, full+" "+digit+" 3")
        self.index = index

    def project(self, row):
        """Use full scaled parent bases for positions, unit quaternions for directions."""
        if len(row["local"]) != len(self.parents):
            raise ValueError("Wrong joint count")
        positions, rotations, bases = [], [], []
        for pose, parent in zip(row["local"], self.parents):
            p, scale, rot = vec(pose["position"]), vec(pose["scale"]), pose["rotation"]
            q = (*vec(rot), rot["w"])
            n = math.sqrt(sum(x*x for x in q))
            if not (.99 < n < 1.01 and max(map(abs, p+scale)) < 1000 and
                    all(math.isfinite(x) for x in p+scale)):
                raise ValueError(f"Invalid transform at tick {row['tick']}")
            q = tuple(x/n for x in q)
            axes = (rotate(q, (scale[0], 0, 0)), rotate(q, (0, scale[1], 0)),
                    rotate(q, (0, 0, scale[2])))
            if parent >= 0:
                x, y, z = bases[parent]

                def project(v):
                    return add(add(mul(x, v[0]), mul(y, v[1])), mul(z, v[2]))

                p = add(positions[parent], project(p))
                axes = tuple(project(a) for a in axes)
                q = product(rotations[parent], q)
            positions.append(p)
            rotations.append(q)
            bases.append(axes)
        points = {key: positions[i] for key, i in self.index.items()}
        pose = {key: rotations[i] for key, i in self.index.items()}
        pose["root"] = rotations[0]
        for s, full in SIDES:
            points[s+"ankle"] = add(points[s+"shin"], bases[self.index[s+"shin"]][1])
            # ReplayCamera.Hands frames this geometric point. The simulation's
            # swept proxy may be the wrist or an offset partway along the hand.
            points[s+"palm"] = add(points[s+"hand"], mul(bases[self.index[s+"hand"]][2], .065))
            points[s+"proxy"] = vec(row["state"][full.lower()+"Hand"])
            for digit, extent in DIGITS:
                key = s+digit
                distal = self.index[key]
                middle = self.parents[distal]
                points[key+"Base"] = positions[self.parents[middle]]
                points[key+"Mid"] = positions[middle]
                pose[key+"Base"] = rotations[self.parents[middle]]
                pose[key+"Mid"] = rotations[middle]
                points[key+"Tip"] = add(points[key], mul(bases[distal][2], extent))
        return points, pose


def centre(p):
    # Same segment masses as motion_review.centre, using the visible palms.
    value = add(mul(p["head"], .08), mul(p["hip"], .25))
    for s, _ in SIDES:
        for key, w in (("upper", .139), ("fore", .022), ("hand", .011), ("palm", .003),
                       ("thigh", .05), ("shin", .0725), ("ankle", .03), ("shoe", .0075)):
            value = add(value, mul(p[s+key], w))
    return value


def hinge(a, b, c):
    axis = unit(sub(c, a))
    bend = sub(b, a)
    pole = sub(bend, mul(axis, dot(axis, bend)))
    return angle(sub(a, b), sub(c, b)), axis, pole


def pole_turn(previous, current):
    """Carry the old bend plane along the shortest change of limb direction."""
    _, old, before = previous
    _, new, after = current
    denom = 1+dot(old, new)
    if min(length(before), length(after)) < .025 or denom < .001:
        return None  # Nearly straight or antiparallel, no reliable bend side.
    transported = sub(before, mul(add(old, new), dot(before, new)/denom))
    return angle(transported, after)


# Selected (height, half-width, half-depth, forward offset) sections in mm
# from AthletePortrait and AthleteUniform. Ignore folds, tapes and hair.
PROFILES = {
    "head": ((-125, 1, 1, 79), (-117, 28, 44, 51), (-103, 47, 61, 39), (-84, 67, 78, 28),
             (-66, 79, 91, 20), (-48, 88, 97, 16), (-34, 94, 101, 12), (-20, 98, 106, 8),
             (-9, 99, 107, 5), (10, 101, 109, 4), (29, 104, 112, 3), (56, 104, 113, 0),
             (90, 100, 107, -3), (127, 80, 87, -6), (153, 44, 48, -8), (161, 1, 1, -9)),
    "chest": ((36, 139, 97, 0), (69, 179, 138, 0), (104, 177, 126, 0), (126, 181, 134, 0),
              (175, 171, 123, 0), (214, 169, 122, 0), (261, 171, 121, 0), (319, 184, 130, 2),
              (363, 191, 137, 5), (419, 206, 141, 5), (458, 219, 136, 3), (492, 209, 125, 0),
              (520, 186, 115, 0), (541, 144, 95, 0), (554, 103, 85, 0), (570, 10, 12, 0)),
    "hip": ((-111, 118, 81, 0), (-75, 162, 120, -10), (-25, 182, 140, -10),
            (14, 181, 146, -6), (65, 173, 131, 0), (116, 156, 113, 0)),
}


def inside_profile(points, centre, rotation, profile):
    """Depth of the innermost sampled centreline point, not a mesh collision."""
    depth = 0
    for point in points:
        x, y, z = mul(rotate(rotation, sub(point, centre)), 1000)
        if y <= profile[0][0] or y >= profile[-1][0]:
            continue
        j = bisect_right(profile, (y, math.inf))
        a, b = profile[j-1], profile[j]
        t = (y-a[0])/(b[0]-a[0])
        w, d, shift = (x0+(x1-x0)*t for x0, x1 in zip(a[1:], b[1:]))
        fill = math.hypot(x/w, (z-shift)/d)
        depth = max(depth, min((1-fill)*min(w, d), y-profile[0][0], profile[-1][0]-y))
    return depth


def signed_twist(delta):
    """Signed shortest twist in the forearm's frame, along local +Y."""
    if delta[1]**2 + delta[3]**2 < 1e-10:
        return None
    return (math.degrees(2*math.atan2(delta[1], delta[3]))+180) % 360-180


def extended_metrics(p, q, cache, live):
    """Independent signed projections and contact checks for close-up review."""
    out = {}
    for s, _ in SIDES:
        side = 1 if s == "R" else -1
        elbow, wrist = p[s+"fore"], p[s+"hand"]
        hand, shoe = q[s+"hand"], q[s+"shoe"]
        fore = rotate(inverse(hand), unit(sub(wrist, elbow)))
        # +Z runs along the fingers. Positive flexion points to the palm.
        # Mirror lateral deviation so the thumb side is positive for both hands.
        out[s+"wrist_flex_deg"] = math.degrees(math.atan2(fore[1], fore[2]))
        out[s+"wrist_deviation_deg"] = side*math.degrees(math.asin(max(-1, min(1, fore[0]))))
        local = relative(q[s+"fore"], hand)
        root_hand = relative(q["root"], hand)
        twist = jump = hand_step = wrist_step = None
        if s in cache:
            prev, last_hand, last_twist = cache[s]
            delta = product(local, inverse(prev))
            twist = signed_twist(delta)
            if last_twist is not None and twist is not None:
                jump = (twist-last_twist+180) % 360-180
            hand_step = turn(relative(last_hand, root_hand))
            wrist_step = turn(delta)
        cache[s] = local, root_hand, twist
        out[s+"hand_turn_deg"] = hand_step
        out[s+"wrist_turn_deg"] = wrist_step
        out[s+"wrist_twist_deg"] = twist
        out[s+"wrist_twist_change_deg"] = jump
        ankle = p[s+"ankle"]
        up = rotate(inverse(shoe), unit(sub(p[s+"shin"], ankle)))
        out[s+"ankle_tilt_deg"] = angle(UP, up)
        out[s+"ankle_roll_deg"] = side*math.degrees(math.asin(max(-1, min(1, up[0]))))
        shoe_joint = add(p[s+"shoe"], rotate(shoe, (0, .097, 0)))
        out[s+"ankle_gap_mm"] = 1000*math.dist(ankle, shoe_joint)
        fingers = [p[s+digit+k] for digit, _ in DIGITS for k in ("Base", "Mid", "", "Tip")]
        palm = [p[s+"palm"], wrist, *fingers]
        arm = [add(elbow, mul(sub(wrist, elbow), t)) for t in (0, .25, .5, .75)]
        for name, profile in PROFILES.items():
            rot = inverse(q[name])
            out[s+"hand_"+name+"_mm"] = inside_profile(palm, p[name], rot, profile)
            out[s+"fore_"+name+"_mm"] = inside_profile(arm, p[name], rot, profile)
        out[s+"finger_floor_mm"] = max(0, -1000*min(x[1] for x in fingers))
        depth = .105-min(math.dist(x, p["ball"]) for x in fingers)
        out[s+"finger_ball_mm"] = max(0, 1000*depth) if live else None
    return out


def measurements(h, rows):
    rig = Rig(h)
    hz, contact = h["hz"], h["contact"]
    validate(h, rows)
    old, last_q, last_joints, prior = None, {}, {}, {}
    last_v = None
    for tick, row in enumerate(rows):
        state = row["state"]
        p, q = rig.project(row)
        p["com"], p["root"], p["ball"] = centre(p), vec(state["feet"]), vec(state["ball"])
        if not all(math.isfinite(x) for value in p.values() for x in value):
            raise ValueError(f"Non-finite point at tick {tick}")
        prev = old if old is not None else p
        data = dict(tick=tick, clock_s=state["clock"], grounded=int(state["grounded"]),
                    locked=int(state.get("locked", False)), camera=state.get("camera"),
                    contact=int(contact == tick))

        def velocity(key):
            return mul(sub(p[key], prev[key]), hz)

        v = velocity("com")
        for k, a in enumerate("xyz"):
            data["com_"+a+"_m"] = p["com"][k]
            data["com_v"+a+"_mps"] = v[k] if tick else None
        data["com_dv_mps"] = length(sub(v, last_v)) if last_v else None
        flight = tick and not state["grounded"] and not rows[tick-1]["state"]["grounded"]
        data["air_com_drift_mps"] = math.dist(v, velocity("root")) if flight else None
        last_v = v if tick else None
        data["head_height_m"] = p["head"][1]
        data["head_speed_mps"] = length(velocity("head")) if tick else None
        for child, base in (("head", "chest"), ("chest", "hip")):
            rot = relative(q[base], q[child])
            data[child+"_relative_deg"] = turn(rot)
            data[child+"_turn_deg"] = turn(relative(last_q[child], rot)) if tick else None
            last_q[child] = rot
        live = (0 <= h["launch"] <= tick and (h["landing"] < 0 or tick <= h["landing"]))
        for s, _ in SIDES:
            shoulder, elbow, wrist = (p[s+k] for k in ("upper", "fore", "hand"))
            hip, knee, ankle = (p[s+k] for k in ("thigh", "shin", "ankle"))
            for label, a, b, c in (("elbow", shoulder, elbow, wrist), ("knee", hip, knee, ankle)):
                key = s+label
                opening, axis, pole = hinge(a, b, c)
                # A turn of the entire torso or pelvis cannot reverse a hinge.
                base = inverse(q["hip" if label == "knee" else "chest"])
                joint = opening, rotate(base, axis), rotate(base, pole)
                data[key+"_deg"] = joint[0]
                data[key+"_step_deg"] = abs(joint[0]-last_joints[key][0]) if tick else None
                data[key+"_pole_deg"] = pole_turn(last_joints[key], joint) if tick else None
                if label == "knee":
                    # Posterior knee offset is only a cue during a roll or a side step.
                    data[key+"_back_mm"] = -1000*joint[2][2]
                last_joints[key] = joint
            for part, a, b, nominal in (("upper", shoulder, elbow, .315), ("fore", elbow, wrist, .315),
                                         ("thigh", hip, knee, .427), ("shin", knee, ankle, .427)):
                key = s+part
                size = 1000*math.dist(a, b)
                data[key+"_mm"] = size
                data[key+"_error_mm"] = abs(size-1000*nominal)
                data[key+"_step_mm"] = abs(size-prior[key+"_mm"]) if tick else None
                if part in ("thigh", "shin"):
                    rot = relative(q["hip"], q[key])
                    delta = relative(last_q.get(key, rot), rot)
                    data[key+"_twist_deg"] = axial(delta) if tick else None
                    data[key+"_swing_deg"] = angle(UP, rotate(delta, UP)) if tick else None
                    last_q[key] = rot
            hand = rotate(q[s+"hand"], FORWARD)
            data[s+"wrist_bend_deg"] = angle(sub(wrist, elbow), hand)
            data[s+"wrist_speed_mps"] = length(velocity(s+"hand")) if tick else None
            data[s+"palm_speed_mps"] = length(velocity(s+"palm")) if tick else None
            data[s+"palm_proxy_mm"] = 1000*math.dist(p[s+"palm"], p[s+"proxy"])
            data[s+"shoe_speed_mps"] = length(velocity(s+"shoe")) if tick else None
            # Section heights of the centreline outsole from BuildShoe.
            sole = min(p[s+"shoe"][1]+rotate(q[s+"shoe"], (0, y, z))[1] for y, z in
                       ((.005, -.084), (0, -.039), (0, .135), (.004, .161), (.011, .183), (.024, .198)))
            data[s+"sole_depth_mm"] = -1000*sole
            # Bone landmarks inside the ball are a conservative overlap estimate.
            # Never use a collision proxy's artificial radius to infer penetration.
            gap = min(math.dist(p["ball"], p[s+k]) for k in
                      ["hand", "palm"] + [d+t for d, _ in DIGITS for t in ("", "Tip")]) - .105
            data[s+"hand_ball_mm"] = 1000*gap if live else None
            data[s+"miss_depth_mm"] = -1000*gap if live and contact < 0 and tick > h["launch"]+3 else None
            data[s+"hit_depth_mm"] = -1000*gap if live and 0 <= contact <= tick <= contact+6 else None
        if not all(x is None or math.isfinite(x) for x in data.values()):
            raise ValueError(f"Non-finite measure at tick {tick}")
        yield data, p, q
        old, prior = p, data


def hit_metrics(h, previous, p, q, actual):
    """Project the reported launch and the actual contact tick separately.

    A compliant set releases over multiple ticks. A proxy's radial normal can
    differ from the visible palm normal, particularly on a fist or a forearm.
    """
    i, t, hz = h["contact"], h["report"], h["hz"]
    if i <= 0 or "outgoing" not in t or "incoming" not in t:
        return None
    before, after = vec(t["incoming"]), vec(t["outgoing"])
    dv = sub(after, before)
    if length(dv) < 1e-6:
        return None
    # Some solvers save a swept intersection, others save the end of the tick.
    # Reconstruct the approximate fraction using the distance the ball travelled.
    f = min(1, math.dist(p["ball"], previous["ball"])*hz/max(length(before), .001))
    part = t.get("bodyPart", "")
    contact = {"part": part, "fraction": f, "delta_v_mps": length(dv),
               "release_difference_mps": math.dist(actual, after)}
    for s, _ in SIDES:
        if (s == "L" and part.startswith("右")) or (s == "R" and part.startswith("左")):
            continue
        proxy = s+"proxy"
        delta = sub(p[proxy], previous[proxy])
        normal = unit(sub(p["ball"], add(previous[proxy], mul(delta, f))))
        v = mul(sub(p[s+"palm"], previous[s+"palm"]), hz)
        contact[s] = dict(
            palm_along_impulse_mps=dot(v, unit(dv)),
            palm_normal_impulse_deg=angle(rotate(q[s+"hand"], (0, -1, 0)), dv),
            proxy_normal_impulse_deg=angle(normal, dv),
            approach_mps=dot(sub(before, mul(delta, hz)), normal),
            tick_separation_mps=dot(sub(actual, mul(delta, hz)), normal),
            separation_mps=dot(sub(after, mul(delta, hz)), normal))
    return contact


# (view, direction, review, severe). Degrees and length changes are per 120 Hz
# tick. Keep ambiguous findings out of strict mode. A deep crouch, near-straight
# arm or a negative projected hand speed is not, on its own, a reversed joint.
def rules():
    limits = {
        "head_relative_deg": ("body", "max", 88, 122),
        "chest_relative_deg": ("body", "max", 75, 115),
        "head_turn_deg": ("body", "max", 14, 36),
        "chest_turn_deg": ("body", "max", 12, 32),
        "head_speed_mps": ("body", "max", 9, 16),
        "com_dv_mps": ("body", "max", 2.5, 8),
        "air_com_drift_mps": ("body", "max", 1, None),
    }
    for s, _ in SIDES:
        for key, view in (("elbow", "hands"), ("knee", "body")):
            limits[s+key+"_deg"] = (view, "min", 32, 14)
            limits[s+key+"_step_deg"] = (view, "max", 21, 42)
            limits[s+key+"_pole_deg"] = (view, "max", 38, 95)
        limits[s+"knee_back_mm"] = ("body", "max", 50, None)
        for key in ("upper", "fore", "thigh", "shin"):
            leg = key in ("thigh", "shin")
            view = "body" if leg else "hands"
            limits[s+key+"_step_mm"] = (view, "max", 8, 24)
            limits[s+key+"_error_mm"] = (view, "max", 13 if leg else 25, 25 if leg else 42)
            if leg:
                limits[s+key+"_twist_deg"] = (view, "max", 35, 80)
                limits[s+key+"_swing_deg"] = (view, "max", 16, 35)
        limits[s+"shoe_speed_mps"] = ("body", "max", 14, 25)
        limits[s+"sole_depth_mm"] = ("body", "max", 8, 30)
        limits[s+"wrist_bend_deg"] = ("hands", "max", 88, 116)
        limits[s+"wrist_speed_mps"] = ("hands", "max", 18, 30)
        limits[s+"miss_depth_mm"] = ("hands", "max", 5, 30)
        limits[s+"hit_depth_mm"] = ("hands", "max", 28, 70)
    return limits


def analyse(h, rows, source, path, start, stop, limits, writer=None, extended=False):
    meta = h["report"]
    drill, number = meta["drill"], meta.get("number", 0)
    record = dict(file=path.name, drill=drill, number=number, build=meta.get("build"),
                  source_view=(source.get("replay") or {}).get("camera") or source.get("view"),
                  launch=h["launch"], contact=h["contact"], landing=h["landing"],
                  bookmark=h.get("bookmark"), ticks=[start, min(stop, len(rows)-1)],
                  peaks={}, events=[], impact=None)
    open_events, cache = {}, {}
    if extended:
        record["extended"] = {}
    previous = None
    for data, p, q in measurements(h, rows):
        tick = data["tick"]
        if tick > stop:
            break
        if extended and tick >= start-2:
            extra = extended_metrics(p, q, cache, data["Lhand_ball_mm"] is not None)
            data.update(extra)
        if start <= tick:
            if extended:
                for key, value in extra.items():
                    peak = record["extended"].get(key)
                    if value is not None and (peak is None or abs(value) > abs(peak["value"])):
                        record["extended"][key] = dict(tick=tick, value=value)
            if writer is not None:
                writer(dict(file=path.name, drill=drill, number=number, **data))
            if tick == h["contact"]:
                record["impact"] = hit_metrics(h, previous, p, q, vec(rows[tick]["state"]["velocity"]))
            for key, (focus, direction, warn, severe) in limits.items():
                value = data[key]
                sign = 1 if direction == "max" else -1
                peak = record["peaks"].get(key)
                if value is not None and (peak is None or sign*(value-peak["value"]) > 0):
                    record["peaks"][key] = dict(tick=tick, value=value)
                if value is None or sign*(value-warn) <= 0:
                    open_events.pop(key, None)
                    continue
                if key not in open_events:
                    event = dict(metric=key, focus=focus, severity="review",
                                 start=tick, tick=tick, value=value)
                    record["events"].append(event)
                    open_events[key] = event
                event = open_events[key]
                event["end"] = tick
                if sign*(value-event["value"]) > 0:
                    event.update(tick=tick, value=value)
                if severe is not None and sign*(value-severe) > 0:
                    event["severity"] = "severe"
        previous = p
    return record


def show(record, focus):
    events = record["events"]
    count = sum(e["severity"] == "severe" for e in events)
    print(f"{record['drill']} #{record['number']}  t{record['ticks'][0]}-{record['ticks'][1]}"
          f"  hit {record['contact']}  severe {count}  review {len(events)-count}")
    for view in ("body", "hands"):
        if focus not in ("all", view):
            continue
        # Collapse repeated warnings for the same metric in the terminal.
        peak_keys = sorted({e["metric"] for e in events if e["focus"] == view})
        severe = {e["metric"] for e in events if e["severity"] == "severe"}
        if peak_keys:
            peaks = record["peaks"]
            print("  "+view, " ".join(
                f"{'!' if k in severe else ''}{k}={peaks[k]['value']:.1f}@{peaks[k]['tick']}"
                for k in peak_keys))
    if "extended" in record:
        extra = record["extended"]
        for s, _ in SIDES:
            labels = ("wrist_deviation_deg", "wrist_twist_deg", "wrist_twist_change_deg",
                      "ankle_tilt_deg", "ankle_gap_mm")
            keys = [s+k for k in labels if s+k in extra and
                    (focus == "all" or (focus == "body") == k.startswith("ankle"))]
            keys += [k for k in extra if k.startswith(s) and k.endswith("_mm")
                     and k not in keys and "ankle" not in k and extra[k]["value"] > 0 and focus != "body"]
            print("  detail", " ".join(f"{k}={extra[k]['value']:.1f}@{extra[k]['tick']}" for k in keys))
    impact = record["impact"]
    if impact and focus != "body":
        for s, _ in SIDES:
            if s in impact:
                side = impact[s]
                print(f"  {s} palm along impulse {side['palm_along_impulse_mps']:.2f} m/s,"
                      f" palm/proxy normal vs impulse {side['palm_normal_impulse_deg']:.1f}/"
                      f"{side['proxy_normal_impulse_deg']:.1f} deg,"
                      f" relative normal at contact {side['approach_mps']:.2f} -> "
                      f"{side['tick_separation_mps']:.2f} m/s")
    return count


def inputs(paths):
    # A directory may contain both feedback and its sidecar, or only exports.
    seen = set()
    for path in paths:
        for item in sorted(path.rglob("*.jsonl.gz")) if path.is_dir() else [path]:
            raw = item.with_suffix(".jsonl.gz") if item.suffix.lower() == ".json" else item
            if raw.resolve() not in seen:
                seen.add(raw.resolve())
                yield item


def tick_range(value):
    try:
        lo, hi = value.split(":")
        start, stop = int(lo or 0), int(hi or 1439)
        if 0 <= start <= stop:
            return start, stop
    except ValueError:
        pass
    raise argparse.ArgumentTypeError("Expected inclusive START:END ticks")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", type=Path, nargs="+", help="Feedback JSON, raw .jsonl.gz, or directory")
    parser.add_argument("--drill", action="append", help="Keep this drill ID. May be repeated")
    parser.add_argument("--number", action="append", type=int, help="Keep this trial number. May be repeated")
    parser.add_argument("--ticks", type=tick_range, default=(0, 1439), help="Inclusive tick range, e.g. 210:400")
    parser.add_argument("--focus", choices=("all", "body", "hands"), default="all",
                        help="Filter findings by suggested replay view. CSV retains all measures")
    parser.add_argument("--json", type=Path, help="Write thresholds, peaks, intervals and contact metrics")
    parser.add_argument("--csv", type=Path, help="Write one row of measures per tick")
    parser.add_argument("--extended", action="store_true",
                        help="Also export signed wrist motion, ankle alignment and approximate overlaps")
    parser.add_argument("--strict", action="store_true", help="Exit 1 on severe findings, 2 for input errors")
    args = parser.parse_args()
    limits = {key: rule for key, rule in rules().items() if args.focus in ("all", rule[0])}
    paths = list(inputs(args.paths))
    targets = [x.resolve() for x in (args.csv, args.json) if x]
    protected = set()
    for path in paths:
        note = path if path.suffix.lower() == ".json" else path.with_suffix("").with_suffix(".json")
        protected.update((path.resolve(), note.resolve(), note.with_suffix(".jsonl.gz").resolve()))
    if len(set(targets)) < len(targets) or protected.intersection(targets):
        parser.error("Output files must be distinct from each other and from the inputs")
    start, stop = args.ticks
    trials, severe = [], 0
    stream = writer = None

    def append(data):
        nonlocal stream, writer
        if writer is None:
            stream = args.csv.open("w", encoding="utf-8-sig", newline="")
            writer = csv.DictWriter(stream, fieldnames=list(data))
            writer.writeheader()
        writer.writerow(data)

    try:
        for path in paths:
            h, rows, source = read_take(path)
            if ((args.drill and h["report"]["drill"] not in args.drill) or
                    (args.number and h["report"].get("number") not in args.number) or start >= len(rows)):
                continue
            record = analyse(h, rows, source, path, start, stop, limits,
                             append if args.csv else None, args.extended)
            severe += show(record, args.focus)
            trials.append(record)
        if not trials:
            parser.error("No matching trials or ticks")
        if args.json:
            result = dict(format="ProjectVolley/anatomy-1", hz=120, severe=severe, trials=trials,
                          thresholds={k: dict(focus=f, direction=d, review=r, severe=s)
                                      for k, (f, d, r, s) in limits.items()})
            args.json.write_text(json.dumps(result, ensure_ascii=False, indent=2, allow_nan=False)+"\n",
                                 encoding="utf-8")
    except (OSError, EOFError, ValueError, TypeError, IndexError, KeyError, StopIteration, AttributeError) as exc:
        parser.error(f"{path.name}: {exc}")
    finally:
        if stream:
            stream.close()
    print(f"Reviewed {len(trials)} trials, {severe} severe intervals. ! marks severe peaks.")
    return int(args.strict and severe > 0)


if __name__ == "__main__":
    sys.exit(main())
