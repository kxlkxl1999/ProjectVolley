"""Compare an Easy beach pilot rally with and without the flight guide."""
import argparse
import gzip
from itertools import zip_longest
import json
from pathlib import Path


def header(stream):
    data = json.loads(next(stream))
    report = data["report"]
    if data["schema"] != "projectvolley.beach.v1" or report["mode"] != "Easy":
        raise ValueError("expected an Easy beach rally")
    # These identify this particular recording, not the play or camera.
    report.pop("trialId", None)
    report["beachView"].pop("observedUtc", None)
    return data


def compare(enabled, disabled):
    game = header(enabled)
    if game != header(disabled):
        raise ValueError("rally, build, outcome or camera metadata mismatch")
    changes = []
    frames = 0
    for tick, (left, right) in enumerate(zip_longest(enabled, disabled)):
        if not left or not right:
            raise ValueError(f"truncated recording at tick {tick}")
        a, b = json.loads(left), json.loads(right)
        for inp in a["inputs"]:
            state = inp.pop("Guide")
            if state not in (0, 1, 2, 3):
                raise ValueError(f"unexpected guide state at tick {tick}")
            if not changes or changes[-1][1] != state:
                changes.append((tick, state))
        for inp in b["inputs"]:
            if inp.pop("Guide") != 0:
                raise ValueError(f"disabled guide appeared at tick {tick}")
        if a["state"]["tick"] != tick or a != b:
            raise ValueError(f"input or simulation mismatch at tick {tick}")
        frames += 1
    if game["frames"] != frames or frames != game["report"]["decisionTick"] + 241:
        raise ValueError("missing frames or incomplete two-second tail")
    states = [value for _, value in changes]
    if (1, 2) not in zip(states, states[1:]) or states[-1] != 0:
        raise ValueError("expected white to green on approach and hidden at the end")
    return frames, changes


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("enabled", type=Path)
    parser.add_argument("disabled", type=Path)
    args = parser.parse_args()
    with gzip.open(args.enabled) as on, gzip.open(args.disabled) as off:
        count, transitions = compare(on, off)
    print(count, "identical frames. Guide transitions (tick, state)", transitions)
