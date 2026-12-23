#!/usr/bin/env python3
"""Draws the app icon from the sample county: Lanternport's streets and buildings, in their zones' colours, on a
night-blue ground with a porch light's glow. Writes AppIcon.appiconset (the iOS 1024 and the Mac sizes).

    python3 -m pip install pillow
    python3 mac/scripts/make-icon.py

Run it again only to change the icon; its output is checked in.
"""
import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent / "PorchlightCounty"
OUT = ROOT / "Assets.xcassets" / "AppIcon.appiconset"
ZONES = ["D9B44A", "E8833A", "E2525C", "C85FB4", "8F78E0", "4A9EE0"]
S = 1024
SS = 4  # supersampling, for smooth edges


def rgb(h, a=255):
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4)) + (a,)


def artwork():
    """The full-bleed square: what iOS masks into its own shape."""
    n = S * SS
    town = next(t for t in json.loads((ROOT / "SampleCounty.json").read_text())["towns"] if t["name"] == "Lanternport")

    # Ground: night blue, lighter toward a warm glow just above the middle.
    top, bottom = (24, 30, 52), (9, 11, 20)
    strip = Image.new("RGBA", (1, 256))
    for y in range(256):
        strip.putpixel((0, y), tuple(round(top[i] + (bottom[i] - top[i]) * y / 255) for i in range(3)) + (255,))
    ground = strip.resize((n, n), Image.BILINEAR)
    glow = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    g = ImageDraw.Draw(glow)
    r = n * 0.36
    g.ellipse((n / 2 - r, n * 0.46 - r, n / 2 + r, n * 0.46 + r), fill=rgb("F2C463", 90))
    glow = glow.filter(ImageFilter.GaussianBlur(n * 0.12))
    img = Image.alpha_composite(ground, glow)

    # The town, centred on its buildings and scaled so they fill the square with a little margin.
    bs = [b for b in town.get("buildings") or [] if len(b) >= 5]
    x0, y0 = min(b[1] for b in bs), min(b[2] for b in bs)
    x1, y1 = max(b[3] for b in bs), max(b[4] for b in bs)
    scale = n * 0.80 / max(x1 - x0, y1 - y0)
    ox = n / 2 - (x0 + x1) / 2 * scale
    oy = n / 2 - (y0 + y1) / 2 * scale
    at = lambda x, y: (ox + x * scale, oy + y * scale)
    d = ImageDraw.Draw(img)
    for road in town.get("roads") or []:
        if len(road) < 6:
            continue
        pts = [at(road[k], road[k + 1]) for k in range(2, len(road) - 1, 2)]
        w = max(SS, round(road[1] * scale * 0.9))
        d.line(pts, fill=(196, 204, 226, 150 if road[0] == 2 else 205), width=w, joint="curve")
        for p in (pts[0], pts[-1]):
            d.ellipse((p[0] - w / 2, p[1] - w / 2, p[0] + w / 2, p[1] + w / 2), fill=(196, 204, 226, 205))
    for b in town.get("buildings") or []:
        if len(b) < 5 or not 0 <= int(b[0]) < len(ZONES):
            continue
        x0, y0 = at(b[1], b[2])
        x1, y1 = at(b[3], b[4])
        d.rectangle((x0, y0, x1, y1), fill=rgb(ZONES[int(b[0])]))
    return img.resize((S, S), Image.LANCZOS)


def mac(art):
    """The Mac's icon draws its own shape: the rounded square of Apple's grid (824 of 1024), with a soft shadow."""
    n = S * SS
    inset, size, radius = 100 * SS, 824 * SS, 185 * SS
    mask = Image.new("L", (n, n), 0)
    ImageDraw.Draw(mask).rounded_rectangle((inset, inset, inset + size, inset + size), radius, fill=255)
    shadow = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((inset, inset + 12 * SS, inset + size, inset + size + 12 * SS), radius,
                                             fill=(0, 0, 0, 110))
    shadow = shadow.filter(ImageFilter.GaussianBlur(14 * SS))
    face = art.resize((size, size), Image.LANCZOS)
    layer = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    layer.paste(face.resize((size, size)), (inset, inset))
    layer.putalpha(mask)
    return Image.alpha_composite(shadow, layer).resize((S, S), Image.LANCZOS)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    art = artwork()
    art.convert("RGB").save(OUT / "icon-ios.png")  # no alpha: App Store Connect refuses an iOS icon with one
    m = mac(art)
    images = [{"filename": "icon-ios.png", "idiom": "universal", "platform": "ios", "size": "1024x1024"}]
    for pt in (16, 32, 128, 256, 512):
        for k in (1, 2):
            name = f"icon-mac-{pt}@{k}x.png"
            m.resize((pt * k, pt * k), Image.LANCZOS).save(OUT / name)
            images.append({"filename": name, "idiom": "mac", "scale": f"{k}x", "size": f"{pt}x{pt}"})
    (OUT / "Contents.json").write_text(json.dumps({"images": images, "info": {"author": "xcode", "version": 1}},
                                                  indent=2) + "\n")
    (OUT.parent / "Contents.json").write_text(json.dumps({"info": {"author": "xcode", "version": 1}}, indent=2) + "\n")
    print(f"wrote {OUT}")


if __name__ == "__main__":
    main()
