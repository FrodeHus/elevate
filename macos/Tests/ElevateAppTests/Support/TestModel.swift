import Foundation
import ElevateCore
@testable import Elevate

/// Tracks the throwaway UserDefaults suite backing each `AppSettings` created by `makeSettings()`,
/// so `cleanup(_:)` can remove it after the test is done with it.
@MainActor
private var settingsSuites: [ObjectIdentifier: String] = [:]

/// Tracks the throwaway state directory backing each `AppModel` created by `makeModel(...)`,
/// so `cleanup(_:)` can remove it after the test is done with it.
@MainActor
private var modelDirectories: [ObjectIdentifier: URL] = [:]

/// Fresh `AppSettings` over a throwaway UserDefaults suite, so nothing leaks between tests
/// or into the host app's own defaults. Its suite is removed by `cleanup(_:)` once the
/// `AppModel` it ends up attached to is done with it.
@MainActor
func makeSettings(managed: ManagedConfiguration = .none) -> AppSettings {
    let suiteName = "elevate-tests-\(UUID().uuidString)"
    let settings = AppSettings(defaults: UserDefaults(suiteName: suiteName)!, managed: managed)
    settingsSuites[ObjectIdentifier(settings)] = suiteName
    return settings
}

/// Builds an `AppModel` wired entirely to fakes: no MSAL, no real network, its own state file and
/// its own UserDefaults suite. The monitor is pinned (offline by default) so `bootstrap()` performs
/// no refresh and no update check of its own. Call `cleanup(_:)` once the test is done with the
/// model to remove its temp state directory and UserDefaults suite.
///
/// Pass `network` to keep hold of the monitor, so the test can flip it with
/// `simulatePathChange(online:)` and exercise what the app does when the path comes back;
/// `online` is ignored then, the monitor carries its own state.
///
/// Pass `directory` to put the state file (and the managed profile cache beside it) somewhere the
/// test chose, e.g. to give a second model the first one's cache.
///
/// `ownAppViaLoopback` stands in for what `BuildInfo.signingState` would say. That describes the
/// test host, not a build under test, and an unsigned test host is ad-hoc, so leaving it to the
/// signing state would reconcile own-app accounts against the real login keychain whenever the
/// settings pick up a client id (e.g. migrated from a legacy bundle id on a developer Mac). It is
/// false by default (MSAL transport); pass true to model an unsigned build, where the own-app
/// registration signs in through the loopback flow instead.
@MainActor
func makeModel(state: AppState = AppState(), http: StubHTTPClient = StubHTTPClient(),
               online: Bool = false, network: NetworkMonitor? = nil, settings: AppSettings? = nil,
               managed: ManagedConfiguration = .none,
               tokens: FakeTokenProvider = FakeTokenProvider(),
               ownAppViaLoopback: Bool = false, notifier: any ExpiryNotifying = NoopNotifier(),
               directory: URL? = nil, recovery: RecoveryServices = .none) async -> AppModel {
    let stateDirectory = directory ?? URL(fileURLWithPath: NSTemporaryDirectory())
        .appendingPathComponent("elevate-tests-\(UUID().uuidString)", isDirectory: true)
    let store = AppStateStore(directory: stateDirectory)
    if state != AppState() { try? await store.save(state) }
    let model = AppModel(tokens: tokens, http: http, store: store, notifier: notifier,
                         network: network ?? NetworkMonitor(forcedOnline: online),
                         settings: settings ?? makeSettings(managed: managed),
                         ownAppViaLoopbackOverride: ownAppViaLoopback, recovery: recovery)
    await model.bootstrap()
    modelDirectories[ObjectIdentifier(model)] = stateDirectory
    return model
}

/// Removes the temp state directory and UserDefaults suite created for `model` by `makeModel(...)`
/// (and, transitively, by `makeSettings()`), so nothing leaks on disk or into `UserDefaults`
/// between test runs. Safe to call even if either was never registered.
@MainActor
func cleanup(_ model: AppModel) {
    if let directory = modelDirectories.removeValue(forKey: ObjectIdentifier(model)) {
        try? FileManager.default.removeItem(at: directory)
    }
    if let suiteName = settingsSuites.removeValue(forKey: ObjectIdentifier(model.settings)) {
        UserDefaults.standard.removePersistentDomain(forName: suiteName)
    }
}

// MARK: Sample data

enum Sample {
    static let identityId = "id-1"
    static let tenantId = "tenant-1"
    static var tenantKey: TenantKey { TenantKey(identityId: identityId, tenantId: tenantId) }

    static func identity(_ id: String = identityId, method: SignInMethod = .ownApp) -> Identity {
        Identity(id: id, upn: "\(id)@example.com", displayName: id.uppercased(), homeTenantId: tenantId, signInMethod: method)
    }

    static func tenant(identityId: String = identityId, tenantId: String = tenantId, name: String = "Contoso") -> TenantContext {
        TenantContext(identityId: identityId, tenantId: tenantId, displayName: name, source: .home)
    }

    static func key(_ scope: RoleScope, identityId: String = identityId, tenantId: String = tenantId) -> RoleKey {
        RoleKey(identityId: identityId, tenantId: tenantId, scope: scope)
    }

    static var entraKey: RoleKey { key(.entraDirectory(roleDefinitionId: "role-def", directoryScopeId: "/")) }
    static var azureKey: RoleKey { key(.azureResource(scope: "/subscriptions/s1", roleDefinitionId: "owner-def")) }
    static var groupKey: RoleKey { key(.group(groupId: "group-1", accessId: .member)) }

    static func role(_ key: RoleKey, name: String) -> EligibleRole {
        EligibleRole(key: key, displayName: name, source: .discovered, policy: .manualDefault)
    }

    static func assignment(_ key: RoleKey, ends: Date? = Date().addingTimeInterval(3600)) -> ActiveAssignment {
        ActiveAssignment(roleKey: key, assignmentId: "a", startDateTime: .now, endDateTime: ends, status: .active)
    }
}
