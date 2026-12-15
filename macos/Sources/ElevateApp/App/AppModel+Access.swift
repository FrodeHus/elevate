import Foundation
import ElevateCore

/// The three lists of Active access: access held now, what this user asked for, and what waits on them.
enum AccessView: String, CaseIterable, Sendable {
    case active = "Active", mine = "My requests", review = "To review"
}

/// One list read from one provider, for one account in one tenant. Each succeeds or fails alone.
struct AccessSource: Hashable, Sendable {
    /// `mine` is the assignments read, behind both Active and My requests.
    enum List: Sendable { case mine, review }
    let tenant: TenantKey
    let kind: RoleScopeKind
    let list: List
}

struct AccessSourceState: Equatable, Sendable {
    enum Problem: Equatable, Sendable {
        case signIn
        /// The account may not read this list. Common and permanent, so it is not reported as a failure.
        case notPermitted
        case failed(String)
    }
    /// When the rows on screen were read; a failure since then leaves it standing.
    var lastRead: Date?
    var problem: Problem?
}

/// What an Active access list says about a part of it that could not be read.
struct AccessNotice: Identifiable, Equatable {
    let id: String
    let text: String
}

@MainActor
extension AppModel {
    // MARK: Scope and counts

    /// The account and tenant Active access is narrowed to; nil is all of them, as is one no longer tracked.
    var accessScope: TenantKey? {
        get { storedAccessScope.flatMap { tenant($0) == nil ? nil : $0 } }
        set { storedAccessScope = newValue }
    }

    /// The scope picker's choices in the sidebar's order.
    var accessScopeChoices: [TenantContext] { identities.flatMap { tenants(for: $0.id) } }

    func accessScopeLabel(_ key: TenantKey) -> String {
        "\(tenant(key)?.displayName ?? key.tenantId) · \(identity(key.identityId)?.upn ?? key.identityId)"
    }

    /// What each list holds in the chosen scope, whatever the search says.
    func accessCount(_ view: AccessView) -> Int {
        switch view {
        case .active: activeNowCount(in: accessScope)
        case .mine: requests(in: accessScope).count
        case .review: accessScope.map { key in allApprovals.count { $0.tenantKey == key } } ?? pendingApprovalCount
        }
    }

    /// Requests of this user on their way: scheduled, awaiting approval, provisioning. Not access yet.
    private func requests(in scope: TenantKey?) -> [ActiveAssignment] {
        ActiveSummary.order(active.values.filter { $0.status != .active && (scope == nil || $0.roleKey.tenantKey == scope) })
    }

    var requestRows: [ActiveAssignment] { requests(in: accessScope).filter(matchesQuery) }

    // MARK: Freshness

    /// Why this list cannot be trusted right now, or nil when its last read succeeded.
    func accessProblem(_ source: AccessSource) -> AccessSourceState.Problem? {
        signInNeeded.contains(source.tenant.identityId) ? .signIn : sources[source]?.problem
    }

    /// Whether something in this list may be acted on: only what was last read without trouble.
    func canAct(on source: AccessSource) -> Bool { isOnline && accessProblem(source) == nil }

    func source(of a: ActiveAssignment) -> AccessSource {
        AccessSource(tenant: a.roleKey.tenantKey, kind: a.roleKey.scope.kind, list: .mine)
    }

    func source(of key: ApprovalKey) -> AccessSource { AccessSource(tenant: key.tenantKey, kind: key.kind, list: .review) }

    /// "Last read 10:25", for a row that may be out of date; nil for a current one.
    func staleCaption(_ source: AccessSource) -> String? {
        guard !canAct(on: source) else { return nil }
        return sources[source]?.lastRead.map { "Last read \(Self.time($0))" } ?? "May be out of date"
    }

    static func time(_ date: Date) -> String {
        date.formatted(date: Calendar.current.isDateInToday(date) ? .omitted : .abbreviated, time: .shortened)
    }

    func markRead(_ source: AccessSource) { sources[source] = AccessSourceState(lastRead: .now) }

    func markFailed(_ source: AccessSource, _ error: any Error) {
        if error is CancellationError { return }
        let problem: AccessSourceState.Problem = switch error as? PIMError {
        case .interactionRequired, .signInDeclined, .claimsChallenge: .signIn
        case .consentRequired, .forbidden, .policyViolation: .notPermitted
        default: .failed(Self.message(error))
        }
        sources[source, default: AccessSourceState()].problem = problem
    }

    /// Replaces one provider's list. Counting the reads lets one that started earlier be told apart
    /// and dropped, so it cannot bring back a request decided meanwhile.
    func storeApprovals(_ list: [ApprovalRequest], from source: AccessSource) {
        approvals[source.tenant, default: [:]][source.kind] = list
        approvalReads[source, default: 0] += 1
        markRead(source)
    }

    /// Refreshes once the tenant is free: a refresh already running would make this one a no-op.
    func refreshWhenIdle(_ key: TenantKey, kinds: Set<RoleScopeKind>) {
        let generation = configGeneration
        Task {
            for _ in 0..<150 where busy.contains(key) { try? await Task.sleep(for: .milliseconds(200)) }
            guard generation == configGeneration else { return }
            await refresh(key, kinds: kinds)
        }
    }

    // MARK: Notices and empty lists

    private func accessSources(for view: AccessView) -> [AccessSource] {
        let list: AccessSource.List = view == .review ? .review : .mine
        return sources.keys.filter { $0.list == list && (accessScope == nil || $0.tenant == accessScope) && tenant($0.tenant) != nil }
    }

    private func isShown(_ source: AccessSource, in view: AccessView) -> Bool {
        switch view {
        case .active: active.values.contains { $0.status == .active && self.source(of: $0) == source }
        case .mine: active.values.contains { $0.status != .active && self.source(of: $0) == source }
        case .review: approvals[source.tenant]?[source.kind]?.isEmpty == false
        }
    }

    /// What could not be read, one line per account and tenant, in the sidebar's order. A list the
    /// account may not read is worth a line only while it still shows rows.
    func accessNotices(_ view: AccessView) -> [AccessNotice] {
        let sources = accessSources(for: view)
        func lastRead(_ of: [AccessSource]) -> String {
            of.compactMap { self.sources[$0]?.lastRead }.min().map { " Showing what was last read at \(Self.time($0))." } ?? ""
        }
        guard isOnline else { return [AccessNotice(id: "offline", text: "Offline. Reconnect to make changes.\(lastRead(sources))")] }
        let order = accessScopeChoices.map(\.id).filter { accessScope == nil || $0 == accessScope }
        return order.compactMap { key in
            let label = accessScopeLabel(key)
            let mine = sources.filter { $0.tenant == key }
            if signInNeeded.contains(key.identityId) { return AccessNotice(id: label, text: "\(label): sign in again to read this list.\(lastRead(mine))") }
            let troubled = mine.filter { s in
                guard let problem = self.sources[s]?.problem else { return false }
                return problem != .notPermitted || isShown(s, in: view)
            }
            guard !troubled.isEmpty else { return nil }
            let kinds = troubled.map { Self.label($0.kind) }.sorted().formatted(.list(type: .and))
            let signIn = troubled.contains { self.sources[$0]?.problem == .signIn }
            return AccessNotice(id: label, text: "\(label): \(kinds) could not be read\(signIn ? " without signing in" : "").\(lastRead(troubled)) Refresh before acting.")
        }
    }

    enum AccessEmptyState: Equatable { case noMatches, offline, signInRequired, failed, loading, empty }

    /// Why the list has no rows. Only `.empty` means there is nothing: the others could not tell.
    func accessEmptyState(_ view: AccessView) -> AccessEmptyState {
        if isFiltering && accessCount(view) > 0 { return .noMatches }
        if !isOnline { return .offline }
        let sources = accessSources(for: view)
        let problems = sources.compactMap(accessProblem)
        if problems.contains(where: { if case .failed = $0 { true } else { false } }) { return .failed }
        if problems.contains(.signIn) || accessScopeChoices.contains(where: { (accessScope == nil || $0.id == accessScope) && signInNeeded.contains($0.identityId) }) {
            return .signInRequired
        }
        return sources.isEmpty ? .loading : .empty
    }

    /// Lists the sign-in may not read at all, named where "nothing to review" would otherwise overstate.
    func unreadableKinds(_ view: AccessView) -> Int { accessSources(for: view).count { sources[$0]?.problem == .notPermitted } }
}
