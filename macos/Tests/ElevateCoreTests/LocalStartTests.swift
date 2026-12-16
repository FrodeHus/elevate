import Testing
import Foundation
@testable import ElevateCore

@Suite struct LocalStartTests {
    let oslo = TimeZone(identifier: "Europe/Oslo")!

    func wallClock(_ y: Int, _ mo: Int, _ d: Int, _ h: Int, _ mi: Int) -> DateComponents {
        DateComponents(year: y, month: mo, day: d, hour: h, minute: mi)
    }

    func instant(_ iso: String) -> Date { ISO8601DateFormatter().date(from: iso)! }

    @Test func skippedSpringTimeIsRefused() {
        #expect(LocalStart.problem(wallClock(2026, 3, 29, 2, 30), in: oslo) == LocalStart.skipped)
        #expect(LocalStart.problem(wallClock(2026, 3, 29, 3, 30), in: oslo) == nil)
        #expect(LocalStart.problem(wallClock(2026, 3, 29, 1, 59), in: oslo) == nil)
    }

    @Test func repeatedAutumnTimeIsRefused() {
        #expect(LocalStart.problem(wallClock(2026, 10, 25, 2, 30), in: oslo) == LocalStart.repeated)
        #expect(LocalStart.problem(wallClock(2026, 10, 25, 3, 0), in: oslo) == nil)
        #expect(LocalStart.problem(wallClock(2026, 10, 25, 1, 30), in: oslo) == nil)
    }

    @Test func eitherInstantOfARepeatedTimeIsRefused() {
        // What a date picker hands over: 02:30 summer time, then 02:30 winter time.
        #expect(LocalStart.problem(instant("2026-10-25T00:30:00Z"), in: oslo) == LocalStart.repeated)
        #expect(LocalStart.problem(instant("2026-10-25T01:30:00Z"), in: oslo) == LocalStart.repeated)
        #expect(LocalStart.problem(instant("2026-10-25T02:30:00Z"), in: oslo) == nil)
        #expect(LocalStart.problem(instant("2026-07-01T12:00:00Z"), in: oslo) == nil)
    }

    @Test func aZoneWithoutDaylightSavingNeverObjects() {
        let utc = TimeZone(identifier: "UTC")!
        #expect(LocalStart.problem(wallClock(2026, 3, 29, 2, 30), in: utc) == nil)
        #expect(LocalStart.problem(wallClock(2026, 10, 25, 2, 30), in: utc) == nil)
    }
}
