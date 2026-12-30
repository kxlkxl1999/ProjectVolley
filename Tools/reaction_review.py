"""Verify reaction delays against the packets actually consumed by BeachPilot.

Run on a completed pilot session. When handing over after a fixed approach,
--setup N explicitly exempts only packets 1..N. Optional rally files report
the first visible green position tick and subsequent key-down. Versions
through 0.10.16 used a separate, darker timing cue.
"""
import argparse
from collections import Counter
import gzip
import json
from pathlib import Path

from human_pilot import plan


def verify(folder, setup=0):
    def packet(index):
        if index == 0:
            return "1 - 0 0 -"
        return (folder / f"in{index:04d}.txt").read_text(encoding="utf-8-sig").strip()

    if setup < 0:
        raise ValueError("negative setup length")
    counts = Counter()
    previous = packet(setup)
    index = setup
    records = (folder / "human_pilot.jsonl").read_text(encoding="utf8").splitlines()
    for line in records:
        row = json.loads(line)
        expected = f"in{index+1:04d}.txt"
        if row["out"] != index or row["file"] != expected or previous == "quit":
            raise ValueError(f"unexpected order or missing decision at OUT {index}")
        ms = row["delay_ms"]
        if not isinstance(ms, int) or ms < 150:
            raise ValueError(f"invalid reaction delay before {expected}")
        sent, frames = plan(row["command"], ms, previous)
        if sent != row["sent"] or sent != packet(index+1):
            raise ValueError(f"reaction or held inputs differ in {expected}")
        if row["delay_frames"] != frames or row["effective_ms"] != round(frames*1000/60, 3):
            raise ValueError(f"wrong reaction timing in {expected}")
        if frames:
            counts[ms, frames] += 1
        index += 1
        previous = sent
    if previous != "quit" or not counts:
        raise ValueError("incomplete pilot session or no decisions")
    indices = {int(f.stem[2:]) for f in folder.glob("in*.txt") if f.stem[2:].isdigit()}
    if indices != set(range(1, index+1)):
        raise ValueError("unexpected or missing input packets")
    return counts


def cues(path):
    with gzip.open(path, "rt", encoding="utf-8-sig") as stream:
        header = json.loads(next(stream))
        if header["schema"] != "projectvolley.beach.v1" or header["report"]["physicsHz"] != 120:
            raise ValueError("expected a 120 Hz beach rally")
        end = header["report"]["decisionTick"]
        # Preserve the meaning of the archived timing measurements.
        version = tuple(map(int, header["report"].get("build", "0.0.0").split(".")))
        cue_color = 2 if version >= (0, 10, 17) else 3
        results = []
        active = None
        held = None
        previous = 0
        tick = -1
        for tick, line in enumerate(stream):
            row = json.loads(line)
            state = row["state"]
            if state["tick"] != tick:
                raise ValueError(f"missing physics step at {tick}")
            if tick > end:
                continue
            for cmd in row["inputs"]:
                guide = cmd["Guide"]
                if guide == cue_color and previous != cue_color:
                    active = dict(cue=tick, kind='position' if cue_color == 2 else 'timing')
                    results.append(active)
                previous = guide
                if held is not None and cmd["JumpUp"]:
                    held["release"] = tick
                    held = None
                if active is None:
                    continue
                if guide != cue_color:
                    active.setdefault("cue_end", tick)
                if cmd["JumpDown"] and "down" not in active:
                    held = active
                    active.update(down=tick, on_cue=(guide == cue_color),
                                  elapsed_ms=round((tick-active["cue"])*1000/120, 1))
                if "down" not in active:
                    if state["actor"] >= 0:
                        active = None
                    continue
                if cmd["Pass"] or cmd["RightClick"]:
                    active.setdefault("click", tick)
                if state["actors"][0]["feet"]["y"] > .005:
                    active.setdefault("air", tick)
                if state["actor"] >= 0:
                    active.update(next_touch=tick, actor=state["actor"], action=state["action"])
                    active = None
        if tick+1 != header["frames"] or tick != end+240:
            raise ValueError("incomplete rally or tail")
        return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--setup", type=int, default=0)
    parser.add_argument("--rally", type=Path, help="optional completed audit or replay for timing")
    args = parser.parse_args()
    for (delay, frames), n in sorted(verify(args.folder, args.setup).items()):
        print(f"{delay} ms -> {frames} frames, {n} decisions")
    if args.rally:
        print(args.rally, json.dumps(cues(args.rally), ensure_ascii=False))
