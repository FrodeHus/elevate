import SwiftUI
import ElevateCore

/// One incoming request in full, then the decision on it. The request stays in view while the
/// reason is written, and nothing is sent by Return: only the button with the verb on it decides.
struct DecisionView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    let key: ApprovalKey

    private enum Step: Equatable { case details, decide(approve: Bool), done(String) }

    @State private var step = Step.details
    /// What was on screen when the reviewer started to decide: the decision is sent for exactly this.
    @State private var reviewed: ApprovalRequest?
    /// One reason per decision: what was typed for a denial never ends up on an approval.
    @State private var approveReason = ""
    @State private var denyReason = ""
    @State private var running = false
    @State private var reasonHeight: CGFloat = 0
    @State private var refreshing = false
    @FocusState private var reasonFocused: Bool

    /// Looked up in the unfiltered set so an active panel search never hides the request shown here.
    private var live: ApprovalRequest? { model.approval(key) }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            if case .done(let message) = step {
                finished(message)
            } else if model.identity(key.tenantKey.identityId) == nil || model.tenant(key.tenantKey) == nil {
                closing("That account or tenant is no longer in Elevate. Nothing was sent.")
            } else if let request = running ? reviewed : live {
                content(request)
            } else {
                closing(AppModel.noLongerPending)
            }
        }
        .padding(16)
        .frame(width: 460)
        .navigationTitle(title)
        .onChange(of: live) { _, now in
            // A refresh that brings the same request leaves the draft alone; a changed one is read again first.
            guard case .decide = step, !running, let now, now != reviewed else { return }
            model.approvalErrors[key] = AppModel.requestChanged
            step = .details
        }
        .onDisappear { reset() }
    }

    private var title: String {
        switch step {
        case .decide(let approve): approve ? "Approve request" : "Deny request"
        case .details, .done: "Review request"
        }
    }

    private func reset() {
        step = .details; reviewed = nil; approveReason = ""; denyReason = ""
    }

    // MARK: The request

    @ViewBuilder private func content(_ r: ApprovalRequest) -> some View {
        Text(title).font(.title3.bold()).accessibilityAddTraits(.isHeader)
        details(r)
        reason(r)
        if let problem = blocked { blockedNotice(problem) }
        if let error = model.approvalErrors[key] {
            Label(error, systemImage: "exclamationmark.triangle")
                .font(.callout).foregroundStyle(PanelTheme.danger).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
        }
        if case .decide(let approve) = step { decision(r, approve: approve) } else { choices(r) }
    }

    private func details(_ r: ApprovalRequest) -> some View {
        // A grid, not stacked LabeledContent: the labels line up in one column and the values on one edge.
        Grid(alignment: .leadingFirstTextBaseline, horizontalSpacing: 10, verticalSpacing: 5) {
            detailRow("Requester", r.requesterName, bold: true)
            detailRow(r.kind == .group ? "Group" : "Role", r.targetName)
            detailRow("Scope", model.approvalScopeText(r))
            if let reference = r.exactReference { detailRow(r.kind == .group || r.kind == .appRole ? "ID" : "Path", reference, mono: true) }
            detailRow("Deciding as", model.identity(key.tenantKey.identityId)?.upn ?? key.tenantKey.identityId)
            detailRow("Tenant", model.approvalTenantName(r))
            detailRow("Request", r.action.title)
            detailRow("Duration", r.requestedDuration.map { Countdown.label($0) } ?? "Not stated")
            detailRow("Submitted", r.createdAt?.formatted(date: .abbreviated, time: .shortened) ?? "Time unavailable")
        }
        .textSelection(.enabled)
    }

    private func detailRow(_ label: String, _ value: String, bold: Bool = false, mono: Bool = false) -> some View {
        GridRow {
            Text(label).foregroundStyle(.secondary).gridColumnAlignment(.trailing)
            Text(value).font(mono ? .callout.monospaced() : bold ? .body.bold() : .body)
                .fixedSize(horizontal: false, vertical: true)
        }
        .accessibilityElement(children: .combine)
    }

    /// The requester's words, as plain text and apart from what the reviewer types.
    private func reason(_ r: ApprovalRequest) -> some View {
        let given = r.justification?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return VStack(alignment: .leading, spacing: 4) {
            Text("Requester’s reason").font(.caption).foregroundStyle(.secondary)
            // As tall as the text, up to a limit: a long reason scrolls and the buttons stay in view.
            ScrollView {
                Text(given.isEmpty ? "No reason provided" : given)
                    .foregroundStyle(given.isEmpty ? .secondary : .primary).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { reasonHeight = $0 }
            }
            .scrollBounceBehavior(.basedOnSize)
            .frame(height: min(max(reasonHeight, 16), 180))
        }
        .padding(10)
        .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 6))
        .accessibilityElement(children: .contain)
    }

    // MARK: Freshness

    private var blocked: String? {
        let source = model.source(of: key)
        guard !running, !model.canAct(on: source) else { return nil }
        if !model.isOnline { return "Offline. Reconnect to make changes." }
        let read = model.staleCaption(source).map { " \($0)." } ?? ""
        return model.accessProblem(source) == .signIn ? "Sign in again before making changes.\(read)" : "Refresh before making changes.\(read)"
    }

    private func blockedNotice(_ text: String) -> some View {
        HStack {
            Label(text, systemImage: "clock.badge.exclamationmark").font(.callout).foregroundStyle(PanelTheme.attention)
                .fixedSize(horizontal: false, vertical: true)
            Spacer()
            if refreshing { ProgressView().controlSize(.small) }
            Button("Refresh") {
                refreshing = true
                Task { await model.refresh(key.tenantKey, kinds: [key.kind]); refreshing = false }
            }
            .disabled(refreshing || !model.isOnline)
        }
    }

    // MARK: Steps

    @ViewBuilder private func choices(_ r: ApprovalRequest) -> some View {
        if let reason = r.portalReason {
            let portal = r.kind == .azureResource ? AdminPortal.azure : .entra
            Text("\(reason) Open Privileged Identity Management, then Approve requests.")
                .fixedSize(horizontal: false, vertical: true)
            HStack {
                Button("Close") { dismiss() }.keyboardShortcut(.cancelAction)
                Spacer()
                Button("Open \(portal.title)") { NSWorkspace.shared.open(portal.url(tenantId: key.tenantKey.tenantId)) }
            }
        } else {
            HStack {
                Button("Close") { dismiss() }.keyboardShortcut(.cancelAction)
                Spacer()
                Button("Deny…") { begin(r, approve: false) }.disabled(blocked != nil)
                Button("Approve…") { begin(r, approve: true) }.buttonStyle(.borderedProminent).disabled(blocked != nil)
            }
        }
    }

    private func begin(_ r: ApprovalRequest, approve: Bool) {
        reviewed = r
        model.approvalErrors[key] = nil
        step = .decide(approve: approve)
        reasonFocused = true
    }

    @ViewBuilder private func decision(_ r: ApprovalRequest, approve: Bool) -> some View {
        let text = approve ? $approveReason : $denyReason
        let blank = text.wrappedValue.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        VStack(alignment: .leading, spacing: 4) {
            Text(approve ? "Your reason (optional)" : "Your reason (required)")
            TextField("", text: text, axis: .vertical).lineLimit(3...6).labelsHidden()
                .textFieldStyle(.roundedBorder)
                .focused($reasonFocused).disabled(running)
                .accessibilityLabel(approve ? "Your reason, optional" : "Your reason, required")
        }
        HStack {
            Button("Back") { step = .details }.keyboardShortcut(.cancelAction).disabled(running)
            Spacer()
            if running { ProgressView().controlSize(.small); Text("Sending…").foregroundStyle(.secondary) }
            Button(approve ? "Approve" : "Deny") { submit(approve: approve) }
                .buttonStyle(.borderedProminent).tint(approve ? PanelTheme.primary : PanelTheme.critical)
                .disabled(running || blocked != nil || (!approve && blank))
                .accessibilityLabel("\(approve ? "Approve" : "Deny") \(r.targetName) for \(r.requesterName)")
        }
    }

    private func submit(approve: Bool) {
        guard !running, let reviewed else { return }
        running = true
        Task {
            let outcome = await model.decide(reviewed, approve: approve, justification: approve ? approveReason : denyReason)
            // A sign-in prompt may have taken the focus to the browser.
            NSApp.activate(ignoringOtherApps: true)
            running = false
            switch outcome {
            case .submitted: finish(approve ? "Approval submitted" : "Denial submitted")
            case .noLongerPending: finish(AppModel.noLongerPending)
            case .changed: step = .details; announce(AppModel.requestChanged)
            case .failed: announce(model.approvalErrors[key] ?? "The decision was not sent.")
            }
        }
    }

    private func finish(_ message: String) {
        approveReason = ""; denyReason = ""
        step = .done(message)
        announce(message)
    }

    private func announce(_ message: String) { AccessibilityNotification.Announcement(message).post() }

    // MARK: Endings

    @ViewBuilder private func finished(_ message: String) -> some View {
        Text(message).font(.title3.bold())
        if message == "Approval submitted" {
            Text("The requester has access only after every approval stage is complete and the service has provisioned it.")
                .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        closeButton
    }

    @ViewBuilder private func closing(_ message: String) -> some View {
        Text(message).fixedSize(horizontal: false, vertical: true)
        closeButton
    }

    private var closeButton: some View {
        HStack { Spacer(); Button("Close") { dismiss() }.keyboardShortcut(.cancelAction) }
    }
}
