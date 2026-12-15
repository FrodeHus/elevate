import Foundation
import Testing
@testable import ElevateCore

@Suite struct TenantRolesStateTests {
    private func state(everRead: Bool = true, reading: Bool = false, online: Bool = true, roles: Int = 0,
                       failed: [RoleScopeKind] = [], narrowing: Bool = false, lastRead: Date? = nil) -> TenantRolesState {
        TenantRolesState(everRead: everRead, reading: reading, online: online, roleCount: roles, failed: failed,
                         narrowing: narrowing, lastRead: lastRead)
    }

    @Test func firstReadIsCheckingNeverEmpty() {
        #expect(state(everRead: false, reading: true).body == .checking)
        #expect(state(everRead: false, reading: true).banner == nil)
        // Offline or failed before anything was read: never "no roles".
        #expect(state(everRead: false, online: false).body == .notChecked(offline: true))
        #expect(state(everRead: false).body == .notChecked(offline: false))
    }

    @Test func noRolesOnlyAfterEverySourceAnswered() {
        #expect(state().body == .noRoles)
        #expect(state(roles: 2).body == nil)
        // A failed source, offline, or a filter: the empty list says nothing about the tenant.
        #expect(state(failed: [.azureResource]).body == nil)
        #expect(state(online: false).body == nil)
        #expect(state(narrowing: true).body == nil)
    }

    @Test func partialAndOfflineBannersKeepTheList() {
        let partial = state(roles: 3, failed: [.group, .azureResource])
        #expect(partial.banner == .partial([.azureResource, .group]))
        #expect(partial.body == nil)
        let when = Date(timeIntervalSince1970: 1_000)
        // Offline outranks a failure: nothing can be retried until the connection is back.
        #expect(state(online: false, roles: 3, failed: [.group], lastRead: when).banner == .offline(lastRead: when))
        #expect(state(roles: 3).banner == nil)
    }
}
