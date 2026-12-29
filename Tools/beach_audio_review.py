"""Check beach action audio exports and render short stereo reference mixes.

    python -B Tools/beach_audio_review.py samples/final --mix samples/listen

Use the dry game samples and actual event log. These offline references use a
simple equal-power pan law, independent of system volume and the Unity mixer.
"""
import argparse
from collections import Counter, defaultdict
import csv
import gzip
import json
from pathlib import Path
import wave

import numpy as np


RATE = 24000
NAMES = ('stepA', 'stepB', 'stepC', 'stepD', 'stopA', 'stopB', 'land', 'bounce',
         'slide', 'set', 'spike', 'serve', 'poke', 'block', 'glance', 'pass', 'net')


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


def pilot(folder, dest):
    """Rebuild the frame-clock soundtrack of a deterministic pilot rerun."""
    bank = [read_pcm(folder / 'sounds' / (str(i) + '.wav')) for i in range(len(NAMES))]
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
    bank = [read_pcm(folder / 'sounds' / (str(i) + '.wav')) for i in range(len(NAMES))]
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
            marks = set(header['marks'])
            hits = []
            stereo = {}
            for i, line in enumerate(f):
                if i in marks:
                    state = json.loads(line)['state']
                    hits.append((state["tick"], state["actor"]))
                    if state.get("cameraMode") == 2:
                        b = state["impact"]["point"]
                        side = -1 if report["swapped"] else 1
                        right = (3.1 * side * b["x"] + 13 * b["z"]) / np.hypot(3.1, 13)
                        stereo[hits[-1]] = float(np.clip(.074 * right, -.77, .77))
        entries = groups[point]
        observed = [(t, a) for t, a, cue, *_ in entries if 9 <= cue <= 15]
        assert hits == observed, (point, hits, observed)
        if stereo:
            # The capture driver can switch from sideline to player view
            # mid-rally. Compare only matching camera/tick/actor pairs.
            pan = {(t, a): p for t, a, cue, g, p, _ in entries if 9 <= cue <= 15}
            for hit, expected in stereo.items():
                assert abs(pan[hit]-expected) < .00002, (point, hit, expected, pan[hit])
        decision = report['decisionTick']
        seconds = (decision + 240) / 120
        output = render(bank, entries, decision + 240)
        peak = np.max(np.abs(output))
        slides = [(t, a) for t, a, cue, *_ in entries if cue == 8]
        print(f'ball {point:02d} {seconds:.2f}s, {len(hits)} hits, peak {peak:.3f}, slides {slides}, '
              f'post-score {sum(t > decision for t, *_ in entries)}')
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
