#if os(iOS)
import SwiftUI
import UIKit
import UIKit.UIGestureRecognizerSubclass

/// The presentation mode the HIG tour runs the app in (`scripts/record-demo.sh`), and only then: it's on when the tour
/// launches the app with `HIGDEMO_LOG`, the path of the tour's live log on the Mac.
///
/// It does two things, both drawn in the app so they land on the same frames as what they mark:
/// - **A dot on every touch**: the real ones, as the window receives them, like the "Show Touches" of a screen
///   recorder.
/// - **A sync mark**: a small square in the screen's top-left corner, a different hue for each caption the tour has
///   logged so far. overlay.py finds the frame each hue first shows on and starts that caption there; the finished
///   video rounds the screen's corners, which hides the square.
/// - **Slow motion**, when the tour asks for it (`Presentation.slow`): every window's Core Animation clock runs that
///   many times slower (UIKit's transitions, sheets, the keyboard, refreshing), and so do the app's own SwiftUI
///   animations (`Animation.paced`), so a slow Mac's few frames a second become many per second of the sped-up video.
///   Not while the keyboard is up: a slowed text cursor keeps XCUITest from ever seeing the app settle, and it waits
///   a minute before each keystroke. So typing goes at full speed, and the tour puts the keyboard away after.
@MainActor
enum DemoMode {
    static let log = ProcessInfo.processInfo.environment["HIGDEMO_LOG"].flatMap { $0.isEmpty ? nil : $0 }
    private static var overlay: UIWindow?
    private static weak var scene: UIWindowScene?
    private static let model = DemoOverlayModel()
    private static var keyboardUp = false
    /// A text field or view is being edited: its cursor blinks, keyboard or not (a simulator with a hardware
    /// keyboard shows none), and a slowed cursor keeps XCUITest from seeing the app settle.
    private static var editing = false

    /// Starts it, if the tour asked; call once the app's scene is up.
    static func start() {
        guard log != nil, overlay == nil,
              let scene = UIApplication.shared.connectedScenes.compactMap({ $0 as? UIWindowScene }).first else { return }
        let window = PassthroughWindow(windowScene: scene)
        window.windowLevel = .alert + 1
        window.isUserInteractionEnabled = false
        window.accessibilityElementsHidden = true
        let host = UIHostingController(rootView: DemoOverlay(model: model))
        host.view.backgroundColor = .clear
        window.rootViewController = host
        window.isHidden = false
        overlay = window
        self.scene = scene
        let center = NotificationCenter.default
        center.addObserver(forName: UIResponder.keyboardWillShowNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { keyboardUp = true; tick() }
        }
        center.addObserver(forName: UIResponder.keyboardDidHideNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { keyboardUp = false; tick() }
        }
        for name in [UITextField.textDidBeginEditingNotification, UITextView.textDidBeginEditingNotification] {
            center.addObserver(forName: name, object: nil, queue: .main) { _ in
                MainActor.assumeIsolated { editing = true; tick() }
            }
        }
        for name in [UITextField.textDidEndEditingNotification, UITextView.textDidEndEditingNotification] {
            center.addObserver(forName: name, object: nil, queue: .main) { _ in
                MainActor.assumeIsolated { editing = false; tick() }
            }
        }
        tick()

        Timer.scheduledTimer(withTimeInterval: 0.1, repeats: true) { _ in
            MainActor.assumeIsolated { tick() }
        }
    }

    /// Watches the app's windows for touches (a sheet is in the same window; a new window is picked up as it comes),
    /// and the log for captions.
    private static func tick() {
        guard let log, let scene else { return }
        let speed = Float(keyboardUp || editing ? 1 : 1 / Presentation.slow)
        for w in scene.windows where w.layer.speed != speed { w.layer.speed = speed }
        for w in scene.windows where w !== overlay && !(w.gestureRecognizers ?? []).contains(where: { $0 is TouchObserver }) {
            w.addGestureRecognizer(TouchObserver(model: model))
        }
        model.captions = captionCount(in: log)
    }

    private static func captionCount(in path: String) -> Int {
        guard let text = try? String(contentsOfFile: path, encoding: .utf8) else { return 0 }
        return text.components(separatedBy: "\"kind\":\"caption\"").count - 1
    }
}

@Observable
final class DemoOverlayModel {
    var touches: [ObjectIdentifier: CGPoint] = [:]
    var captions = 0
}

/// The hue of the sync mark for caption `k` (1 the first): nine apart round the color wheel, full strength.
func syncHue(_ k: Int) -> Double { Double((k - 1) % 9) / 9 }

struct DemoOverlay: View {
    let model: DemoOverlayModel

    var body: some View {
        ZStack(alignment: .topLeading) {
            Color.clear
            if model.captions > 0 {
                Color(hue: syncHue(model.captions), saturation: 1, brightness: 1)
                    .frame(width: 6, height: 6)
            }
            ForEach(Array(model.touches), id: \.key) { touch in
                TouchDot()
                    .position(touch.value)
                    .transition(.opacity.combined(with: .scale(scale: 1.4)))
            }
        }
        .ignoresSafeArea()
        .animation(.easeOut(duration: 0.25).paced, value: model.touches.count)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// A touch: a see-through dark middle in a white ring, edged dark, so it reads on light and dark alike.
struct TouchDot: View {
    var body: some View {
        Circle()
            .fill(.black.opacity(0.25))
            .overlay(Circle().strokeBorder(.white.opacity(0.95), lineWidth: 3.5))
            .overlay(Circle().strokeBorder(.black.opacity(0.3), lineWidth: 1))
            .frame(width: 52, height: 52)
    }
}

/// Says which appearance the app is in, for the tour to wait on after it asks for Dark Mode (the switch is the
/// simulator's, and can take a few seconds). Invisible; only there in the presentation mode.
struct AppearanceProbe: View {
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        Color.clear
            .frame(width: 1, height: 1)
            .accessibilityElement()
            .accessibilityIdentifier("appearance")
            .accessibilityValue(scheme == .dark ? "dark" : "light")
    }
}

/// Never takes a touch: the overlay only shows.
final class PassthroughWindow: UIWindow {
    override func hitTest(_ point: CGPoint, with event: UIEvent?) -> UIView? { nil }
}

/// Sees every touch the window gets, and never recognizes, so it never gets in the way of what the touch does.
final class TouchObserver: UIGestureRecognizer, UIGestureRecognizerDelegate {
    private let model: DemoOverlayModel

    init(model: DemoOverlayModel) {
        self.model = model
        super.init(target: nil, action: nil)
        cancelsTouchesInView = false
        delaysTouchesBegan = false
        delaysTouchesEnded = false
        delegate = self
    }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent) { update(touches) }
    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent) { update(touches) }
    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent) { end(touches) }
    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent) { end(touches) }

    private func update(_ touches: Set<UITouch>) {
        for t in touches { model.touches[ObjectIdentifier(t)] = t.location(in: nil) }
    }

    private func end(_ touches: Set<UITouch>) {
        // Hold the dot a moment, so a quick tap still shows.
        let ids = touches.map(ObjectIdentifier.init)
        let model = model
        Task { @MainActor in
            try? await Task.sleep(for: .milliseconds(300 * Presentation.slow))
            for id in ids { model.touches[id] = nil }
        }
        state = .failed
    }

    override func reset() {}

    func gestureRecognizer(_ g: UIGestureRecognizer, shouldRecognizeSimultaneouslyWith other: UIGestureRecognizer) -> Bool { true }
}
#endif
