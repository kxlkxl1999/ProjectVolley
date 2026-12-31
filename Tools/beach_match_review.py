"""Offline beach checks. Read anonymised player exports or a feedback folder.
No game simulation or input inference from a video. Python standard library.
"""
import argparse
import gzip
import json
import math
from pathlib import Path


def angle(a):
    return (a + 180) % 360 - 180


def heading(q):
    x, y, z, w = (q[u] for u in "xyzw")
    return math.degrees(math.atan2(2*(x*z+w*y), 1-2*(x*x+y*y)))



def shared_dive_support(first, other, state, hz):
    """Reconstruct a paired load from the *incoming* flight before either rebound."""
    if (state["touches"] not in (2, 3) or first["controlled"] or first["hand"] < 0
            or other["hand"] != 1 - first["hand"] or min(first["probe"], other["probe"]) < 32
            or first["player"] != other["player"] or state["actors"][first["player"]]["action"] != "Dive"):
        return False
    seconds = (other["tick"] - first["tick"] + other["fraction"] - first["fraction"]) / hz
    if not 0 < seconds <= .004001:
        return False
    # Use recorded endpoints rather than trusting the stored velocity.
    def rate(hit):
        return [(hit["surfaceTo"][k] - hit["surfaceFrom"][k]) * hz for k in "xyz"]
    velocity = rate(other)
    if math.dist(rate(first), velocity) > 1.0002:
        return False
    centre = [other["surfaceFrom"][k] + v * (other["fraction"] / hz - seconds)
              for k, v in zip("xyz", velocity)]
    start = [first["point"][k] - v for k, v in zip("xyz", centre)]
    relative = [first["incoming"][k] - v for k, v in zip("xyz", velocity)]
    approach = -sum(x * v for x, v in zip(start, relative))
    radius = .105 + other["radius"]
    if approach <= 0 or math.hypot(*start) > radius + .01801:
        return False
    at = min(seconds, approach / sum(v * v for v in relative))
    return math.hypot(*(x + at * v for x, v in zip(start, relative))) <= radius + .00001


def landing_depth(before, end, hz):
    """Reconstruct a landing that crosses the centre line *after* bouncing."""
    z = end["ball"]["z"]
    start = before["ball"]
    if start["z"] * z > 0 or not (start["y"] >= .105 and end["velocity"]["y"] > 0):
        return z
    # The floor sweep uses the chord of a single flight step. Its mark
    # predates the post-bounce remainder recorded in the end-of-step pose.
    u = before["velocity"]
    w = before.get("angular")
    if not w or u["y"] >= 0 or end["actor"] >= 0 or end.get("brushes"):
        return z
    dt = 1.0 / hz
    travel = -math.expm1(-.22 * dt) / .22
    weight = (dt - travel) / .22
    dy = travel * u["y"] + weight * (-9.81 + .004 * (w["z"] * u["x"] - w["x"] * u["z"]))
    dz = travel * u["z"] + weight * .004 * (w["x"] * u["y"] - w["y"] * u["x"])
    if dy >= 0 or start["y"] + dy > .10501:
        return z
    fraction = (.105 - start["y"]) / dy
    return start["z"] + dz * fraction


def measure_impact(hit, tick):
    """Check a ball segment and a complete limb step independently."""
    def vec(k):
        return tuple(hit[k][c] for c in 'xyz')

    def point(a, b, u):
        return tuple(x+(y-x)*u for x, y in zip(vec(a), vec(b)))

    t, start = hit['fraction'], hit.get('startFraction', 0)
    assert hit['tick'] == tick and 0 <= start <= t <= 1 and start < 1
    assert hit['hand'] in (-1, 0, 1) and hit['radius'] > 0
    ball = point('from', 'to', (t-start)/(1-start))
    surface = point('surfaceFrom', 'surfaceTo', t)
    assert math.dist(ball, vec('point')) < .0002
    gap = math.dist(ball, surface) - .105 - hit['radius']
    assert gap < .0002, (tick, 'air gap', gap)
    n = vec('normal')
    assert abs(math.hypot(*n)-1) < .001
    assert math.dist(tuple(x-y for x, y in zip(ball, surface)),
                     tuple(c*math.dist(ball, surface) for c in n)) < .0003

    def relative(key):
        return sum((a-b)*k for a, b, k in zip(vec(key), vec('surfaceVelocity'), n))

    assert relative('incoming') < 0
    # With a driven stroke the measured surface velocity precedes the
    # transfer of impulse to the arm. Report closing cases separately.
    if not hit['controlled']:
        pinned = hit.get("post") and ball[1] <= .1211 and n[1] < -.08
        if not pinned:
            assert relative('outgoing') > -.002, (tick, relative('outgoing'))
    for key in ('incoming', 'outgoing', 'spinIn', 'spinOut'):
        assert all(math.isfinite(v) for v in vec(key))
    return 1000*gap, relative('outgoing')


def inspect(path):
    with gzip.open(path, "rt", encoding="utf-8-sig") as f:
        header = json.loads(next(f))
        if header.get("schema") != "projectvolley.beach.v1":
            return
        report = header["report"]
        samples = [json.loads(line) for line in f]
    if "openingDraw" in report:
        assert isinstance(report["openingDraw"], int) and report["openingDraw"] >= -1
    decision = report["decisionTick"]
    assert len(samples) == header["frames"] and samples[-1]["state"]["tick"] == decision + 240
    end = next(r["state"] for r in samples if r["state"]["tick"] == decision)
    assert end["hits"] == samples[-1]["state"]["hits"]
    contacts = [samples[i]["state"] for i in header["marks"]]
    assert len(contacts) == end["hits"]
    measured, secondary = [], []
    body_brushes = 0
    fouls, tail = [], []
    primary = None
    for j, row in enumerate(samples):
        s = row["state"]
        strokes = s.get("brushes") or []
        mesh = s.get("netTouch") or {}
        if mesh.get("radius", 0) and mesh["tick"] == s["tick"]:
            assert s["tick"] == decision and 0 <= mesh["fraction"] <= 1
            if j in header["marks"]:
                assert s["impact"]["fraction"] <= mesh["fraction"] + 1e-6
            for event in strokes:
                assert event["fraction"] <= mesh["fraction"] + 1e-6
        if not strokes and j not in header["marks"]:
            continue
        if "impact" not in s:
            continue  # Original v1 files have no sub-step records.
        assert j and samples[j-1]["state"]["tick"] == s["tick"]-1
        last = 0
        if j in header["marks"]:
            hit = s["impact"]
            assert hit["player"] == s["actor"]
            if hit["hand"] < 0 and hit["controlled"]:
                # Easy can direct a requested first dig off the body. Check
                # the command on this flight, not just the assist flag.
                assert (hit.get("easyReceive") and not hit["block"] and not report["auto"]
                        and report["mode"] == "Easy" and hit["player"] == 0 and s["touches"] == 1
                        and s["action"] != "发球" and primary and primary["player"] >= 2)
                since = max(primary["tick"], s["tick"] - int(.64 * report["physicsHz"]))
                assert any(cmd["Pass"]
                           for sample in samples[max(0, j - s["tick"] + since):j + 1]
                           for cmd in sample.get("inputs") or ())
            measured.append(measure_impact(hit, s["tick"]))
            primary = hit
            last = hit["fraction"]
        for stroke in strokes:
            assert 0 <= stroke["player"] < 4 and not stroke["controlled"]
            if stroke.get("post") or stroke.get("fault"):
                # Whistled touches and loose balls are physical contacts.
                # Neither advances the rally or counts as a legal stroke.
                assert stroke["startFraction"] >= last - .0002
                assert stroke["post"] != stroke["fault"]
                if stroke["post"]:
                    assert s["tick"] > decision and s["hits"] == end["hits"] and s["touches"] == end["touches"]
                    tail.append(measure_impact(stroke, s["tick"]))
                else:
                    assert s["tick"] == decision and report["reason"]
                    fouls.append(measure_impact(stroke, s["tick"]))
                last = stroke["fraction"]
                continue
            assert primary and stroke["player"] == s["last"] == primary["player"]
            assert not stroke["controlled"]
            if stroke["block"]:
                assert primary["block"] and s["touches"] == 1 and stroke["hand"] in (-1, 0, 1)
                # An uninterrupted block can also glance off the head or torso.
                dt = s["tick"] + stroke["fraction"] - primary["tick"] - primary["fraction"]
                assert -.0001 <= dt <= .060 * report["physicsHz"] + .001
                if stroke["hand"] == -1:
                    assert 0 <= stroke["probe"] < 17 + 2 * 27 and not stroke.get("fault")
            else:
                # The primary contact can be a passive hit on the body,
                # followed by another patch during the same movement.
                # A second-team touch after separation must be a fault.
                assert not primary["block"] and s["touches"] in (1, 2, 3)
                assert s["action"] != "发球"
                # A wrist-first spike may roll straight onto the palm and
                # fingertips. Check the time at the beginning of this tick,
                # just as the contact solver does before sweeping the skin.
                follow = (primary["controlled"] and primary["hand"] >= 0 and primary["probe"] == 32
                          and s["actors"][primary["player"]]["action"] == "Spike"
                          and s["tick"] - primary["tick"] - primary["fraction"] < .030 * report["physicsHz"] + .001)
                paired = shared_dive_support(primary, stroke, s, report["physicsHz"])
                if stroke["hand"] >= 0 and primary["hand"] >= 0 and not follow:
                    action = s["actors"][s["last"]]["action"]
                    soft_hand = primary["probe"] < 32 and (action in ("Dive", "Pass") or
                                action == "Set" and not primary["controlled"])
                    # A shank can reach the other hand on the same first dig.
                    forearm_glance = (not primary["controlled"] and s["touches"] == 1
                                      and primary["probe"] >= 32
                                      and stroke["hand"] == 1 - primary["hand"])
                    assert soft_hand or forearm_glance or paired
                if s["touches"] > 1:
                    adjacent = (primary["hand"] == stroke["hand"] >= 0
                                and (primary["probe"] < 32 or follow) and stroke["probe"] < 32)
                    if not adjacent and s["tick"] == primary["tick"]:
                        t = stroke["fraction"]
                        centre = tuple(primary["surfaceFrom"][k] * (1 - t) + primary["surfaceTo"][k] * t for k in "xyz")
                        gap = math.dist(centre, [stroke["point"][k] for k in "xyz"]) - .105 - primary["radius"]
                        if gap > (.01801 if paired else .00501):
                            assert s["tick"] == decision and report["reason"] == "连击"
                dt = s["tick"] + stroke["fraction"] - primary["tick"] - primary["fraction"]
                first = s["touches"] == 1 and s["actors"][s["last"]]["action"] in ("Dive", "Pass")
                limit = .29 if first and "fault" in stroke else .06
                assert -.0001 <= dt <= limit * report["physicsHz"] + .001, (s["tick"], dt, limit)
                body_brushes += 1
            assert abs(stroke["startFraction"]-last) < .0002
            secondary.append(measure_impact(stroke, s["tick"]))
            last = stroke["fraction"]
    previous = None
    count = 0
    for s in contacts:
        i = s["actor"]
        assert 0 <= i <= 3 and s["tick"] <= decision
        if previous is None:
            assert s["action"] == "发球" and i == report["server"]
        else:
            assert i != previous["actor"] or previous["action"] == "拦网"
            assert not (previous["action"] == "发球" and s["action"] == "拦网")
            # A block may ricochet from the wrist onto the head. Check
            # primary contacts as well as brushes: otherwise mislabelling
            # the head as a new team touch would bypass the brush checks.
            if (i == previous["actor"] and previous["action"] == "拦网"
                    and "impact" in previous and "impact" in s and "net" in s):
                first, second = previous["impact"], s["impact"]
                dt = (s["tick"] - previous["tick"] + second["fraction"] - first["fraction"])
                a, b = previous["actors"][i], s["actors"][i]
                if (a["action"] == b["action"] == "Block" and b["age"] >= a["age"]
                        and min(a["feet"]["y"], b["feet"]["y"]) > 0
                        and previous["net"]["recent"]["start"] == s["net"]["recent"]["start"]
                        and second["hand"] == -1 and not second["controlled"]):
                    assert dt > .060 * report["physicsHz"], (s["tick"], "split block")
        count = 0 if previous is None else 1 if i//2 != previous["actor"]//2 else count+1
        assert count <= 3 and count == s["touches"]
        previous = s
    if contacts and report["reason"] in ("界内落地", "发球直接得分", "拦网得分", "发球未过网",
                                         "最后触球出界", "打手出界", "发球出界"):
        b = end["ball"]
        if abs(abs(b["x"])-4) > .12 and abs(abs(b["z"])-8) > .12:
            previous = next(r["state"] for r in samples if r["state"]["tick"] == decision-1)
            mark = landing_depth(previous, end, report["physicsHz"])
            side = int((mark > 0) != report["swapped"]) if mark else end["last"]//2
            loser = side if abs(b["x"]) <= 4 and abs(b["z"]) <= 8 else end["last"]//2
            assert report["winner"] == 1-loser
    control, quick, old, drift, lock, free, peaks = 0, 0, None, 0, 0, 0, []
    for row in samples:
        s = row["state"]
        a = s["actors"][0]
        yaw = heading(a["gaze"])
        if s["tick"] >= decision:
            break
        if s["last"] == 1 and s["touches"] == 1:
            peaks.append(s["ball"]["y"])
        if old:
            quick = max(quick, abs(angle(yaw-old[0]))/(s["tick"]-old[1]))
        old = (yaw, s["tick"])
        if not row["inputs"] or report["auto"]:
            continue
        move = row["inputs"][-1]["Move"]
        if s.get("follow", 0) > .01:
            lock += 1
        else:
            free += 1
        if (move["x"] or move["y"]) and s.get("cameraMode", 0) != 2:
            control += 1
            drift = max(drift, abs(angle(yaw-s.get("moveYaw", 180 if report["swapped"] else 0))))
            assert not any(s.get("assist", {}).values())
    return {"name": path.stem.split(".")[0], "winner": report["winner"], "reason": report["reason"],
            "sweeps": len(measured), "block_brushes": len(secondary) - body_brushes,
            "body_brushes": body_brushes, "fault_impulses": len(fouls), "after_point": len(tail),
            "post_overlap_mm": round(max([0] + [-x[0] for x in tail]), 4),
            "max_gap_mm": round(max((x[0] for x in measured+secondary), default=0), 4),
            "max_overlap_mm": round(max((-x[0] for x in measured+secondary), default=0), 4),
            "closing_vs_preimpact": sum(x[1]<0 for x in measured),
            "touches": len(contacts), "moving": control, "yaw_error": round(drift, 3),
            "peak_turn_per_tick": round(quick, 3), "high_pass": round(max(peaks or [0]), 2),
            "follow_percent": round(100*lock/max(1, lock+free), 1)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--json", type=Path)
    args = parser.parse_args()
    reports = []
    for file in sorted(args.folder.glob("*.jsonl.gz")):
        try:
            item = inspect(file)
        except Exception as exc:
            raise ValueError(f"Invalid rally in {file}") from exc
        if item:
            reports.append(item)
            print(*item.values())
    if not reports:
        raise SystemExit("No beach recordings found")
    if args.json:
        args.json.write_text(json.dumps(reports, ensure_ascii=False, indent=2), encoding="utf-8")
    print("Rallies", len(reports), "touches", sum(x["touches"] for x in reports))
