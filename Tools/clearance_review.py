"""Review overlapping limbs and sudden joint motion in Project Volley replays.

    python -B Tools/clearance_review.py tracks --json review.json --csv intervals.csv
    python -B Tools/clearance_review.py tracks/RUN-06-0.jsonl.gz --ticks 140:160 --contacts

Times are inclusive physics ticks at 120 Hz. Clock is the game's feed clock.
L and R always refer to the athlete. A feature describes the worst sample of
an interval. Signed elbow/knee motion is positive for extension. Wrist twist
is measured around the forearm's local +Y. The rate change compares two ticks.
Hold marks a pause in a swinging arm after impact and is advisory.

Contact includes adjacent surfaces or a shallow overlap. Overlap and axis
report progressively deeper centreline incursions. Finger-to-finger contact
in a normal clasp is deliberately omitted. These are rig-specific geometric
estimates, not mesh intersections or medical limits. Check both replay views.
The JSON and CSV retain contact intervals even without --contacts. Fractions
run from proximal (0) to distal (1) on the named bone or individual phalanx.
For a hand, value is the depth of its axis inside the target, in mm. For two
limbs it is the sum of their local radii minus the distance between their axes.
Adjacent bones at a knee can both register the same impact.
For hand/floor pairs the reported depth comes from the skinned hand vertices.
A positive skin_height_mm means clearance. axis_height_mm is the height of the
lowest hand joint or fingertip centre, which may be a different part of the hand.
--torso adds changes in world-space chest rotation and the bare arm against
the jersey. Jersey depth uses its elliptical cross sections, excluding folds,
trim and the shoulder seam. The reported ring offset is measured from the
elbow in bind pose, negative towards the shoulder. Thresholds screen replays.
"""
import argparse
from collections import Counter
import csv
from functools import lru_cache
from itertools import groupby
import json
import math
from pathlib import Path
import sys

if __package__:
    from . import anatomy_review as rig
else:
    import anatomy_review as rig


# Lower radii of the elliptical cross sections in AthleteUniform, in mm.
# Each sample is (fraction along bone, radius). A short tapered end keeps
# ordinary close wrists from counting as two intersecting lower arms.
RADII = {
    "thigh": ((0, 105), (.15, 109), (.33, 103), (.53, 98), (.54, 85),
              (.65, 81), (.72, 75), (.81, 67), (.89, 64), (1, 62)),
    "shin": ((0, 76), (.10, 71), (.20, 64), (.26, 59), (.34, 63), (.50, 56),
             (.62, 48), (.73, 42), (.83, 39), (1, 36)),
    "upper": ((0, 55), (.25, 52), (.49, 59), (.66, 58), (.81, 50), (1, 46)),
    "fore": ((0, 46), (.12, 49), (.29, 51), (.50, 43), (.65, 37), (.79, 31),
             (.89, 28), (1, 25)),
}
BONES = {"thigh": ("thigh", "shin"), "shin": ("shin", "ankle"),
         "upper": ("upper", "fore"), "fore": ("fore", "hand")}
PAIRS = (("Lshin", "Rshin"), ("Lfore", "Rfore"), ("Lupper", "Rfore"), ("Rupper", "Lfore"),
         ("Lfore", "Lthigh"), ("Rfore", "Rthigh"), ("Lfore", "Rthigh"), ("Rfore", "Lthigh"))


def clamp(x):
    return max(0., min(1., x))


def radius(part, at):
    curve = RADII[part]
    x, y = curve[0]
    for u, v in curve[1:]:
        if at <= u:
            return y+(v-y)*(at-x)/(u-x)
        x, y = u, v
    return y


class Segment:
    __slots__ = ("a", "d", "size")

    def __init__(self, a, b):
        self.a = a
        self.d = rig.sub(b, a)
        self.size = rig.dot(self.d, self.d)

    def point(self, t):
        return rig.add(self.a, rig.mul(self.d, t))

    def near(self, p, reach):
        t = clamp(rig.dot(rig.sub(p, self.a), self.d)/max(self.size, 1e-12))
        return math.dist(p, self.point(t)) <= reach


def closest(a, b):
    """Minimum distance between two bounded axes, including parallel/end cases."""
    w = rig.sub(a.a, b.a)
    u, v, k = rig.dot(w, a.d), rig.dot(w, b.d), rig.dot(a.d, b.d)
    det = a.size*b.size-k*k
    s = clamp((k*v-b.size*u)/det) if det > 1e-14 else 0.
    t = (k*s+v)/b.size if b.size > 1e-14 else 0.
    if t <= 0 or t >= 1 or b.size <= 1e-14:
        t = clamp(t)
        s = clamp((k*t-u)/a.size) if a.size > 1e-14 else 0.
    return math.dist(a.point(s), b.point(t))*1000, s, t


def hand_segments(p, s):
    yield "palm", Segment(p[s+"hand"], p[s+"palm"]), 17
    for digit, _ in rig.DIGITS:
        key = s+digit
        chain = [p[key+x] for x in ("Base", "Mid", "", "Tip")]
        # Bridge the webbing too, without filling the gaps between fingertips.
        yield digit+".web", Segment(p[s+"palm"], chain[0]), 10
        for i in range(3):
            yield digit+"."+str(i+1), Segment(chain[i], chain[i+1]), (10, 9, 7)[i]


def collision(a, b, feature, result, hand_radius=None):
    distance, s, t = result
    ra = hand_radius if hand_radius else radius(a[1:], s)
    rb = radius(b[1:], t)
    # For a digit, measure penetration of its centreline into the other
    # limb. Its own skin only extends the range of ordinary contact.
    limit = rb if hand_radius else ra+rb
    depth = limit-distance
    if depth < -(ra if hand_radius else 0)-2:
        return None
    core = rb*.5 if hand_radius else min(ra, rb)
    level = "axis" if distance < core else "overlap" if depth > (6 if hand_radius else 10) else "contact"
    return dict(kind="clearance", source=a, target=b, feature=feature, level=level,
                value=depth, unit="mm", distance_mm=distance, limit_mm=limit, core_mm=core,
                source_fraction=s, target_fraction=t)


def crossings(p):
    axes = {s+k: Segment(p[s+a], p[s+b]) for s in "LR" for k, (a, b) in BONES.items()}
    for a, b in PAIRS:
        event = collision(a, b, "bone", closest(axes[a], axes[b]))
        if event:
            yield event
    for s, other in (("L", "R"), ("R", "L")):
        hand = list(hand_segments(p, s))
        for b in ("Lthigh", "Rthigh", "Lshin", "Rshin", other+"fore", other+"upper"):
            # Cull by the wrist and maximum uncurled hand length before
            # projecting the individual phalanges against the target axis.
            if not axes[b].near(p[s+"hand"], .315):
                continue
            best = None
            for feature, bone, r in hand:
                result = closest(bone, axes[b])
                if result[0] > 130:
                    continue
                event = collision(s+"hand", b, feature, result, r)
                if event and (not best or rank(event) > rank(best)):
                    best = event
            if best:
                yield best


def rank(event):
    return ({"axis": 2, "overlap": 1, "contact": 0}[event["level"]], event["value"])


# HandRig.HandMesh bind geometry, in mm. A flat floor attains its minimum at
# a vertex of each triangle. Project only the vertical component of the two
# weighted transforms, preserving the 16-sided rings and the tapered tip.
FINGERS = ((-28, -6, 26, 40, 31, 25, 13), (-31, 1, 91, 37, 23, 20, 10.6),
           (-10, 3, 94, 41, 25, 21, 10.9), (11, 2, 91, 38, 24, 20, 10.3),
           (30, -1, 84, 31, 18, 17, 9))


@lru_cache(maxsize=2)
def hand_bind(side):
    sign = 1 if side == "R" else -1
    palm = side+"hand"
    vertices = []
    for z, w, d, pad in ((-18, 1, 1, 0), (-9, 27, 21, 0), (2, 30, 23, 0), (12, 33, 22, 2),
                         (25, 37, 21, 6), (38, 41, 18, 9), (51, 43, 16, 8), (63, 43, 15, 5),
                         (73, 42, 13, 2)):
        for j in range(64):
            u = 2*abs(1-j/32)-1
            x = u*sign
            belly = math.exp(-10*(x+.57)**2)+.60*math.exp(-14*(x-.64)**2)
            arc = d if j < 32 else -(d+pad*belly)
            pt = (w*u-sign*pad*.29, math.sqrt(1-u**4)*arc, z-max(0, x)*max(0, z-51)*.24)
            vertices.append(("palm", palm, pt, None, None, 0))
    for i, ((digit, _), (x, y, z, a, b, c, r)) in enumerate(zip(rig.DIGITS, FINGERS)):
        key = side+digit
        names = (palm, key+"Base", key+"Mid", key)
        joint, end = a+b, a+b+c
        origins = ((0, 0, 0), (x*sign, y, z), (x*sign, y, z+a), (x*sign, y, z+joint))

        def ring(at, w, d, bone, other=0, blend=0, nail=0):
            label = digit+(".nail" if nail else "."+str(1 if at < a else 2 if at < joint else 3))
            for j in range(16):
                angle = j*math.pi/8
                pt = (x*sign+w*math.cos(angle), y+nail+d*math.sin(angle), z+at)
                vertices.append((label, names[bone], rig.sub(pt, origins[bone]), names[other],
                                 rig.sub(pt, origins[other]), blend))

        if i == 0:
            ring(-15, r*.25, r*.25, 0)
            ring(-7, r*1.09, r*1.09*.9, 0, 1, .12)
        else:
            start = (4-i if sign > 0 else i-1)*8
            for j in range(16):
                k = min(j, 16-j)
                u = 1-(start+k)/16
                arc = (1 if j < 8 else -1)*max(0, math.sin(k*math.pi/8))**.62
                pt = (41.5*u, 1+r*1.12*arc, 86-10*max(0, u*sign)**2)
                vertices.append((digit+".web", palm, pt, None, None, 0))
        for at, size, bone, other, weight in (
                (0, 1.06, 0, 1, .46), (7, 1.02, 1, 0, .08), (a*.57, .91, 1, 0, 0),
                (a-6, .92, 1, 2, .05), (a-2.7, .955, 1, 2, .27), (a, .985, 1, 2, .5),
                (a+2.7, .947, 2, 1, .27), (a+6, .90, 2, 1, .05), (a+.57*b, .81, 2, 0, 0),
                (joint-5, .80, 2, 3, .06), (joint, .86, 2, 3, .5), (joint+5, .80, 3, 2, .05),
                (end-7, .775, 3, 0, 0), (end-3, .64, 3, 0, 0), (end-1, .41, 3, 0, 0),
                (end, .01, 3, 0, 0)):
            ring(at, r*size, r*size*.9, bone, other, weight)
        for j in range(9):
            angle = j*math.pi/8
            k = max(.001, math.sin(angle))
            ring(end-c*(.445+.29*math.cos(angle)), r*.56*k, 1.35*k, 3,
                 nail=r*(.657+.06*math.cos(angle)))
    return vertices


def hand_floor(p, q):
    """Hand bones are unscaled. Exclude the decorative outline pass."""
    for side in "LR":
        palm = side+"hand"
        if p[palm][1] > .24:
            continue
        keys = [palm]+[side+d+k for d, _ in rig.DIGITS for k in ("Base", "Mid", "")]
        axis = 1000*min(p[k][1] for k in keys+[side+d+"Tip" for d, _ in rig.DIGITS])
        if axis > 48:
            continue
        y = {k: 1000*p[k][1] for k in keys}
        up = {k: rig.rotate(rig.inverse(q[k]), rig.UP) for k in keys}
        low = math.inf
        for label, a, u, b, v, blend in hand_bind(side):
            height = y[a]+rig.dot(up[a], u)
            if blend:
                height += blend*(y[b]+rig.dot(up[b], v)-height)
            if height < low:
                low, feature = height, label
        if low <= 2:
            level = "axis" if axis < -2 else "overlap" if low < -2 else "contact"
            yield dict(kind="clearance", source=palm, target="floor", feature=feature, level=level,
                       value=-low, unit="mm", axis_height_mm=axis, skin_height_mm=low)


# Samples from the lower shoe edge in BuildShoe. A centre-distance test
# misses one toe entering the other shoe during an opening or closing step.
SOLE = ((-.088, .007, .014), (-.084, .031, .005), (-.064, .054, .001), (-.039, .061, 0),
        (.006, .062, 0), (.046, .059, .008), (.074, .061, .004), (.106, .067, 0),
        (.135, .068, 0), (.161, .060, .004), (.183, .043, .011), (.196, .019, .018),
        (.198, .001, .024))


def sole_depth(x, y, z, sign):
    if not SOLE[0][0] < z < SOLE[-1][0]:
        return 0
    a, w, h = SOLE[0]
    for b, width, height in SOLE[1:]:
        if z <= b:
            t = (z-a)/(b-a)
            across = abs(x+sign*.15*max(0, z-.098))
            up = y-h-(height-h)*t
            return max(0, min(w+(width-w)*t+.004-across, up, .034-up, z+.088, .198-z))*1000
        a, w, h = b, width, height
    return 0


def shoe_overlap(p, q):
    if math.dist(p["Lshoe"], p["Rshoe"]) > .46:
        return
    best = 0
    for s, other, sign in (("Lshoe", "Rshoe", -1), ("Rshoe", "Lshoe", 1)):
        local = rig.relative(q[other], q[s])
        shift = rig.rotate(rig.inverse(q[other]), rig.sub(p[s], p[other]))
        for z, width, h in SOLE[1:-1]:
            for edge in (-width, width):
                x = edge-sign*.15*max(0, z-.098)
                for y in (h+.012, h+.028):
                    pt = rig.add(shift, rig.rotate(local, (x, y, z)))
                    d = sole_depth(*pt, -sign)
                    if d > best:
                        best = d
                        feature = s+" edge at "+str(round(z*1000))+"mm"
    if best > 0:
        yield dict(kind="clearance", source="Lshoe", target="Rshoe", feature=feature,
                   level="overlap" if best > 4 else "contact", value=best, unit="mm")


# (review speed, snap speed, review change, snap change), in deg/tick at
# 120 Hz. The sign of a rate matters: a reversal is a larger change than
# continuing through the same arc. These are independent of anatomy_review.
MOTION = {"elbow": (20, 32, 14, 26), "knee": (15, 26, 12, 22),
          "wrist_twist": (13, 21, 12, 20), "wrist_flex": (18, 32, 14, 26),
          "wrist_side": (12, 22, 10, 19), "ankle_roll": (10, 20, 10, 18)}
HOLD = dict(quiet_mm_tick=.1, moving_mm_tick=15, min_ticks=6, window_ticks=22)


def joint_angles(p, q, s):
    elbow, wrist = p[s+"fore"], p[s+"hand"]
    knee, ankle = p[s+"shin"], p[s+"ankle"]
    side = 1 if s == "R" else -1
    fore = rig.rotate(rig.inverse(q[s+"hand"]), rig.unit(rig.sub(wrist, elbow)))
    up = rig.rotate(rig.inverse(q[s+"shoe"]), rig.unit(rig.sub(knee, ankle)))
    return {
        "elbow": rig.angle(rig.sub(p[s+"upper"], elbow), rig.sub(wrist, elbow)),
        "knee": rig.angle(rig.sub(p[s+"thigh"], knee), rig.sub(ankle, knee)),
        "wrist_twist": rig.relative(q[s+"fore"], q[s+"hand"]),
        "wrist_flex": math.degrees(math.atan2(fore[1], fore[2])),
        "wrist_side": side*math.degrees(math.asin(max(-1, min(1, fore[0])))),
        "ankle_roll": side*math.degrees(math.asin(max(-1, min(1, up[0])))),
    }


def motion(p, q, history):
    for s in "LR":
        for key, angle in joint_angles(p, q, s).items():
            joint = s+key
            last, old_speed = history.get(joint, (None, None))
            speed = None
            if last is not None:
                if key == "wrist_twist":
                    speed = rig.signed_twist(rig.product(angle, rig.inverse(last)))
                else:
                    speed = (angle-last+180) % 360-180
            history[joint] = angle, speed
            if speed is None:
                continue
            change = speed-old_speed if old_speed is not None else None
            lo, hi, dlo, dhi = MOTION[key]
            for feature, value, warn, snap, unit in (("speed", speed, lo, hi, "deg/tick"),
                                                     ("change", change, dlo, dhi, "deg/tick^2")):
                if value is None or abs(value) <= warn:
                    continue
                yield dict(kind="motion", source=joint, target="", feature=feature,
                           level="snap" if abs(value) > snap else "review",
                           value=value, unit=unit, previous_deg_tick=old_speed,
                           speed_deg_tick=speed, speed_deg_s=speed*120)


def arm_holds(skeleton, rows, hit, start, stop):
    """Find a freeze between two fast movements, not sustained ready poses."""
    end = min(len(rows)-1, hit+HOLD["window_ticks"])
    if hit < 0 or start > end or stop <= hit:
        return
    # Inspect the entire contact window even when --ticks clips the interval.
    # Measure wrist and elbow relative to the shoulder to ignore a moving root.
    last, rates = {}, {"L": {}, "R": {}}
    for t in range(max(0, hit-6), min(len(rows), end+8)):
        p, _ = skeleton.project(rows[t])
        for s in "LR":
            arm = [rig.sub(p[s+k], p[s+"upper"]) for k in ("fore", "hand")]
            if s in last:
                rates[s][t] = 1000*max(map(math.dist, arm, last[s]))
            last[s] = arm
    for s, rate in rates.items():
        for quiet, group in groupby(range(hit+1, end+1), lambda t: rate[t] < HOLD["quiet_mm_tick"]):
            ticks = list(group)
            if not quiet or len(ticks) < HOLD["min_ticks"]:
                continue
            a, b = ticks[0], ticks[-1]
            left, right = max(a, start), min(b, stop)
            before = max(rate.get(t, 0) for t in range(a-6, a))
            after = max(rate.get(t, 0) for t in range(b+1, b+8))
            if left <= right and min(before, after) >= HOLD["moving_mm_tick"]:
                peak = max(range(left, right+1), key=rate.get)
                yield dict(start=left, end=right, peak=peak, kind="motion", source=s+"arm",
                           target="", feature="pause", level="hold", value=rate[peak],
                           unit="mm/tick", before_mm_tick=before, after_mm_tick=after)


# Bare-arm rings from AthleteUniform.BuildBareArm in mm. Exclude the shoulder
# attachment and stop at the wrist tape. Angles run around local +Y.
ARM_RINGS = ((-136, 60, 62, 3), (-109, 58, 59, 3), (-81, 54, 55, 3), (-61, 50, 51, 2),
             (-35, 47, 48, 0), (-14, 46, 49, 0), (0, 47, 50, 0), (11, 47, 50, 0),
             (38, 49, 52, 0), (69, 52, 53, 0), (93, 51, 52, 0), (118, 48, 49, 0),
             (161, 43, 44, 0), (209, 37, 39, 0), (252, 31, 35, 0))
RING_POINTS = tuple((math.cos(j*math.pi/10), math.sin(j*math.pi/10)) for j in range(20))
JERSEY = tuple(sorted(rig.PROFILES["chest"]+((58, 168, 131, 0), (82, 176, 134, 0),
                      (95, 179, 135, 0), (149, 173, 127, 0), (568, 70, 70, 0))))
TORSO = dict(change_review_deg_tick2=3.5, change_snap_deg_tick2=8,
             axis_depth_mm=5, skin_depth_mm=15)


def torso_motion(q, history):
    last, previous = history.get("chest", (None, None))
    delta = rig.product(q["chest"], rig.inverse(last)) if last else None
    history["chest"] = q["chest"], delta
    if previous:
        # Compare rotation vectors, so an abrupt reversal is visible even if
        # the magnitude of the angular speed is unchanged.
        change = rig.turn(rig.relative(previous, delta))
        if change > TORSO["change_review_deg_tick2"]:
            yield dict(kind="motion", source="chest", target="", feature="rotation_change",
                       level="snap" if change > TORSO["change_snap_deg_tick2"] else "review",
                       value=change, unit="deg/tick^2", previous_deg_tick=rig.turn(previous),
                       speed_deg_tick=rig.turn(delta), speed_deg_s=120*rig.turn(delta))


def arm_jersey(p, q):
    rotation = rig.inverse(q["chest"])
    for side in "LR":
        shoulder, elbow, wrist = (p[side+k] for k in ("upper", "fore", "hand"))
        upper, fore = q[side+"upper"], q[side+"fore"]
        rows = [(rig.sub(elbow, shoulder), rig.rotate(upper, (1, 0, 0)), rig.rotate(upper, rig.FORWARD)),
                (rig.sub(wrist, elbow), rig.rotate(fore, (1, 0, 0)), rig.rotate(fore, rig.FORWARD))]
        best = {}
        for at, width, depth, shift in ARM_RINGS:
            t = clamp((at+49)/98)
            weight = t*t*(3-2*t)
            if weight == 0 or weight == 1:
                axis, x, z = rows[int(weight)]
            else:
                axis, x, z = (rig.add(rig.mul(a, 1-weight), rig.mul(b, weight))
                              for a, b in zip(*rows))
            mid = rig.add(rig.add(elbow, rig.mul(axis, at/320)), rig.mul(z, shift*.001))
            local = rig.rotate(rotation, rig.sub(mid, p["chest"]))
            if abs(local[0]) > .285 or abs(local[2]) > .212 or not -.03 < local[1] < .635:
                continue
            centre = rig.inside_profile([mid], p["chest"], rotation, JERSEY)
            # Near the sleeve, skin can legitimately merge with fabric.
            # Keep these rings only for an actual centreline incursion.
            if at < -81 and centre <= 0:
                continue
            ring = (rig.add(mid, rig.add(rig.mul(x, u*width*.001), rig.mul(z, v*depth*.001)))
                    for u, v in RING_POINTS)
            skin = rig.inside_profile(ring, p["chest"], rotation, JERSEY)
            if skin <= 0 and centre <= 0:
                continue
            level = ("axis" if centre > TORSO["axis_depth_mm"] else
                     "overlap" if skin > TORSO["skin_depth_mm"] else "contact")
            source = side+("upper" if at < 0 else "fore")
            event = dict(kind="clearance", source=source, target="chest", feature="ring",
                         level=level, value=skin, unit="mm", ring_mm=at, axis_depth_mm=centre)
            if source not in best or rank(event) > rank(best[source]):
                best[source] = event
        yield from best.values()


def intervals(h, rows, start, stop, torso=False):
    """Keep an interval open only while the same pair stays in the same class."""
    rig.validate(h, rows)
    skeleton = rig.Rig(h)
    events, current, cache = [], {}, {}
    for tick in range(max(0, start-2), min(stop+1, len(rows))):
        p, q = skeleton.project(rows[tick])
        samples = list(motion(p, q, cache))
        if torso:
            samples.extend(torso_motion(q, cache))
        if tick < start:
            continue
        samples.extend(crossings(p))
        samples.extend(hand_floor(p, q))
        samples.extend(shoe_overlap(p, q))
        if torso:
            samples.extend(arm_jersey(p, q))
        for sample in samples:
            feature = sample["feature"] if sample["kind"] == "motion" else ""
            key = sample["source"], sample["target"], feature
            event = current.get(key)
            if not event or event["end"] != tick-1 or event["level"] != sample["level"]:
                event = dict(start=tick, peak=tick, **sample)
                events.append(event)
                current[key] = event
            elif (abs(sample["value"]) > abs(event["value"]) if sample["kind"] == "motion"
                  else sample["value"] > event["value"]):
                event.update(sample, peak=tick)
            event["end"] = tick
    events.extend(arm_holds(skeleton, rows, h["contact"], start, stop))
    events.sort(key=lambda e: e["start"])
    for e in events:
        n = e["end"]-e["start"]+1
        e.update(ticks=n, duration_ms=n*1000/h["hz"], time_s=e["peak"]/h["hz"],
                 clock_s=rows[e["peak"]]["state"]["clock"],
                 from_hit_ms=(e["peak"]-h["contact"])*1000/h["hz"] if h["contact"] >= 0 else None)
        for k, value in e.items():
            if isinstance(value, float):
                e[k] = round(value, 5)
    return events


def show(trial, contacts, summary):
    events = trial["events"]
    counts = Counter(e["level"] for e in events)
    print(trial["file"], " ".join(f"{k}={n}" for k, n in sorted(counts.items())) or "clear")
    for e in events:
        if summary or (e["level"] == "contact" and not contacts):
            continue
        name = e["source"]+(" / "+e["target"] if e["target"] else "")
        detail = f"{e['value']:.2f} {e['unit']}"
        if "distance_mm" in e:
            detail += f" (axis distance {e['distance_mm']:.2f} mm)"
        if "axis_height_mm" in e:
            detail += f" (lowest axis {e['axis_height_mm']:.2f} mm above floor)"
        if "ring_mm" in e:
            detail += f" (ring {e['ring_mm']:+d} mm, axis depth {e['axis_depth_mm']:.2f} mm)"
        if e.get("previous_deg_tick") is not None:
            detail += f" ({e['previous_deg_tick']:.2f} -> {e['speed_deg_tick']:.2f} deg/tick)"
        if e["level"] == "hold":
            detail += f" (before {e['before_mm_tick']:.2f}, after {e['after_mm_tick']:.2f} mm/tick)"
        print(f"  {e['level']:<7} {name} {e['feature']} t{e['start']}-{e['end']}"
              f" {e['duration_ms']:.1f} ms, peak t{e['peak']} {detail}")
    return counts


def exports(args, trials, counts):
    if args.json:
        result = dict(format="ProjectVolley/clearance-1", hz=120, counts=dict(counts),
                      motion_limits_deg_per_tick=MOTION,
                      motion_limits_order=["speed_review", "speed_snap", "change_review", "change_snap"],
                      hold_limits=HOLD, torso_limits=TORSO if args.torso else None, radii_mm=RADII, trials=trials)
        args.json.write_text(json.dumps(result, ensure_ascii=False, indent=2, allow_nan=False)+"\n",
                             encoding="utf-8")
    if args.csv:
        fields = ("file", "drill", "number", "kind", "level", "source", "target", "feature",
                  "start", "end", "ticks", "duration_ms", "peak", "time_s", "clock_s", "from_hit_ms",
                  "value", "unit", "distance_mm", "limit_mm", "core_mm", "source_fraction",
                  "target_fraction", "previous_deg_tick", "speed_deg_tick", "speed_deg_s",
                  "before_mm_tick", "after_mm_tick", "axis_height_mm", "skin_height_mm",
                  "ring_mm", "axis_depth_mm")
        with args.csv.open("w", encoding="utf-8-sig", newline="") as f:
            writer = csv.DictWriter(f, fieldnames=fields)
            writer.writeheader()
            for t in trials:
                for event in t["events"]:
                    writer.writerow(dict(file=t["file"], drill=t["drill"], number=t["number"], **event))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", type=Path, nargs="+", help="Feedback JSON, raw .jsonl.gz, or directories")
    parser.add_argument("--drill", action="append", help="Filter by drill ID. May be repeated")
    parser.add_argument("--number", type=int, action="append", help="Filter by report number. May be repeated")
    parser.add_argument("--ticks", type=rig.tick_range, default=(0, 1439), help="Inclusive START:END")
    parser.add_argument("--json", type=Path, help="Trial metadata, intervals and limits")
    parser.add_argument("--csv", type=Path, help="One row per interval")
    parser.add_argument("--contacts", action="store_true", help="Print shallow contacts too")
    parser.add_argument("--torso", action="store_true", help="Check chest rotation and arm/jersey overlap")
    parser.add_argument("--summary", action="store_true", help="Print counts only")
    parser.add_argument("--strict", action="store_true", help="Exit 1 on axis or snap events, 2 on errors")
    args = parser.parse_args()
    paths = list(rig.inputs(args.paths))
    protected = set()
    for path in paths:
        note = path if path.suffix.lower() == ".json" else path.with_suffix("").with_suffix(".json")
        protected.update((path.resolve(), note.resolve(), note.with_suffix(".jsonl.gz").resolve()))
    outputs = [p.resolve() for p in (args.json, args.csv) if p]
    if protected.intersection(outputs) or len(set(outputs)) != len(outputs):
        parser.error("Output files must be distinct from one another and the inputs")
    trials, counts = [], Counter()
    try:
        for path in paths:
            h, rows, _ = rig.read_take(path)
            t = h["report"]
            if ((args.drill and t["drill"] not in args.drill)
                    or (args.number and t.get("number") not in args.number)
                    or args.ticks[0] >= len(rows)):
                continue
            events = intervals(h, rows, *args.ticks, torso=args.torso)
            trial = dict(file=path.name, drill=t["drill"], number=t.get("number"), contact=h["contact"],
                         start=args.ticks[0], end=min(len(rows)-1, args.ticks[1]), events=events)
            trials.append(trial)
            counts.update(show(trial, args.contacts, args.summary))
        if not trials:
            parser.error("No matching trials or ticks")
        exports(args, trials, counts)
    except (OSError, EOFError, ValueError, TypeError, IndexError, KeyError, StopIteration, AttributeError) as exc:
        parser.error(f"{path.name}: {exc}")
    print(f"Reviewed {len(trials)} trials.", " ".join(f"{k}={n}" for k, n in sorted(counts.items())))
    return int(args.strict and counts["axis"]+counts["snap"] > 0)


if __name__ == "__main__":
    sys.exit(main())
