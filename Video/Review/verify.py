"""Check the distribution and the per-skill candidate counts. --index needs OpenCV."""
from collections import defaultdict
import hashlib
import json
import sys
import review

def audit(create=False):
    db, media, assigned = review.catalog()
    clips = db["clips"]
    manifest = {}
    groups = []
    for s in db["skills"]:
        seen = defaultdict(list)
        rows = [clips[i] for i in s["clips"]]
        assert len(rows) == 20, (s["id"], len(rows))
        for r in rows:
            url = r["url"]
            for t in seen[url]:
                assert t is not None and r.get("at") is not None and abs(r["at"]-t)>1.5, (s["id"],url,t)
            seen[url].append(r.get("at"))
        count = sum(bool(r.get("available")) for r in rows)
        confirmed = sum(bool(r.get("available")) and not r.get("uncertain") for r in rows)
        groups.append((s["id"],s["name"], count, count-confirmed, len(rows)-count))
    path = review.ROOT / "media.json"
    stored = {} if create else review.load("media.json")
    assert len(assigned) == 820 and len(groups) == 41
    assert len(media) == sum(bool(v.get("file")) for v in clips.values())
    assert set(media.values()) == set((review.ROOT/"media").rglob("*.mp4"))
    for clip in clips.values():
        name = clip.get("file")
        if not name:
            continue
        file = media["/media/"+name]
        digest = hashlib.sha256(file.read_bytes()).hexdigest()
        if create:
            import cv2
            v = cv2.VideoCapture(str(file))
            fps, n = v.get(cv2.CAP_PROP_FPS), int(v.get(cv2.CAP_PROP_FRAME_COUNT))
            v.set(cv2.CAP_PROP_POS_FRAMES,round(fps*clip["cue"]))
            ok, frame = v.read()
            v.release()
            assert ok and min(frame.shape[:2]) >= 300, name
            manifest[name] = dict(sha256=digest, fps=round(fps,4), frames=n)
        else:
            manifest[name] = stored[name]
            assert digest == stored[name]["sha256"], name
        meta = manifest[name]
        assert 0 <= clip["cue"]*meta["fps"] < meta["frames"]
        assert all(0 <= clip[axis] <= 1 for axis in ("x","y"))
    assert len({r["sha256"] for r in manifest.values()})==len(media)
    if create:
        path.write_text(json.dumps(manifest, sort_keys=True, indent=1),encoding="utf8")
    else:
        assert manifest==stored
    links = set(r["url"] for r in clips.values() if not r.get("file"))
    print("distinct files",len(media),"distinct links",len(links),"local entries",sum(g[2] for g in groups),
          "pending local",sum(g[3] for g in groups),"web entries",sum(g[4] for g in groups))
    return groups

if __name__=="__main__":
    audit("--index" in sys.argv)
