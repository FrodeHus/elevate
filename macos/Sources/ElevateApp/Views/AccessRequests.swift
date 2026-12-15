import SwiftUI
import ElevateCore

/// Which of Active access's lists is shown, and the account and tenant it is narrowed to. The
/// counts follow the scope, not the search.
struct AccessBar: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Picker("List", selection: Binding(get: { model.accessView }, set: { model.searchQuery = ""; model.accessView = $0 })) {
                ForEach(AccessView.allCases, id: \.self) { Text("\($0.rawValue) \(model.accessCount($0))").tag($0) }
            }
            .pickerStyle(.segmented).labelsHidden()
            if model.accessScopeChoices.count > 1 {
                HStack(spacing: 8) {
                    Menu {
                        Picker("Account and tenant", selection: Binding(get: { model.accessScope }, set: { model.accessScope = $0 })) {
                            Text("All accounts and tenants").tag(TenantKey?.none)
                            ForEach(model.accessScopeChoices) { Text(model.accessScopeLabel($0.id)).tag(TenantKey?.some($0.id)) }
                        }
                        .pickerStyle(.inline).labelsHidden()
                    } label: {
                        Text(model.accessScope.map(model.accessScopeLabel) ?? "All accounts and tenants").lineLimit(1).truncationMode(.middle)
                    }
                    .accessibilityLabel("Account and tenant")
                    .accessibilityValue(model.accessScope.map(model.accessScopeLabel) ?? "All")
                    if model.accessScope != nil {
                        Button("Show all tenants") { model.accessScope = nil }.fixedSize()
                    }
                }
                .controlSize(.small)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 12).padding(.bottom, 8)
    }
}

/// What happened last, then what could not be read: above the rows, in the same scroll area.
struct AccessNotices: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        if let outcome = model.accessOutcome {
            line(outcome, symbol: "info.circle", tint: PanelTheme.accent)
        }
        ForEach(model.accessNotices(model.accessView)) { notice in
            line(notice.text, symbol: "exclamationmark.triangle", tint: PanelTheme.attention)
        }
    }

    private func line(_ text: String, symbol: String, tint: Color) -> some View {
        Label { Text(text).fixedSize(horizontal: false, vertical: true).textSelection(.enabled) } icon: { Image(systemName: symbol).foregroundStyle(tint) }
            .font(.caption)
            .padding(.horizontal, 12).padding(.vertical, 6)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(tint.opacity(0.1))
    }
}

/// Requests from other people that wait on this user, oldest first. Every one has a button that
/// opens it in full; nothing is decided from the row.
struct ReviewList: View {
    @Environment(AppModel.self) private var model
    @FocusState private var focused: ApprovalKey?

    var body: some View {
        @Bindable var model = model
        let items = model.approvals(in: model.accessScope)
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                AccessNotices()
                ForEach(items, id: \.key) { request in
                    ReviewRow(request: request, showsReference: hasTwin(request)).focused($focused, equals: request.key)
                }
                if items.isEmpty { AccessEmpty(view: .review) }
            }
            .scrollTargetLayout()
        }
        .scrollPosition(id: $model.reviewAnchor, anchor: .top)
        // Back from a review: the keyboard is on the request that was open, when it is still here.
        // After this pass, since the panel puts the focus in the search field as it opens.
        .onChange(of: model.panelIsOpen, initial: true) { _, open in
            guard open, let key = model.lastReviewed else { return }
            DispatchQueue.main.async {
                if model.reviewAnchor == nil { model.reviewAnchor = key }
                focused = key
            }
        }
    }

    /// Two requests that would read the same: their exact paths tell them apart.
    private func hasTwin(_ r: ApprovalRequest) -> Bool {
        model.allApprovals.contains {
            $0.key != r.key && $0.targetName == r.targetName && model.approvalScopeText($0) == model.approvalScopeText(r)
        }
    }
}

struct ReviewRow: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    let request: ApprovalRequest
    var showsReference = false

    var body: some View {
        let scope = model.approvalScopeText(request)
        let owner = model.accessScopeLabel(request.tenantKey)
        let submitted = request.createdAt.map { "Submitted \(AppModel.time($0))" } ?? "Time unavailable"
        let stale = model.staleCaption(model.source(of: request.key))
        HStack(alignment: .top, spacing: 8) {
            Image(systemName: "person.badge.clock").foregroundStyle(PanelTheme.attention).frame(width: 18).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(request.requesterName).font(.body.weight(.semibold))
                Text(summary)
                Text(scope).font(.callout).foregroundStyle(.secondary)
                if showsReference, let reference = request.exactReference {
                    Text(reference).font(.caption.monospaced()).foregroundStyle(.secondary).textSelection(.enabled)
                }
                Text(owner).font(.callout).foregroundStyle(.secondary)
                if let stale { Text(stale).font(.caption).foregroundStyle(PanelTheme.attention) }
                if let error = model.approvalErrors[request.key] {
                    Text(error).font(.caption).foregroundStyle(PanelTheme.danger).textSelection(.enabled)
                }
            }
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
            VStack(alignment: .trailing, spacing: 6) {
                Text(submitted).font(.caption).foregroundStyle(.secondary)
                if model.decisionInFlight.contains(request.key) {
                    ProgressView().controlSize(.small).accessibilityLabel("Sending a decision")
                } else {
                    Button(request.canDecide ? "Review" : "Details") {
                        model.reviewOpened(request.key)
                        openWindow(value: PanelRoute.review(request.key))
                        NSApp.activate(ignoringOtherApps: true)
                    }
                    .accessibilityLabel("\(request.canDecide ? "Review" : "Details"), \(request.requesterName), \(summary), \(scope), \(owner), \(submitted)")
                }
            }
            .fixedSize()
        }
        .padding(.vertical, 8).padding(.leading, 12).padding(.trailing, PanelMetrics.trailingInset)
        .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.divider).frame(height: 1).padding(.leading, 12) }
    }

    private var summary: String {
        [request.targetName, request.requestedDuration.map { Countdown.label($0) }, request.action.title].compactMap { $0 }.joined(separator: " · ")
    }
}

extension ApprovalRequest.Action {
    var title: String {
        switch self { case .activate: "Activation"; case .extend: "Extension"; case .renew: "Renewal"; case .other: "Other request" }
    }
}

/// This user's own requests that are not access yet.
struct MyRequestsList: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let rows = model.requestRows
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                AccessNotices()
                ForEach(rows) { ActiveRow(assignment: $0, showsOwner: true) }
                if rows.isEmpty { AccessEmpty(view: .mine) }
            }
        }
    }
}

/// An Active access list without rows: says whether there is nothing, or Elevate could not tell.
struct AccessEmpty: View {
    @Environment(AppModel.self) private var model
    let view: AccessView

    var body: some View {
        let state = model.accessEmptyState(view)
        VStack(alignment: .leading, spacing: 6) {
            Text(title(state)).font(.headline)
            if let detail = detail(state) {
                Text(detail).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            if view == .active {
                Button(state == .noMatches || model.isFiltering ? "Search all roles" : "Browse all roles") { model.browsing = true }.controlSize(.small)
                if !model.isFiltering, model.accessCount(.review) > 0 {
                    Button("\(model.accessCount(.review)) to review") { model.accessView = .review }.controlSize(.small)
                }
            }
        }
        .padding(12)
    }

    private func title(_ state: AppModel.AccessEmptyState) -> String {
        switch state {
        case .noMatches: "No matches"
        case .loading: "Reading…"
        case .offline: "Offline"
        case .signInRequired: "Sign-in required"
        case .failed: "Could not read every list"
        case .empty:
            switch view { case .active: "No active access"; case .mine: "No open requests"; case .review: "All caught up" }
        }
    }

    private func detail(_ state: AppModel.AccessEmptyState) -> String? {
        switch state {
        case .noMatches: return "Try a different name or scope. The search covers this list only."
        case .loading: return nil
        case .offline, .signInRequired, .failed: return "Refresh to verify the latest status."
        case .empty:
            let unread = model.unreadableKinds(view)
            if view == .review, unread > 0 { return "Nothing waits on you in the lists this sign-in may read. \(unread) \(unread == 1 ? "is" : "are") not open to it." }
            switch view {
            case .active: return model.accessScope == nil ? "You hold no elevated access right now." : "No elevated access in this tenant right now."
            case .mine: return "Nothing is awaiting approval, scheduled or being provisioned."
            case .review: return "No request is waiting for your decision."
            }
        }
    }
}

/// A tenant's own page points at what waits on this user there; the list itself is in one place.
struct TenantReviewSummary: View {
    @Environment(AppModel.self) private var model
    let tenant: TenantKey

    var body: some View {
        let n = model.allApprovals.count { $0.tenantKey == tenant }
        if n > 0 {
            HStack(spacing: 8) {
                Image(systemName: "person.badge.clock").foregroundStyle(PanelTheme.attention).frame(width: 18).accessibilityHidden(true)
                Text("\(n) request\(n == 1 ? "" : "s") to review").font(.body.weight(.medium))
                Spacer(minLength: 6)
                Button("Show") { model.openReview(in: tenant) }.controlSize(.small)
                    .accessibilityLabel("Show requests to review in \(model.accessScopeLabel(tenant))")
            }
            .padding(.vertical, 6).padding(.leading, 12).padding(.trailing, PanelMetrics.trailingInset)
            .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.divider).frame(height: 1) }
        }
    }
}

extension View {
    /// Under a request's row, wherever it is listed: the confirmation, what went wrong, and how old the row is.
    func requestFooter(for assignment: ActiveAssignment?) -> some View { modifier(RequestRowFooter(assignment: assignment)) }
}

private struct RequestRowFooter: ViewModifier {
    @Environment(AppModel.self) private var model
    let assignment: ActiveAssignment?

    func body(content: Content) -> some View {
        if let a = assignment, a.status == .pendingApproval || a.status == .scheduled || a.status == .pendingProvisioning {
            let scheduled = a.status == .scheduled
            let role = model.role(for: a.roleKey) ?? model.standIn(for: a)
            let scope = RoleCaption.text(role: role, assignment: a, parent: model.subscriptionName(for: a.roleKey))
            VStack(alignment: .leading, spacing: 0) {
                content
                if let error = model.requestErrors[a.id] { line(error, PanelTheme.danger) }
                if let stale = model.staleCaption(model.source(of: a)) { line(stale, PanelTheme.attention) }
            }
            .inlineConfirmation(
                scheduled ? "Cancel schedule?" : "Withdraw request?",
                message: "\(role.displayName) · \(scope)\n\(model.accessScopeLabel(a.roleKey.tenantKey))\n"
                    + (scheduled ? "This activation will no longer start at \(AppModel.time(a.startDateTime))." : "This removes the pending request from the approval queue.")
                    + " Nothing that is active is affected.",
                confirmTitle: scheduled ? "Cancel schedule" : "Withdraw request",
                cancelTitle: scheduled ? "Keep schedule" : "Keep request",
                isPresented: Binding(get: { model.confirmingRequest == a.id }, set: { if !$0 { model.confirmingRequest = nil } })
            ) {
                Task { if scheduled { await model.cancelSchedule(a.id) } else { await model.cancelPending(a.id) } }
            }
        } else {
            content
        }
    }

    private func line(_ text: String, _ tint: Color) -> some View {
        Text(text).font(.caption).foregroundStyle(tint).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
            .padding(.leading, 44).padding(.trailing, 12).padding(.bottom, 6)
    }
}
