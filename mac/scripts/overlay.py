#!/usr/bin/env python3
"""Draws the HIG tour's touches and captions over a raw simulator recording (see record-demo.sh).

The UI test logs `HIGDEMO {json}` lines: a `screen` (its size in points), each `tap` and `drag` (in points), each
`caption`, and the `end`, all stamped with the wall clock. This lines them up with the video, trims it to the tour,
adds a band under the screen for the captions, and puts a dot on every touch: still for a tap, sliding for a drag.

The dot and the captions are PNGs drawn by render-overlays.swift (AppKit, in the system font), so ffmpeg needs no
text or drawing filters of its own: only overlay, pad and scale, which every build has.
"""
import argparse
import json
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
TAP_SECONDS = 0.55  # how long a tap's dot stays
LEAD_IN, LEAD_OUT = 1.0, 1.5  # seconds kept before the first step and after the last


def probe(video):
    out = subprocess.check_output([
        "ffprobe", "-v", "error", "-select_streams", "v:0",
        "-show_entries", "stream=width,height:format=duration", "-of", "json", video,
    ])
    info = json.loads(out)
    s = info["streams"][0]
    return s["width"], s["height"], float(info["format"]["duration"])


def events(log):
    found = []
    with open(log, errors="replace") as f:
        for line in f:
            # events.jsonl's lines are the JSON alone; xcodebuild's output has it after "HIGDEMO ".
            at = line.find("HIGDEMO {")
            text = line[at + len("HIGDEMO "):] if at >= 0 else line if line.startswith("{") else ""
            try:
                event = json.loads(text) if text.strip() else None
            except json.JSONDecodeError:
                event = None  # some other line of xcodebuild's that starts with a brace
            if isinstance(event, dict) and "kind" in event:
                found.append(event)
    return found


def encoder():
    """libx264 where ffmpeg has it; otherwise the Mac's own hardware encoder."""
    have = subprocess.run(["ffmpeg", "-hide_banner", "-encoders"], capture_output=True, text=True).stdout
    if "libx264" in have:
        return ["-c:v", "libx264", "-crf", "24", "-preset", "slow"]
    return ["-c:v", "h264_videotoolbox", "-b:v", "6M"]


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--video", required=True)
    p.add_argument("--log", required=True)
    p.add_argument("--started", default="")
    p.add_argument("--stopped", type=float, required=True)
    p.add_argument("--out", required=True)
    args = p.parse_args()

    vw, vh, duration = probe(args.video)
    evs = events(args.log)
    screen = next((e for e in evs if e["kind"] == "screen"), None)
    steps = [e for e in evs if e["kind"] in ("tap", "drag", "caption", "end")]
    if not screen or not steps:
        sys.exit("overlay: no HIGDEMO events in the test log")

    # The video's zero on the wall clock: when recordVideo said it started, or else its length back from when it
    # was stopped.
    zero = float(args.started) if args.started else args.stopped - duration
    if args.started:
        # If these two differ much, the first frame wasn't when we thought.
        print(f"overlay: recording {duration:.1f} s long, {args.stopped - zero:.1f} s from its start to its stop")
    scale = vw / screen["w"]
    first = min(e["t"] for e in steps) - zero
    last = max(e["t"] for e in steps) - zero
    start = max(0.0, first - LEAD_IN)
    length = min(duration - start, last - start + LEAD_OUT)
    rel = lambda e: e["t"] - zero - start  # an event's time in the trimmed video

    captions = [e for e in steps if e["kind"] == "caption"]
    touches = [e for e in steps if e["kind"] in ("tap", "drag")]
    dot = int(vw * 0.13) // 2 * 2
    band = int(vh * 0.16) // 2 * 2
    half = dot / 2

    tmp = tempfile.mkdtemp(prefix="higdemo-")
    spec = os.path.join(tmp, "spec.json")
    with open(spec, "w") as f:
        json.dump({"dir": tmp, "width": vw, "band": band, "dot": dot,
                   "captions": [{"title": c["title"], "detail": c["detail"]} for c in captions]}, f)
    renderer = os.environ.get("OVERLAY_RENDERER", "").split() or ["xcrun", "swift", os.path.join(HERE, "render-overlays.swift")]
    subprocess.run(renderer + [spec], check=True)

    # Inputs: 0 the recording, 1 the dot, then each caption.
    inputs = ["-ss", f"{start:.3f}", "-t", f"{length:.3f}", "-i", args.video,
              "-loop", "1", "-i", os.path.join(tmp, "dot.png")]
    for k in range(len(captions)):
        inputs += ["-loop", "1", "-i", os.path.join(tmp, f"caption{k}.png")]

    chain = [f"[0:v]fps=30,pad=w=iw:h=ih+{band}:x=0:y=0:color=0x101114[v0]"]
    if len(touches) > 1:
        chain.append("[1:v]split=%d%s" % (len(touches), "".join(f"[d{k}]" for k in range(len(touches)))))
    elif touches:
        chain.append("[1:v]null[d0]")
    n = 0

    def link(inputs, f):
        nonlocal n
        chain.append(f"[v{n}]{inputs}{f}[v{n + 1}]")
        n += 1

    # Captions, in the band under the screen: each stays until the next.
    for k, c in enumerate(captions):
        a = rel(c)
        b = rel(captions[k + 1]) if k + 1 < len(captions) else length
        link(f"[{k + 2}:v]", f"overlay=x=0:y={vh}:enable='between(t,{a:.3f},{b:.3f})'")

    # Touches: a dot on each tap, and one that slides along each drag.
    for k, e in enumerate(touches):
        a = rel(e)
        x0, y0 = e["x"] * scale - half, e["y"] * scale - half
        if e["kind"] == "tap":
            link(f"[d{k}]", f"overlay=x={x0:.1f}:y={y0:.1f}:enable='between(t,{a:.3f},{a + TAP_SECONDS:.3f})'")
        else:
            d = e.get("duration", 0.5)
            x1, y1 = e["x1"] * scale - half, e["y1"] * scale - half
            p = f"clip((t-{a:.3f})/{d},0,1)"
            link(f"[d{k}]", f"overlay=x='{x0:.1f}+({x1 - x0:.1f})*{p}':y='{y0:.1f}+({y1 - y0:.1f})*{p}'"
                            f":enable='between(t,{a:.3f},{a + d + 0.35:.3f})'")

    chain.append(f"[v{n}]scale=-2:'min(1920,ih)':flags=lanczos,format=yuv420p[out]")

    graph = os.path.join(tmp, "graph.txt")
    with open(graph, "w") as f:
        f.write(";\n".join(chain))
    subprocess.run(["ffmpeg", "-v", "error", "-y", *inputs, "-/filter_complex", graph, "-map", "[out]",
                    "-t", f"{length:.3f}", "-r", "30", *encoder(), "-movflags", "+faststart", args.out], check=True)


if __name__ == "__main__":
    main()
