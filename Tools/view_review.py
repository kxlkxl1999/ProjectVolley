"""Review first-person Project Volley captures from -auditFirst -auditFull.

    python -B Tools/view_review.py motion --csv views.csv --json views.json
    python -B Tools/view_review.py motion/view.csv motion/tracks --filter DEF REC --ticks-csv ticks.csv

Use the CSV and tracks from the same capture. Times are inclusive physics ticks.
The frame column points to the next scheduled image, which can be several ticks
later or absent. 'tracking' is the game's lock request, even when a ball behind
the player's back is deliberately left alone. Ball projection is from Unity.
near_plane_samples counts ball centres within 35 mm of the eye plane on either
side. Only the view and depth are checked there. near_clip_samples is the
subset in front of the eye but closer than the near clipping plane.
L_in and R_in use the recorded palm proxies. Hand visibility includes the wrist,
anatomical palm and fingertips, since a one-handed tip can sit on the edge of
the frame. A point inside the viewport can still be hidden. Sleeve clearance
estimates use upper-arm sections only.
Check the actual images for fabric, hands, the net and other occluders.

Use -auditGait -auditLookDown with the two capture flags to look down during
the unladen runs. These cuts have a -lookdown suffix. At 60 degrees and below
the horizon, check that the open neck seam stays outside the camera frustum
and report hand and shoe-tip projections. The toe sightline test uses the
jersey sections, excluding folds. Arms, knees or shorts can still hide a shoe.

Each summary includes the contact tick and the preceding 12 and following four
samples (100 ms before, 33 ms after). It also records gaps in the next 500 ms.
Angular speed uses successive view quaternions, avoiding Euler wrap. Relative
steps remove foot translation, retaining camera movement with respect to the
player. Acceleration is an unsmoothed camera difference, not a force estimate.
"""
import argparse
import csv
import json
import math
from pathlib import Path

if __package__:
    from . import anatomy_review as rig
    from . import clearance_review as arm
else:
    import anatomy_review as rig
    import clearance_review as arm


NEAR = .035  # FeedPreview.view.nearClipPlane, metres
RADIUS = .105
SIDES = "LR"
HAND_POINTS = ("hand", "palm", *(name+"Tip" for name, _ in rig.DIGITS))


def read_views(path):
    groups = {}
    with path.open(encoding="utf-8-sig", newline="") as source:
        for raw in csv.DictReader(source):
            key = raw["cut"]
            if not key or "/" in key or "\\" in key or ":" in key:
                raise ValueError("Invalid cut name")
            rows = groups.setdefault(key, [])
            tick = int(raw["tick"])
            if tick != len(rows):
                raise ValueError(f"{key}: expected tick {len(rows)}, found {tick}")
            row = {k: float(raw[k]) for k in ("x", "y", "z", "pitch", "yaw", "roll",
                                               "ball_u", "ball_v", "depth")}
            if not all(map(math.isfinite, row.values())) or raw["tracking"] not in ("0", "1"):
                raise ValueError(f"{key}: invalid view at tick {tick}")
            rows.append(dict(row, tick=tick, frame=int(raw["frame"]), tracking=int(raw["tracking"])))
    if not groups:
        raise ValueError(f"No cuts found in {path}")
    return groups


def spans(ticks):
    """Compact inclusive intervals without writing a list of hundreds of ticks."""
    result = []
    for t in ticks:
        if result and result[-1][1] == t-1:
            result[-1][1] = t
        else:
            result.append([t, t])
    return " ".join(str(a) if a == b else f"{a}-{b}" for a, b in result)


def in_frame(u, v, z):
    return z >= NEAR and 0 <= u <= 1 and 0 <= v <= 1


def sight_gap(eye, target, uppers):
    """Signed mm to the nearer estimated sleeve along the finite sightline."""
    ray = arm.Segment(eye, target)
    gaps = []
    for upper in uppers:
        distance, _, at = arm.closest(ray, upper)
        gaps.append(distance - arm.radius("upper", at))
    return min(gaps)


def sample(row, state, points, aspect):
    t = row["tick"]
    eye = rig.vec(state["viewPosition"])
    rot = state["viewRotation"]
    q = (*rig.vec(rot), rot["w"])
    fov = state["viewFov"]
    if (not state["viewSample"] or state["camera"] != 0 or not 0 < fov < 180 or
            not math.dist(eye, rig.vec(row)) < .00002 or
            not .999 < math.sqrt(sum(x*x for x in q)) < 1.001):
        raise ValueError(f"Missing or mismatched first-person view at tick {t}")

    # Reproject the recorded ball as an independent pairing/aspect check.
    # Compare in camera space to avoid division close to the eye plane.
    local = rig.inverse(q)
    sy = math.tan(math.radians(fov / 2))
    sx = sy * aspect
    ball = rig.vec(state["ball"])
    x, y, z = rig.rotate(local, rig.sub(ball, eye))
    u, v = row["ball_u"], row["ball_v"]
    # Unity uses single precision. At a crossing of the eye plane, even a
    # sub-micron difference in depth can send u or v into the thousands.
    # Always pair the camera and depth, including these clipped samples.
    near_plane = abs(z) < NEAR
    error = abs(z-row["depth"])
    if not near_plane:
        error = max(error, abs(x-(2*u-1)*z*sx), abs(y-(2*v-1)*z*sy))
    if not error < .0004 * (1+abs(z)):
        raise ValueError(f"Ball projection mismatch at t{t}. Verify capture pair and --aspect")
    margin = min(z-NEAR, (z*sx-abs(x))/math.hypot(1, sx),
                 (z*sy-abs(y))/math.hypot(1, sy)) - RADIUS
    feet = rig.vec(state["feet"])
    yaw = math.radians(state["yaw"])
    delta = rig.sub(ball, eye)
    uppers = [arm.Segment(points[s+"upper"], points[s+"fore"]) for s in SIDES]
    out = dict(tick=t, frame=row["frame"], tracking=row["tracking"],
               ball_u=u, ball_v=v, ball_depth_m=row["depth"],
               ball_in=int(in_frame(u, v, z)), ball_margin_mm=margin*1000,
               near_plane=int(near_plane), near_clip=int(0 <= z < NEAR),
               behind_body=int(delta[0]*math.sin(yaw)+delta[2]*math.cos(yaw) < 0),
               ball_sleeve_mm=sight_gap(eye, ball, uppers),
               roll_deg=abs((row["roll"]+180) % 360-180),
               head_gap_mm=math.dist(eye, points["head"])*1000,
               arm_gap_mm=min(math.dist(eye, points[s+k])*1000 for s in SIDES
                              for k in ("upper", "fore", "hand", "proxy")))
    for s in SIDES:
        palm = points[s+"proxy"]
        px, py, pz = rig.rotate(local, rig.sub(palm, eye))
        pu = .5+px/(2*sx*pz) if pz >= NEAR else None
        pv = .5+py/(2*sy*pz) if pz >= NEAR else None
        out[s+"_u"], out[s+"_v"], out[s+"_depth_m"] = pu, pv, pz
        out[s+"_in"] = int(in_frame(pu, pv, pz))
        out[s+"_sleeve_mm"] = sight_gap(eye, palm, uppers)
        # A proxy can be off-screen even when the visible fingertips meet the ball.
        hand_in = out[s+"_in"]
        for bone in HAND_POINTS:
            if hand_in:
                break
            a, b, d = rig.rotate(local, rig.sub(points[s+bone], eye))
            hand_in = int(d >= NEAR and abs(a) <= d*sx and abs(b) <= d*sy)
        out[s+"_hand_in"] = hand_in
    return out, eye, q, rig.sub(eye, feet), points["head"]


def inspect_down(row, points, rotations, eye, q, view, fov, aspect):
    """Project the jersey opening and toe boxes in a deliberate downward glance."""
    local = rig.inverse(q)
    sy = math.tan(math.radians(fov / 2))
    sx = sy * aspect

    def world(part, offset):
        return rig.add(points[part], rig.rotate(rotations[part], offset))

    def inside(point):
        x, y, z = rig.rotate(local, rig.sub(point, eye))
        return z >= NEAR and abs(x) <= z*sx and abs(y) <= z*sy

    def shirt_blocks(toe):
        inverse = rig.inverse(rotations["chest"])
        x, y, z = rig.rotate(inverse, rig.sub(eye, points["chest"]))
        u, v, w = rig.rotate(inverse, rig.sub(toe, points["chest"]))
        if abs(v-y) < 1e-6:
            return False
        for height, width, depth, shift in arm.JERSEY:
            t = (height*.001-y)/(v-y)
            if 0 < t < 1:
                a = 1000*(x+t*(u-x))/width
                b = (1000*(z+t*(w-z))-shift)/depth
                if a*a + b*b < 1:
                    return True
        return False

    # AthleteUniform.BuildJersey terminates in a 10 x 12 mm half-section.
    row["looking_down"] = int((view["pitch"]+180) % 360-180 >= 60)
    rim = ((0, 0), (.010, 0), (-.010, 0), (0, .012), (0, -.012))
    row["neck_seam_in"] = int(any(inside(world("chest", (x, .570, z))) for x, z in rim))
    for side, inward in (("L", .01275), ("R", -.01275)):
        toe = world(side+"shoe", (inward, .060, .183))
        row[side+"_toe_in"] = int(inside(toe))
        row[side+"_toe_clear"] = int(row[side+"_toe_in"] and not shirt_blocks(toe))


def trace(header, track, views, aspect):
    skeleton = rig.Rig(header)
    hz = header["hz"]
    prev = prev_vy = prev_planar = None
    history = []
    for view, pose in zip(views, track):
        points, rotations = skeleton.project(pose)
        row, eye, q, offset, head = sample(view, pose["state"], points, aspect)
        if header["trialId"].endswith("-lookdown"):
            inspect_down(row, points, rotations, eye, q, view, pose["state"]["viewFov"], aspect)
        old_eye, old_q, old_offset, old_head = prev or (eye, q, offset, head)
        dx, dy, dz = rig.sub(offset, old_offset)
        vy = (eye[1]-old_eye[1])*hz
        planar = dx, dz
        # Smooth travel around a rolling torso can be fast. Flag the abrupt
        # change in the relative step, not the magnitude of steady motion.
        jump = math.dist(planar, prev_planar)*1000 if view["tick"] > 1 else 0.
        # Large opposite vertical movements can reveal a second crouch
        # curve applied to the camera just as the legs start extending.
        oppose = 0.
        if len(history) >= 8:
            eye0, head0 = history[-8]
            a, b = eye[1]-eye0, head[1]-head0
            if a*b < 0:
                oppose = abs(a-b)*1000
        history.append((eye[1], head[1]))
        row.update(turn_deg_s=rig.turn(rig.relative(old_q, q))*hz,
                   eye_vy=vy, head_vy=(head[1]-old_head[1])*hz,
                   eye_ay=(vy-prev_vy)*hz if view["tick"] > 1 else 0.,
                   opposite_y_8t_mm=oppose,
                   rel_step_mm=math.hypot(dx, dy, dz)*1000,
                   rel_horizontal_mm=math.hypot(dx, dz)*1000,
                   rel_vertical_mm=dy*1000, rel_planar_change_mm=jump)
        prev = eye, q, offset, head
        prev_vy, prev_planar = vy, planar
        yield row


def summarize(key, header, rows):
    hit, launch, r = header["contact"], header["launch"], header["report"]
    part = r.get("bodyPart", "") or ""
    active = hit >= 0 and bool(r["passed"])
    info = dict(cut=key, build=r.get("build"), build_id=r.get("buildId"),
                source_commit=r.get("sourceCommit"), mode=r.get("mode"),
                samples=len(rows), launch=launch, hit=hit, active=active, surface=part)
    issues, notes = [], []
    for name in ("turn_deg_s", "roll_deg", "eye_ay", "rel_step_mm", "rel_horizontal_mm",
                 "rel_planar_change_mm", "opposite_y_8t_mm", "head_gap_mm", "arm_gap_mm"):
        peak = (min if name == "arm_gap_mm" else max)(rows, key=lambda row: abs(row[name]))
        info[name], info[name+"_tick"] = abs(peak[name]), peak["tick"]
    if info["turn_deg_s"] > 500:
        notes.append("fast-turn")
    if info["rel_planar_change_mm"] > 25:
        notes.append("horizontal-step")
    if info["arm_gap_mm"] < 90:
        notes.append("arm-near-eye")
    if info["opposite_y_8t_mm"] > 100:
        notes.append("opposite-rise")
    if key.endswith("-lookdown"):
        down = [row for row in rows if row["looking_down"]]
        info["down_samples"] = len(down)
        info["down_seam"] = spans(row["tick"] for row in down if row["neck_seam_in"])
        info["down_hands"] = sum(bool(row["L_hand_in"] or row["R_hand_in"]) for row in down)
        info["down_toes"] = sum(bool(row["L_toe_in"] or row["R_toe_in"]) for row in down)
        info["down_toes_clear"] = sum(bool(row["L_toe_clear"] or row["R_toe_clear"]) for row in down)
        if info["down_seam"]:
            issues.append("neck-seam-in")
        if not down:
            notes.append("no-downward-samples")
        elif not info["down_toes_clear"] or not info["down_hands"]:
            notes.append("check-limbs")

    info["lock_ball_out"] = spans(a["tick"] for a in rows if a["tracking"] and not a["ball_in"])
    info["lock_behind"] = spans(a["tick"] for a in rows if a["tracking"] and a["behind_body"])
    info["near_plane_samples"] = sum(a["near_plane"] for a in rows)
    info["near_clip_samples"] = sum(a["near_clip"] for a in rows)
    airborne = rows[launch:hit if hit >= 0 else None] if launch >= 0 else []
    info["approach_out"] = spans(a["tick"] for a in airborne if not a["ball_in"])
    info["approach_edge"] = spans(a["tick"] for a in airborne if a["ball_in"] and a["ball_margin_mm"] < 0)
    if hit >= 0:
        contact = rows[hit]
        before = rows[max(0, hit-12):hit]
        after = rows[hit+1:hit+5]
        window = before + [contact] + after
        follow = rows[hit+1:hit+1+header["hz"]//2]
        info.update(window=len(window), before=len(before), after=len(after),
                    hit_u=contact["ball_u"], hit_v=contact["ball_v"],
                    hit_depth_m=contact["ball_depth_m"], hit_ball_in=contact["ball_in"],
                    hit_ball_margin_mm=contact["ball_margin_mm"],
                    hit_ball_sleeve_mm=contact["ball_sleeve_mm"],
                    hit_step_mm=contact["rel_horizontal_mm"],
                    ball_in=sum(a["ball_in"] for a in window),
                    ball_before=sum(a["ball_in"] for a in before),
                    ball_after=sum(a["ball_in"] for a in after),
                    follow_samples=len(follow),
                    follow_out_count=sum(not a["ball_in"] for a in follow),
                    follow_min_margin_mm=min((a["ball_margin_mm"] for a in follow), default=None),
                    follow_out=spans(a["tick"] for a in follow if not a["ball_in"]),
                    follow_behind=spans(a["tick"] for a in follow if a["behind_body"]))
        if active and r.get("action") == "双臂垫球" and any(
                a["tracking"] and not a["ball_in"] and not a["behind_body"] for a in follow):
            notes.append("pass-leaves-frame")
        for s in SIDES:
            info[s+"_in"] = sum(a[s+"_in"] for a in window)
            info[s+"_hand_in"] = sum(a[s+"_hand_in"] for a in window)
            info["hit_"+s+"_in"] = contact[s+"_in"]
            info["hit_"+s+"_hand_in"] = contact[s+"_hand_in"]
            info["hit_"+s+"_sleeve_mm"] = contact[s+"_sleeve_mm"]
        if part == "头部":
            notes.append("head-close-up")
        if contact["behind_body"] and not contact["ball_in"]:
            notes.append("contact-behind")
        if active:
            # Suppress the hand requirement on intentional body rebounds.
            sides = "L" if "左" in part else "R" if "右" in part else SIDES
            if not contact["ball_in"]:
                issues.append("ball-out")
            if not any(info[s+"_hand_in"] for s in sides):
                issues.append("hand-out")
            elif not any(info[s+"_in"] for s in sides):
                notes.append("palm-out")
            if any(contact[s+"_in"] and contact[s+"_sleeve_mm"] < 0 for s in sides):
                notes.append("check-sleeve")
        elif not contact["ball_in"]:
            notes.append("passive-out")
    info.update(issues=" ".join(issues), review=" ".join(notes))
    return info


def rounded(record):
    return {k: round(v, 5) if isinstance(v, float) else v for k, v in record.items()}


def analyze(key, views, path, aspect):
    header, track, _ = rig.read_take(path)
    rig.validate(header, track)
    if header["trialId"] != key or len(track) != len(views):
        raise ValueError("Track id or tick count differs from view.csv")
    rows = list(trace(header, track, views, aspect))
    return rounded(summarize(key, header, rows)), rows


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("source", type=Path, help="Motion directory or view.csv")
    parser.add_argument("tracks", type=Path, nargs="?", help="Defaults to tracks beside view.csv")
    parser.add_argument("--filter", nargs="+", help="Cut prefixes, for example ATK-001 SRV")
    parser.add_argument("--aspect", type=float, default=16/9, help="Viewport width divided by height")
    parser.add_argument("--csv", type=Path, help="One row per cut")
    parser.add_argument("--json", type=Path, help="Per-cut metrics and review flags")
    parser.add_argument("--ticks-csv", type=Path, help="Detailed projections and camera motion")
    parser.add_argument("--strict", action="store_true",
                        help="Fail on missed contact/hand projections or a visible seam in a look-down test")
    args = parser.parse_args()
    if not math.isfinite(args.aspect) or args.aspect <= 0:
        parser.error("Invalid aspect ratio")
    path = args.source / "view.csv" if args.source.is_dir() else args.source
    tracks = args.tracks or path.parent / "tracks"
    outputs = [p.resolve() for p in (args.csv, args.json, args.ticks_csv) if p]
    if (len(outputs) != len(set(outputs)) or path.resolve() in outputs or
            any(p.name.lower().endswith(".jsonl.gz") for p in outputs)):
        parser.error("Use distinct input and output files")
    summaries = []
    try:
        groups = read_views(path)
        if args.filter:
            groups = {k: v for k, v in groups.items() if k.startswith(tuple(args.filter))}
        if not groups:
            parser.error("No cuts matched")
        tick_rows = []
        for key, views in groups.items():
            try:
                info, rows = analyze(key, views, tracks / (key+".jsonl.gz"), args.aspect)
            except (ValueError, OSError, KeyError, TypeError, EOFError, IndexError) as exc:
                parser.error(f"{key}: {exc}")
            summaries.append(info)
            if args.ticks_csv:
                tick_rows.extend(dict(cut=key, **rounded(row)) for row in rows)
            detail = "no touch"
            if info["hit"] >= 0:
                detail = (f"t{info['hit']} uv({info['hit_u']:.2f},{info['hit_v']:.2f}) "
                          f"ball {info['ball_in']}/{info['window']} palms L{info['L_in']} R{info['R_in']}")
            elif "down_samples" in info:
                detail = (f"down {info['down_samples']} hands {info['down_hands']} "
                          f"toes {info['down_toes_clear']}/{info['down_toes']} seam {info['down_seam'] or '-'}")
            flags = " ".join(filter(None, (info["issues"], info["review"])))
            print(f"{key:16} {detail:44} turn {info['turn_deg_s']:.0f} deg/s @t{info['turn_deg_s_tick']} "
                  f"planar step {info['rel_horizontal_mm']:.1f} mm @t{info['rel_horizontal_mm_tick']} "
                  f"{flags}".rstrip())
        for output, data in ((args.csv, summaries), (args.ticks_csv, tick_rows)):
            if output:
                with output.open("w", encoding="utf-8-sig", newline="") as f:
                    writer = csv.DictWriter(f, fieldnames=list(dict.fromkeys(k for row in data for k in row)))
                    writer.writeheader()
                    writer.writerows(data)
        if args.json:
            args.json.write_text(json.dumps(dict(aspect=args.aspect, cuts=summaries),
                                            ensure_ascii=False, allow_nan=False, indent=2)+"\n", encoding="utf-8")
    except (ValueError, OSError, KeyError, TypeError, csv.Error) as exc:
        parser.error(str(exc))
    misses = sum(bool(row["issues"]) for row in summaries)
    print(f"{len(summaries)} cuts, {sum(row['active'] for row in summaries)} active contacts, "
          f"{misses} projection issues. Review sleeve and camera flags in the images.")
    return int(args.strict and misses > 0)


if __name__ == "__main__":
    raise SystemExit(main())
