#!/usr/bin/env python3
"""Puts the HIG tour's captions under a raw simulator recording (see record-demo.sh), and frames it.

The touch dots are already in the recording: the app draws them itself in its presentation mode, on the frames the
touches land on. What this adds is each step's caption, in a band under the screen, starting on the right frame.

Finding that frame: when the tour logs a caption, the app paints a small square in the screen's top-left corner, a
different hue for each caption (DemoMode.swift). This reads that corner from every frame of the recording and starts
caption k where hue k first shows. (The simulator's frames can reach the recorder late, by more or less as a run
goes on, so the wall clock alone can't place them; the clock is only the fallback.) The screen's corners are then
rounded, which hides the square.

Slow motion: the tour may run the app several times slower than life (its "speed" event, k), so that a Mac without a
GPU still records many frames of each animation. The recording is sped back up k times here, into a 60 fps video.
Everything found in the recording (sync marks, stillness) is in its own time, and becomes video time on division by k.

The captions and the corner mask are PNGs drawn by render-overlays.swift (AppKit, in the system font), so ffmpeg
needs no text filters of its own: only crop, overlay, pad and scale, which every build has.
"""
import argparse
import colorsys
import json
import os
import re
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
LEAD_IN, LEAD_OUT = 1.0, 0.0  # seconds kept before the first caption and after the tour's end (the app quits at the end)
HOLD = 2.5  # the longest the screen stays still in the video (the tour's own pauses); waits beyond it are cut
HUES = 9  # the app's sync mark cycles through this many hues (DemoMode.swift, syncHue)
FPS = 60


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


def timeline(video):
    """An ffmpeg setpts expression that makes the recording's timestamps run forwards. simctl's recorder sometimes
    stamps a stretch of frames tens of seconds off, and then jumps back (one CI run went from 63.5 s to 25.9 s). The
    frames themselves are in the order they were captured, so each jump back is taken out: every frame from there on
    moves later by as much, to just after the frame before it."""
    run = subprocess.run([
        "ffmpeg", "-v", "info", "-i", video, "-an", "-vf", "scale=16:-2,showinfo",
        "-fps_mode", "passthrough", "-f", "null", "-",
    ], capture_output=True)
    times = [float(m) for m in re.findall(rb"pts_time:\s*([0-9.]+)", run.stderr)]
    shifts, offset = [], 0.0
    for n in range(1, len(times)):
        if times[n] < times[n - 1]:
            jump = times[n - 1] - times[n] + 1 / 60
            shifts.append((n, jump))
            offset += jump
    if shifts:
        print(f"overlay: the recording's clock jumped back {len(shifts)} time(s), by "
              + ", ".join(f"{j:.1f} s at frame {n}" for n, j in shifts))
    terms = "+".join(f"if(gte(N,{n}),{j:.6f},0)" for n, j in shifts)
    return (f"PTS+({terms})/TB" if terms else "PTS"), offset


def marks(video, count, scale, fix):
    """When each caption's sync mark first shows: {caption index: seconds into the video}."""
    size = max(2, int(4 * scale))  # inside the 6-point square, clear of its edges
    inset = max(1, int(scale))
    run = subprocess.run([
        "ffmpeg", "-v", "info", "-i", video, "-an",
        "-vf", f"setpts='{fix}',crop={size}:{size}:{inset}:{inset},scale=1:1:flags=area,showinfo",
        "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "rgb24", "-",
    ], capture_output=True)
    times = [float(m) for m in re.findall(rb"pts_time:\s*([0-9.]+)", run.stderr)]
    pixels = run.stdout
    found, want = {}, 0
    for i, t in enumerate(times):
        if want >= count or 3 * i + 3 > len(pixels):
            break
        r, g, b = (c / 255 for c in pixels[3 * i:3 * i + 3])
        h, s, v = colorsys.rgb_to_hsv(r, g, b)
        if s < 0.5 or v < 0.5:
            continue  # no mark: the screen's own pixels
        if round(h * HUES) % HUES == want % HUES:
            found[want] = t
            want += 1
    return found


def changes(video, fix):
    """When the screen visibly changes: the frames left once ffmpeg's mpdecimate drops each that looks the same as the
    one before (a blinking caret or a fading dot can keep frames coming while nothing really happens). At a twelfth
    of the size, a text cursor's blink is too small to count."""
    run = subprocess.run([
        "ffmpeg", "-v", "info", "-i", video, "-an", "-vf", f"setpts='{fix}',scale=iw/12:-2,mpdecimate,showinfo",
        "-fps_mode", "passthrough", "-f", "null", "-",
    ], capture_output=True)
    return [float(m) for m in re.findall(rb"pts_time:\s*([0-9.]+)", run.stderr)]


def cuts_for(times, start, length, k):
    """Where the screen sat still longer than HOLD, in the trimmed, sped-up video's time: keep HOLD of it, cut the
    rest. XCUITest waits for the app to settle before each touch, and on a slow Mac that wait shows as the screen
    standing still. `times`, `start` and `length` are the recording's; k is the speed-up."""
    t = [(x - start) / k for x in times if start <= x <= start + length] + [length / k]
    return [(a + HOLD, b) for a, b in zip(t, t[1:]) if b - a > HOLD]


def remap(t, cuts):
    """A moment in the trimmed video, once the cuts are taken out."""
    return t - sum(min(max(0.0, t - a), b - a) for a, b in cuts)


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
    captions = [e for e in evs if e["kind"] == "caption"]
    end = next((e for e in evs if e["kind"] == "end"), None)
    if not screen or not captions:
        sys.exit("overlay: no tour events in the log")
    scale = vw / screen["w"]
    pace = float(next((e["k"] for e in evs if e["kind"] == "speed"), 1)) or 1.0

    # Each caption's moment in the video: its sync mark, or failing that the clock, measured from the nearest
    # caption before it that was found (or from when the recording started).
    zero = float(args.started) if args.started else args.stopped - duration
    fix, shifted = timeline(args.video)
    duration += shifted
    found = marks(args.video, len(captions), scale, fix)
    print(f"overlay: found the sync marks of {len(found)} of {len(captions)} captions")
    at = []
    for k, c in enumerate(captions):
        if k in found:
            at.append(found[k])
        elif at:
            at.append(at[-1] + c["t"] - captions[k - 1]["t"])
        else:
            at.append(c["t"] - zero)
    finish = at[-1] + ((end["t"] - captions[-1]["t"]) if end else 3.0)
    start = max(0.0, at[0] - LEAD_IN * pace)
    length = min(duration - start, finish - start + LEAD_OUT * pace)
    cuts = cuts_for(changes(args.video, fix), start, length, pace)
    print(f"overlay: {length:.1f} s recorded at 1/{pace:g} speed, {length / pace:.1f} s sped up, "
          f"{sum(b - a for a, b in cuts):.1f} s of it waiting, cut")

    band = int(vh * 0.16) // 2 * 2
    margin = int(vw * 0.05) // 2 * 2
    radius = int(vw * 0.137)  # the screen's own corners (55 of an iPhone 17 Pro's 402 points)

    tmp = tempfile.mkdtemp(prefix="higdemo-")
    spec = os.path.join(tmp, "spec.json")
    with open(spec, "w") as f:
        json.dump({"dir": tmp, "width": vw, "height": vh, "radius": radius, "band": band + margin,
                   "captions": [{"title": c["title"], "detail": c["detail"]} for c in captions]}, f)
    renderer = os.environ.get("OVERLAY_RENDERER", "").split() or ["xcrun", "swift", os.path.join(HERE, "render-overlays.swift")]
    subprocess.run(renderer + [spec], check=True)

    # Inputs: 0 the recording, 1 the corner mask, then each caption.
    # The whole recording goes in, and is trimmed once its clock is mended (a seek would trust the broken one).
    inputs = ["-i", args.video,
              "-loop", "1", "-i", os.path.join(tmp, "corners.png")]
    for k in range(len(captions)):
        inputs += ["-loop", "1", "-i", os.path.join(tmp, f"caption{k}.png")]

    W, H = vw + 2 * margin, vh + margin + band + margin
    keep = "+".join(f"between(t,{a:.3f},{b:.3f})" for a, b in cuts) or "0"
    chain = [
        f"[0:v]setpts='{fix}',trim=start={start:.3f}:duration={length:.3f},"
        f"setpts=(PTS-STARTPTS)/{pace:g},fps={FPS},select='not({keep})',setpts=N/{FPS}/TB[s0]",
        "[s0][1:v]overlay=x=0:y=0[s1]",
        f"[s1]pad=w={W}:h={H}:x={margin}:y={margin}:color=0x101114[v0]",
    ]
    n = 0
    total = remap(length / pace, cuts)
    for i in range(len(captions)):
        a = remap((at[i] - start) / pace, cuts)
        b = remap((at[i + 1] - start) / pace, cuts) if i + 1 < len(captions) else total
        chain.append(f"[v{n}][{i + 2}:v]overlay=x={margin}:y={margin + vh}:enable='between(t,{a:.3f},{b:.3f})'[v{n + 1}]")
        n += 1
    chain.append(f"[v{n}]scale=-2:'min(1920,ih)':flags=lanczos,format=yuv420p[out]")

    graph = os.path.join(tmp, "graph.txt")
    with open(graph, "w") as f:
        f.write(";\n".join(chain))
    subprocess.run(["ffmpeg", "-v", "error", "-y", *inputs, "-/filter_complex", graph, "-map", "[out]",
                    "-t", f"{total:.3f}", "-r", str(FPS), *encoder(), "-movflags", "+faststart", args.out], check=True)


if __name__ == "__main__":
    main()
