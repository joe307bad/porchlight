#!/usr/bin/env python3
"""Draws the HIG tour's touches and captions over a raw simulator recording (see record-demo.sh).

The UI test logs `HIGDEMO {json}` lines: a `screen` (its size in points), each `tap` and `drag` (in points), each
`caption`, and the `end`, all stamped with the wall clock. This lines them up with the video, trims it to the tour,
adds a band under the screen for the captions, and draws a dot at every touch: still for a tap, sliding for a drag.
"""
import argparse
import json
import os
import subprocess
import sys
import tempfile
import textwrap

FONTS = [
    "/System/Library/Fonts/SFNS.ttf",
    "/System/Library/Fonts/SFNSDisplay.ttf",
    "/System/Library/Fonts/Helvetica.ttc",
    "/Library/Fonts/Arial.ttf",
    "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
]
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
            at = line.find("HIGDEMO {")
            if at >= 0:
                found.append(json.loads(line[at + len("HIGDEMO "):].strip()))
    return found


def make_dot(path, size):
    """A touch indicator: a dark, see-through middle in a white ring with a dark edge, readable on light and dark."""
    r = size / 2
    d = f"hypot(X-{r},Y-{r})"
    ring = f"between({d},{r * 0.74},{r * 0.9})"
    a = f"if(lt({d},{r * 0.74}),95,if(lt({d},{r * 0.9}),240,if(lt({d},{r}),120,0)))"
    subprocess.run([
        "ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", f"color=c=black@0:s={size}x{size},format=rgba",
        "-vf", f"geq=r='if({ring},255,0)':g='if({ring},255,0)':b='if({ring},255,0)':a='{a}'",
        "-frames:v", "1", path,
    ], check=True)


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
    scale = vw / screen["w"]
    first = min(e["t"] for e in steps) - zero
    last = max(e["t"] for e in steps) - zero
    start = max(0.0, first - LEAD_IN)
    length = min(duration - start, last - start + LEAD_OUT)
    rel = lambda e: e["t"] - zero - start  # an event's time in the trimmed video

    font = next((f for f in FONTS if os.path.exists(f)), None)
    if not font:
        sys.exit("overlay: no font found for the captions")

    tmp = tempfile.mkdtemp(prefix="higdemo-")
    dot_size = int(vw * 0.13) // 2 * 2
    dot = os.path.join(tmp, "dot.png")
    make_dot(dot, dot_size)
    half = dot_size / 2

    band = int(vh * 0.16) // 2 * 2
    title_size, detail_size = int(vw * 0.06), int(vw * 0.04)
    chain = [f"[0:v]fps=30,pad=w=iw:h=ih+{band}:x=0:y=0:color=0x101114[v0]"]
    n = 0

    def link(f):
        nonlocal n
        chain.append(f"[v{n}]{f}[v{n + 1}]")
        n += 1

    # Captions, in the band: each stays until the next.
    captions = [e for e in steps if e["kind"] == "caption"]
    for k, c in enumerate(captions):
        a = rel(c)
        b = rel(captions[k + 1]) if k + 1 < len(captions) else length
        title_file = os.path.join(tmp, f"title{k}.txt")
        detail_file = os.path.join(tmp, f"detail{k}.txt")
        with open(title_file, "w") as f:
            f.write(c["title"])
        with open(detail_file, "w") as f:
            f.write("\n".join(textwrap.wrap(c["detail"], 44)))
        on = f"enable='between(t,{a:.3f},{b:.3f})'"
        y0 = vh + int(band * 0.16)
        link(f"drawtext=fontfile='{font}':textfile='{title_file}':fontcolor=white:fontsize={title_size}"
             f":x=(w-text_w)/2:y={y0}:{on}")
        link(f"drawtext=fontfile='{font}':textfile='{detail_file}':fontcolor=0xC8C8D0:fontsize={detail_size}"
             f":line_spacing={int(detail_size * 0.3)}:x=(w-text_w)/2:y={y0 + int(title_size * 1.35)}:{on}")

    # Touches: a dot on each tap, and one that slides along each drag.
    inputs = 0
    for e in steps:
        if e["kind"] == "tap":
            a = rel(e)
            x, y = e["x"] * scale - half, e["y"] * scale - half
            chain.append(f"[v{n}][1:v]overlay=x={x:.1f}:y={y:.1f}:enable='between(t,{a:.3f},{a + TAP_SECONDS:.3f})'[v{n + 1}]")
            n += 1
            inputs += 1
        elif e["kind"] == "drag":
            a, d = rel(e), e.get("duration", 0.5)
            x0, y0 = e["x"] * scale - half, e["y"] * scale - half
            x1, y1 = e["x1"] * scale - half, e["y1"] * scale - half
            p = f"clip((t-{a:.3f})/{d},0,1)"
            chain.append(
                f"[v{n}][1:v]overlay=x='{x0:.1f}+({x1 - x0:.1f})*{p}':y='{y0:.1f}+({y1 - y0:.1f})*{p}'"
                f":enable='between(t,{a:.3f},{a + d + 0.35:.3f})'[v{n + 1}]")
            n += 1
            inputs += 1

    # The dot is one input, shared by every overlay: split it as many times as it's used.
    if inputs:
        splits = "".join(f"[d{k}]" for k in range(inputs))
        chain.insert(0, f"[1:v]split={inputs}{splits}" if inputs > 1 else "[1:v]null[d0]")
        k = 0
        for i, f in enumerate(chain):
            if "[1:v]overlay" in f:
                chain[i] = f.replace("[1:v]overlay", f"[d{k}]overlay")
                k += 1
    chain.append(f"[v{n}]scale=-2:'min(1920,ih)':flags=lanczos,format=yuv420p[out]")

    graph = os.path.join(tmp, "graph.txt")
    with open(graph, "w") as f:
        f.write(";\n".join(chain))
    subprocess.run([
        "ffmpeg", "-v", "error", "-y",
        "-ss", f"{start:.3f}", "-t", f"{length:.3f}", "-i", args.video,
        "-loop", "1", "-i", dot,
        "-/filter_complex", graph, "-map", "[out]",
        "-t", f"{length:.3f}", "-r", "30", "-c:v", "libx264", "-crf", "24", "-preset", "slow",
        "-movflags", "+faststart", args.out,
    ], check=True)


if __name__ == "__main__":
    main()
