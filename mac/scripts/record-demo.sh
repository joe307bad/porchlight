#!/usr/bin/env bash
# Records the HIG tour (PorchlightCountyUITests/HIGTourTests.swift) on an iOS simulator, as an mp4 with a touch
# indicator wherever the test touches the screen and a caption naming the guideline each step shows.
#
#   mac/scripts/record-demo.sh                   # writes mac/build/demo/porchlight-county-hig.mp4
#   mac/scripts/record-demo.sh out.mp4
#   DEVICE="iPhone 17 Pro" mac/scripts/record-demo.sh
#   SLOW=1 mac/scripts/record-demo.sh            # in real time (fine on a Mac with a GPU)
#
# Needs Xcode 26 (with an iOS 26 simulator), ffmpeg (brew install ffmpeg) and python3.
#
# How it works: the UI test logs each touch and caption as a line of JSON stamped with the wall clock, appended to
# build/demo/events.jsonl as it goes. The simulator shares the Mac's clock, so once we know when the recording's
# first frame was, overlay.py can put each indicator on the right frame. This script also watches that file while
# the test runs, to switch the simulator to Dark Mode when the tour asks (only simctl can).
#
# Slow motion: a Mac without a GPU (a CI runner) renders the simulator at a few frames a second, so the tour runs the
# app SLOW times slower than life (4 unless set: its animations, its pauses and its drags), and overlay.py speeds the
# recording back up as many times, into a 60 fps video. Each animation then gets SLOW times the frames.
set -euo pipefail
slow="${SLOW:-4}"

here="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:-$here/build/demo/porchlight-county-hig.mp4}"
work="$here/build/demo"
derived="$here/build/DerivedData"
mkdir -p "$work" "$(dirname "$out")"
rm -f "$work/raw.mp4" "$work/test.log" "$work/events.jsonl" "$work/watch.log"
touch "$work/events.jsonl"

for tool in xcrun xcodebuild ffmpeg ffprobe python3; do
  command -v "$tool" >/dev/null || { echo "record-demo: $tool is missing${tool/ffmpeg*/ (brew install ffmpeg)}" >&2; exit 1; }
done

# The device: $DEVICE by name, or the newest iPhone the installed runtimes have.
udid=$(DEVICE="${DEVICE:-}" python3 - <<'EOF'
import json, os, re, subprocess, sys
want = os.environ.get("DEVICE") or ""
data = json.loads(subprocess.check_output(["xcrun", "simctl", "list", "devices", "available", "-j"]))
best = None
for runtime, devices in data["devices"].items():
    if "iOS" not in runtime:
        continue
    version = tuple(int(n) for n in re.findall(r"\d+", runtime.split("iOS")[-1]))
    for d in devices:
        if want and d["name"] != want:
            continue
        if not want and not d["name"].startswith("iPhone"):
            continue
        # Prefer the newest runtime, then a Pro, then the highest model number.
        model = tuple(int(n) for n in re.findall(r"\d+", d["name"])) or (0,)
        rank = (version, "Pro" in d["name"] and "Max" not in d["name"], model)
        if best is None or rank > best[0]:
            best = (rank, d["udid"], d["name"], runtime)
if best is None:
    sys.exit("record-demo: no available iPhone simulator" + (f" named {want}" if want else ""))
print(best[1])
print(f"{best[2]} ({best[3].split('.')[-1]})", file=sys.stderr)
EOF
)

echo "Booting the simulator ..."
xcrun simctl boot "$udid" 2>/dev/null || true
xcrun simctl bootstatus "$udid" -b >/dev/null
# The status bar Apple's own screenshots use.
xcrun simctl status_bar "$udid" override --time 9:41 --dataNetwork wifi --wifiBars 3 --cellularBars 4 \
  --batteryState charged --batteryLevel 100 || true
xcrun simctl ui "$udid" appearance light || true
# No keyboard tips over the tour.
for key in DidShowContinuousPathIntroduction DidShowGestureKeyboardIntroduction; do
  xcrun simctl spawn "$udid" defaults write com.apple.keyboard.preferences "$key" -bool true || true
done

echo "Building ..."
xcodebuild build-for-testing -quiet \
  -project "$here/PorchlightCounty.xcodeproj" -scheme PorchlightCounty \
  -destination "id=$udid" -derivedDataPath "$derived"

echo "Recording ..."
xcrun simctl io "$udid" recordVideo --codec=h264 --force "$work/raw.mp4" 2>"$work/record.log" &
recorder=$!
# recordVideo says when it's ready, but it only gets a frame when the screen changes, and the home screen sits
# still. So change it at once: the video's first frame is now, give or take a frame.
synced=""
for _ in $(seq 1 100); do
  if grep -q "Recording started" "$work/record.log" 2>/dev/null; then
    synced=$(python3 -c 'import time; print(time.time())')
    xcrun simctl ui "$udid" appearance dark
    sleep 0.6
    xcrun simctl ui "$udid" appearance light
    break
  fi
  sleep 0.1
done
[ -n "$synced" ] || echo "record-demo: recordVideo never said it started; timing from when it stops instead" >&2

# Act on the tour's requests as they come: a plain polling loop, one process to stop (with no pipe left holding
# the terminal open after it).
watch_events() {
  local handled=0 wanted value
  while sleep 0.25; do
    wanted=$(grep -c '"kind":"appearance"' "$work/events.jsonl" || true)
    while [ "$handled" -lt "$wanted" ]; do
      handled=$((handled + 1))
      value=$(grep '"kind":"appearance"' "$work/events.jsonl" | sed -n "${handled}p" | grep -o '"value":"[a-z]*"' | cut -d'"' -f4)
      [ -n "$value" ] || continue
      for try in 1 2 3; do
        if xcrun simctl ui "$udid" appearance "$value"; then
          echo "$(date +%T) appearance $value" >>"$work/watch.log"
          break
        fi
        echo "$(date +%T) appearance $value failed (try $try)" >>"$work/watch.log"
        sleep 1
      done
    done
  done
}
watch_events </dev/null >>"$work/watch.log" 2>&1 &
watcher=$!

set +e
TEST_RUNNER_HIGDEMO_LOG="$work/events.jsonl" TEST_RUNNER_HIGDEMO_SLOW="$slow" xcodebuild test-without-building \
  -project "$here/PorchlightCounty.xcodeproj" -scheme PorchlightCounty \
  -destination "id=$udid" -derivedDataPath "$derived" \
  -only-testing:PorchlightCountyUITests/HIGTourTests/testHIGTour 2>&1 | tee "$work/test.log" | grep -E "HIGDEMO|error|Test Case|\*\*"
status=${PIPESTATUS[0]}
set -e

stopped=$(python3 -c 'import time; print(time.time())')
kill -INT "$recorder" 2>/dev/null || true
wait "$recorder" 2>/dev/null || true
kill "$watcher" 2>/dev/null || true
wait "$watcher" 2>/dev/null || true
xcrun simctl ui "$udid" appearance light || true
xcrun simctl status_bar "$udid" clear || true

if [ "$status" -ne 0 ]; then
  echo "record-demo: the tour failed (see $work/test.log); the raw recording is $work/raw.mp4" >&2
  exit "$status"
fi

echo "Drawing touches and captions ..."
# The live log, or what xcodebuild printed if the test couldn't write it.
log="$work/events.jsonl"
[ -s "$log" ] || log="$work/test.log"
python3 "$here/scripts/overlay.py" --video "$work/raw.mp4" --log "$log" \
  --started "${synced:-}" --stopped "$stopped" --out "$out"
echo "Wrote $out"
