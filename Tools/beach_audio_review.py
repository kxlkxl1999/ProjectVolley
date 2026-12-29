"""Check beach action audio exports and render short stereo reference mixes.

    python -B Tools/beach_audio_review.py samples/final --mix samples/listen

Use the dry game samples and actual event log. These offline references use a
simple equal-power pan law, independent of system volume and the Unity mixer.
"""
import argparse
import base64
from collections import Counter, defaultdict
import csv
import gzip
import json
from pathlib import Path
import wave

import numpy as np

if __package__:
    from .beach_pose_review import resolve, rotation
    from .stride_review import SOLES
else:
    from beach_pose_review import resolve, rotation
    from stride_review import SOLES


RATE = 24000
EDGES = [(7, np.array(SOLES["L"])), (29, np.array(SOLES["R"]))]
NAMES = ('stepA', 'stepB', 'stepC', 'stepD', 'stopA', 'stopB', 'land', 'bounce',
         'slide', 'set', 'spike', 'serve', 'poke', 'block', 'glance', 'pass', 'net', 'water', 'brush')


def samples(folder):
    # Older players exported 17 samples. Require both extra cues together.
    sources = folder / 'sounds'
    size = len(NAMES) if any((sources / (str(i) + '.wav')).exists() for i in (17, 18)) else 17
    return [read_pcm(sources / (str(i) + '.wav')) for i in range(size)]


def read_pcm(path):
    with wave.open(str(path), 'rb') as wav:
        assert wav.getsampwidth() == 2 and wav.getnchannels() == 1
        samples = np.frombuffer(wav.readframes(wav.getnframes()), '<i2').astype(float) / 32768
        assert np.max(np.abs(samples)) > .008, (path, "silent")
        return samples, wav.getframerate()


def render(bank, entries, frames):
    output = np.zeros((frames * (RATE // 120) + RATE, 2))
    for tick, actor, cue, gain, pan, pitch in entries:
        assert 0 <= tick <= frames and 0 <= actor <= 4
        assert 0 < gain <= 1.3 and abs(pan) <= 1 and .7 <= pitch <= 1.3
        samples, rate = bank[cue]
        phase = np.arange(0, len(samples) - 1, rate * pitch / RATE)
        source = np.interp(phase, np.arange(len(samples)), samples)
        stereo = np.sqrt(.5 * np.array([1 - pan, 1 + pan])) * gain
        start = round(tick * RATE / 120)
        output[start:start + len(source)] += source[:, None] * stereo
    return output


def save(path, output):
    with wave.open(str(path), 'wb') as wav:
        wav.setparams((2, 2, RATE, 0, 'NONE', 'NONE'))
        wav.writeframes((np.clip(output, -1, 1) * 32767).round().astype('<i2').tobytes())


def check_motion(header, stream, entries):
    """Use the recorded eye, gaze and both sole outlines at each sound onset."""
    report = header['report']
    point = report['number']
    marks = set(header['marks'])
    cues = defaultdict(list)
    for tick, actor, cue, _, pan, _ in entries:
        cues[tick].append((actor, cue, pan))
    states, poses, hits = [], [], []
    secondary, last = {}, [-1.] * 4
    for index, line in enumerate(stream):
        if index not in cues and index not in marks and '"post":' not in line:
            continue
        row = json.loads(line)
        state = row['state']
        assert state['tick'] == index, (point, index, state['tick'])
        if index in marks:
            hits.append((index, state['actor']))
            last[state['actor']] = (index - 1 + state['impact']['fraction']) / 120
        for hit in state.get('brushes') or ():
            if 'post' not in hit:  # no secondary cue on older players
                continue
            actor = hit['player']
            now = (index - 1 + hit['fraction']) / 120
            impulse = np.linalg.norm([hit['outgoing'][k] - hit['incoming'][k] for k in 'xyz'])
            if now - last[actor] >= .018 and impulse >= 1.5:
                secondary[index, actor] = hit['point']
                last[actor] = now
        states.append(state)
        poses.append(np.frombuffer(base64.b64decode(row['pose']), '<f4'))
    observed = [(t, a) for t, a, cue, *_ in entries if 9 <= cue <= 15]
    assert hits == observed, (point, hits, observed)
    extra = [(t, a) for t, a, cue, *_ in entries if cue == 18]
    assert list(secondary) == extra, (point, 'secondary', list(secondary), extra)
    assert set(cues) <= {s['tick'] for s in states}, (point, "missing cue frame")
    xyz, axes, _ = resolve(header, poses)
    side = -1 if report['swapped'] else 1
    max_error = max_gap = 0.
    for i, state in enumerate(states):
        tick = state['tick']
        camera = state['cameraMode']
        player = state['actors'][0]
        yaw = np.radians(player['yaw'])
        eye = xyz[i, 0, 4] + [.085 * np.sin(yaw), .065, .085 * np.cos(yaw)]
        right = rotation(np.array([player['gaze'][k] for k in 'xyzw']))[:, 0]
        for actor, cue, pan in cues[tick]:
            if cue < 6:
                gap = min(xyz[i, actor, foot, 1] + np.min(edge @ axes[i, actor, foot, 1])
                          for foot, edge in EDGES)
                if cue < 4 or state['actors'][actor]['action'] == 'Dive':
                    max_gap = max(max_gap, gap)
                    assert gap < .0011, (point, tick, actor, "unsupported step", gap)
                else:
                    assert gap < .0181, (point, tick, actor, "unsupported brake", gap)
            # A capture may switch cameras mid-rally. The trailing camera's
            # orbit is not stored in the player gaze.
            if camera == 1:
                continue
            pos = (secondary[tick, actor] if cue == 18 else
                   state['impact']['point'] if 9 <= cue <= 15 else
                   state['ball'] if actor == 4 else state['actors'][actor]['feet'])
            if camera == 2:
                lateral = (3.1 * side * pos['x'] + 13 * pos['z']) / np.hypot(3.1, 13)
                expected = np.clip(.074 * lateral, -.77, .77)
            else:
                delta = np.array([pos[k] for k in 'xyz']) - eye
                distance = np.linalg.norm(delta)
                expected = .66 * (right @ delta) / distance if distance > 1e-5 else 0
            error = abs(pan - expected)
            assert error < .00002, (point, tick, actor, cue, expected, pan)
            max_error = max(max_error, error)
    return hits, max_error, 1000 * max_gap


def pilot(folder, dest):
    """Rebuild the frame-clock soundtrack of a deterministic pilot rerun."""
    bank = samples(folder)
    entries = []
    with (folder / 'timeline.csv').open(encoding='utf-8-sig') as f:
        for row in csv.DictReader(f):
            entries.append((int(row['sampleTick']), int(row['actor']), int(row['cue']),
                            float(row['gain']), float(row['pan']), float(row['pitch'])))
    frames = len(list(folder.glob('play*.png')))
    assert frames > 0 and entries
    output = render(bank, entries, 4 * frames)[:frames * (RATE // 30)]
    peak = np.max(np.abs(output))
    assert 0 < peak < 1, peak
    print(f'pilot {frames} frames, {len(entries)} cues, peak {peak:.3f}')
    dest.mkdir(parents=True, exist_ok=True)
    save(dest / 'pilot.wav', output)


def check(folder, dest):
    bank = samples(folder)
    groups = defaultdict(list)
    counts = Counter()
    if dest:
        dest.mkdir(parents=True, exist_ok=True)
    with (folder / 'sounds.csv').open(encoding='utf-8-sig') as f:
        for row in csv.DictReader(f):
            cue = int(row['cue'])
            counts[NAMES[cue]] += 1
            groups[int(row['point'])].append((int(row['tick']), int(row['actor']), cue,
                                              float(row['gain']), float(row['pan']), float(row['pitch'])))
    tracks = folder / 'audit' if (folder / 'audit').is_dir() else folder
    paths = sorted(tracks.glob('auto*.jsonl.gz'))
    assert paths and len(paths) == len(groups), (len(paths), len(groups))
    for path in paths:
        with gzip.open(path, 'rt', encoding='utf-8-sig') as f:
            header = json.loads(next(f))
            report = header['report']
            point = report['number']
            entries = groups[point]
            hits, pan_error, step_gap = check_motion(header, f, entries)
        decision = report['decisionTick']
        seconds = (decision + 240) / 120
        output = render(bank, entries, decision + 240)
        peak = np.max(np.abs(output))
        slides = [(t, a) for t, a, cue, *_ in entries if cue == 8]
        print(f'ball {point:02d} {seconds:.2f}s, {len(hits)} hits, peak {peak:.3f}, slides {slides}, '
              f'post-score {sum(t > decision for t, *_ in entries)}, '
              f'max pan error {pan_error:.6f}, max step gap {step_gap:.2f} mm')
        assert np.isfinite(peak) and peak < 1
        if dest:
            save(dest / f'auto{point}.wav', output[:round(seconds * RATE)])
    print('cues', sum(counts.values()), dict(sorted(counts.items())))
    print('No judgement of hardware playback or perceived loudness.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    parser.add_argument('--mix', type=Path)
    opt = parser.parse_args()
    if (opt.folder / 'timeline.csv').exists():
        pilot(opt.folder, opt.mix or opt.folder)
    else:
        check(opt.folder, opt.mix)
