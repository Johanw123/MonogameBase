#!/usr/bin/env python3
"""Labelled contact sheet of a time range, for picking in/out points.

strip.py NAME START END STEP [--cols 6] [--width 420] [--video PATH]
Times are seconds or m:s. Writes strips/NAME.jpg next to this folder.
"""
import argparse
import math
import os
import subprocess

VIDEO = "/home/johan/Videos/btb-runs/2026-11-22_1500_baseline-1/_resolve/session-01.mov"
OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "strips")


def secs(text):
    parts = [float(p) for p in str(text).split(":")]
    value = 0.0
    for part in parts:
        value = value * 60 + part
    return value


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("name")
    ap.add_argument("start")
    ap.add_argument("end")
    ap.add_argument("step", type=float)
    ap.add_argument("--cols", type=int, default=6)
    ap.add_argument("--width", type=int, default=420)
    ap.add_argument("--video", default=VIDEO)
    args = ap.parse_args()
    start, end = secs(args.start), secs(args.end)
    count = int(math.floor((end - start) / args.step + 1e-6)) + 1
    rows = math.ceil(count / args.cols)
    os.makedirs(OUT, exist_ok=True)
    label = (
        "drawtext=text='%{eif\\:floor((t+" + f"{start}" + ")/60)\\:d}\\:%{eif\\:mod(t+" + f"{start}" + "\\,60)\\:d\\:2}"
        ".%{eif\\:mod((t+" + f"{start}" + ")*100\\,100)\\:d\\:2}'"
        ":x=6:y=6:fontsize=26:fontcolor=white:box=1:boxcolor=black@0.6"
    )
    every = max(1, round(args.step * 60))
    # select exact frames (labels are true source times; the fps filter lagged by a step)
    vf = f"select='not(mod(n\\,{every}))',scale={args.width}:-2,{label},tile={args.cols}x{rows}:padding=3"
    path = os.path.join(OUT, args.name + ".jpg")
    subprocess.run(
        ["ffmpeg", "-v", "error", "-nostdin", "-y", "-hwaccel", "auto", "-ss", f"{start}", "-t", f"{count * args.step}",
         "-i", args.video, "-an", "-vf", vf, "-fps_mode", "passthrough", "-frames:v", "1", "-q:v", "4", path],
        check=True,
    )
    print(path, f"{count} tiles from {start:.2f}s step {args.step}s")


if __name__ == "__main__":
    main()
