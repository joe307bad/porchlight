// Draws the demo video's overlays as PNGs, natively: the mask that rounds the screen's corners, and one caption band
// per step, set in the system font (SF Pro) with AppKit. overlay.py runs it and lays the PNGs over the recording.
//
//   xcrun swift render-overlays.swift spec.json
//
// spec.json: { "dir": "...", "width": 1206, "height": 2622, "radius": 165, "band": 480,
//              "captions": [{ "title": "Hierarchy", "detail": "..." }, ...] }
// Writes dir/corners.png and dir/caption0.png, caption1.png, ...
import AppKit

struct Spec: Decodable {
    struct Caption: Decodable { var title: String; var detail: String }
    var dir: String
    var width: Int
    var height: Int
    var radius: Int
    var band: Int
    var captions: [Caption]
}

let spec = try JSONDecoder().decode(Spec.self, from: Data(contentsOf: URL(fileURLWithPath: CommandLine.arguments[1])))

func png(width: Int, height: Int, to path: String, draw: (CGRect) -> Void) throws {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: height, bitsPerSample: 8,
                               samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                               bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    draw(CGRect(x: 0, y: 0, width: width, height: height))
    NSGraphicsContext.restoreGraphicsState()
    try rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: path))
}

// The screen's corners, rounded as the device's are, in the video's background color. (It also hides the app's sync
// mark in the top-left corner.)
let background = NSColor(red: 0.063, green: 0.067, blue: 0.078, alpha: 1)
try png(width: spec.width, height: spec.height, to: "\(spec.dir)/corners.png") { rect in
    let r = CGFloat(spec.radius)
    let outside = NSBezierPath(rect: rect)
    outside.append(NSBezierPath(roundedRect: rect, xRadius: r, yRadius: r).reversed)
    background.setFill()
    outside.fill()
}

// A caption: the guideline's name, and a line or two on how the step shows it, centered in the band under the screen.
let width = CGFloat(spec.width), band = CGFloat(spec.band)
let center = NSMutableParagraphStyle()
center.alignment = .center
center.lineBreakMode = .byWordWrapping
for (k, caption) in spec.captions.enumerated() {
    try png(width: spec.width, height: spec.band, to: "\(spec.dir)/caption\(k).png") { rect in
        background.setFill()
        rect.fill()

        let title = NSAttributedString(string: caption.title, attributes: [
            .font: NSFont.systemFont(ofSize: width * 0.062, weight: .bold),
            .foregroundColor: NSColor.white,
            .paragraphStyle: center,
        ])
        let detail = NSAttributedString(string: caption.detail, attributes: [
            .font: NSFont.systemFont(ofSize: width * 0.04, weight: .regular),
            .foregroundColor: NSColor(white: 0.8, alpha: 1),
            .paragraphStyle: center,
        ])
        let side = width * 0.08
        let box = CGSize(width: width - 2 * side, height: band)
        let t = title.boundingRect(with: box, options: [.usesLineFragmentOrigin])
        let s = detail.boundingRect(with: box, options: [.usesLineFragmentOrigin])
        let gap = width * 0.02
        // AppKit's origin is the bottom left: lay the pair out from the top of the band, centered as a block.
        let top = band - (band - (t.height + gap + s.height)) / 2
        title.draw(in: CGRect(x: side, y: top - t.height, width: box.width, height: t.height))
        detail.draw(in: CGRect(x: side, y: top - t.height - gap - s.height, width: box.width, height: s.height))
    }
}
