import Foundation
import ElevateCore

/// How one attempt to send a decision ended.
enum DecisionOutcome: Equatable {
    /// The service took the decision. Not a grant: a further stage may still be waiting.
    case submitted
    /// Someone else settled it first, or it was withdrawn. Nothing was sent, or nothing was left to decide.
    case noLongerPending
    /// The request reads differently from what the reviewer saw. Nothing was sent.
    case changed
    /// Nothing was sent, or the service refused; `approvalErrors` says which.
    case failed
}

@MainActor
extension AppModel {
    // MARK: Derived

    /// Every pending request across accounts and tenants, oldest first, with tiebreaks down to the
    /// request's own key so the order is stable between refreshes. Filtered by the panel search when active.
    var approvalsOrdered: [ApprovalRequest] {
        let tiebreak = { (r: ApprovalRequest) in
            [self.approvalTenantName(r), r.tenantKey.tenantId, r.tenantKey.identityId, r.kind.rawValue, r.id]
        }
        let ordered = allApprovals.sorted { a, b in
            let da = a.createdAt ?? .distantPast, db = b.createdAt ?? .distantPast
            return da != db ? da < db : tiebreak(a).lexicographicallyPrecedes(tiebreak(b))
        }
        guard isFiltering else { return ordered }
        return ordered.filter { r in
            let fields = [r.requesterName, r.targetName, approvalScopeText(r), r.scopePath ?? "", approvalTenantName(r),
                          identity(r.tenantKey.identityId)?.upn ?? r.tenantKey.identityId]
            return fields.contains { PanelFilter.matches(query: searchQuery, text: $0) }
        }
    }

    func approvals(in tenant: TenantKey?) -> [ApprovalRequest] {
        tenant == nil ? approvalsOrdered : approvalsOrdered.filter { $0.tenantKey == tenant }
    }

    /// The menu bar glyph's condition: everything pending, never narrowed by a search or a scope.
    var pendingApprovalCount: Int { allApprovals.count }

    // internal for AppModel+Access
    var allApprovals: [ApprovalRequest] { approvals.values.flatMap { $0.values.flatMap { $0 } } }

    /// One request in the unfiltered set, so a request that falls outside the panel's current
    /// search still resolves for the window that is showing it.
    func approval(_ key: ApprovalKey) -> ApprovalRequest? {
        approvals[key.tenantKey]?[key.kind]?.first { $0.key == key }
    }

    func approvalTenantName(_ request: ApprovalRequest) -> String {
        tenant(request.tenantKey)?.displayName ?? request.tenantKey.tenantId
    }

    /// Kind, scope and type, with the subscription by name when a role in that tenant told us one.
    func approvalScopeText(_ request: ApprovalRequest) -> String {
        let name = request.subscriptionId.flatMap { id in
            subscriptions(for: request.tenantKey).first { $0.subscriptionId.lowercased() == id.lowercased() }?.name
        }
        return request.scopeText(subscriptionName: name)
    }

    // MARK: Announcements

    /// Notifies once per request the user has not seen before. Only adds here: a single tenant's
    /// refresh knows nothing about the tenants that have not been read yet this launch, so pruning
    /// here would forget their requests and re-notify them a moment later. `refreshAll` prunes instead.
    // internal for AppModel+Refresh
    func announceNewApprovals() async {
        guard !writesSuspended else { return }
        let all = allApprovals
        let newRequests = ApprovalDiff.newRequests(seen: settings.seenApprovals, legacyIds: settings.seenApprovalIds, current: all)
        // Mark every currently pending request as seen before the first await below, so a concurrently
        // refreshing tenant cannot re-announce these same requests.
        settings.seenApprovals.formUnion(all.map(\.key))
        for r in newRequests {
            let account = identity(r.tenantKey.identityId).map { " · \($0.upn)" } ?? ""
            await notifier.notifyApproval(title: "Approval requested",
                                          body: "\(r.targetName) for \(r.requesterName), \(approvalTenantName(r))\(account)", request: r.key)
        }
    }

    /// After a full sweep the seen set is cut back to what is still pending, so a request that is
    /// withdrawn and comes back notifies again. Only lists that were read count: one that could not
    /// be says nothing about its requests, and forgetting them would announce them twice.
    // internal for AppModel+Refresh
    func pruneSeenApprovals() {
        guard !writesSuspended else { return }
        let current = Set(allApprovals.map(\.key))
        settings.seenApprovals = settings.seenApprovals.filter { key in
            if current.contains(key) { return true }
            guard tenant(key.tenantKey) != nil else { return false }
            let source = sources[AccessSource(tenant: key.tenantKey, kind: key.kind, list: .review)]
            return source == nil || source?.problem != nil
        }
        guard !settings.seenApprovalIds.isEmpty else { return }
        let everythingRead = state.tenants.allSatisfy { tenant in
            let read = sources.filter { $0.key.tenant == tenant.id && $0.key.list == .review }
            return !read.isEmpty && read.values.allSatisfy { $0.problem == nil || $0.problem == .notPermitted }
        }
        if everythingRead { settings.seenApprovalIds = [] }
    }

    // MARK: Decisions

    static let requestChanged = "This request changed since you opened it, so nothing was sent. Check the details and decide again."
    static let noLongerPending = "This request is no longer pending."

    /// Sends one Approve or Deny for the request exactly as the reviewer saw it. The list it came
    /// from is read again first, so nothing is sent on a stale, changed or settled request.
    /// On `.failed` and `.changed` the reason is in `approvalErrors`.
    func decide(_ reviewed: ApprovalRequest, approve: Bool, justification: String) async -> DecisionOutcome {
        let key = reviewed.key
        let reason = justification.trimmingCharacters(in: .whitespacesAndNewlines)
        func refuse(_ message: String, _ outcome: DecisionOutcome = .failed) -> DecisionOutcome {
            approvalErrors[key] = message
            logError("Approval \(reviewed.targetName): \(message)")
            return outcome
        }
        guard !decisionInFlight.contains(key) else { return refuse("A decision for this request is already being sent.") }
        guard let identity = self.identity(key.tenantKey.identityId), let tenant = self.tenant(key.tenantKey) else {
            return refuse("That account is no longer signed in.")
        }
        guard reviewed.canDecide, let provider = approvalProviders[key.kind] else { return refuse("This request cannot be decided from Elevate.") }
        guard approve || !reason.isEmpty else { return refuse("A denial needs a reason.") }
        guard isOnline else { return refuse("Offline. Reconnect to send a decision.") }

        let generation = configGeneration
        let source = AccessSource(tenant: key.tenantKey, kind: key.kind, list: .review)
        let interrupted = "Decision not completed; refresh and try again"
        decisionInFlight.insert(key)
        approvalErrors[key] = nil
        defer { decisionInFlight.remove(key) }

        do {
            let live = try await InteractionRetry.run(tokens: tokens, identity: identity, tenantId: key.tenantKey.tenantId,
                                                      scopes: provider.scopes) { @Sendable in
                try await provider.pendingApprovals(identity: identity, tenant: tenant)
            }
            guard generation == configGeneration, self.tenant(key.tenantKey) != nil else { return refuse(interrupted) }
            storeApprovals(live, from: source)
        } catch {
            guard generation == configGeneration else { return refuse(interrupted) }
            markFailed(source, error)
            return refuse("Nothing was sent, because the request could not be checked first: \(Self.message(error))")
        }
        guard let current = approval(key) else { return settled(key) }
        guard current == reviewed else { return refuse(Self.requestChanged, .changed) }

        do {
            try await InteractionRetry.run(tokens: tokens, identity: identity, tenantId: key.tenantKey.tenantId,
                                           scopes: provider.scopes) { @Sendable in
                try await provider.decide(current, approve: approve, justification: reason, identity: identity)
            }
            guard generation == configGeneration else { return refuse(interrupted) }
            // Drop the row now; the follow-up refresh re-lists it if a further approval stage remains.
            approvals[key.tenantKey]?[key.kind]?.removeAll { $0.key == key }
            approvalReads[source, default: 0] += 1
            accessOutcome = approve ? "Approval submitted" : "Denial submitted"
            refreshWhenIdle(key.tenantKey, kinds: [key.kind])
            return .submitted
        } catch {
            guard generation == configGeneration else { return refuse(interrupted) }
            // The service may have taken it before the answer was lost, or someone else was first:
            // look before inviting another try. Silent: the user has just seen the prompts there are.
            let message = Self.message(error)
            do {
                let live = try await provider.pendingApprovals(identity: identity, tenant: tenant)
                guard generation == configGeneration, self.tenant(key.tenantKey) != nil else { return refuse(interrupted) }
                storeApprovals(live, from: source)
                return approval(key) == nil ? settled(key) : refuse("\(message). The request is still pending.")
            } catch {
                guard generation == configGeneration else { return refuse(interrupted) }
                markFailed(source, error)
                return refuse("\(message). Elevate could not check whether the decision arrived; refresh before you try again.")
            }
        }
    }

    private func settled(_ key: ApprovalKey) -> DecisionOutcome {
        approvalErrors[key] = nil
        accessOutcome = Self.noLongerPending
        refreshWhenIdle(key.tenantKey, kinds: [key.kind])
        return .noLongerPending
    }

    // MARK: Review window

    /// Opens To review on this account and tenant, or on all of them.
    func openReview(in tenant: TenantKey? = nil) {
        openActiveOverview()
        accessScope = tenant
        accessView = .review
    }

    /// Opens a request's review page over To review.
    func openRequestReview(_ key: ApprovalKey) {
        reviewOpened(key)
        requestDecision = nil
        requestDraft = RequestDraft()
        reviewingRequest = key
    }

    /// Back to To review, at the request that was open. The draft goes with it.
    func closeRequestReview() {
        reviewingRequest = nil
        requestDecision = nil
        requestDraft = RequestDraft()
    }

    /// A notification was clicked: To review on the request's account and tenant, at the request
    /// when it is still there. The panel opens right after and must not reset what is set here.
    func openReview(_ key: ApprovalKey) {
        guard resetPhase == nil else { return }
        openReview(in: key.tenantKey)
        lastReviewed = key
        keepsAccessView = !panelIsOpen
    }

    /// The review window takes the panel's place: the panel comes back to the same list.
    func reviewOpened(_ key: ApprovalKey) {
        accessOutcome = nil
        lastReviewed = key
        if !decisionInFlight.contains(key) { approvalErrors[key] = nil }
    }

    static func message(_ error: any Error) -> String { (error as? PIMError)?.userMessage ?? error.localizedDescription }
}

/// A decision being written on a request's review page.
struct RequestDraft {
    /// What was on screen when the reviewer started to decide: the decision is sent for exactly this.
    var reviewed: ApprovalRequest?
    /// One reason per decision: what was typed for a denial never ends up on an approval.
    var approveReason = ""
    var denyReason = ""
}
