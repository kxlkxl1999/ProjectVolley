"""Send a preplanned 60 Hz keyboard/mouse sequence to a local -beachPilot session.

Omit the command to inspect the current prompt and image path. After looking at
that image, use --expect with its OUT number. Examples (PowerShell):
  python -B Tools/human_pilot.py pilot --expect 0 --delay-ms 180 "6 wr 8 0 l;4 - 0 0 -"
  python -B Tools/human_pilot.py pilot "watch 12" --wait-next
  python -B Tools/human_pilot.py pilot quit

Each new plan incurs one reaction delay. Watch continues the previous hold
without mouse movement. Releasing a key/button is a new plan. These delays
model game frames, not measured human response times.
"""
import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import sys
from tempfile import NamedTemporaryFile
import time


def packet(step):
    fields = step.split()
    if len(fields) != 5:
        raise ValueError("Expected: frames keys dx dy buttons")
    n, keys, x, y, buttons = fields
    if not re.fullmatch(r"-|[wasdrjtyn]+", keys) or not re.fullmatch(r"-|[lr]+", buttons):
        raise ValueError("Invalid keys or buttons: " + step)
    n, x, y = int(n), int(x), int(y)
    if not 1 <= n <= 300 or not all(-2**31 <= v < 2**31 for v in (x, y)):
        raise ValueError("Use 1..300 frames and signed 32-bit mouse deltas")
    return f"{n} {keys} {x} {y} {buttons}"


def plan(command, delay_ms, previous):
    if command == "quit":
        return "quit", 0
    _, keys, _, _, buttons = packet(previous.split(";")[-1]).split()
    if command == "watch" or command.startswith("watch "):
        frames = int(command[5:].strip() or 1)
        return packet(f"{frames} {keys} 0 0 {buttons}"), 0
    steps = [packet(step) for step in command.split(";")]
    delay = (delay_ms * 60 + 999) // 1000
    # BeachPilot clamps each individual packet to 300 frames.
    hold = [f"{min(300, left)} {keys} 0 0 {buttons}" for left in range(delay, 0, -300)]
    return ";".join(hold + steps), delay


def ready(folder, serial, timeout):
    out = folder / f"out{serial:04d}.txt"
    view = folder / f"view{serial:04d}.png"
    deadline = time.monotonic() + timeout
    while True:
        try:
            prompt = out.read_text(encoding="utf-8-sig").strip()
            with view.open("rb") as image:
                image.seek(-12, os.SEEK_END)
                if prompt and image.read() == b"\0\0\0\0IEND\xaeB`\x82":
                    return f"OUT {serial:04d}  {prompt}\n{view}"
        except (OSError, UnicodeDecodeError):
            pass  # Unity may still be writing the prompt or PNG.
        if time.monotonic() >= deadline:
            raise TimeoutError(f"Waiting for {out.name} and {view.name} timed out")
        time.sleep(0.05)


def publish(target, content):
    tmp = NamedTemporaryFile(dir=target.parent, delete=False)
    temp = Path(tmp.name)
    try:
        with tmp:
            tmp.write(content.encode("ascii"))
        # Both operations fail if another reviewer already supplied this IN.
        if os.name == "nt":
            os.rename(temp, target)
        else:
            os.link(temp, target)
    finally:
        temp.unlink(missing_ok=True)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path)
    parser.add_argument("command", nargs="?")
    parser.add_argument("--delay-ms", type=int, default=250, help="minimum 150, default 250")
    parser.add_argument("--expect", type=int, help="only act on this OUT serial")
    parser.add_argument("--timeout", type=float, default=30)
    parser.add_argument("--wait-next", action="store_true", help="also show the result after sending")
    args = parser.parse_intermixed_args()
    folder = args.folder.resolve()
    if not folder.is_dir() or args.delay_ms < 150 or not 0 <= args.timeout < float("inf"):
        parser.error("Require a session directory, delay >= 150 ms and a finite nonnegative timeout")
    serial = max((int(p.stem[len(prefix):]) for prefix in ("in", "out")
                  for p in folder.glob(prefix + "*.txt")
                  if re.fullmatch(prefix + r"[0-9]{4,}", p.stem)), default=0)
    if args.expect is not None and serial != args.expect:
        parser.error(f"Expected OUT {args.expect}, current or pending OUT is {serial}")
    try:
        previous = (folder / f"in{serial:04d}.txt").read_text(encoding="utf-8-sig").strip() if serial else "1 - 0 0 -"
        if previous == "quit":
            parser.error("Session already ended")
        print(ready(folder, serial, args.timeout), flush=True)
        if args.command is None:
            return
        command = args.command.strip()
        sent, delay = plan(command, args.delay_ms, previous)
        target = folder / f"in{serial+1:04d}.txt"
        record = dict(utc=datetime.now(timezone.utc).isoformat(), out=serial, file=target.name,
                      delay_ms=args.delay_ms, delay_frames=delay, effective_ms=round(delay*1000/60, 3),
                      command=command, sent=sent)
        with (folder / "human_pilot.jsonl").open("a", encoding="utf-8") as log:
            publish(target, sent)
            log.write(json.dumps(record) + "\n")
        print(f"Sent {target.name}  {sent}", flush=True)
        if args.wait_next and sent != "quit":
            print(ready(folder, serial+1, args.timeout))
    except (OSError, ValueError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
