import Testing
import Foundation
@testable import ElevateCore

@Suite struct RoleUsageLogTests {
    let day: TimeInterval = 86_400
    let now = Date(timeIntervalSince1970: 1_800_000_000)
    func key(_ n: String, tenant: String = "t") -> RoleKey {
        RoleKey(identityId: "i", tenantId: tenant, scope: .entraDirectory(roleDefinitionId: n, directoryScopeId: "/"))
    }
    /// A log whose entry for `k` was first seen `ago` days before `now`.
    func log(_ k: RoleKey, firstSeenDaysAgo ago: Double) -> RoleUsageLog {
        var l = RoleUsageLog()
        l.observe(tenant: k.tenantKey, discovered: [k], now: now.addingTimeInterval(-ago * day))
        return l
    }

    @Test func observeStampsFirstSeenOnce() {
        var l = RoleUsageLog()
        l.observe(tenant: key("a").tenantKey, discovered: [key("a")], now: now)
        l.observe(tenant: key("a").tenantKey, discovered: [key("a")], now: now + 5 * day)
        #expect(l.entry(key("a"))?.firstSeen == now)
    }

    @Test func observeIgnoresEmptyDiscovery() {
        var l = log(key("a"), firstSeenDaysAgo: 1)
        let before = l
        l.observe(tenant: key("a").tenantKey, discovered: [], now: now)
        #expect(l == before)
    }

    @Test func observeDropsVanishedRoleOfThatTenantOnly() {
        var l = RoleUsageLog()
        l.observe(tenant: key("a").tenantKey, discovered: [key("a"), key("b")], now: now)
        l.observe(tenant: key("x", tenant: "u").tenantKey, discovered: [key("x", tenant: "u")], now: now)
        l.observe(tenant: key("a").tenantKey, discovered: [key("a")], now: now)
        #expect(l.entry(key("b")) == nil)
        #expect(l.entry(key("a")) != nil)
        #expect(l.entry(key("x", tenant: "u")) != nil)
    }

    @Test func observeKeepsDismissedEntry() {
        var l = RoleUsageLog()
        l.observe(tenant: key("a").tenantKey, discovered: [key("a"), key("b")], now: now)
        l.dismiss(key("b"), now: now)
        l.observe(tenant: key("a").tenantKey, discovered: [key("a")], now: now)
        #expect(l.entry(key("b"))?.dismissed == true)
    }

    @Test func unusedNeedsBothClocks() {
        let k = key("a")
        #expect(!log(k, firstSeenDaysAgo: 89).isUnused(k, now: now))
        #expect(log(k, firstSeenDaysAgo: 90).isUnused(k, now: now))
        var used = log(k, firstSeenDaysAgo: 90)
        used.markUsed(k, direct: false, now: now - 10 * day)
        #expect(!used.isUnused(k, now: now))
        var old = log(k, firstSeenDaysAgo: 120)
        old.markUsed(k, direct: false, now: now - 90 * day)
        #expect(old.isUnused(k, now: now))
    }

    @Test func unusedIsFalseWithoutEntryAndWithFutureDates() {
        let k = key("a")
        #expect(!RoleUsageLog().isUnused(k, now: now))
        #expect(!log(k, firstSeenDaysAgo: -1).isUnused(k, now: now))
        var future = log(k, firstSeenDaysAgo: 120)
        future.markUsed(k, direct: false, now: now + day)
        #expect(!future.isUnused(k, now: now))
    }

    @Test func markUsedKeepsNewestThreeDirect() {
        let k = key("a")
        var l = RoleUsageLog()
        for i in 0..<4 { l.markUsed(k, direct: true, now: now + Double(i) * day) }
        #expect(l.entry(k)?.recentDirect == [now + 3 * day, now + 2 * day, now + day])
        l.markUsed(k, direct: false, now: now + 9 * day)
        #expect(l.entry(k)?.lastUsed == now + 9 * day)
        #expect(l.entry(k)?.recentDirect.count == 3)
        #expect(l.entry(k)?.recentDirect.first == now + 3 * day)
    }

    func marked(_ k: RoleKey, _ daysAgo: [Double]) -> RoleUsageLog {
        var l = RoleUsageLog()
        for d in daysAgo { l.markUsed(k, direct: true, now: now - d * day) }
        return l
    }

    @Test func suggestsAfterThreeDirectWithinThirtyDays() {
        let k = key("a")
        #expect(marked(k, [29, 10, 1]).suggestionCandidates(now: now) == [k])
        #expect(marked(k, [31, 10, 1]).suggestionCandidates(now: now).isEmpty)
        #expect(marked(k, [10, 1]).suggestionCandidates(now: now).isEmpty)
        var dismissed = marked(k, [29, 10, 1])
        dismissed.dismiss(k, now: now)
        #expect(dismissed.suggestionCandidates(now: now).isEmpty)
        #expect(marked(k, [10, 1, -1]).suggestionCandidates(now: now).isEmpty)
    }

    @Test func candidatesNewestFirst() {
        var l = marked(key("old"), [20, 15, 10])
        for d in [9.0, 5, 1] { l.markUsed(key("new"), direct: true, now: now - d * day) }
        #expect(l.suggestionCandidates(now: now) == [key("new"), key("old")])
    }

    @Test func encodesAsArrayAndRoundTrips() throws {
        let l = marked(key("a"), [3, 2, 1])
        let data = try JSONEncoder().encode(l)
        #expect(String(decoding: data, as: UTF8.self).hasPrefix("["))
        #expect(try JSONDecoder().decode(RoleUsageLog.self, from: data) == l)
    }
}
