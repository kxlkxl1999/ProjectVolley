"""Check scripted timing variants and passive collisions using recorded controls.

Run on -auditFull track directories made with or without -auditBias:
    python Tools/bias_review.py baseline early late --csv cases.csv --strict

All clips should be from one build. No feedback notes or personal input traces
are read. Early/late variants are matched to their nominal clip when included.
For passive rebounds, count changes in velocity beyond drag, gravity and
Magnus acceleration, from launch to the first net or floor interaction.
A bounce on the same tick as a court event is deliberately not inferred.
Rebound records may contain several contacts inside a single physics tick.
Check each against its moving surface and count the affected ticks separately.
For jumps, compare input order with actual toe-off and sample both shoe
meshes over the final 100 ms of the support phase.
"""
import argparse
from collections import Counter
import csv
import math
from pathlib import Path
import re

if __package__:
    from . import anatomy_review as rig
    from .contact_review import cross
    from .stride_review import shoe
else:
    import anatomy_review as rig
    from contact_review import cross
    from stride_review import shoe


NAME = re.compile(r"^([A-Z]{3}-[0-9]+(?:-[LR])?)-0(?:-(early|late)(4|8))?\.jsonl\.gz$")


def impacts(states, start, end):
    b = -math.expm1(-.22/120)/.22
    for tick in range(max(1, start+1), end):
        prev, now = states[tick-1], states[tick]
        if now['netHits']:
            break
        v = rig.vec(prev['velocity'])
        a = rig.add((0, -9.81, 0), rig.mul(cross(rig.vec(prev['spin']), v), .004))
        expected = rig.add(v, rig.mul(rig.sub(a, rig.mul(v, .22)), b))
        if math.dist(expected, rig.vec(now['velocity'])) > .002:
            yield tick


def dissipative(event):
    # A moving limb can accelerate the ball in world space. Compare kinetic
    # energy including shell spin in the frame of the contact patch instead.
    u = rig.vec(event['surfaceVelocity'])
    n = rig.vec(event['normal'])
    vin = rig.sub(rig.vec(event['incoming']), u)
    vout = rig.sub(rig.vec(event['outgoing']), u)
    def energy(v, spin):
        w = rig.vec(event[spin])
        return rig.dot(v,v) + (2/3)*.105**2*rig.dot(w,w)
    return (rig.dot(vin,n)<=.001 and rig.dot(vout,n)>=-.001
            and energy(vout,'spinAfter')<=energy(vin,'spinBefore')+.001)


def event_ticks_match(events, states, observed):
    # Each event must fall within an observed impulse step and vice versa.
    def covers(event, i):
        return states[i-1]['clock']-2e-6<=event['time']<=states[i]['clock']+2e-6
    return (all(any(covers(e, i) for i in observed) for e in events)
            and all(any(covers(e, i) for e in events) for i in observed))


def push_gap(h, rows, takeoff):
    """Largest simultaneous gap under both shoes just before toe-off, in mm."""
    skeleton = rig.Rig(h)
    poses = (skeleton.project(row) for row in rows[max(0,takeoff-12):takeoff])
    return max((min(shoe(side, pose, None)[0] for side in 'LR') for pose in poses), default=0)


def gait_tick(name, inputs):
    """The single sprint, reversal, camera or brake edge varied by VaryExample."""
    if name in ('RUN-01','RUN-04','RUN-05'):
        return next((i+1 for i in reversed(range(len(inputs)))
                     if any(inputs[i]['Move'].values())), -1)
    if name=='RUN-02':
        return next((i for i, m in enumerate(inputs) if m['Sprint']), -1)
    if name=='RUN-03':
        return next((i for i, m in enumerate(inputs) if m['Move']['x']>0), -1)
    if name=='RUN-06':
        return next((i for i, m in enumerate(inputs) if m['Mouse']['x']), -1)
    if name=='RUN-07':
        return next((i+1 for i in reversed(range(len(inputs))) if inputs[i]['Mouse']['x']), -1)
    return -1


def sample(path):
    name, sign, ticks = NAME.fullmatch(path.name).groups()
    bias = int(ticks or 0)*(-1 if sign == 'early' else 1)
    h, rows, r = rig.read_take(path)
    rig.validate(h, rows)
    if r['number'] or r['view'] != 'audit':
        raise ValueError(f"Expected scripted audit trajectory: {path.name}")
    if r['physicsHz']!=120:
        raise ValueError(f"Expected a 120 Hz recording: {path.name}")
    states = [row['state'] for row in rows]
    controls = [s['input'] for s in states]
    buttons = [i for i, m in enumerate(controls) if m['Pass'] or m['RightClick']]
    if name.startswith('SRV-'):
        buttons = buttons[1:]  # toss
    jump_key = 'JumpDown' if name.startswith('SRV-') else 'JumpUp'
    release = [i for i, m in enumerate(controls) if m[jump_key]]
    # Keep both edges. An off-tempo key can inadvertently repeat the entire
    # push after the body has begun extending on the scheduled approach.
    takeoff = -1
    if r['jumps']:
        takeoff = next((i for i in range(1, len(states))
                        if states[i-1]['grounded'] and not states[i]['grounded']), -1)
    push = takeoff-release[0] if release and takeoff>=0 else -1
    gap = push_gap(h, rows, takeoff) if takeoff>=0 else None
    hit, landed = h['contact'], h['landing']
    passive = r['passiveTouches']
    status = 'active' if r['passed'] else 'passive' if passive else 'free'
    flags = []
    if (hit >= 0) != r['contacted'] or r['contacted'] != (r['passed'] or passive > 0):
        flags.append('contact-state')
    if r['passed'] and (passive or not buttons or buttons[0]>hit):
        flags.append('active-input')
    if hit >= 0 and landed >= 0 and hit>landed:
        flags.append('after-floor')
    if len(buttons)>1 or len(release)>1:
        flags.append('duplicate-input')
    if r['jumps'] and (not release or push<0):
        flags.append('jump-state')
    # Allow for the 2.5 mm support margin plus sole sampling and floor clearance.
    if gap is not None and gap>5:
        flags.append('unsupported-push')
    if r['supportPulses'] and (not r['passed'] or r['maxSupportGap'] > .00901):
        flags.append('support')
    events = r.get('rebounds') or []
    # TrialReport.AddRebound stores the first 16 events. Older reports may
    # contain only the total, so retain the independent velocity check.
    if 'rebounds' in r and len(events)!=min(16, passive):
        flags.append('event-count')
    if any(not dissipative(e) for e in events):
        flags.append('passive-energy')
    observed = []
    # Passive clips have no float wake. Stop before net and floor impulses.
    if h['launch']>=0 and not r['passed'] and not r['netHits'] and not states[-1]['netHits']:
        observed = list(impacts(states, h['launch'], landed if landed>=0 else len(states)))
        if landed<0 or hit!=landed:
            valid = 0 < len(events) < passive  # truncated event log
            if not events:
                valid = len(observed)==passive
            elif len(events)==passive:
                valid = event_ticks_match(events, states, observed)
            if not valid or (observed and observed[0]!=hit):
                flags.append('passive-count')
    return dict(cut=name, offset_ticks=bias, mode=r['mode'], build=r['buildId'],
                launch=h['launch'], button=buttons[0] if buttons else -1,
                gait=gait_tick(name, controls),
                jump=release[0] if release else -1, takeoff=takeoff, push=push,
                push_gap_mm=round(gap, 2) if gap is not None else None,
                contact=hit, outcome=status,
                action=r['action'], surface=r['contactSurface'], passive=passive,
                recorded_events=len(events),
                rebounds=' '.join(map(str, observed)), support=r['supportPulses'],
                early_release=r['earlyRelease'], flags=flags)


def check_offsets(case, nominal):
    shift, cut = case['offset_ticks'], case['cut']
    lift = (5 if shift>0 else -5) if abs(shift)==8 else 0
    if cut.startswith('RUN-') or cut=='DEF-009':
        lift = shift
    # MovementPreview.VaryExample shifts only the brake/cut/look input
    # in the extended turn drills, preserving toe-off in RUN-14 and RUN-15.
    if cut in ('RUN-14', 'RUN-15'):
        lift = 0
    for field, delta in [('button', shift), ('gait', shift), ('jump', lift), ('launch', 0)]:
        expected = nominal[field]+delta if nominal[field]>=0 else -1
        if case[field]!=expected:
            case['flags'].append(field+'-offset')
    if cut.startswith('COL-') and case['rebounds']!=nominal['rebounds']:
        case['flags'].append('passive-control')
    if case['push']>=0 and nominal['push']>=0:
        if (case['jump']-nominal['jump'])*(case['takeoff']-nominal['takeoff'])<0:
            case['flags'].append('takeoff-order')


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('tracks', nargs='+', type=Path)
    p.add_argument('--csv', type=Path)
    p.add_argument('--strict', action='store_true')
    args = p.parse_args()
    if args.csv and args.csv.suffix.lower()!='.csv':
        p.error("Use a .csv output file")
    results = []
    for folder in args.tracks:
        paths = sorted(x for x in folder.glob("*.jsonl.gz") if NAME.fullmatch(x.name))
        if not paths:
            p.error(f"No scripted trajectories in {folder}")
        results.extend(sample(x) for x in paths)
    variants = {(r['build'], r['mode'], r['cut'], r['offset_ticks']):r for r in results}
    if len({r['build'] for r in results})!=1:
        p.error("Use one build for nominal and biased inputs")
    if len(variants)!=len(results):
        p.error("Repeated build/mode/drill/offset")
    counts = Counter()
    failures = 0
    for key, case in variants.items():
        normal = variants.get(key[:3]+(0,))
        if key[3] and normal:
            check_offsets(case, normal)
            counts['compared']+=1
        counts[case['outcome']]+=1
        case['flags']=' '.join(case['flags'])
        if case['flags']:
            failures+=1
            print(case['cut'], case['offset_ticks'], case['flags'], case['rebounds'])
    print(len(results), 'trials', dict(counts), 'flags', failures)
    if args.csv:
        with args.csv.open('w', encoding='utf-8-sig', newline='') as f:
            writer=csv.DictWriter(f, fieldnames=list(results[0]))
            writer.writeheader()
            writer.writerows(results)
    return int(args.strict and failures>0)


if __name__=='__main__':
    raise SystemExit(main())
