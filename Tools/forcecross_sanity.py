"""Synthetic invariance / corruption checks, no Unity process needed."""
from copy import deepcopy
import numpy as np
from forcecross import Trial, coast, brake, spin


def base():
    n = 104
    t = np.arange(n) / 120
    root = np.stack((t * 2, 1.1 + 9.81 / 2 * t * (t[-1] - t), 0.35 * t - 0.5), 1)
    p = {
        "report": {},
        "contact": 67,
        "clock": t,
        "charging": np.zeros(n, dtype=bool),
        "grounded": np.zeros(n, dtype=bool),
        "movement": np.tile([2.0, 0.0, 0.35], (n, 1)),
        "hip": root,
        "head": root + [0, 0.78, 0.05],
    }
    for s, f in [("L", -1), ("R", 1)]:
        for key, offset in {
            "upper": [0.2 * f, 0.49, 0],
            "fore": [0.3 * f, 0.22, 0.15],
            "hand": [0.21 * f, 0.22, 0.46],
            "palm": [0.21 * f, 0.22, 0.52],
            "thigh": [0.094 * f, 0.0, 0.0],
            "shin": [0.1 * f, -0.40, 0.09],
            "ankle": [0.1 * f, -0.82, 0.02],
            "shoe": [0.1 * f, -0.917, 0.02],
        }.items():
            p[s + key] = root + offset
        p[s + "shoeR"] = np.tile(np.eye(3), (n, 1, 1))
    return p


def move(p, field):
    for k, v in p.items():
        if isinstance(v, np.ndarray) and v.ndim == 2 and k != "movement":
            p[k] = v + field
    return p


def rotate(p, a):
    q = p["hip"].copy()
    n = len(a)
    rot = np.tile(np.eye(3), (n, 1, 1))
    rot[:, 1, 1] = rot[:, 2, 2] = np.cos(a)
    rot[:, 2, 1] = np.sin(a)
    rot[:, 1, 2] = -np.sin(a)
    for k, v in p.items():
        if isinstance(v, np.ndarray):
            if v.ndim == 2 and k != "movement":
                p[k] = q + np.einsum("ijk,ik->ij", rot, v - q)
            if v.ndim == 3:
                p[k] = np.matmul(rot, v)
    return p


def run():
    p = base()
    r = Trial(p)
    t = r.t
    assert coast(r)["free_mm"] < 1e-5
    assert spin(r)["spin_area"] < 1.0e-5
    assert brake(r) == None
    p0 = move(base(), [12.1, 0, -8.5])
    p0 = move(p0, (t / 120)[:, None] * np.array([1.0, 0, -4.0]))
    assert coast(Trial(p0))["free_mm"] < 1.0e-5
    # 33 mm lateral pulse at peak, one true corruption
    p1 = move(base(), (0.033 * np.exp(-(((t - 32) / 6) ** 2)))[:, None] * np.array([1.0, 0, 0]))
    assert coast(Trial(p1))["free_mm"] > 31
    # An actual ball impulse should split the supported trajectory
    p2 = move(base(), (np.maximum(0, t - 67) / 120)[:, None] * np.array([2.2, 0, 0]))
    assert coast(Trial(p2))["free_mm"] < 1.0e-5
    # Rotating as a rigid body at a uniform rate increases absolute angular
    # momentum but must not trigger the pre-contact acceleration test.
    const = Trial(rotate(base(), 0.006 * t))
    assert spin(const)["spin_area"] < 0.00002
    sudden = Trial(rotate(base(), np.tanh((t - 55) / 6) * 0.111))
    assert spin(sudden)["spin_area"] > 0.015
    assert spin(sudden)["spin_tilt"] > 4
    # A gradual braking phase on supported feet vs a visible overshoot.
    p3 = base()
    v = np.clip(3.0 - 0.06 * (t - 12), 0, 3.0)
    x = np.cumsum(v) / 120
    p3["movement"] = np.stack((v, v * 0, v * 0), 1)
    p3 = move(p3, np.stack((x, np.full_like(v, 0.917), v * 0), 1) - p3["hip"])
    p3["grounded"][:] = True
    p3["contact"] = -1
    slow = brake(Trial(p3))
    assert slow["bounce_mps"] < 0.001 and slow["back_mm"] < 0.1
    p4 = move(deepcopy(p3), -0.20 * (1 + np.tanh((t - 50) / 6))[:, None] * np.array([1.0, 0, 0]))
    bad = brake(Trial(p4))
    assert bad["back_mm"] > 80 and bad["back_mps"] > 0.85
    print("Synthetic invariance, known contact, drift, rotation and brake controls passed.")


if __name__ == "__main__":
    run()
