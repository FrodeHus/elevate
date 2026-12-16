import Foundation
import ElevateCore

extension ActivationProfile {
    /// Personal single-role pins are favorites. Published profiles stay under Profiles.
    var isSidebarFavorite: Bool { source == .user && pinned && entries.count == 1 }
}

@MainActor
extension AppModel {
    // MARK: Profiles

    /// The user's own profiles, then the ones the organization publishes. Managed profiles live
    /// only in memory: they are resolved on every read and never reach `state.json`.
    var profiles: [ActivationProfile] { state.profiles + managedProfiles }
    /// One star per role: a pinned one-role profile saved under another name stays in Manage profiles only.
    var sidebarFavorites: [ActivationProfile] {
        var seen: Set<RoleKey> = []
        return state.profiles.filter { $0.isSidebarFavorite && seen.insert($0.entries[0].roleKey).inserted }
    }
    var sidebarProfiles: [ActivationProfile] { profiles.filter { !$0.isSidebarFavorite } }

    func profile(id: UUID) -> ActivationProfile? {
        state.profile(id: id) ?? managedProfiles.first { $0.id == id }
    }

    func requestRun(_ id: UUID) { runRequests[id, default: 0] += 1 }

    private func orderedKeys(_ keys: [RoleKey]) -> [RoleKey] {
        // Stable, readable order: by account, then tenant, then kind, then name.
        keys.sorted { a, b in
            let ia = identity(a.identityId)?.upn ?? "", ib = identity(b.identityId)?.upn ?? ""
            if ia != ib { return ia < ib }
            let ta = tenant(a.tenantKey)?.displayName ?? "", tb = tenant(b.tenantKey)?.displayName ?? ""
            if ta != tb { return ta < tb }
            if a.scope.kind != b.scope.kind { return a.scope.kind.rawValue < b.scope.kind.rawValue }
            return (role(for: a)?.displayName ?? "") < (role(for: b)?.displayName ?? "")
        }
    }

    /// The one refusal for a name a published profile already carries, worded as the CLI words it.
    static func managedProfileRefusal(_ name: String) -> String {
        "'\(name)' is published by your organization and cannot be changed."
    }

    /// Refuses a name a published profile already carries, so a user profile cannot shadow one —
    /// the CLI refuses the same name, and a state the app allowed must not error there.
    /// Returns the notice to show, or nil when the name is free.
    /// Why a new or renamed profile cannot carry `name`; nil when it can. Shown next to the name.
    func profileNameRefusal(_ name: String) -> String? {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? "Enter a name for the profile." : managedNameRefusal(trimmed)
    }

    private func managedNameRefusal(_ name: String) -> String? {
        guard let published = managedProfiles.first(where: { $0.name.caseInsensitiveCompare(name) == .orderedSame })
        else { return nil }
        return Self.managedProfileRefusal(published.name)
    }

    /// Saves the bulk selection as a profile and leaves select mode. Returns nil on success, else
    /// why the name was refused, with the selection and select mode untouched for another try.
    /// Saving never activates anything. A pin that does not fit leaves the profile saved and says so.
    func saveSelectedProfile(name: String, keys: [RoleKey], durations: [RoleKey: Duration] = [:], pin: Bool = false) -> String? {
        // A role that became view-only or lost its eligibility since it was checked could never run.
        let blocked = keys.filter { !canSelect($0) }
        if !blocked.isEmpty {
            return "\(blocked.map(summaryName(for:)).joined(separator: ", ")) can no longer be activated here. Uncheck \(blocked.count == 1 ? "it" : "them") to save the profile."
        }
        let before = notice
        guard let saved = saveProfile(name: name, keys: keys, durations: durations) else {
            // The dialog shows the refusal itself; the panel's notice stays as it was.
            let refusal = notice ?? "The profile could not be saved."
            notice = before
            return refusal
        }
        if pin, !setPinned(id: saved.id, true) {
            notice = "\"\(saved.name)\" was saved but not pinned: Quick access holds \(ProfilePins.limit) pinned profiles."
        }
        selectMode = false
        return nil
    }

    /// Saves a new profile, or returns nil having set `notice` when the organization publishes a
    /// profile by that name. `durations` are the ones chosen in the form, capped at today's policy
    /// maximum; a role without one keeps the remembered duration, as before.
    @discardableResult
    func saveProfile(name: String, keys: [RoleKey], durations: [RoleKey: Duration] = [:]) -> ActivationProfile? {
        let entries = orderedKeys(keys).map { key in
            let chosen = durations[key].map { min($0, (role(for: key)?.policy ?? .manualDefault).maximumDuration) }
            return ActivationProfile.Entry(roleKey: key, lastDuration: chosen ?? remembered(for: key)?.lastDuration)
        }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let final = trimmed.isEmpty ? "Untitled profile" : trimmed
        if let refusal = managedNameRefusal(final) {
            notice = refusal
            return nil
        }
        let profile = ActivationProfile(name: final, entries: entries)
        state.upsertProfile(profile); persist()
        return profile
    }

    func updateProfile(id: UUID, keys: [RoleKey]) {
        guard !isManagedProfile(id), var p = state.profile(id: id) else { return }
        let old = Dictionary(p.entries.map { ($0.roleKey, $0) }, uniquingKeysWith: { _, b in b })
        p.entries = orderedKeys(keys).map { old[$0] ?? ActivationProfile.Entry(roleKey: $0, lastDuration: remembered(for: $0)?.lastDuration) }
        state.upsertProfile(p); persist()
    }

    /// Renames a profile. Returns why the name was refused, with the profile unchanged, else nil;
    /// the editor shows the reason next to the name.
    @discardableResult
    func renameProfile(id: UUID, name: String) -> String? {
        guard !isManagedProfile(id), var p = state.profile(id: id) else { return nil }
        if let refusal = profileNameRefusal(name) { return refusal }
        p.name = name.trimmingCharacters(in: .whitespacesAndNewlines); state.upsertProfile(p); persist()
        return nil
    }

    func deleteProfile(id: UUID) {
        guard !isManagedProfile(id) else { return }
        let favorite = favoriteRole(id)
        state.removeProfile(id: id)
        if let favorite { state.roleUsage.dismiss(favorite, now: usageNow()) }
        persist()
        forgetProfile(id)
        // The global shortcut pointed at a profile that no longer exists; drop the binding with it.
        if settings.hotKeyProfileId == id {
            settings.hotKeyProfileId = nil
            applyHotKey()
        }
    }

    /// What deleting `profile` takes with it, and that it ends no access.
    func profileDeleteMessage(_ profile: ActivationProfile) -> String {
        var text = "The profile and its \(ProfileSummary.caption(entries: profile.entries)) are removed."
        if profile.pinned { text += " It also leaves Quick access." }
        if settings.hotKeyProfileId == profile.id { text += " The global shortcut will no longer run a profile." }
        return text + " Current access is not changed."
    }

    /// Cancels a pending delete whose confirmation card can no longer be seen.
    ///
    /// `profileToDelete` is one piece of model state, but the card it drives is rendered by the row
    /// for that profile — so a search query that filters the row out of a list takes the card with
    /// it and leaves the pending delete with nothing on screen to confirm or cancel it. Callers pass
    /// the profiles their list is currently showing; a pending delete outside that set is cancelled
    /// rather than left orphaned.
    func cancelProfileDeleteIfHidden(visible: [ActivationProfile]) {
        guard let pending = profileToDelete else { return }
        if !visible.contains(where: { $0.id == pending }) { profileToDelete = nil }
    }

    /// Reorders the user's profiles. The managed ones are listed after them and cannot be moved,
    /// so offsets that reach into that tail are ignored rather than applied to the wrong profile.
    func moveProfile(fromOffsets: IndexSet, toOffset: Int) {
        let count = state.profiles.count
        guard fromOffsets.allSatisfy({ $0 < count }), toOffset <= count else { return }
        state.moveProfile(fromOffsets: fromOffsets, toOffset: toOffset); persist()
    }

    /// The keyboard's way to reorder: one step up or down among the user's own profiles.
    func moveProfile(id: UUID, up: Bool) {
        guard let i = state.profiles.firstIndex(where: { $0.id == id }), up ? i > 0 : i < state.profiles.count - 1 else { return }
        moveProfile(fromOffsets: [i], toOffset: up ? i - 1 : i + 2)
    }

    /// Profiles shown as chips in the panel, in list order. Pinned managed profiles come first and
    /// do not count against `ProfilePins.limit`: the organization asked for them, so they never
    /// cost the user a pin of their own.
    var pinnedProfiles: [ActivationProfile] { managedProfiles.filter(\.pinned) + state.pinnedProfiles }

    /// Whether the user still has a pin slot free. Only the user's own pins count against
    /// `ProfilePins.limit`; pinned managed profiles must not cost the user a slot here either.
    var canPinAnotherProfile: Bool { state.pinnedProfiles.count < ProfilePins.limit }

    /// Pins or unpins a profile. Returns false, changing nothing, when the pinned row is full
    /// (`ProfilePins.limit`); the caller says so instead of silently ignoring the click.
    @discardableResult
    func setPinned(id: UUID, _ pinned: Bool) -> Bool {
        let favorite = pinned ? nil : favoriteRole(id)
        guard !isManagedProfile(id), state.setPinned(id: id, pinned) else { return false }
        if let favorite { state.roleUsage.dismiss(favorite, now: usageNow()) }
        persist()
        return true
    }

    /// The role of a favorite (a pinned one-role profile). Removing one, from the sidebar or a
    /// role row's star, is a decision: the usage log must not suggest the role again.
    private func favoriteRole(_ id: UUID) -> RoleKey? {
        guard let p = state.profiles.first(where: { $0.id == id }), p.pinned, p.entries.count == 1 else { return nil }
        return p.entries[0].roleKey
    }

    // MARK: Favorites

    /// A favorite role is a pinned one-role profile of the user's own, so it runs, syncs and unpins like any other chip.
    func isFavorite(_ key: RoleKey) -> Bool { favoriteProfile(key)?.pinned == true }

    private func favoriteProfile(_ key: RoleKey) -> ActivationProfile? {
        state.profiles.first { $0.entries.count == 1 && $0.entries[0].roleKey == key }
    }

    /// Pins a one-role profile for `key` (reusing one that exists), or unpins it. Returns false,
    /// having set `notice`, when it could not be pinned.
    @discardableResult
    func setFavorite(_ key: RoleKey, name: String, _ favorite: Bool) -> Bool {
        let existing = favoriteProfile(key)
        guard favorite else {
            guard let existing else { return true }
            // What the star made, the star removes; a profile the user renamed or bound to the shortcut is only unpinned.
            if existing.name == name, settings.hotKeyProfileId != existing.id {
                deleteProfile(id: existing.id)
                return true
            }
            return setPinned(id: existing.id, false)
        }
        // Checked before saving, so a full sidebar does not leave an unpinned profile behind.
        if existing?.pinned != true, !canPinAnotherProfile {
            notice = "The sidebar holds \(ProfilePins.limit) favorites and pinned profiles in total. Remove one to add \(name)."
            return false
        }
        guard let profile = existing ?? saveProfile(name: name, keys: [key]) else { return false }
        return setPinned(id: profile.id, true)
    }

    // MARK: In-place editing (the Profiles window)

    /// Adds roles to a profile after the entries it already has, whose order and durations stay
    /// as they are. Keys already present are ignored.
    func addProfileEntries(id: UUID, keys: [RoleKey]) {
        guard !isManagedProfile(id), var p = state.profile(id: id) else { return }
        var seen = Set(p.entries.map(\.roleKey))
        let added = orderedKeys(keys.filter { seen.insert($0).inserted })
        guard !added.isEmpty else { return }
        p.entries += added.map { ActivationProfile.Entry(roleKey: $0, lastDuration: remembered(for: $0)?.lastDuration) }
        state.upsertProfile(p); persist()
    }

    func removeProfileEntry(id: UUID, key: RoleKey) {
        guard !isManagedProfile(id), var p = state.profile(id: id) else { return }
        p.entries.removeAll { $0.roleKey == key }
        state.upsertProfile(p); persist()
    }

    /// The duration the next run proposes for one entry; nil falls back to memory or the policy.
    func setProfileEntryDuration(id: UUID, key: RoleKey, duration: Duration?) {
        guard !isManagedProfile(id), var p = state.profile(id: id), let i = p.entries.firstIndex(where: { $0.roleKey == key }) else { return }
        p.entries[i].lastDuration = duration
        state.upsertProfile(p); persist()
    }

    /// Which profile the global shortcut runs; nil unbinds it. The key itself is recorded in Settings.
    func setHotKeyProfile(_ id: UUID?) {
        settings.hotKeyProfileId = id
        applyHotKey()
    }

    func plan(for profileId: UUID) -> [ProfilePlanItem] {
        guard let p = profile(id: profileId) else { return [] }
        var rolesByKey: [RoleKey: EligibleRole] = [:]
        for list in roles.values { for r in list { rolesByKey[r.key] = r } }
        let memoryByKey = Dictionary(state.memory.map { ($0.roleKey, $0) }, uniquingKeysWith: { _, b in b })
        // Only a refresh in flight is "loading": a tenant nothing is reading — signed out, removed,
        // unknown here — would otherwise load forever.
        let loadedTenants = Set(p.entries.map(\.roleKey.tenantKey)).subtracting(busy)
        // `active` keeps an ended activation for a grace period; a plan must not call it already active.
        return ProfilePlanner.plan(p, roles: rolesByKey, active: active.primaries { !$0.hasLapsed(at: .now) }, memory: memoryByKey,
                                   loadedTenants: loadedTenants)
    }

    /// A draft's plan is a snapshot: rows with no role, planned while `key` was still being read,
    /// are planned again once it is not, or they would say "loading…" until the form is reopened.
    func replanUnloadedRows(_ key: TenantKey) {
        for (id, session) in runSessions where !session.running && !session.finished {
            guard session.items.contains(where: { $0.roleKey.tenantKey == key && $0.role == nil }) else { continue }
            let fresh = plan(for: id)
            session.items = session.items.map { old in
                guard old.roleKey.tenantKey == key, old.role == nil else { return old }
                return fresh.first { $0.roleKey == old.roleKey } ?? old
            }
        }
    }

    /// Activates the plan's `.activate` items, then remembers the reason and each duration on the profile.
    /// Returns the outcomes of that activation so callers can report on them.
    @discardableResult
    func runProfile(id: UUID, items: [ProfilePlanItem], justification: String, ticket: TicketInfo?,
                    startDateTime: Date? = nil) async -> [ActivationOutcome] {
        // `active` keeps an ended activation for a grace period; it must not make this run skip the role.
        for item in items where item.disposition == .activate && active[item.roleKey]?.hasLapsed(at: .now) == true {
            active.removeAll { $0.roleKey == item.roleKey && $0.hasLapsed(at: .now) }
            stopWatchingPropagation(item.roleKey)
        }
        let requests = items.filter { item in
            guard item.disposition == .activate, !inFlight.contains(item.roleKey) else { return false }
            if let current = active[item.roleKey] {
                if case .failed = current.status { return true }
                return false
            }
            return true
        }.map {
            ActivationRequest(roleKey: $0.roleKey, duration: $0.duration, justification: justification, ticket: ticket,
                              authenticationContext: $0.role?.policy.authenticationContext,
                              startDateTime: startDateTime)
        }
        let generation = configGeneration
        var verified: [ActivationRequest] = []
        var verificationFailures: [ActivationOutcome] = []
        // A profile is never an Extend operation, even if the confirmation sheet or panel is stale.
        for request in requests {
            let key = request.roleKey
            guard !inFlight.contains(key), let identity = identity(key.identityId), let tenant = tenant(key.tenantKey),
                  let provider = coordinator.provider(for: key.scope.kind) else { continue }
            do {
                let assignments = try await provider.activeAssignments(identity: identity, tenant: tenant)
                guard generation == configGeneration else { return [] }
                let existing = assignments.filter { a in
                    guard a.roleKey == key else { return false }
                    if case .failed = a.status { return false }
                    return a.endDateTime.map { $0 > Date.now } ?? true
                }
                if !existing.isEmpty {
                    active.replace(key, with: existing)
                    continue
                }
                guard !inFlight.contains(key) else { continue }
                if let cached = active[key] {
                    guard case .failed = cached.status else { continue }
                    active[key] = nil
                }
                verified.append(request)
            } catch {
                let result = ActivationOutcome.Result.failed((error as? PIMError) ?? .unexpected(status: 0, body: error.localizedDescription))
                progress[key] = result
                verificationFailures.append(ActivationOutcome(roleKey: key, result: result))
            }
        }
        let run = ProfileRun(profileId: id, profileName: profile(id: id)?.name ?? "Profile")
        if !verified.isEmpty { state.profileRuns.append(run); persist() }
        let outcomes = (verified.isEmpty ? [] : await activate(verified, profileRunId: run.id)) + verificationFailures
        // A managed profile is the organization's document; nothing is remembered onto it. The
        // per-role memory `activate` writes is unaffected.
        guard !isManagedProfile(id), var p = state.profile(id: id) else { return outcomes }
        p.lastJustification = justification
        for item in items where item.disposition != .notEligible && item.disposition != .notLoaded {
            // `rekey` may have moved a manual Azure entry onto the key the provider resolved, so the
            // planned key can be gone. Fall back to the one active key of the same tenant carrying the
            // same display name; ambiguity means we leave the remembered duration alone.
            var index = p.entries.firstIndex { $0.roleKey == item.roleKey }
            if index == nil, active[item.roleKey] == nil, let name = item.role?.displayName {
                let candidates = active.keys.filter { candidate in
                    candidate.tenantKey == item.roleKey.tenantKey && role(for: candidate)?.displayName == name
                        && p.entries.contains { $0.roleKey == candidate }
                }
                if candidates.count == 1 { index = p.entries.firstIndex { $0.roleKey == candidates[0] } }
            }
            if let i = index { p.entries[i].lastDuration = item.duration }
        }
        state.upsertProfile(p); persist()
        return outcomes
    }

    // MARK: Manual roles

    func setManualRoles(_ manual: [ManualRole], for key: TenantKey) {
        state.manualRoles.removeAll { $0.tenantKey == key }
        state.manualRoles += manual
        persist()
        let discovered = roles(for: key).filter { $0.source == .discovered }
        roles[key] = ManualRoleSource.merge(discovered: discovered, manual: ManualRoleSource.eligibleRoles(from: manual, tenantKey: key))
    }

    func manualRoles(for key: TenantKey) -> [ManualRole] { state.manualRoles.filter { $0.tenantKey == key } }
}
