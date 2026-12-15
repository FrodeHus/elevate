import Foundation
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

    /// "Activate again" after expiry carries no expected end and opens the normal form.
    @Test func expiredAlertOpensTheNormalForm() async {
        let model = await model()
        defer { cleanup(model) }
        model.openRoleAlert(Sample.entraKey, expectedEnd: nil)
        #expect(model.pendingExtend == Sample.entraKey)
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
