import Testing
import Foundation
@testable import ElevateCore

@Suite struct ExpiryAlertTests {
    let now = Date(timeIntervalSince1970: 1_000_000)
    let key = RoleKey(identityId: "i", tenantId: "t", scope: .entraDirectory(roleDefinitionId: "r", directoryScopeId: "/"))

    func assignment(_ status: ActiveAssignment.Status = .active, id: String? = nil, endsIn: TimeInterval? = 300) -> ActiveAssignment {
        ActiveAssignment(roleKey: key, assignmentId: id, startDateTime: now.addingTimeInterval(-3600),
                         endDateTime: endsIn.map { now.addingTimeInterval($0) }, status: status)
    }

    @Test func identityPrefersTheProviderId() {
        #expect(ExpiryAlert.identity(of: assignment(id: "abc")) == "abc")
    }

    /// No random fallback: two observations of the same assignment get the same alert id.
    @Test func identityWithoutIdsIsDeterministic() {
        #expect(ExpiryAlert.identity(of: assignment()) == ExpiryAlert.identity(of: assignment(endsIn: 900)))
        let other = ActiveAssignment(roleKey: RoleKey(identityId: "j", tenantId: "t", scope: key.scope), assignmentId: nil,
                                     startDateTime: now, endDateTime: nil, status: .active)
        #expect(ExpiryAlert.identity(of: assignment()) != ExpiryAlert.identity(of: other))
    }

    @Test func stillActiveOrExtendedIsCurrent() {
        #expect(!ExpiryAlert.isOutdated(current: assignment(), now: now))
        #expect(!ExpiryAlert.isOutdated(current: assignment(endsIn: 7200), now: now))
    }

    @Test func endedGoneOrNotActiveIsOutdated() {
        #expect(ExpiryAlert.isOutdated(current: nil, now: now))
        #expect(ExpiryAlert.isOutdated(current: assignment(endsIn: -1), now: now))
        #expect(ExpiryAlert.isOutdated(current: assignment(.pendingApproval), now: now))
    }
}
