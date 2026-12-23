import XCTest

/// A tour of the app for the demo video (`scripts/record-demo.sh`): each step names the Human Interface Guidelines
/// principle it shows, and every touch is logged, so the script can draw a touch indicator and a caption over the
/// recording at the right moment.
///
/// Each event is a line of JSON stamped with the wall clock; the simulator shares the Mac's clock, so the script
/// lines it up with the time the recording started. The events are appended to `$HIGDEMO_LOG` (a path on the Mac,
/// which a simulator can write to) as they happen, so the script can act on them live: it switches the simulator to
/// Dark Mode when asked, since only `simctl` can. They're also printed as `HIGDEMO {json}`, which xcodebuild shows
/// once the test is over.
@MainActor
final class HIGTourTests: XCTestCase {
    private var app: XCUIApplication!
    /// How many times slower than life the app runs (`HIGDEMO_SLOW`, set by record-demo.sh): the tour's own pauses and
    /// drags stretch by as much, so once overlay.py speeds the video back up they look as they would at full speed.
    private let slow: Double = {
        let k = Double(ProcessInfo.processInfo.environment["HIGDEMO_SLOW"] ?? "") ?? 1
        return k >= 1 ? k : 1
    }()

    func testHIGTour() throws {
        continueAfterFailure = false
        app = XCUIApplication()
        // The app's presentation mode: it draws each touch, and marks each caption for the script to sync on.
        if let path = ProcessInfo.processInfo.environment["HIGDEMO_LOG"] { app.launchEnvironment["HIGDEMO_LOG"] = path }
        app.launchEnvironment["HIGDEMO_SLOW"] = String(slow)
        _ = file
        log(["kind": "speed", "k": slow])
        app.launch()

        let frame = app.windows.firstMatch.frame
        log(["kind": "screen", "w": Double(frame.width), "h": Double(frame.height)])

        let porchlight = element("town-Porchlight")
        XCTAssert(porchlight.waitForExistence(timeout: 20), "the county never loaded")

        caption("Consistency", "A standard list of towns, with the system's search, refresh and navigation.")
        pause(2.5)

        caption("Interactions", "Pull to refresh: the gesture people already know, not a custom button.")
        let list = app.collectionViews.firstMatch
        drag(list.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3)),
             to: list.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.65)))
        pause(2.5)

        caption("Search", "Search sits where the system puts it, and the list filters as you type.")
        let search = app.searchFields.firstMatch
        XCTAssert(search.waitForExistence(timeout: 5))
        tap(search)
        pause(0.6)
        search.typeText("lantern")
        pause(1.8)
        // Search, which puts the keyboard away and keeps the filter (and lets the app go back to slow motion).
        search.typeText("\n")
        pause(0.8)

        let lanternport = element("town-Lanternport")
        XCTAssert(lanternport.waitForExistence(timeout: 5))
        tap(lanternport)
        caption("Hierarchy", "The town's map is the content and fills the screen. Controls float above it.")
        pause(3)

        caption("Liquid Glass", "Used sparingly: one strip of glass for the zone filter, over the map, not in it.")
        for zone in ["Retail", "Office", "Homes"] {
            let chip = app.buttons["zone-\(zone)"]
            XCTAssert(chip.waitForExistence(timeout: 5))
            tap(chip)
            pause(1.6)
        }
        tap(app.buttons["zone-Homes"])
        pause(1.2)

        caption("Harmony", "The figures are a system sheet and form: its glass, detents and Dynamic Type come free.")
        tap(element("town-figures"))
        pause(2.5)
        let done = element("done")
        XCTAssert(done.waitForExistence(timeout: 5))
        tap(done)
        pause(1.2)

        caption("Dark Mode", "Adapts to appearance changes: the map and the glass follow the system.")
        // The script switches the simulator; wait until the app is dark before going on. On a busy Mac the switch
        // can be slow or go missing, so ask again once, and in the end go on without it rather than lose the tour.
        for _ in 1...2 {
            log(["kind": "appearance", "value": "dark"])
            let dark = XCTNSPredicateExpectation(predicate: NSPredicate(format: "value == 'dark'"), object: element("appearance"))
            if XCTWaiter().wait(for: [dark], timeout: 30) == .completed { break }
        }
        pause(2.5)

        caption("Navigation", "Swipe from the edge to go back, as everywhere else in iOS.")
        drag(app.coordinate(withNormalizedOffset: CGVector(dx: 0.01, dy: 0.5)),
             to: app.coordinate(withNormalizedOffset: CGVector(dx: 0.85, dy: 0.5)))
        pause(2.5)

        log(["kind": "end"])
    }

    // MARK: Logging each step

    /// The element with this accessibility identifier, whatever it shows up as (a list row is a cell or a button).
    private func element(_ id: String) -> XCUIElement {
        let button = app.buttons[id]
        return button.exists ? button : app.descendants(matching: .any).matching(identifier: id).firstMatch
    }

    private func tap(_ element: XCUIElement) {
        XCTAssert(element.waitForExistence(timeout: 5), "\(element) is missing")
        let f = element.frame
        log(["kind": "tap", "x": Double(f.midX), "y": Double(f.midY)])
        element.tap()
    }

    private func drag(_ from: XCUICoordinate, to: XCUICoordinate) {
        let a = from.screenPoint, b = to.screenPoint
        log(["kind": "drag", "x": Double(a.x), "y": Double(a.y), "x1": Double(b.x), "y1": Double(b.y), "duration": 0.5 * slow])
        // 600 points a second at full speed (a deliberate pull), slowed to the app's pace. (XCUITest's own .slow and
        // .fast are placeholders below zero, not speeds, so they can't be divided.)
        let velocity = XCUIGestureVelocity(rawValue: 600 / CGFloat(slow))
        from.press(forDuration: 0.05 * slow, thenDragTo: to, withVelocity: velocity,
                   thenHoldForDuration: 0.2 * slow)
    }

    private func caption(_ title: String, _ detail: String) {
        log(["kind": "caption", "title": title, "detail": detail])
    }

    private func pause(_ seconds: TimeInterval) {
        Thread.sleep(forTimeInterval: seconds * slow)
    }

    private func log(_ event: [String: Any]) {
        var event = event
        event["t"] = Date().timeIntervalSince1970
        let data = try! JSONSerialization.data(withJSONObject: event, options: [.sortedKeys])
        print("HIGDEMO " + String(decoding: data, as: UTF8.self))
        if let file {
            file.write(data + Data("\n".utf8))
            try? file.synchronize()
        }
    }

    /// `$HIGDEMO_LOG`, opened to append; nil when it isn't set (run from Xcode, say).
    private lazy var file: FileHandle? = {
        guard let path = ProcessInfo.processInfo.environment["HIGDEMO_LOG"], !path.isEmpty else { return nil }
        FileManager.default.createFile(atPath: path, contents: nil)
        let handle = FileHandle(forWritingAtPath: path)
        handle?.seekToEndOfFile()
        return handle
    }()
}
