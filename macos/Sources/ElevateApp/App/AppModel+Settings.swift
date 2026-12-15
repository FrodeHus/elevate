import Foundation
import ElevateCore

/// The pages of Settings, in sidebar order.
enum SettingsSection: String, CaseIterable, Identifiable {
    case general = "General"
    case accounts = "Accounts"
    case registration = "App registration"
    case shortcut = "Shortcut"
    case organization = "Organization"
    case about = "About & support"

    var id: String { rawValue }

    var symbol: String {
        switch self {
        case .general: "slider.horizontal.3"
        case .accounts: "person.2"
        case .registration: "square.grid.2x2"
        case .shortcut: "keyboard"
        case .organization: "building.2"
        case .about: "info.circle"
        }
    }
}

@MainActor
extension AppModel {
    /// Organization is listed only while a policy is in effect.
    var settingsSections: [SettingsSection] {
        SettingsSection.allCases.filter { $0 != .organization || !managed.isEmpty }
    }

    func openSettings(_ section: SettingsSection) {
        settingsSection = section
        settingsDiscover = nil
        discoveryReturnsToCaller = false
        reviewingSharedApp = false
        showingSettings = true
    }

    func closeSettings() {
        showingSettings = false
        settingsDiscover = nil
        discoveryReturnsToCaller = false
        reviewingSharedApp = false
    }

    var settingsTitle: String {
        settingsDiscover != nil ? "Discover tenants" : reviewingSharedApp ? SharedAppConsent.title : settingsSection.rawValue
    }

    /// Settings → Accounts → Discover tenants for one account, from anywhere in the panel. Opened
    /// from outside Settings, backing out returns to that caller rather than to the account list.
    func openDiscovery(for identityId: String) {
        let fromOutside = !showingSettings
        openSettings(.accounts)
        settingsDiscover = identityId
        discoveryReturnsToCaller = fromOutside
    }

    /// One Back step out of discovery.
    func closeDiscovery() {
        if discoveryReturnsToCaller { closeSettings() } else { settingsDiscover = nil }
    }

    // MARK: Accounts

    /// Every account with the tenants `query` matches. An account that matches by name, sign-in
    /// name or id keeps all its tenants; otherwise only its matching tenants are listed, under it.
    func settingsAccounts(matching query: String) -> [(identity: Identity, tenants: [TenantContext])] {
        let q = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return identities.compactMap { identity in
            let all = tenants(for: identity.id)
            if q.isEmpty || [identity.upn, identity.displayName, identity.id].contains(where: { $0.lowercased().contains(q) }) {
                return (identity, all)
            }
            let matches = all.filter { $0.displayName.lowercased().contains(q) || $0.tenantId.lowercased().contains(q) }
            return matches.isEmpty ? nil : (identity, matches)
        }
    }

    /// Whether any of the account's tenants is being read right now.
    func isAccountLoading(_ identityId: String) -> Bool { busy.contains { $0.identityId == identityId } }

    /// What Elevate itself holds for the tenants `match` picks, for a removal confirmation:
    /// "2 configured roles and 1 profile entry", or nil when there is nothing but the tenant.
    func localEntries(where match: (TenantKey) -> Bool) -> String? {
        let roles = state.manualRoles.count { match($0.tenantKey) }
        let entries = state.profiles.reduce(0) { $0 + $1.entries.count { match($0.roleKey.tenantKey) } }
        let parts = [roles > 0 ? Plural.count(roles, "configured role") : nil,
                     entries > 0 ? "\(entries) profile entr\(entries == 1 ? "y" : "ies")" : nil].compactMap { $0 }
        return parts.isEmpty ? nil : parts.joined(separator: " and ")
    }

    // MARK: Default registration

    /// The accounts a change of the default registration signs out: those that follow it. Accounts
    /// with a registration of their own and tool sign-ins (Azure CLI, Azure PowerShell) are not here.
    var defaultRegistrationAccounts: [Identity] { state.identities.filter { $0.signInMethod == .ownApp } }

    /// Applies a reviewed change of the default registration. `reviewed` is the ids of the accounts
    /// the user was shown; false, with nothing changed, when that list no longer holds, so the
    /// caller shows the new one and asks again. Throws for a managed, malformed or unchanged id.
    func changeDefaultRegistration(to raw: String, reviewed: [String]) throws -> Bool {
        let id = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard AppSettings.isValidClientId(id) else {
            throw PIMError.unexpected(status: 0, body: "Enter the application (client) ID as a GUID")
        }
        guard SignInMethod.normalizedClientId(id) != SignInMethod.normalizedClientId(settings.clientId) else {
            throw PIMError.unexpected(status: 0, body: "That is already the default registration")
        }
        guard defaultRegistrationAccounts.map(\.id) == reviewed else { return false }
        try applyClientId(id)
        return true
    }

    // MARK: Discovery

    static let offlineDiscoveryMessage = "You are offline. Connect to the internet and try again."

    /// Tracks the chosen tenants for one account, reading its memberships again first: a tenant
    /// the account has left, or one policy no longer permits, fails on its own while the rest are
    /// tracked. Returns why each failed tenant failed, by tenant id; empty when all went through.
    func trackDiscovered(identityId: String, tenantIds: Set<String>) async -> [String: String] {
        func all(_ message: String) -> [String: String] { Dictionary(uniqueKeysWithValues: tenantIds.map { ($0, message) }) }
        guard isOnline else { return all(Self.offlineDiscoveryMessage) }
        let current: [DiscoveredTenant]
        do {
            current = try await discoverTenants(identityId: identityId)
        } catch {
            return all((error as? PIMError)?.userMessage ?? error.localizedDescription)
        }
        var failures: [String: String] = [:]
        var allowed: [DiscoveredTenant] = []
        for id in tenantIds where tenant(TenantKey(identityId: identityId, tenantId: id)) == nil {
            if !isTenantAllowed(id) {
                failures[id] = "Not permitted by your organization"
            } else if let found = current.first(where: { $0.tenantId == id }) {
                allowed.append(found)
            } else {
                failures[id] = "This account is no longer a member of this tenant"
            }
        }
        await trackTenants(identityId: identityId, tenants: allowed)
        return failures
    }
}
