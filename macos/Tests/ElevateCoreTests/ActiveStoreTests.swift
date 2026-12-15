import Testing
import Foundation
@testable import ElevateCore

@Suite struct ActiveStoreTests {
    let key = RoleKey(identityId: "A", tenantId: "T1", scope: .azureResource(scope: "/subscriptions/P", roleDefinitionId: "owner"))
    let t0 = Date(timeIntervalSince1970: 1_800_000_000)

    func instance(_ schedule: String?, minutes: Double, request: String? = nil, assignment: String? = nil, source: AssignmentSource? = nil) -> ActiveAssignment {
        ActiveAssignment(roleKey: key, assignmentId: assignment ?? schedule.map { "inst-\($0)" }, startDateTime: t0,
                         endDateTime: t0.addingTimeInterval(minutes * 60), status: .active, scheduleId: schedule,
                         activationRequestId: request, source: source)
    }

    @Test func keepsEveryInstanceOfOneEntitlement() {
        let store = ActiveStore([instance("s-direct", minutes: 42, source: .direct), instance("s-ops", minutes: 18, source: .group("Ops"))])
        #expect(store.values.count == 2)
        #expect(Set(store.values.map(\.id)).count == 2)
        // The entitlement lasts as long as its longest instance.
        #expect(store[key]?.scheduleId == "s-direct")
    }

    @Test func aSecondRepresentationOfTheSameInstanceReplacesIt() {
        var store = ActiveStore([instance("s-direct", minutes: 42), instance("s-ops", minutes: 18)])
        store.upsert(instance("s-direct", minutes: 41, request: "req-1"))
        #expect(store.values.count == 2)
        #expect(store.instances(for: key).first { $0.scheduleId == "s-direct" }?.activationRequestId == "req-1")
    }

    @Test func aRequestBecomesItsInstanceByTheRequestId() {
        // The activation's answer knows only the request; the refreshed instance carries the link.
        let answered = ActiveAssignment(roleKey: key, assignmentId: "req-9", startDateTime: t0, endDateTime: nil, status: .pendingProvisioning, activationRequestId: "req-9")
        var store = ActiveStore([answered])
        let refreshed = instance("s-new", minutes: 60, request: "req-9")
        #expect(answered.id == refreshed.id)
        store.upsert(refreshed)
        #expect(store.values == [refreshed])
    }

    @Test func removingOneInstanceLeavesItsSibling() {
        var store = ActiveStore([instance("s-direct", minutes: 42), instance("s-ops", minutes: 18)])
        store.remove(instance("s-direct", minutes: 42).id)
        #expect(store.values.map(\.scheduleId) == ["s-ops"])
        #expect(store[key]?.scheduleId == "s-ops")
    }

    @Test func instancesThatCannotBeToldApartAreAmbiguous() {
        let a = instance(nil, minutes: 42, assignment: "x"), b = instance(nil, minutes: 18, assignment: "y")
        let store = ActiveStore([a, b])
        #expect(store.isAmbiguous(a))            // no schedule to name: the service would choose
        let named = ActiveStore([instance("s-1", minutes: 42), instance("s-2", minutes: 18)])
        #expect(!named.isAmbiguous(instance("s-1", minutes: 42)))
        #expect(!ActiveStore([a]).isAmbiguous(a))
    }

    @Test func aRetryReplacesItsFailure() {
        let failed = ActiveAssignment(roleKey: key, assignmentId: nil, startDateTime: t0, endDateTime: nil, status: .failed("Denied"))
        var store = ActiveStore([failed])
        store[key] = instance("s-1", minutes: 60)
        #expect(store.values.count == 1)
        store[key] = nil
        #expect(store.isEmpty)
    }
}
