import Foundation
import os
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct AppModelNotificationsTests {
    private func model() async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state)
        model.roles[Sample.tenantKey] = [Sample.role(Sample.entraKey, name: "Global Reader")]
        model.panelIsOpen = true
        model.rolesReadAt[Sample.tenantKey] = .now
        return model
    }

    @Test func currentExpiryAlertOpensTheExactRole() async {
        let model = await model()
        defer { cleanup(model) }
        model.active[Sample.entraKey] = Sample.assignment(Sample.entraKey, ends: .now.addingTimeInterval(240))
        model.openRoleAlert(Sample.entraKey, expectedEnd: .now.addingTimeInterval(240))
        #expect(model.pendingExtend == Sample.entraKey)
        #expect(model.notice == nil)
    }

    /// The assignment the alert announced has ended: say so, never open a form for the role.
    @Test func outdatedExpiryAlertExplainsInsteadOfOpening() async {
        let model = await model()
        defer { cleanup(model) }
        model.openRoleAlert(Sample.entraKey, expectedEnd: .now.addingTimeInterval(-60))
        #expect(model.pendingExtend == nil)
        #expect(model.notice?.contains("out of date") == true)
    }

    /// Another instance of the same role is live, but not the one the alert announced.
    @Test func alertForAnEndedInstanceIsOutdatedWhileASiblingIsLive() async {
        let model = await model()
        defer { cleanup(model) }
        model.active[Sample.entraKey] = Sample.assignment(Sample.entraKey, ends: .now.addingTimeInterval(3600))
        model.openRoleAlert(Sample.entraKey, expectedEnd: .now.addingTimeInterval(240), assignment: "gone")
        #expect(model.pendingExtend == nil)
        #expect(model.notice?.contains("out of date") == true)
        model.notice = nil
        model.openRoleAlert(Sample.entraKey, expectedEnd: .now.addingTimeInterval(240), assignment: "a")
        #expect(model.pendingExtend == Sample.entraKey)
    }

    /// Before the tenant's first read nothing is known to have ended: the alert waits for that read.
    @Test func alertOpenedBeforeTheFirstReadWaitsForIt() async {
        let model = await model()
        defer { cleanup(model) }
        model.rolesReadAt[Sample.tenantKey] = nil
        model.openRoleAlert(Sample.entraKey, expectedEnd: .now.addingTimeInterval(240), assignment: "a")
        #expect(model.notice == nil)
        #expect(model.pendingExtend == nil)
        model.active[Sample.entraKey] = Sample.assignment(Sample.entraKey, ends: .now.addingTimeInterval(240))
        model.rolesReadAt[Sample.tenantKey] = .now
        model.resolvePendingRoleAlert(Sample.tenantKey)
        #expect(model.pendingRoleAlert == nil)
        #expect(model.notice == nil)
        #expect(model.pendingExtend == Sample.entraKey)
    }

    /// "Activate again" after expiry carries no expected end and opens the normal form.
    @Test func expiredAlertOpensTheNormalForm() async {
        let model = await model()
        defer { cleanup(model) }
        model.openRoleAlert(Sample.entraKey, expectedEnd: nil)
        #expect(model.pendingExtend == Sample.entraKey)
    }

    /// Pending alerts are rebuilt under the new choice: the notifier hears the choice first, then reschedules.
    @Test func togglingPrivacyReschedulesPendingAlerts() async {
        let notifier = PrivacyRecordingNotifier()
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state, notifier: notifier)
        defer { cleanup(model) }
        model.active[Sample.entraKey] = Sample.assignment(Sample.entraKey, ends: .now.addingTimeInterval(3600))
        await model.rescheduleTask?.value
        notifier.log.withLock { $0 = [] }

        model.setHideNotificationDetails(!model.settings.hideNotificationDetails)
        let hidden = model.settings.hideNotificationDetails
        await notifier.waitForEntries(2)   // the toggle reschedules by itself
        #expect(notifier.log.withLock { $0 } == ["hide \(hidden)", "reschedule 1 hidden \(hidden)"])

        notifier.log.withLock { $0 = [] }
        model.setHideNotificationDetails(!hidden)
        await notifier.waitForEntries(2)
        #expect(notifier.log.withLock { $0 } == ["hide \(!hidden)", "reschedule 1 hidden \(!hidden)"])
    }

    @Test func upgradeKeepsDetailedAlertsAndTheChoiceIsStored() {
        let suite = "elevate-tests-\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        defaults.set("all", forKey: AppSettings.panelTabKey)
        #expect(AppSettings(defaults: defaults, managed: ManagedConfiguration.none).hideNotificationDetails == false)
        defaults.set(true, forKey: AppSettings.hideNotificationDetailsKey)
        #expect(AppSettings(defaults: defaults, managed: ManagedConfiguration.none).hideNotificationDetails == true)
    }
}

/// Records the privacy choice and what each reschedule was built under, in order.
final class PrivacyRecordingNotifier: ExpiryNotifying {
    let log = OSAllocatedUnfairLock<[String]>(initialState: [])
    private let hidden = OSAllocatedUnfairLock(initialState: false)
    func setHidesDetails(_ hide: Bool) {
        hidden.withLock { $0 = hide }
        log.withLock { $0.append("hide \(hide)") }
    }
    func reschedule(assignments: [ActiveAssignment], names: [RoleKey: String], tenantNames: [TenantKey: String]) async {
        let hide = hidden.withLock { $0 }
        log.withLock { $0.append("reschedule \(assignments.count) hidden \(hide)") }
    }
    func notify(title: String, body: String) async {}
    func setPackageExpiries(_ expiries: [PackageExpiry]) async {}
    func waitForEntries(_ n: Int) async {
        for _ in 0..<200 where log.withLock({ $0.count }) < n { try? await Task.sleep(for: .milliseconds(10)) }
    }
}
