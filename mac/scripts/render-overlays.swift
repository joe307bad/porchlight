// Draws the demo video's overlays as PNGs, natively: the touch dot, and one caption band per step, set in the
// system font (SF Pro) with AppKit. overlay.py runs it and lays the PNGs over the recording with ffmpeg.
//
//   xcrun swift render-overlays.swift spec.json
//
// spec.json: { "dir": "...", "width": 1206, "band": 420, "dot": 156,
//              "captions": [{ "title": "Hierarchy", "detail": "..." }, ...] }
// Writes dir/dot.png and dir/caption0.png, caption1.png, ...
import AppKit

struct Spec: Decodable {
    struct Caption: Decodable { var title: String; var detail: String }
    var dir: String
    var width: Int
    var band: Int
    var dot: Int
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

// The touch indicator: a see-through dark middle in a white ring, edged dark, so it reads on light and dark alike.
let d = CGFloat(spec.dot)
try png(width: spec.dot, height: spec.dot, to: "\(spec.dir)/dot.png") { rect in
    let ring = d * 0.07
    let outer = NSBezierPath(ovalIn: rect.insetBy(dx: ring / 2 + 1, dy: ring / 2 + 1))
    NSColor.black.withAlphaComponent(0.28).setFill()
    outer.fill()
    NSColor.black.withAlphaComponent(0.35).setStroke()
    outer.lineWidth = ring + 3
    outer.stroke()
    NSColor.white.withAlphaComponent(0.95).setStroke()
    outer.lineWidth = ring
    outer.stroke()
}

// A caption: the guideline's name, and a line or two on how the step shows it, centered in the band under the screen.
let width = CGFloat(spec.width), band = CGFloat(spec.band)
let center = NSMutableParagraphStyle()
center.alignment = .center
center.lineBreakMode = .byWordWrapping
for (k, caption) in spec.captions.enumerated() {
    try png(width: spec.width, height: spec.band, to: "\(spec.dir)/caption\(k).png") { rect in
        NSColor(red: 0.063, green: 0.067, blue: 0.078, alpha: 1).setFill()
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
