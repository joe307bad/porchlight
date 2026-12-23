import SwiftUI

/// How many times slower than life the HIG tour runs the app: `HIGDEMO_SLOW`, which only the tour sets, and 1
/// otherwise. A Mac without a GPU (a CI runner) renders the simulator at 10 to 20 frames a second; at an eighth of the
/// speed, each animation gets eight times the frames, and the video is sped back up to match (scripts/overlay.py).
enum Presentation {
    static let slow: Double = {
        let k = Double(ProcessInfo.processInfo.environment["HIGDEMO_SLOW"] ?? "") ?? 1
        return k >= 1 ? k : 1
    }()
}

extension Animation {
    /// This animation at the tour's pace; exactly itself outside the tour.
    var paced: Animation { Presentation.slow == 1 ? self : speed(1 / Presentation.slow) }
}
