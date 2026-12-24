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

        // Partners: nobody yet.
        let wake = app.buttons["wake-someone"]
        XCTAssert(wake.waitForExistence(timeout: 30), "the partners never loaded")
        caption("Clarity", "Three slots, all free: the system's empty-state view, with one clear action.")
        pause(2.5)
        tap(wake)

        // People: the town's list, then a filter.
        let nora = element("person-Nora")
        XCTAssert(nora.waitForExistence(timeout: 30), "the town's people never loaded")
        caption("Consistency", "The town's people in a standard list, searched on the server, 50 at a time.")
        pause(2.5)

        caption("Search", "Filters are a form on a sheet with a live count, and each one becomes a token in the search field.")
        tap(element("filter"))
        let woman = app.buttons["Woman"]
        XCTAssert(woman.waitForExistence(timeout: 10))
        pause(1)
        tap(woman)
        pause(2)
        tap(element("show-results"))
        pause(2.5)

        // A person's card, and waking her.
        tap(element("person-Nora"))
        caption("Sheets", "A person's card is a sheet with detents: what the sim knows, and one prominent action.")
        pause(3)
        tap(element("extract"))

        // The revelation.
        let proof = app.buttons["choice-proof:leave"]
        XCTAssert(proof.waitForExistence(timeout: 60), "the revelation never opened")
        caption("Focus", "The truth is a moment of its own, so it opens full screen (a fade, under Reduce Motion).")
        pause(3)
        caption("Liquid Glass", "Suggested replies sit on one glass bar at the bottom: the only glass on the screen.")
        tap(proof)
        let second = app.buttons["choice-proof:money"]
        XCTAssert(second.waitForExistence(timeout: 60), "no second proof")
        pause(1.5)
        // The chat under the full-screen revelation has its own copy of each message: take the one in front.
        let whys = app.buttons.matching(NSPredicate(format: "label == %@", "Why do you say that?"))
        if whys.firstMatch.waitForExistence(timeout: 5),
           let why = whys.allElementsBoundByIndex.last(where: { $0.isHittable }) {
            caption("Evidence", "Why do you say that? shows the sim's facts behind each reply.")
            tap(why)
            pause(2.5)
        }
        tap(second)
        let goal = app.buttons["choice-goal:security"]
        XCTAssert(goal.waitForExistence(timeout: 60), "she never accepted")
        caption("Agency", "Once she believes you, she says what she wants, and you agree a goal together.")
        pause(3)
        tap(goal)

        // The ordinary chat.
        let header = element("partner-header")
        XCTAssert(header.waitForExistence(timeout: 90), "the revelation never closed into the chat")
        pause(1.5)
        caption("Conversation", "Ask in your own words: the field grows over lines, and a typing indicator waits with you.")
        let composer = element("composer")
        // The field takes focus once the slowed-down app has settled: tap until the keyboard's up.
        let focused = NSPredicate(format: "hasKeyboardFocus == true")
        for _ in 1...4 {
            tap(composer)
            let focus = XCTNSPredicateExpectation(predicate: focused, object: composer)
            if XCTWaiter().wait(for: [focus], timeout: 4 * slow) == .completed { break }
        }
        pause(0.6)
        composer.typeText("How could you earn more?")
        pause(0.8)
        tap(element("send"))
        // Done above the keyboard puts it away (and lets the app go back to slow motion).
        putKeyboardAway()
        let approve = element("card-approve")
        XCTAssert(approve.waitForExistence(timeout: 60), "no proposal came")
        caption("Proposals", "Plans come as cards with what the sim expects: each effect has a word, not just a colour.")
        pause(3.5)
        tap(approve)
        XCTAssert(element("card-done").waitForExistence(timeout: 60), "the card was never approved")
        pause(2)

        caption("Gauges", "Money and happiness as two small gauges with words. Tap for the details.")
        tap(element("partner-header"))
        pause(3)
        let done = element("done")
        XCTAssert(done.waitForExistence(timeout: 5))
        tap(done)
        pause(1.2)

        // The county's map, as before: back to the partners first, then the County tab.
        putKeyboardAway()
        let back = app.navigationBars.buttons["Partners"]
        if back.waitForExistence(timeout: 5) {
            tap(back)
            pause(1.5)
        }
        // Put the keyboard away (the chat's field keeps focus after sending), so the tab bar shows.
        putKeyboardAway()
        let barTab = app.tabBars.buttons["County"]
        let countyTab = barTab.waitForExistence(timeout: 10) ? barTab : app.buttons["County"].firstMatch
        tap(countyTab)
        let lanternport = element("town-Lanternport")
        XCTAssert(lanternport.waitForExistence(timeout: 20), "the county never loaded")
        pause(1.5)
        tap(lanternport)
        caption("Hierarchy", "The town's map is the content and fills the screen. Controls float above it.")
        pause(2.5)

        for zone in ["Retail", "Homes"] {
            let chip = app.buttons["zone-\(zone)"]
            XCTAssert(chip.waitForExistence(timeout: 5))
            tap(chip)
            pause(1.6)
        }
        tap(app.buttons["zone-Homes"])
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

    /// The keyboard's Done, if the keyboard's up; a swipe down the conversation if Done isn't there.
    private func putKeyboardAway() {
        // Done shows over the keyboard, or alone at the bottom when the simulator has a hardware keyboard.
        let done = app.buttons["keyboard-done"]
        if done.exists {
            tap(done)
        } else if app.keyboards.firstMatch.exists {
            app.scrollViews.firstMatch.swipeDown()
        } else {
            return
        }
        _ = app.keyboards.firstMatch.waitForNonExistence(timeout: 5 * slow)
        pause(1)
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
