import Foundation
import Observation
import ElevateCore

/// User-editable configuration. The client id is the only required value; it lives in UserDefaults, not in a bundled plist.
@MainActor
@Observable
final class AppSettings {
    static let bundleId = "no.reothor.elevate"
    /// Bundle ids used before the app was renamed; their UserDefaults are migrated on first launch.
    static let legacyBundleIds = ["no.frodehus.elevate", "no.frodehus.pimtray"]
    static var redirectUri: String { "msauth.\(bundleId)://auth" }
    static let clientIdKey = "clientId"
    /// The client id of the Elevate app registration the project provides, for organizations that
    /// would rather use it than register their own. Public knowledge — not a secret — but still
    /// never printed in diagnostics, where only "shared Elevate app" appears.
    static let sharedClientId = "c9011cc5-7422-4630-a432-73ff4df5834e"
    /// Admin consent `redirect_uri` for the shared Elevate app registration: a Web redirect
    /// registered on the shared app, so the admin lands on a page that explains what just
    /// happened instead of Microsoft's "this is not the right page" screen for `nativeclient`.
    static let sharedConsentRedirectURI = "https://frodehus.github.io/elevate/consent.html"
    static let customClientIdKey = "customLoopbackClientId"
    static let pinnedClientIdKey = "pinnedClientId"
    static let panelTabKey = "panelTab"
    static let panelTenantKey = "panelTenant"
    private static let collapsedCategoriesKey = "collapsedRoleCategories"
    private static let expandedRarelyUsedKey = "expandedRarelyUsed"
    private static let tenantTabsKey = "panelTenantTabs"
    private static let scopeExpansionKey = "panelScopeExpansion"
    static let collapsedActiveKey = "collapsedActive"
    static let sidebarProfilesCollapsedKey = "sidebarProfilesCollapsed"
    static let sidebarTenantsCollapsedKey = "sidebarTenantsCollapsed"
    static let seenApprovalsKey = "seenApprovals"
    static let seenApprovalIdsKey = "seenApprovalIds"
    static let hotKeyKey = "hotKey"
    static let hotKeyProfileKey = "hotKeyProfileId"
    static let lastUpdateCheckKey = "lastUpdateCheck"
    static let panelWidthKey = "panelWidth"
    static let panelHeightKey = "panelHeight"
    static let dismissedUpdateVersionKey = "dismissedUpdateVersion"
    static let dismissedTokenHintAccountsKey = "dismissedTokenHintAccounts"
    static let managedProfilesFetchedAtKey = "managedProfilesFetchedAt"
    static let hideNotificationDetailsKey = "hideNotificationDetails"
    static let themeKey = "theme"
    static let neumorphismAppearanceKey = "neumorphismAppearance"
    /// Written by Reset Elevate and never removed, so the legacy client id is not imported back.
    static let legacyImportBlockedKey = "legacyImportBlocked"
    /// Every key this class writes, older ones included; Reset Elevate removes them all.
    static let ownedKeys = [clientIdKey, customClientIdKey, pinnedClientIdKey, panelTabKey, panelTenantKey,
                            collapsedCategoriesKey, expandedRarelyUsedKey, tenantTabsKey, scopeExpansionKey,
                            collapsedActiveKey, sidebarProfilesCollapsedKey, sidebarTenantsCollapsedKey,
                            seenApprovalsKey, seenApprovalIdsKey, hotKeyKey, hotKeyProfileKey, lastUpdateCheckKey,
                            panelWidthKey, panelHeightKey, dismissedUpdateVersionKey, dismissedTokenHintAccountsKey,
                            managedProfilesFetchedAtKey, hideNotificationDetailsKey, themeKey, neumorphismAppearanceKey,
                            // Written only by a pre-release build that had Liquid Glass.
                            "glassAppearance", "lastApprovalJustification"]

    let defaults: UserDefaults   // internal for tests

    /// The settings an organization pushes through MDM. Read once at launch: managed preferences
    /// do not change under a running app in any way we need to follow live.
    let managed: ManagedConfiguration

    /// The user's own client id, as typed in Settings. Managed configuration overrides what
    /// `clientId` reports but never touches this value, so removing the MDM payload brings the
    /// user's own id back.
    var storedClientId: String {
        didSet { defaults.set(storedClientId, forKey: Self.clientIdKey) }
    }

    /// The client id in effect: the managed one when an administrator pushed one, otherwise the
    /// user's. Writes are ignored while it is managed — `AppModel.applyClientId` throws instead,
    /// so the user gets a reason rather than a silently discarded edit.
    var clientId: String {
        get { managed.clientId ?? storedClientId }
        set { if !isClientIdManaged { storedClientId = newValue } }
    }

    /// True when the client id comes from managed configuration and cannot be edited here.
    var isClientIdManaged: Bool { managed.clientId != nil }

    /// True when the organization turned the update check off; the app then never calls GitHub.
    var updateCheckDisabled: Bool { managed.disableUpdateCheck }

    /// Last client id typed into "Other app (browser sign-in)" in Add account, so the next account
    /// from the same other app needs no retyping. Not a configuration value in its own right.
    var customClientId: String {
        didSet { defaults.set(customClientId, forKey: Self.customClientIdKey) }
    }

    /// Last client id typed into "Use a different registration" in Add account.
    var pinnedClientId: String {
        didSet { defaults.set(pinnedClientId, forKey: Self.pinnedClientIdKey) }
    }

    /// The panel's last-used tab, so it reopens where the user left it.
    var panelTab: PanelTab {
        didSet { defaults.set(panelTab.rawValue, forKey: Self.panelTabKey) }
    }

    /// The tenant the panel is scoped to, as JSON. Nil means all tenants.
    var panelTenant: TenantKey? {
        didSet {
            if let panelTenant, let data = try? JSONEncoder().encode(panelTenant) {
                defaults.set(data, forKey: Self.panelTenantKey)
            } else {
                defaults.removeObject(forKey: Self.panelTenantKey)
            }
        }
    }

    /// Disclosure choices in All are independent for each account and tenant.
    var collapsedCategories: [TenantKey: Set<PanelTab>] {
        didSet {
            if let data = try? JSONEncoder().encode(collapsedCategories) {
                defaults.set(data, forKey: Self.collapsedCategoriesKey)
            }
        }
    }

    /// The kind last shown in each tenant's own view; `panelTab` is the All tenants preference.
    var tenantTabs: [TenantKey: PanelTab] {
        didSet { if let data = try? JSONEncoder().encode(tenantTabs) { defaults.set(data, forKey: Self.tenantTabsKey) } }
    }

    /// Azure scopes the user opened (true) or closed (false) by hand, by `AppModel.scopeNodeKey`.
    /// A scope with no entry follows the default for its tenant's size.
    var scopeExpansion: [String: Bool] {
        didSet { defaults.set(scopeExpansion, forKey: Self.scopeExpansionKey) }
    }

    /// Rarely used groups the user opened; collapsed is the default, so only the open ones are stored.
    var expandedRarelyUsed: [TenantKey: Set<PanelTab>] {
        didSet {
            if let data = try? JSONEncoder().encode(expandedRarelyUsed) {
                defaults.set(data, forKey: Self.expandedRarelyUsedKey)
            }
        }
    }

    var collapsedActive: Bool {
        didSet { defaults.set(collapsedActive, forKey: Self.collapsedActiveKey) }
    }

    /// Whether the sidebar's PROFILES and TENANTS sections are collapsed; both start expanded.
    var sidebarProfilesCollapsed: Bool {
        didSet { defaults.set(sidebarProfilesCollapsed, forKey: Self.sidebarProfilesCollapsedKey) }
    }
    var sidebarTenantsCollapsed: Bool {
        didSet { defaults.set(sidebarTenantsCollapsed, forKey: Self.sidebarTenantsCollapsedKey) }
    }

    /// Approval requests already notified about, as JSON, so a relaunch does not re-notify.
    var seenApprovals: Set<ApprovalKey> {
        didSet {
            guard seenApprovals != oldValue, let data = try? JSONEncoder().encode(seenApprovals) else { return }
            defaults.set(data, forKey: Self.seenApprovalsKey)
        }
    }

    /// The bare request ids older versions stored. Only read, to keep an upgrade from announcing
    /// the same requests again, and emptied once every list has been read.
    var seenApprovalIds: Set<String> {
        didSet { if seenApprovalIds.isEmpty { defaults.removeObject(forKey: Self.seenApprovalIdsKey) } }
    }

    /// The global shortcut, stored as JSON. Nil means no shortcut is registered.
    var hotKey: HotKeyBinding? {
        didSet {
            if let hotKey, let data = try? JSONEncoder().encode(hotKey) {
                defaults.set(data, forKey: Self.hotKeyKey)
            } else {
                defaults.removeObject(forKey: Self.hotKeyKey)
            }
        }
    }

    /// The profile the global shortcut runs. Without it the shortcut stays unregistered.
    var hotKeyProfileId: UUID? {
        didSet {
            if let hotKeyProfileId {
                defaults.set(hotKeyProfileId.uuidString, forKey: Self.hotKeyProfileKey)
            } else {
                defaults.removeObject(forKey: Self.hotKeyProfileKey)
            }
        }
    }

    static let defaultPanelWidth: Double = 630
    static let defaultPanelHeight: Double = 650
    static let minimumPanelHeight: Double = 420
    static let panelWidthRange: ClosedRange<Double> = 516...900
    static func clampedPanelWidth(_ width: Double) -> Double {
        min(max(width, panelWidthRange.lowerBound), panelWidthRange.upperBound)
    }

    /// The panel's width as the user last dragged it. Clamped on the way in and out, so a stale or
    /// hand-edited value cannot break the layout.
    var panelWidth: Double {
        didSet {
            let clamped = Self.clampedPanelWidth(panelWidth)
            if clamped != panelWidth { panelWidth = clamped }
            defaults.set(panelWidth, forKey: Self.panelWidthKey)
        }
    }

    /// Keep the requested height when the panel temporarily moves to a smaller screen.
    static func fittedPanelHeight(_ requested: Double, visibleHeight: Double) -> Double {
        min(max(requested, minimumPanelHeight), floor(visibleHeight * 0.85))
    }

    var panelHeight: Double {
        didSet {
            if panelHeight < Self.minimumPanelHeight { panelHeight = Self.minimumPanelHeight }
            defaults.set(panelHeight, forKey: Self.panelHeightKey)
        }
    }

    /// When the automatic update check last ran, so it can be throttled to once a day.
    /// Nil until the first check completes.
    var lastUpdateCheck: Date? {
        didSet {
            if let lastUpdateCheck {
                defaults.set(lastUpdateCheck, forKey: Self.lastUpdateCheckKey)
            } else {
                defaults.removeObject(forKey: Self.lastUpdateCheckKey)
            }
        }
    }

    /// The release tag the user dismissed in the panel; that version is never offered again.
    var dismissedUpdateVersion: String? {
        didSet {
            if let dismissedUpdateVersion {
                defaults.set(dismissedUpdateVersion, forKey: Self.dismissedUpdateVersionKey)
            } else {
                defaults.removeObject(forKey: Self.dismissedUpdateVersionKey)
            }
        }
    }

    /// Ids of the accounts for which the stale-token hint after an Azure or group activation was
    /// dismissed. Same key as the CLI's settings file, so the wording of the choice matches.
    var dismissedTokenHintAccounts: Set<String> {
        didSet {
            if dismissedTokenHintAccounts.isEmpty {
                defaults.removeObject(forKey: Self.dismissedTokenHintAccountsKey)
            } else {
                defaults.set(dismissedTokenHintAccounts.sorted(), forKey: Self.dismissedTokenHintAccountsKey)
            }
        }
    }

    /// When the organization's published profile document was last fetched, so the once-a-day
    /// throttle survives a relaunch. Nil until the first successful fetch.
    var managedProfilesFetchedAt: Date? {
        didSet {
            if let managedProfilesFetchedAt {
                defaults.set(managedProfilesFetchedAt, forKey: Self.managedProfilesFetchedAtKey)
            } else {
                defaults.removeObject(forKey: Self.managedProfilesFetchedAtKey)
            }
        }
    }

    /// Alerts say only that something happened, with no role, tenant, account or package names
    /// and no quick actions. On for a fresh installation; an upgrade keeps detailed alerts until
    /// the user changes it.
    var hideNotificationDetails: Bool {
        didSet { defaults.set(hideNotificationDetails, forKey: Self.hideNotificationDetailsKey) }
    }

    /// Settings → General → Theme, for this Mac only: not in exports, kept by Clear cache and import.
    var theme: ElevateTheme {
        didSet { defaults.set(theme.rawValue, forKey: Self.themeKey) }
    }

    /// Neumorphism's own Appearance choice, kept while another theme is in use.
    var neumorphismAppearance: ThemeAppearance {
        didSet { defaults.set(neumorphismAppearance.rawValue, forKey: Self.neumorphismAppearanceKey) }
    }

    var themePolicy: ThemePolicy {
        ThemePolicy(theme: theme, neumorphismAppearance: neumorphismAppearance)
    }

    init(defaults: UserDefaults = .standard, managed: ManagedConfiguration? = nil) {
        self.defaults = defaults
        self.managed = managed ?? ManagedConfiguration.load(from: ManagedPreferences(defaults: defaults))
        var stored = defaults.string(forKey: Self.clientIdKey) ?? ""
        if stored.isEmpty, !defaults.bool(forKey: Self.legacyImportBlockedKey) {
            for legacyId in Self.legacyBundleIds {
                if let legacy = UserDefaults(suiteName: legacyId)?.string(forKey: Self.clientIdKey), !legacy.isEmpty {
                    stored = legacy
                    defaults.set(legacy, forKey: Self.clientIdKey)
                    break
                }
            }
        }
        // Any earlier setting (a migrated legacy client id included) means the app ran before.
        let upgrading = defaults.object(forKey: Self.clientIdKey) != nil || defaults.object(forKey: Self.panelTabKey) != nil
        storedClientId = stored
        customClientId = defaults.string(forKey: Self.customClientIdKey) ?? ""
        pinnedClientId = defaults.string(forKey: Self.pinnedClientIdKey) ?? ""
        panelTab = PanelTab(rawValue: defaults.string(forKey: Self.panelTabKey) ?? "") ?? .all
        panelTenant = (defaults.data(forKey: Self.panelTenantKey)).flatMap { try? JSONDecoder().decode(TenantKey.self, from: $0) }
        collapsedCategories = defaults.data(forKey: Self.collapsedCategoriesKey)
            .flatMap { try? JSONDecoder().decode([TenantKey: Set<PanelTab>].self, from: $0) } ?? [:]
        expandedRarelyUsed = defaults.data(forKey: Self.expandedRarelyUsedKey)
            .flatMap { try? JSONDecoder().decode([TenantKey: Set<PanelTab>].self, from: $0) } ?? [:]
        tenantTabs = defaults.data(forKey: Self.tenantTabsKey)
            .flatMap { try? JSONDecoder().decode([TenantKey: PanelTab].self, from: $0) } ?? [:]
        scopeExpansion = defaults.dictionary(forKey: Self.scopeExpansionKey) as? [String: Bool] ?? [:]
        collapsedActive = defaults.bool(forKey: Self.collapsedActiveKey)
        sidebarProfilesCollapsed = defaults.bool(forKey: Self.sidebarProfilesCollapsedKey)
        sidebarTenantsCollapsed = defaults.bool(forKey: Self.sidebarTenantsCollapsedKey)
        // Older versions kept the last decision's reason to prefill the next one.
        defaults.removeObject(forKey: "lastApprovalJustification")
        seenApprovals = defaults.data(forKey: Self.seenApprovalsKey).flatMap { try? JSONDecoder().decode(Set<ApprovalKey>.self, from: $0) } ?? []
        seenApprovalIds = (defaults.data(forKey: Self.seenApprovalIdsKey)).flatMap { try? JSONDecoder().decode(Set<String>.self, from: $0) } ?? []
        hotKey = (defaults.data(forKey: Self.hotKeyKey)).flatMap { try? JSONDecoder().decode(HotKeyBinding.self, from: $0) }
        hotKeyProfileId = (defaults.string(forKey: Self.hotKeyProfileKey)).flatMap(UUID.init(uuidString:))
        lastUpdateCheck = defaults.object(forKey: Self.lastUpdateCheckKey) as? Date
        panelWidth = Self.clampedPanelWidth(defaults.object(forKey: Self.panelWidthKey) as? Double ?? Self.defaultPanelWidth)
        panelHeight = max(Self.minimumPanelHeight, defaults.object(forKey: Self.panelHeightKey) as? Double ?? Self.defaultPanelHeight)
        dismissedUpdateVersion = defaults.string(forKey: Self.dismissedUpdateVersionKey)
        dismissedTokenHintAccounts = Set(defaults.stringArray(forKey: Self.dismissedTokenHintAccountsKey) ?? [])
        managedProfilesFetchedAt = defaults.object(forKey: Self.managedProfilesFetchedAtKey) as? Date
        hideNotificationDetails = defaults.object(forKey: Self.hideNotificationDetailsKey) as? Bool ?? !upgrading
        // Read only: an unknown value means Follow system, and stays stored until the user picks again.
        theme = defaults.string(forKey: Self.themeKey).flatMap(ElevateTheme.init(rawValue:)) ?? .system
        neumorphismAppearance = defaults.string(forKey: Self.neumorphismAppearanceKey).flatMap(ThemeAppearance.init(rawValue:)) ?? .system
        // Stored at once, so configuring the app later cannot turn a fresh install into an "upgrade".
        defaults.set(hideNotificationDetails, forKey: Self.hideNotificationDetailsKey)
    }

    var isConfigured: Bool { Self.isValidClientId(clientId) }

    /// Removes every key Elevate wrote and blocks the legacy import. Values an organization forces
    /// are not the user's and stay. Returns the keys still present.
    func removeOwnedKeys() -> [String] {
        for key in Self.ownedKeys { defaults.removeObject(forKey: key) }
        defaults.set(true, forKey: Self.legacyImportBlockedKey)
        return remainingOwnedKeys
    }

    var remainingOwnedKeys: [String] {
        Self.ownedKeys.filter { defaults.object(forKey: $0) != nil && !defaults.objectIsForced(forKey: $0) }
    }

    /// Keeps the panel at its current size for the rest of this session without storing it, so the
    /// next launch opens at the default size.
    func keepPanelSizeForThisSession(width: Double, height: Double) {
        panelWidth = width
        panelHeight = height
        defaults.removeObject(forKey: Self.panelWidthKey)
        defaults.removeObject(forKey: Self.panelHeightKey)
    }

    /// True when the client id in effect is the project-provided shared Elevate app registration,
    /// regardless of case or surrounding whitespace.
    var usesSharedClientId: Bool {
        clientId.trimmingCharacters(in: .whitespacesAndNewlines).caseInsensitiveCompare(Self.sharedClientId) == .orderedSame
    }

    /// What a client-id field keeps from pasted text: the one GUID in it when the text is not a GUID
    /// by itself, as when a row of the Entra overview ("Application (client) ID : …") is copied.
    static func pastedClientId(_ text: String) -> String {
        guard !isValidClientId(text) else { return text }
        let guids = text.matches(of: /[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}/)
        return guids.count == 1 ? String(guids[0].output) : text
    }

    static func isValidClientId(_ value: String) -> Bool {
        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
        return UUID(uuidString: trimmed) != nil && trimmed != "00000000-0000-0000-0000-000000000000"
    }
}
