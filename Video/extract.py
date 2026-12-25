"""Cut silent reference clips and estimate 2-D poses. Offline, never runs in Unity."""
import argparse
import csv
import json
from pathlib import Path

import cv2
import numpy as np

HERE = Path(__file__).resolve().parent
JOINTS = ["nose", "leftEye", "rightEye", "leftEar", "rightEar", "leftShoulder",
          "rightShoulder", "leftElbow", "rightElbow", "leftWrist", "rightWrist",
          "leftHip", "rightHip", "leftKnee", "rightKnee", "leftAnkle", "rightAnkle"]


def detect(im, net):
    h, w = im.shape[:2]
    size = 640
    scale = size / max(h, w)
    height = round(scale * h)
    frame = np.full((size, size, 3), 114, np.uint8)
    pad = (size-height)//2
    width = round(w*scale)
    frame[pad:pad+height, :width] = cv2.resize(im, (width, height))
    net.setInput(cv2.dnn.blobFromImage(frame, 1/255, swapRB=True))
    arr = net.forward()[0].T
    arr = arr[arr[:, 4] > .18]
    boxes = arr[:, :4].copy()
    boxes[:, :2] -= boxes[:, 2:] / 2
    keep = cv2.dnn.NMSBoxes(boxes.tolist(), arr[:, 4].tolist(), .18, .45)
    out = []
    for i in np.array(keep, dtype=int).flatten():
        x, y, bw, bh, score = arr[i, :5].tolist()
        points = arr[i, 5:].reshape(17, 3).copy()
        points[:, 0] /= width
        points[:, 1] = (points[:, 1]-pad)/height
        out.append(dict(x=x/width, y=(y-pad)/height, w=bw/width, h=bh/height,
                        score=round(score, 3), joints=np.round(points.astype(float), 4).tolist()))
    return out


def follow(rows, pivot, x, y, step):
    prev = None
    for i in range(pivot, len(rows) if step > 0 else -1, step):
        row = rows[i]
        def cost(box):
            dist = np.hypot(box["x"] - x, .56*(box["y"]-y))
            if prev:
                dist += .13*abs(box["h"]-prev["h"]) + .10*abs(box["w"]-prev["w"])
            return dist + .022*(1-box["score"])
        box = min(row["candidates"], key=cost, default=None)
        if box is None or cost(box) > (.076 if prev is None else max(.068, .29*prev["h"])):
            row["subject"] = None
            continue
        row["subject"] = row["candidates"].index(box)
        prev = box
        x, y = box["x"], box["y"]


def run(item, source, net):
    key = item["id"]
    group = item["group"]
    video = cv2.VideoCapture(str(source))
    fps = video.get(cv2.CAP_PROP_FPS)
    assert 10 < fps < 125, source
    t = float(item["second"])
    start = max(0, round((t-1.04)*fps))
    end = min(round((t+.83)*fps), int(video.get(cv2.CAP_PROP_FRAME_COUNT)))
    video.set(cv2.CAP_PROP_POS_FRAMES, start)
    folder = HERE / "Clips" / group
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / (key+".mp4")
    movie = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*"mp4v"), fps, (960, 540))
    assert movie.isOpened(), path
    rows = []
    for i in range(start, end):
        ok, im = video.read()
        if not ok:
            break
        im = cv2.resize(im, (960, 540), interpolation=cv2.INTER_AREA)
        movie.write(im)
        if (i-start) % max(1, round(fps/12)) == 0:
            if item["source"].startswith(("Z", "K", "M")):
                # Wide broadcast shot. Crop the area around the manual annotation
                # for detection, then scale back to normalized full-frame coordinates.
                x = int(np.clip(float(item["x_pct"])*9.6-260, 0, 440))
                y = int(np.clip(float(item["y_pct"])*5.4-220, 0, 168))
                crop = im[y:y+372, x:x+520]
                people = detect(crop, net)
                if group in ("dive", "roll", "side", "low", "single", "lunge", "recover") and abs(i/fps-t) < .52:
                    # Horizontal players may be missed by an upright detector.
                    for p in detect(cv2.rotate(crop, cv2.ROTATE_90_CLOCKWISE), net):
                        p["x"], p["y"] = p["y"], 1-p["x"]
                        p["h"], p["w"] = p["w"], p["h"]
                        for pt in p["joints"]:
                            pt[0], pt[1] = pt[1], 1-pt[0]
                        people.append(p)
                for p in people:
                    p["x"], p["y"] = (p["x"]*520+x)/960, (p["y"]*372+y)/540
                    p["w"], p["h"] = p["w"]*520/960, p["h"]*372/540
                    for pt in p["joints"]:
                        pt[0], pt[1] = round((pt[0]*520+x)/960, 4), round((pt[1]*372+y)/540, 4)
            else:
                people = detect(im, net)
            rows.append(dict(frame=i-start, source_sec=round(i/fps, 5), candidates=people))
    movie.release()
    video.release()
    pivot = min(range(len(rows)), key=lambda i: abs(rows[i]["source_sec"]-t))
    for d in (1, -1):
        follow(rows, pivot, float(item["x_pct"])/100, float(item["y_pct"])/100, d)
    for row in rows:
        people = row.pop("candidates")
        index = row.pop("subject")
        row["pose"] = None if index is None else people[index]
    record = dict(sample=item, video_fps=fps, start_frame=start, format="COCO17 x/w y/h score",
                  order=JOINTS, model="yolov8n-pose", rows=rows)
    dest = HERE / "Poses" / group
    dest.mkdir(parents=True, exist_ok=True)
    (dest / (key+".json")).write_text(json.dumps(record, ensure_ascii=False), encoding="utf-8")
    print(key, sum(r["pose"] is not None for r in rows), "/", len(rows), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path, help="source clips named by ID, e.g. B.mp4 or M9.webm")
    parser.add_argument("weights", type=Path, help="YOLOv8n-pose 640x640 ONNX")
    parser.add_argument("ids", nargs="*")
    args = parser.parse_args()
    cv2.setNumThreads(4)
    network = cv2.dnn.readNetFromONNX(str(args.weights))
    with (HERE / "selection.csv").open(encoding="utf-8-sig") as f:
        for sample in csv.DictReader(f):
            if args.ids and sample["id"] not in args.ids:
                continue
            file = next((args.folder / (sample["source"] + ext) for ext in (".mp4", ".webm", ".mov")
                         if (args.folder / (sample["source"] + ext)).exists()))
            run(sample, file, network)
