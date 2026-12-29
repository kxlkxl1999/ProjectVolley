"""Reconstruct beach first-person projection from the saved head and gaze.

Check the player's movement basis and the ball's projected centre, independent
of the rendered HUD. A centre outside the viewport can still leave a visible
part of the ball. Occlusion, comfort and reaction time require separate review.
"""
import argparse
import base64
from collections import Counter
import gzip
import json
import math
from pathlib import Path
import struct


def vec3(v):
    return v['x'], v['y'], v['z']


def rotate(q, v):
    x, y, z, w = q
    a, b, c = v
    u = 2 * (y * c - z * b)
    t = 2 * (z * a - x * c)
    s = 2 * (x * b - y * a)
    return a+w*u+y*s-z*t, b+w*t+z*u-x*s, c+w*s+x*t-y*u


def project(row, head, ratio):
    s = row['state']
    p = s['actors'][0]
    raw = base64.b64decode(row['pose'])
    root = struct.unpack_from('<10f', raw)
    point = struct.unpack_from('<3f', raw, 40*head)
    offset = rotate(root[3:7], point)
    yaw = math.radians(p['yaw'])
    eyes = tuple(sum(v) for v in zip(root[:3], offset, (.085*math.sin(yaw), .065, .085*math.cos(yaw))))
    gaze = p['gaze']
    q = (*vec3(gaze), gaze['w'])
    rel = tuple(v - u for v, u in zip(vec3(s['ball']), eyes))
    x, y, z = rotate((-q[0], -q[1], -q[2], q[3]), rel)
    tan = math.tan(math.radians(79/2))
    visible = z > 0 and abs(x) < tan * ratio * z and abs(y) < tan * z
    front = rotate(q, (0, 0, 1))
    azimuth = math.degrees(math.atan2(front[0], front[2]))
    return visible, front, azimuth, eyes


def inspect(path):
    count = Counter()
    last = None
    speed = drift = 0.
    with gzip.open(path, 'rt', encoding='utf-8-sig') as stream:
        h = json.loads(next(stream))
        report = h['report']
        if report['auto']:
            return count
        view = report['beachView']
        head = h['names'].index('Head')
        assert h['roots'][0] == 0 and h['parents'][head] == 0
        for i, line in enumerate(stream):
            row = json.loads(line)
            st = row['state']
            if st['cameraMode'] != 0:
                last = None
                continue
            tick = st['tick']
            inside, front, yaw, eyes = project(row, head, view['aspect'])
            if tick == view['tick'] and view['lens'] == 4 and view['focus'] == 0:
                assert math.dist(eyes, vec3(view['position'])) < .001, (path.name, tick, 'eye mismatch')
                assert math.dist(vec3(st['ball']), vec3(view['ball'])) < .001, (path.name, tick, 'ball mismatch')
            if tick >= report['decisionTick']:
                continue
            if last is not None:
                dist = min(1., math.dist(front, last[0]) / 2)
                dps = math.degrees(2 * math.asin(dist)) * report['physicsHz'] / (tick - last[1])
                speed = max(speed, dps)
            last = front, tick
            if any(st['intent'].values()):
                drift = max(drift, abs(math.remainder(st['moveYaw'] - yaw, 360.)))
                count['moving'] += 1
                assert not any(st['assist'].values())
            if st['follow'] > .95:
                count['tracking'] += 1
                if not inside:
                    count['tracking_outside'] += 1
            if st['actor'] == 0 and i in h['marks']:
                count['contact'] += 1
                if not inside:
                    count['contact_outside'] += 1
                    print('check view', path.name, tick, st['action'])
    print(path.name, 'forward change %.1f deg/s, held axis error %.4f deg' % (speed, drift), dict(count))
    assert drift < .1
    return count


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folders', type=Path, nargs='+')
    total = Counter()
    for folder in parser.parse_args().folders:
        for file in sorted(folder.glob('*.jsonl.gz')):
            total.update(inspect(file))
    assert total['moving']
    print('total', dict(total))
