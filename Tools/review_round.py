"""One row per independent reviewer, for one exact Windows build."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
TABLE = ROOT / "Docs/ReviewChecklist.md"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def roster():
    rows = re.findall(r"^\| ([a-z_]+) \| ([^|]+) \|", TABLE.read_text(encoding="utf8"), re.M)
    if not rows or len(dict(rows)) != len(rows):
        raise ValueError("Empty or duplicate review roles")
    return dict(rows)


def stamp(build):
    data = json.loads((build / "ProjectVolley.build.json").read_text(encoding="utf-8-sig"))
    if not re.fullmatch(r"[a-f0-9]{32}", data["buildId"]):
        raise ValueError("Invalid build id")
    if digest(build / "ProjectVolley_Data/Managed/Assembly-CSharp.dll") != data["codeSha256"].lower():
        raise ValueError("Assembly does not match the manifest")
    return data


def verify_trace(path, identity):
    with gzip.open(path, "rt", encoding="utf-8-sig") as f:
        report = json.loads(next(f))["report"]
    if any(report.get(field) != identity[field] for field in ("buildId", "codeSha256", "sourceCommit")):
        raise ValueError("Recording belongs to a different player build")


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("action", choices=["start", "record", "status"])
    ap.add_argument("build", type=Path)
    ap.add_argument("--role", choices=list(roster()))
    ap.add_argument("--reviewer", help="Unique independent agent name")
    ap.add_argument("--result", choices=["clear", "finding", "limited"])
    ap.add_argument("--evidence", type=Path, help="A local recording, frame or diagnostic output")
    ap.add_argument("--trace", type=Path, help="Associated .jsonl.gz from the same build and test run")
    ap.add_argument("--note", help="Sample, observation, limitations and relevant film reference")
    args = ap.parse_args()
    identity = stamp(args.build)
    folder = ROOT / "Artifacts/ReviewRounds" / identity["buildId"]
    manifest = folder / "round.json"
    if args.action == "start":
        folder.mkdir(exist_ok=True, parents=True)
        if not manifest.exists():
            with manifest.open("x", encoding="utf8") as file:
                json.dump(identity, file, ensure_ascii=False, indent=2)
    if not manifest.exists() or json.loads(manifest.read_text(encoding="utf8")) != identity:
        ap.error("Start a new review for this build")
    rows = {}
    for role in roster():
        path = folder / (role + ".json")
        if path.exists():
            data = json.loads(path.read_text(encoding="utf8"))
            if data["identity"] != identity or data["role"] != role:
                ap.error("Incompatible record: " + role)
            rows[role] = data
    if args.action == "record":
        if not all([args.role, args.reviewer, args.result, args.evidence, args.note]):
            ap.error("record requires --role --reviewer --result --evidence --note")
        if args.role in rows:
            ap.error("Already recorded for this build")
        if args.reviewer in {data["reviewer"] for data in rows.values()}:
            ap.error("Each role must have its own reviewer")
        sample = args.evidence.resolve(strict=True)
        trace = (args.trace or sample).resolve(strict=True)
        verify_trace(trace, identity)
        data = dict(identity=identity, role=args.role, reviewer=args.reviewer, result=args.result,
                    trace=str(trace), traceHash=digest(trace),
                    evidence=str(sample), sha256=digest(sample), note=args.note)
        with (folder / (args.role + ".json")).open("x", encoding="utf8") as file:
            json.dump(data, file, ensure_ascii=False, indent=2)
        print(args.role, args.result)
        return 0
    print(folder)
    missing = failed = 0
    for role, name in roster().items():
        rec = rows.get(role)
        if not rec:
            print(role, name, "PENDING")
            missing += 1
            continue
        path = Path(rec["evidence"])
        trace = Path(rec["trace"])
        ok = (path.is_file() and digest(path) == rec["sha256"]
              and trace.is_file() and digest(trace) == rec["traceHash"])
        print(role, name, rec["reviewer"], rec["result"] if ok else "EVIDENCE CHANGED", rec["note"])
        missing += int(not ok)
        failed += int(rec["result"] != "clear")
    print(f"{len(rows)}/{len(roster())} recorded, {missing} missing or stale, {failed} findings/limits")
    return 0 if args.action == "start" else 2 if missing else 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
