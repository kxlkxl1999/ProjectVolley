"""Review the editor-only approach, overpass and partner cases in VOLLEY_PROBE."""

import argparse
import csv
import itertools
from pathlib import Path


def read(folder, name, fields, expected):
    with (folder / (name + ".csv")).open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    cases = {tuple(r[k] for k in fields): r for r in rows}
    missing = set(itertools.product(*expected)) - cases.keys()
    if missing or len(cases) != len(rows):
        raise ValueError(f"{name} missing {sorted(missing)} or duplicate scenarios")
    return cases


def review(folder):
    plants = read(folder, "plant", ("scene", "shift"), ("123", ("0.00", "-0.10", "0.10")))
    modes = (("1", "-1"), ("True", "False"))
    shots = read(folder, "overpass", ("side", "easy", "delay", "choice"),
                 (*modes, ("2", "15", "24", "31"), "0123"))
    cover = read(folder, "partner", ("side", "easy", "scene"),
                 (*modes, ("long", "near", "inside", "return", "call", "wide")))
    errors = []
    for key, row in plants.items():
        if (int(row["launch"]) <= 0 or not row["at"] or int(row["launch"]) >= int(row["at"])
                or row["hit"] != "扣球" or row["controlled"] != "True" or row["reason"] == "四次击球"):
            errors.append(f"plant {key} failed to launch, hit and separate")
    for key, row in shots.items():
        choice = key[-1]
        if choice in ("0", "3"):
            if row["shot"] in ("扣球", "轻拍"):
                errors.append(f"overpass {key} attacked without a swing or attacked a serve")
        else:
            kind = "扣球" if choice == "1" else "轻拍"
            # Keep the latest taps as a measurement of the edge of the window.
            if key[2] != "31" and (row["shot"] != kind or row["control"] != "True"):
                errors.append(f"overpass {key} failed to {kind}")
    for key, row in cover.items():
        case = key[-1]
        wanted = {"long": "", "call": "0"}.get(case, "1")
        if row["hitter"] != wanted or row["leave"] != str(case == "long"):
            errors.append(f"coverage {key} wrong receiver or line read")
        if case in ("inside", "call", "return") and row["controlled"] != "True":
            errors.append(f"coverage {key} failed to lift")
    recovery = read(folder, "recovery", ("side", "easy", "own", "case"),
                    (*modes, ("True", "False"), ("front", "step", "short", "tooFast", "player", "opposite", "roll")))
    for key, row in recovery.items():
        own, case = key[-2:]
        if case == "player":
            if row["initial"] != "0" or row["hitter"] == "1":
                errors.append(f"rebound {key} took the player's ball")
        elif case == "tooFast":
            if row["control"] == "True":
                errors.append(f"rebound {key} recovered before landing")
        elif (row["initial"] != "1" or row["hitter"] != "1" or row["control"] != "True"
              or float(row["vy"]) <= 0 or int(row["after"]) < 120 * float(row["landing"])
              or (row["action"], row["touches"]) != (("二传", "2") if own == "True" else ("一传", "1"))):
            errors.append(f"rebound {key} failed to save or counted wrong touch")
    print(f"rebound and controls={len(recovery)}")
    print(f"plants={len(plants)} overpasses and controls={len(shots)} partner={len(cover)}")
    for choice in ("1", "2"):
        group = [r for k, r in shots.items() if k[-1] == choice]
        print(f"choice {choice} controlled {sum(r['control']=='True' for r in group)}/{len(group)}")
    if errors:
        raise ValueError("\n".join(errors))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    review(parser.parse_args().folder)
