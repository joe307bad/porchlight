import XCTest

/// A tour of the app for the demo video (`scripts/record-demo.sh`): each step names the Human Interface Guidelines
/// principle it shows, and every touch is logged, so the script can draw a touch indicator and a caption over the
/// recording at the right moment.
///
/// Each log line is `HIGDEMO {json}`, stamped with the wall clock; the simulator shares the Mac's clock, so the
/// script lines it up with the time the recording started.
@MainActor
final class HIGTourTests: XCTestCase {
    private var app: XCUIApplication!

    func testHIGTour() throws {
        continueAfterFailure = false
        app = XCUIApplication()
        app.launch()
        XCUIDevice.shared.appearance = .light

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

        caption("Hierarchy", "The town's map is the content and fills the screen. Controls float above it.")
        let lanternport = element("town-Lanternport")
        XCTAssert(lanternport.waitForExistence(timeout: 5))
        tap(lanternport)
        pause(2.5)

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
        XCUIDevice.shared.appearance = .dark
        pause(2.5)

        caption("Navigation", "Swipe from the edge to go back, as everywhere else in iOS.")
        drag(app.coordinate(withNormalizedOffset: CGVector(dx: 0.01, dy: 0.5)),
             to: app.coordinate(withNormalizedOffset: CGVector(dx: 0.85, dy: 0.5)))
        pause(2.5)

        XCUIDevice.shared.appearance = .light
        log(["kind": "end"])
    }

    // MARK: Logging each step

    /// The element with this accessibility identifier, whatever it shows up as (a list row is a cell or a button).
    private func element(_ id: String) -> XCUIElement {
        app.descendants(matching: .any).matching(identifier: id).firstMatch
    }

    private func tap(_ element: XCUIElement) {
        XCTAssert(element.waitForExistence(timeout: 5), "\(element) is missing")
        let f = element.frame
        log(["kind": "tap", "x": Double(f.midX), "y": Double(f.midY)])
        element.tap()
    }

    private func drag(_ from: XCUICoordinate, to: XCUICoordinate) {
        let a = from.screenPoint, b = to.screenPoint
        log(["kind": "drag", "x": Double(a.x), "y": Double(a.y), "x1": Double(b.x), "y1": Double(b.y), "duration": 0.5])
        from.press(forDuration: 0.05, thenDragTo: to, withVelocity: .slow, thenHoldForDuration: 0.2)
    }

    private func caption(_ title: String, _ detail: String) {
        log(["kind": "caption", "title": title, "detail": detail])
    }

    private func pause(_ seconds: TimeInterval) {
        Thread.sleep(forTimeInterval: seconds)
    }

    private func log(_ event: [String: Any]) {
        var event = event
        event["t"] = Date().timeIntervalSince1970
        let data = try! JSONSerialization.data(withJSONObject: event, options: [.sortedKeys])
        print("HIGDEMO " + String(decoding: data, as: UTF8.self))
    }
}
