"""Read approved local examples only. No network or Unity writes. Run in project checkout."""
import argparse
import hashlib
import json
from pathlib import Path
import sys

import cv2
import numpy as np
import review
sys.path.insert(0, str(review.ROOT.parent))
from extract import detect, follow, JOINTS


def measure(net, source, mark):
    path = review.ROOT / "media" / mark["file"]
    if hashlib.sha256(path.read_bytes()).hexdigest() != mark["mediaHash"]:
        raise ValueError("Media changed " + str(path))
    capture = cv2.VideoCapture(str(path))
    fps = source["fps"]
    cue = mark["cue"] if mark["cue"] is not None else source["cue"]
    center = round(cue*fps)
    if not 0 <= center < int(capture.get(cv2.CAP_PROP_FRAME_COUNT)):
        raise ValueError("Check marked second for " + mark["key"])
    start = max(0, center-round(fps))
    capture.set(cv2.CAP_PROP_POS_FRAMES, start)
    rows = []
    x, y = source["x"], source["y"]
    for i in range(start, center+round(fps)+1):
        ok, im = capture.read()
        if not ok:
            break
        h, w = im.shape[:2]
        left = int(np.clip(x*w-0.3*w,0,0.4*w))
        top = int(np.clip(y*h-0.43*h,0,0.14*h))
        crop = im[top:top+round(.86*h), left:left+round(.6*w)]
        ch, cw = crop.shape[:2]
        people = detect(crop, net)
        if mark["skill"].startswith("DEF") and abs(i-center)<.6*fps:
            for box in detect(cv2.rotate(crop,cv2.ROTATE_90_CLOCKWISE), net):
                box["x"],box["y"]=box["y"],1-box["x"]
                box["w"],box["h"]=box["h"],box["w"]
                for pt in box["joints"]:
                    pt[0],pt[1]=pt[1],1-pt[0]
                people.append(box)
        for box in people:
            box["x"],box["y"]=(left+box["x"]*cw)/w,(top+box["y"]*ch)/h
            box["w"],box["h"]=box["w"]*cw/w,box["h"]*ch/h
            for pt in box["joints"]:
                pt[0],pt[1]=round((left+pt[0]*cw)/w,5),round((top+pt[1]*ch)/h,5)
        rows.append(dict(frame=i, seconds=round(i/fps,5), relative=round((i-center)/fps,5),
                         candidates=people))
    capture.release()
    pivot=center-start
    if len(rows)<=pivot:
        raise ValueError("Clip unreadable " + mark["key"])
    for step in (1,-1):
        follow(rows,pivot,x,y,step)
    for row in rows:
        candidates, chosen = row.pop("candidates"), row.pop("subject")
        pose = None if chosen is None else candidates[chosen]
        row["pose"] = pose if pose and pose["score"]>=.45 else None
    return dict(mark=mark, fps=fps, cueFrame=center, target=[x,y], order=JOINTS,
                format="COCO17 x/w y/h confidence; manual identity check required", rows=rows)


def run(args):
    _, _, index=review.catalog()
    approved=review.selected(args.data,index)
    net=None
    for mark in approved:
        if args.skill and args.skill!=mark["skill"]:
            continue
        if not mark["file"]:
            print("Check at source:",mark["key"], mark["markedSourceTime"],mark["url"])
            continue
        if net is None:
            cv2.setNumThreads(3)
            net=cv2.dnn.readNetFromONNX(str(args.model))
        d=measure(net,index[mark["key"]],mark)
        directory=args.data / "Poses" / mark["skill"]
        directory.mkdir(parents=True,exist_ok=True)
        suffix=hashlib.sha256(review.encoded(mark)).hexdigest()[:12]
        dest=directory / (mark["clip"]+"-"+suffix+".json")
        if not dest.exists():
            with dest.open("x",encoding="utf-8") as f:
                json.dump(d,f,ensure_ascii=False,allow_nan=False)
        print(dest,sum(row["pose"] is not None for row in d["rows"]),"/",len(d["rows"]))


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("model",type=Path,help="Local YOLOv8n-pose ONNX, input 640x640")
    p.add_argument("--data",type=Path,default=review.DATA)
    p.add_argument("--skill")
    run(p.parse_args())
