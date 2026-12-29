"""Run the independent diagnostics on the local recordings of a single build.
Reports are triage for reviewers. Exit zero does not certify physical realism.
"""
from pathlib import Path
import argparse
import os
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor

tools = Path(__file__).resolve().parent


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("folder", type=Path)
    ap.add_argument("--only", nargs="+")
    ap.add_argument("--jobs", type=int, default=3)
    args = ap.parse_args()
    root = args.folder.resolve()
    out = root / "metrics"
    out.mkdir(exist_ok=True)
    motion = root / "pro/motion"
    tracks = motion / "tracks"
    beach = root / "final/audit"
    cases = {key: [tracks] for key in (
        "air_review", "anatomy_review", "ball_review", "clearance_review",
        "contact_review", "forcecross", "head_clearance", "line_review",
        "stride_review", "support_review", "touch_review", "turn_review")}
    cases.update({
        "continuity_review": [tracks, "--strict"],
        "motion_review": [motion / "joints.csv", "--physics", "--check-flight"],
        "beach_match_review": [beach],
        "beach_pose_review": [beach],
        "beach_touch_review": [beach, "--csv", out / "beach_touch_review.csv"],
        "bias_review": [tracks, root / "early/motion/tracks", root / "late/motion/tracks", "--strict"],
        "view_review": [motion],
        "forcecross_sanity": [],
    })

    if (root / "boundary").is_dir():
        cases["beach_boundary_review"] = [root]
    if (beach.parent / "reception/compare.csv").is_file():
        cases["beach_reception_review"] = [beach.parent / "reception"]
        cases["beach_view_review"] = [beach, beach.parent / "reception"]
    if (beach.parent / "sounds.csv").is_file():
        cases["beach_audio_review"] = [beach.parent, "--mix", out / "listening"]

    def check(name):
        with (out / (name + ".txt")).open("w", encoding="utf8") as log:
            p = subprocess.run([sys.executable, "-B", tools / (name + ".py"), *cases[name]],
                               stdout=log, stderr=subprocess.STDOUT,
                               env=dict(os.environ, PYTHONUTF8="1", OPENBLAS_NUM_THREADS="1"))
        print(name, p.returncode, flush=True)
        return p.returncode

    with ThreadPoolExecutor(max_workers=args.jobs) as workers:
        codes = list(workers.map(check, args.only or list(cases)))
    return int(any(codes))


if __name__ == "__main__":
    sys.exit(main())
