import Foundation

/// Export builder, import planner and merge: pure functions over `AppState`, so the app only reads
/// files, shows the plan and writes the result.
public enum ConfigurationTransfer {
    // MARK: Ids

    /// The bare GUID the file carries for an ARM role definition id, or nil when there is none (a
    /// manual role saved by name: the format cannot carry it).
    static func wireRoleDefinitionId(_ id: String) -> String? {
        let last = (id.split(separator: "/").last.map(String.init) ?? id).lowercased()
        return ConfigurationText.isGUID(last) ? last : nil
    }

    /// The ARM id the Azure provider keys a role by: the subscription's copy of the definition, or
    /// the tenant-level one above subscriptions.
    static func armRoleDefinitionId(_ guid: String, scope: String) -> String {
        let segments = scope.split(separator: "/")
        let prefix = segments.first?.lowercased() == "subscriptions" && segments.count >= 2 ? "/subscriptions/\(segments[1])" : ""
        return "\(prefix)/providers/Microsoft.Authorization/roleDefinitions/\(guid)"
    }

    /// A scope as the file carries it, or nil when one of its ids is not a GUID.
    public static func wireScope(_ scope: RoleScope) -> RoleScope? {
        func guid(_ s: String) -> String? { ConfigurationText.isGUID(s.lowercased()) ? s.lowercased() : nil }
        switch scope {
        case .entraDirectory(let def, let dir):
            guard let def = guid(def), ConfigurationText.isDirectoryScope(dir) else { return nil }
            return .entraDirectory(roleDefinitionId: def, directoryScopeId: dir)
        case .azureResource(let path, let def):
            guard let def = wireRoleDefinitionId(def), ConfigurationText.isAzureScope(path) else { return nil }
            return .azureResource(scope: path, roleDefinitionId: def)
        case .group(let gid, let access):
            return guid(gid).map { .group(groupId: $0, accessId: access) }
        case .appRole(let sp, let role):
            guard let sp = guid(sp), let role = guid(role) else { return nil }
            return .appRole(servicePrincipalId: sp, appRoleId: role)
        }
    }

    /// The scope as the providers key it locally.
    static func localScope(_ scope: RoleScope) -> RoleScope {
        guard case .azureResource(let path, let def) = scope else { return scope }
        return .azureResource(scope: path, roleDefinitionId: armRoleDefinitionId(def, scope: path))
    }

    /// Two keys are the same role when the providers would treat them so: ARM and Graph ids compare
    /// case-insensitively, and an Azure definition by its GUID.
    static func canonical(_ key: RoleKey) -> String {
        let scope: String = switch key.scope {
        case .entraDirectory(let def, let dir): "e|\(def)|\(dir)"
        case .azureResource(let path, let def): "a|\(path)|\(wireRoleDefinitionId(def) ?? def)"
        case .group(let gid, let access): "g|\(gid)|\(access.rawValue)"
        case .appRole(let sp, let role): "r|\(sp)|\(role)"
        }
        return "\(key.identityId)|\(key.tenantId)|\(scope)".lowercased()
    }

    // MARK: Export

    /// What Export would write, as the page lists it.
    public struct ExportSummary: Equatable, Sendable {
        public var accounts = 0, trackedTenants = 0, personalProfiles = 0, favorites = 0, manualRoles = 0
        /// Profiles and manual roles the format cannot carry (a role saved by name, an id that is
        /// not a GUID, a reference to an untracked tenant); left out whole, never in part.
        public var skippedProfiles = 0, skippedManualRoles = 0, skippedAccounts = 0
        public init() {}

        public var lines: [(symbol: String, text: String)] {
            func count(_ n: Int, _ noun: String) -> String? { n == 0 ? nil : "\(n) \(noun)\(n == 1 ? "" : "s")" }
            func pair(_ a: String?, _ b: String?) -> String? {
                let parts = [a, b].compactMap { $0 }
                return parts.isEmpty ? nil : parts.joined(separator: " and ")
            }
            return [("person", pair(count(accounts, "account"), count(trackedTenants, "tracked tenant"))),
                    ("star", pair(count(personalProfiles, "personal profile"), count(favorites, "favorite"))),
                    ("slider.horizontal.3", "Manual roles, app IDs and notification privacy")]
                .compactMap { symbol, text in text.map { (symbol, $0) } }
        }

        /// What was left out because the format cannot carry it, or nil.
        public var skippedNote: String? {
            let skipped = skippedAccounts + skippedProfiles + skippedManualRoles
            guard skipped > 0 else { return nil }
            return "\(skipped) item\(skipped == 1 ? "" : "s") can't be exported, such as Azure roles saved by name, and will be left out."
        }
    }

    /// The file for `state`. Only the contract's allowlist: no tokens, justifications, durations,
    /// usage, history, package records, caches or managed values.
    public static func export(state: AppState, hideNotificationDetails: Bool?, personalClientId: String?,
                              platform: ConfigurationFile.Platform = .macOS, now: Date = .now) -> (file: ConfigurationFile, summary: ExportSummary) {
        var file = ConfigurationFile(exportedAt: now, platform: platform)
        var summary = ExportSummary()
        for identity in state.identities {
            let method: ConfigurationFile.Method? = switch identity.signInMethod {
            case .ownApp: .ownApp
            case .azureCLI: .azureCLI
            case .azurePowerShell: .azurePowerShell
            case .pinnedApp(let id): ConfigurationText.isGUID(id.lowercased()) ? .pinnedApp(clientId: id.lowercased()) : nil
            case .custom(let id): ConfigurationText.isGUID(id.lowercased()) ? .custom(clientId: id.lowercased()) : nil
            }
            // An account still waiting for Set up has no method to propose.
            let proposed = identity.state == .setupRequired ? .ownApp : method
            guard let proposed, ConfigurationText.isValid(identity.id, max: 256), ConfigurationText.isGUID(identity.homeTenantId.lowercased()),
                  ConfigurationText.isValid(identity.upn, max: 512) else { summary.skippedAccounts += 1; continue }
            file.accounts.append(.init(homeAccountId: identity.id, homeTenantId: identity.homeTenantId.lowercased(), upn: identity.upn, method: proposed))
        }
        let accounts = Set(file.accounts.map(\.homeAccountId))
        // Exported tenant pairs, in the file's spelling.
        var pairs: [TenantKey: TenantKey] = [:]
        for tenant in state.tenants where accounts.contains(tenant.identityId) && ConfigurationText.isGUID(tenant.tenantId.lowercased()) {
            let wire = TenantKey(identityId: tenant.identityId, tenantId: tenant.tenantId.lowercased())
            guard !pairs.values.contains(wire) else { continue }
            pairs[tenant.id] = wire
            let name = ConfigurationText.isValid(tenant.displayName, max: 256) ? tenant.displayName : wire.tenantId
            file.tenants.append(.init(account: wire.identityId, tenantId: wire.tenantId, displayName: name, discoveryMode: tenant.discoveryMode))
        }
        func ref(_ key: RoleKey) -> ConfigurationRoleRef? {
            guard let pair = pairs[key.tenantKey], let scope = wireScope(key.scope) else { return nil }
            return ConfigurationRoleRef(account: pair.identityId, tenantId: pair.tenantId, scope: scope)
        }
        var manualKeys = Set<ConfigurationRoleRef>()
        for role in state.manualRoles {
            guard let key = ref(RoleKey(identityId: role.tenantKey.identityId, tenantId: role.tenantKey.tenantId, scope: role.scope)),
                  ConfigurationText.isValid(role.displayName, max: 256), manualKeys.insert(key).inserted
            else { summary.skippedManualRoles += 1; continue }
            file.manualRoles.append(.init(key: key, displayName: role.displayName))
        }
        var names = Set<String>()
        for profile in state.profiles where profile.source == .user {
            let entries = profile.entries.compactMap { ref($0.roleKey) }
            guard !entries.isEmpty, entries.count == profile.entries.count, Set(entries).count == entries.count,
                  ConfigurationText.isValid(profile.name, max: 256), names.insert(ConfigurationText.profileNameKey(profile.name)).inserted
            else { summary.skippedProfiles += 1; continue }
            file.profiles.append(.init(id: profile.id.uuidString.lowercased(), name: profile.name, pinned: profile.pinned, entries: entries))
        }
        let personal = personalClientId.map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
        file.preferences = .init(hideNotificationDetails: hideNotificationDetails,
                                 personalClientId: personal.flatMap { ConfigurationText.isGUID($0) ? $0 : nil })
        summary.accounts = file.accounts.count
        summary.trackedTenants = file.tenants.count
        summary.manualRoles = file.manualRoles.count
        summary.favorites = file.profiles.count(where: \.isFavorite)
        summary.personalProfiles = file.profiles.count - summary.favorites
        return (file, summary)
    }

    // MARK: Import plan

    /// What the destination knows besides its state: policy and the device's own values.
    public struct Destination: Equatable, Sendable {
        public var state: AppState
        /// The organization's published profiles: their names are reserved and they never change.
        public var managedProfiles: [ActivationProfile] = []
        /// Nil when every method is allowed.
        public var allowedMethods: Set<SignInMethodKind>?
        /// Nil when every tenant is allowed.
        public var allowedTenantIds: Set<String>?
        public var clientIdManaged = false
        /// The registration this device signs `ownApp` accounts in with, if any.
        public var defaultClientId: String?
        public var hideNotificationDetails = true
        public var pinLimit = ProfilePins.limit

        public init(state: AppState, managedProfiles: [ActivationProfile] = [], allowedMethods: Set<SignInMethodKind>? = nil,
                    allowedTenantIds: Set<String>? = nil, clientIdManaged: Bool = false, defaultClientId: String? = nil,
                    hideNotificationDetails: Bool = true, pinLimit: Int = ProfilePins.limit) {
            self.state = state
            self.managedProfiles = managedProfiles
            self.allowedMethods = allowedMethods
            self.allowedTenantIds = allowedTenantIds
            self.clientIdManaged = clientIdManaged
            self.defaultClientId = defaultClientId
            self.hideNotificationDetails = hideNotificationDetails
            self.pinLimit = pinLimit
        }

        func allows(_ kind: SignInMethodKind) -> Bool { allowedMethods?.contains(kind) ?? true }
        func allowsTenant(_ id: String) -> Bool { ManagedPolicy.isTenantAllowed(id, allowedIds: allowedTenantIds) }
    }

    public enum Outcome: String, Equatable, Sendable { case new, same, review, blocked }

    /// A registration the user must look at: a pinned or custom client id, or an `ownApp` account
    /// whose file proposes a personal default other than this device's.
    public struct Registration: Equatable, Sendable {
        public var clientId: String
        /// `.ownApp` here means the file's personal default, proposed for this account.
        public var method: ConfigurationFile.Method
        /// Why the proposed id cannot be kept here, or nil when it can.
        public var keepRefusal: String?
        /// The device's own default, shown alongside a proposed personal default.
        public var deviceDefault: String?
    }

    public struct AccountItem: Equatable, Sendable {
        public var file: ConfigurationFile.Account
        public var outcome: Outcome
        public var reason: String?
        public var registration: Registration?
    }

    public struct TenantItem: Equatable, Sendable {
        public var file: ConfigurationFile.Tenant
        public var outcome: Outcome
        public var reason: String?
    }

    public struct ManualRoleItem: Equatable, Sendable {
        public var file: ConfigurationFile.ManualRole
        public var outcome: Outcome
        public var reason: String?
    }

    /// A file profile that meets one of this device's by id or by name.
    public struct Conflict: Equatable, Sendable {
        public var localId: UUID
        public var localName: String
        public var localEntries: [RoleKey]
        /// False for a published name, or when the id and the name point at two different profiles.
        public var canReplace: Bool
        public var why: String
        public var suggestedName: String
    }

    public struct ProfileItem: Equatable, Sendable {
        public var file: ConfigurationFile.Profile
        public var outcome: Outcome
        public var reason: String?
        public var conflict: Conflict?
        /// The entries as this device would key them.
        public var entries: [RoleKey]
    }

    public struct Plan: Equatable, Sendable {
        public var accounts: [AccountItem] = []
        public var tenants: [TenantItem] = []
        public var manualRoles: [ManualRoleItem] = []
        public var profiles: [ProfileItem] = []
        /// How many more profiles may be pinned before the limit.
        public var pinCapacity = 0
        /// The device's and the file's notification privacy, when they differ.
        public var privacy: (device: Bool, file: Bool)?
        public var personalClientId: String?

        public static func == (a: Plan, b: Plan) -> Bool {
            a.accounts == b.accounts && a.tenants == b.tenants && a.manualRoles == b.manualRoles && a.profiles == b.profiles
                && a.pinCapacity == b.pinCapacity && a.privacy?.device == b.privacy?.device && a.privacy?.file == b.privacy?.file
                && a.personalClientId == b.personalClientId
        }

        public var registrations: [AccountItem] { accounts.filter { $0.registration != nil } }
        public var conflicts: [ProfileItem] { profiles.filter { $0.conflict != nil } }
        /// Accounts that will be stored disconnected.
        public var newAccounts: [AccountItem] { accounts.filter { $0.outcome == .new || $0.outcome == .review } }
        public var hasChanges: Bool {
            accounts.contains { $0.outcome == .new || $0.outcome == .review } || tenants.contains { $0.outcome == .new }
                || manualRoles.contains { $0.outcome == .new } || profiles.contains { $0.outcome == .new || $0.outcome == .review }
                || privacy != nil
        }

        /// Imported profiles that would take a pin under `decisions`, in file order.
        public func pinCandidates(_ decisions: Decisions) -> [String] {
            profiles.filter { item in
                guard item.file.pinned else { return false }
                if item.outcome == .new { return true }
                if case .saveAs? = decisions.profiles[item.file.id] { return true }
                return false
            }.map(\.file.id)
        }

        public func pinOverflow(_ decisions: Decisions) -> Bool { pinCandidates(decisions).count > pinCapacity }
    }

    public struct Decisions: Equatable, Sendable {
        public enum ProfileChoice: Equatable, Sendable { case keep, saveAs(String), replace }
        public enum RegistrationChoice: Equatable, Sendable { case later, keep, deviceDefault }
        public var profiles: [String: ProfileChoice] = [:]
        public var registrations: [String: RegistrationChoice] = [:]
        /// Pin candidates chosen to keep their pin when they exceed the limit; nil takes the first ones.
        public var pins: Set<String>?
        /// Explicit opt-in to take the file's notification privacy.
        public var adoptPrivacy = false
        public init() {}
    }

    /// Compares `file` with `destination`. Reads nothing else and changes nothing.
    public static func plan(_ file: ConfigurationFile, into destination: Destination) -> Plan {
        let state = destination.state
        var plan = Plan()
        var blockedAccounts = Set<String>()
        for account in file.accounts {
            if let local = state.identities.first(where: { $0.id == account.homeAccountId }) {
                if local.homeTenantId.lowercased() == account.homeTenantId {
                    plan.accounts.append(.init(file: account, outcome: .same))
                } else {
                    blockedAccounts.insert(account.homeAccountId)
                    plan.accounts.append(.init(file: account, outcome: .blocked, reason: "This account's home tenant differs from the one on this device."))
                }
                continue
            }
            var item = AccountItem(file: account, outcome: .new)
            switch account.method {
            case .pinnedApp(let id), .custom(let id):
                let kind: SignInMethodKind = if case .custom = account.method { .custom } else { .ownApp }
                let refusal = !destination.allows(kind) ? "Your organization doesn't allow this sign-in method."
                    : (kind == .ownApp && destination.clientIdManaged) ? "Your organization manages the app registration on this device." : nil
                item.registration = Registration(clientId: id, method: account.method, keepRefusal: refusal)
                item.outcome = .review
            case .ownApp:
                if let proposed = file.preferences.personalClientId,
                   proposed != destination.defaultClientId?.lowercased() {
                    let refusal = !destination.allows(.ownApp) ? "Your organization doesn't allow this sign-in method."
                        : destination.clientIdManaged ? "Your organization manages the app registration on this device." : nil
                    item.registration = Registration(clientId: proposed, method: .ownApp, keepRefusal: refusal,
                                                     deviceDefault: destination.defaultClientId)
                    item.outcome = .review
                } else if !destination.allows(.ownApp) {
                    item.reason = "Your organization doesn't allow this sign-in method. Choose one after import."
                }
            case .azureCLI, .azurePowerShell:
                if !destination.allows(account.method == .azureCLI ? .azureCLI : .azurePowerShell) {
                    item.reason = "Your organization doesn't allow this sign-in method. Choose one after import."
                }
            }
            plan.accounts.append(item)
        }
        var blockedPairs = Set<TenantKey>()
        func localTenant(_ account: String, _ tenantId: String) -> TenantContext? {
            state.tenants.first { $0.identityId == account && $0.tenantId.lowercased() == tenantId }
        }
        for tenant in file.tenants {
            let pair = TenantKey(identityId: tenant.account, tenantId: tenant.tenantId)
            if blockedAccounts.contains(tenant.account) {
                blockedPairs.insert(pair)
                plan.tenants.append(.init(file: tenant, outcome: .blocked, reason: "Its account can't be imported."))
            } else if !destination.allowsTenant(tenant.tenantId) {
                blockedPairs.insert(pair)
                plan.tenants.append(.init(file: tenant, outcome: .blocked, reason: "Your organization doesn't allow this tenant."))
            } else {
                plan.tenants.append(.init(file: tenant, outcome: localTenant(tenant.account, tenant.tenantId) != nil ? .same : .new))
            }
        }
        func localKey(_ ref: ConfigurationRoleRef) -> RoleKey {
            RoleKey(identityId: ref.account, tenantId: localTenant(ref.account, ref.tenantId)?.tenantId ?? ref.tenantId, scope: localScope(ref.scope))
        }
        let localManual = Set(state.manualRoles.map { canonical(RoleKey(identityId: $0.tenantKey.identityId, tenantId: $0.tenantKey.tenantId, scope: $0.scope)) })
        for role in file.manualRoles {
            if blockedPairs.contains(TenantKey(identityId: role.key.account, tenantId: role.key.tenantId)) {
                plan.manualRoles.append(.init(file: role, outcome: .blocked, reason: "Its tenant can't be imported."))
            } else {
                plan.manualRoles.append(.init(file: role, outcome: localManual.contains(canonical(localKey(role.key))) ? .same : .new))
            }
        }
        let personal = state.profiles.filter { $0.source == .user }
        var takenNames = Set((personal + destination.managedProfiles).map { ConfigurationText.profileNameKey($0.name) })
        takenNames.formUnion(file.profiles.map { ConfigurationText.profileNameKey($0.name) })
        func entrySet(_ keys: [RoleKey]) -> Set<String> { Set(keys.map(canonical)) }
        for profile in file.profiles {
            let entries = profile.entries.map(localKey)
            var item = ProfileItem(file: profile, outcome: .new, entries: entries)
            let nameKey = ConfigurationText.profileNameKey(profile.name)
            let mine = entrySet(entries)
            if profile.entries.contains(where: { blockedPairs.contains(TenantKey(identityId: $0.account, tenantId: $0.tenantId)) }) {
                item.outcome = .blocked
                item.reason = "Uses an account or tenant that can't be imported, so the whole profile is left out."
                plan.profiles.append(item)
                continue
            }
            let suggested = uniqueName(profile.name, taken: &takenNames)
            func conflict(_ local: ActivationProfile, canReplace: Bool, why: String) -> Conflict {
                Conflict(localId: local.id, localName: local.name, localEntries: local.entries.map(\.roleKey), canReplace: canReplace,
                         why: why, suggestedName: suggested)
            }
            let id = UUID(uuidString: profile.id)
            // A copy saved by an earlier import of this file.
            let priorCopy = personal.contains { entrySet($0.entries.map(\.roleKey)) == mine
                && ConfigurationText.profileNameKey($0.name).hasPrefix(nameKey + " (imported") }
            if let managed = destination.managedProfiles.first(where: { $0.id == id || ConfigurationText.profileNameKey($0.name) == nameKey }) {
                item.outcome = .review
                item.conflict = conflict(managed, canReplace: false, why: "Your organization publishes a profile with this name.")
            } else if priorCopy {
                item.outcome = .same
            } else if let byId = personal.first(where: { $0.id == id }) {
                let byName = personal.first { ConfigurationText.profileNameKey($0.name) == nameKey }
                if entrySet(byId.entries.map(\.roleKey)) == mine, ConfigurationText.profileNameKey(byId.name) == nameKey {
                    item.outcome = .same
                } else if let byName, byName.id != byId.id {
                    item.outcome = .review
                    item.conflict = conflict(byId, canReplace: false, why: "Its ID and its name match two different profiles on this device.")
                } else {
                    item.outcome = .review
                    item.conflict = conflict(byId, canReplace: true, why: describe(byId.entries.map(\.roleKey), entries, sameName: byName != nil))
                }
            } else if let byName = personal.first(where: { ConfigurationText.profileNameKey($0.name) == nameKey }) {
                if entrySet(byName.entries.map(\.roleKey)) == mine {
                    item.outcome = .same
                } else {
                    item.outcome = .review
                    item.conflict = conflict(byName, canReplace: true, why: describe(byName.entries.map(\.roleKey), entries, sameName: true))
                }
            }
            plan.profiles.append(item)
        }
        plan.pinCapacity = max(0, destination.pinLimit - personal.count(where: \.pinned))
        if let fileValue = file.preferences.hideNotificationDetails, fileValue != destination.hideNotificationDetails {
            plan.privacy = (destination.hideNotificationDetails, fileValue)
        }
        plan.personalClientId = file.preferences.personalClientId
        return plan
    }

    /// One line on what differs between two profiles that share a name or an id.
    static func describe(_ local: [RoleKey], _ file: [RoleKey], sameName: Bool) -> String {
        let a = Set(local.map(canonical)), b = Set(file.map(canonical))
        let lead = sameName ? "Same name" : "Same profile ID"
        if a.count != b.count { return "\(lead), different number of roles." }
        let kinds = Set(local.filter { !b.contains(canonical($0)) }.map(\.scope.kind))
        if kinds == [.azureResource] { return "\(lead), different Azure scope." }
        return "\(lead), different roles."
    }

    /// "Name (imported)", then "Name (imported 2)" and so on, until no profile has it.
    static func uniqueName(_ name: String, taken: inout Set<String>) -> String {
        var candidate = "\(name) (imported)"
        var n = 2
        while taken.contains(ConfigurationText.profileNameKey(candidate)) {
            candidate = "\(name) (imported \(n))"
            n += 1
        }
        taken.insert(ConfigurationText.profileNameKey(candidate))
        return candidate
    }

    /// Why a "Save as" name cannot be used, or nil when it can.
    public static func saveAsRefusal(_ name: String, plan: Plan, destination: Destination, decisions: Decisions, for fileId: String) -> String? {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return "Enter a name for the profile." }
        guard ConfigurationText.isValid(trimmed, max: 256) else { return "Use a shorter name without special characters." }
        let key = ConfigurationText.profileNameKey(trimmed)
        let local = destination.state.profiles.filter { $0.source == .user } + destination.managedProfiles
        let incoming = plan.profiles.filter { $0.file.id != fileId && $0.outcome != .blocked }.compactMap { item -> String? in
            if case .saveAs(let other)? = decisions.profiles[item.file.id] { return other }
            return item.conflict == nil ? item.file.name : nil
        }
        guard !(local.map(\.name) + incoming).contains(where: { ConfigurationText.profileNameKey($0) == key }) else {
            return "A profile with this name already exists."
        }
        return nil
    }

    // MARK: Merge

    public struct Result: Equatable, Sendable {
        public var accountsAdded = 0, tenantsAdded = 0, manualRolesAdded = 0, profilesAdded = 0, favoritesAdded = 0
        public var kept = 0, replaced = 0, renamed = 0, blocked = 0, unresolved = 0
        public var privacyChanged = false

        public var added: Int { accountsAdded + tenantsAdded + manualRolesAdded + profilesAdded + favoritesAdded }

        /// The result page's summary, in plain counts.
        public var lines: [String] {
            func count(_ n: Int, _ noun: String) -> String? { n == 0 ? nil : "\(n) \(noun)\(n == 1 ? "" : "s")" }
            func list(_ parts: [String?]) -> String? {
                let p = parts.compactMap { $0 }
                guard let last = p.last else { return nil }
                return p.count == 1 ? last : p.dropLast().joined(separator: ", ") + " and " + last
            }
            var lines: [String] = []
            if let added = list([count(accountsAdded, "account"), count(tenantsAdded, "tracked tenant"), count(manualRolesAdded, "manual role"),
                                 count(profilesAdded, "personal profile"), count(favoritesAdded, "favorite")]) {
                lines.append("\(added) added.")
            }
            if replaced > 0 { lines.append("\(count(replaced, "profile")!) replaced.") }
            if renamed > 0 { lines.append("\(count(renamed, "profile")!) saved under a new name.") }
            if kept > 0 { lines.append("\(count(kept, "existing item")!) kept.") }
            if blocked > 0 { lines.append("\(count(blocked, "item")!) not imported.") }
            if privacyChanged { lines.append("Notification privacy changed.") }
            if lines.isEmpty { lines.append("No changes were needed.") }
            return lines
        }
    }

    /// `state` with the plan applied under `decisions`. Pure: the caller writes it once.
    public static func apply(_ plan: Plan, decisions: Decisions, to state: AppState) -> (state: AppState, result: Result) {
        var next = state
        var result = Result()
        for item in plan.accounts {
            switch item.outcome {
            case .same: result.kept += 1
            case .blocked: result.blocked += 1
            case .new, .review:
                let (method, accountState) = resolvedMethod(item, decisions.registrations[item.file.homeAccountId] ?? .later)
                if accountState == .setupRequired { result.unresolved += 1 }
                next.identities.append(Identity(id: item.file.homeAccountId, upn: item.file.upn, displayName: item.file.upn,
                                                homeTenantId: item.file.homeTenantId, signInMethod: method, state: accountState))
                result.accountsAdded += 1
            }
        }
        let homes = Dictionary(plan.accounts.map { ($0.file.homeAccountId, $0.file.homeTenantId) }, uniquingKeysWith: { a, _ in a })
        for item in plan.tenants {
            switch item.outcome {
            case .same: result.kept += 1
            case .blocked, .review: result.blocked += 1
            case .new:
                let t = item.file
                next.tenants.append(TenantContext(identityId: t.account, tenantId: t.tenantId, displayName: t.displayName,
                                                  source: homes[t.account] == t.tenantId ? .home : .manual, discoveryMode: t.discoveryMode))
                result.tenantsAdded += 1
            }
        }
        for item in plan.manualRoles {
            switch item.outcome {
            case .same: result.kept += 1
            case .blocked, .review: result.blocked += 1
            case .new:
                let key = item.file.key
                let tenantId = state.tenants.first { $0.identityId == key.account && $0.tenantId.lowercased() == key.tenantId }?.tenantId ?? key.tenantId
                next.manualRoles.append(ManualRole(tenantKey: TenantKey(identityId: key.account, tenantId: tenantId),
                                                   scope: localScope(key.scope), displayName: item.file.displayName))
                result.manualRolesAdded += 1
            }
        }
        let pinnable = Set(plan.pinCandidates(decisions).filter { decisions.pins?.contains($0) ?? true }.prefix(plan.pinCapacity))
        for item in plan.profiles {
            let entries = item.entries.map { ActivationProfile.Entry(roleKey: $0) }
            func add(id: UUID, name: String) -> Bool {
                let pinned = item.file.pinned && pinnable.contains(item.file.id)
                next.profiles.append(ActivationProfile(id: id, name: name, entries: entries, pinned: pinned))
                return pinned && entries.count == 1
            }
            switch item.outcome {
            case .same: result.kept += 1
            case .blocked: result.blocked += 1
            case .new:
                if add(id: UUID(uuidString: item.file.id) ?? UUID(), name: item.file.name) { result.favoritesAdded += 1 } else { result.profilesAdded += 1 }
            case .review:
                guard let conflict = item.conflict else { continue }
                switch decisions.profiles[item.file.id] ?? .keep {
                case .keep: result.kept += 1
                case .saveAs(let name):
                    // A renamed copy gets a fresh id, and is counted as renamed rather than added.
                    _ = add(id: UUID(), name: name.trimmingCharacters(in: .whitespacesAndNewlines))
                    result.renamed += 1
                case .replace:
                    // Only a personal target; the id, name and pin stay, run history goes.
                    guard conflict.canReplace, let i = next.profiles.firstIndex(where: { $0.id == conflict.localId && $0.source == .user }) else {
                        result.kept += 1; continue
                    }
                    next.profiles[i].entries = entries
                    next.profiles[i].lastJustification = nil
                    result.replaced += 1
                }
            }
        }
        if plan.privacy != nil, decisions.adoptPrivacy { result.privacyChanged = true }
        return (next, result)
    }

    /// The method and connection state a new account is stored with.
    static func resolvedMethod(_ item: AccountItem, _ choice: Decisions.RegistrationChoice) -> (SignInMethod, Identity.AccountState) {
        if let registration = item.registration {
            switch choice {
            case .later: return (.ownApp, .setupRequired)
            case .deviceDefault: return (.ownApp, registration.deviceDefault == nil ? .setupRequired : .disconnected)
            case .keep:
                guard registration.keepRefusal == nil else { return (.ownApp, .setupRequired) }
                switch registration.method {
                case .custom(let id): return (.custom(clientId: id), .disconnected)
                default: return (.pinned(registration.clientId), .disconnected)
                }
            }
        }
        // A reason here is always a disallowed method: it waits for Set up.
        if item.reason != nil { return (.ownApp, .setupRequired) }
        switch item.file.method {
        case .azureCLI: return (.azureCLI, .disconnected)
        case .azurePowerShell: return (.azurePowerShell, .disconnected)
        default: return (.ownApp, .disconnected)
        }
    }
}
