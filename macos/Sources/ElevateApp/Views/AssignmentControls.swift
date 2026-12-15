import SwiftUI
import AppKit
import ElevateCore

/// Trailing controls for one assignment, shared by the role rows and the "Active now" summary.
struct AssignmentControls: View {
    @Environment(AppModel.self) private var model
    let key: RoleKey
    let assignment: ActiveAssignment?
    var viewOnlyReason: String? = nil
    /// Policy of the role behind this assignment; Extend is withheld when it needs approval.
    var policy: RolePolicy = .manualDefault
    /// The summary never offers Activate (its rows are already active or pending).
    var allowActivate: Bool = true
    /// Drawn inside the expiring-soon card: the card shows the time left, and Extend is the prominent button.
    var hero = false
    /// Which of the role's rows this is: the activation card opens under the one that was clicked.
    var place: ActivationCardPlace = .roleList

    @State private var successVisible = true
    /// Deactivate asks first, in the row. Row-local: a row that scrolls away comes back unasked.
    @State private var confirmingDeactivate = false
    @FocusState private var cancelFocused: Bool

    var body: some View {
        HStack(spacing: 8) {
            if let phase = deactivation, phase != .succeeded || successVisible {
                DeactivationProgressLabel(phase: phase, showsIcon: false)
                if phase != .working && phase != .succeeded { forStatus }
            } else if model.inFlight.contains(key) {
                ActivationStatusIcon(phase: .working, direction: assignment?.status == .pendingApproval || assignment?.status == .scheduled ? .downward : .upward)
                Text(requestCaption).font(.caption).foregroundStyle(.secondary)
                // The form hides Cancel while it runs; this is the way to put it away.
                if expandedHere { collapseButton }
            } else {
                forStatus
            }
        }
        .task(id: deactivation) {
            successVisible = true
            if deactivation == .succeeded {
                try? await Task.sleep(for: .seconds(3))
                if !Task.isCancelled { successVisible = false }
            }
        }
    }

    /// This line's own deactivation: a sibling instance of the same role shows none of it.
    private var deactivation: DeactivationPhase? {
        if let assignment { return model.deactivationPhase(for: assignment) }
        return model.active.instances(for: key).isEmpty ? model.deactivationProgress[key] : nil
    }

    /// What the request in flight is doing. A pending or scheduled row can only be called off (the
    /// chevrons point down for it); an active one can only extend, since deactivation has its own label.
    private var requestCaption: String {
        switch assignment?.status {
        case .pendingApproval: "withdrawing"
        case .scheduled: "canceling"
        case .active: "extending"
        default: "activating"
        }
    }

    /// This row hosts the open activation card.
    private var expandedHere: Bool { model.expandedActivation == ActivationCardHost(key: key, place: place) }

    /// Stands in for Activate or Extend while the card is open.
    private var collapseButton: some View {
        Button { model.collapseActivation() } label: { Image(systemName: "chevron.up") }
            .buttonStyle(.borderless).controlSize(.small)
            .accessibilityLabel("Collapse").help("Collapse; what you typed is kept")
    }

    @ViewBuilder private var forStatus: some View {
        switch assignment?.status {
        case .active:
            let start = assignment?.startDateTime ?? .distantPast
            TimelineView(.periodic(from: .now, by: 1)) { ctx in
                let lockedFor = 300 - ctx.date.timeIntervalSince(start)
                HStack(spacing: 8) {
                    if !hero, let assignment { RemainingTime(assignment: assignment) }
                    // PIM calls it active; only a probe can call it usable. The countdown stays —
                    // the clock started when PIM recorded the activation — but the row says which.
                    if let note = model.propagationNote(for: key) {
                        Text(note).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                            .help(model.propagationTooltip(for: key) ?? "")
                    }
                    if expandedHere {
                        // Deactivate steps aside while the Extend card is open.
                        collapseButton
                    } else {
                        // A collapsed Extend that failed: the row says so, as an eligible row does.
                        if model.activationSessions[key]?.failed == true {
                            Text("failed").font(.caption).foregroundStyle(PanelTheme.danger)
                        }
                        if confirmingDeactivate, let assignment {
                            // Asked on the assignment's own row: the role, scope and time left it names are the target.
                            Text("End this access now?").font(.caption)
                            Button("Cancel") { confirmingDeactivate = false }
                                .controlSize(.small).keyboardShortcut(.cancelAction).focused($cancelFocused)
                                .onAppear { cancelFocused = true; model.confirmationOpened() }
                                .onDisappear { model.confirmationClosed() }
                            Button("Deactivate", role: .destructive) {
                                confirmingDeactivate = false
                                Task { await model.deactivate(assignment.id) }
                            }
                            .controlSize(.small).tint(PanelTheme.critical).disabled(!model.isOnline)
                            .accessibilityLabel("Deactivate \(model.summaryName(for: key))")
                            .help("Ends exactly this assignment. Other assignments stay as they are")
                        } else {
                            if model.canExtendNow(key, now: ctx.date) {
                                extendButtons(key)
                            }
                            if let reason = assignment.flatMap(model.deactivationUnavailableReason) {
                                // Said on the row, not only on hover: the target cannot be named, so there is no button.
                                Label("Use the portal", systemImage: "info.circle").font(.caption).foregroundStyle(.secondary)
                                    .help(reason).accessibilityLabel("Deactivate is unavailable. \(reason)")
                            } else {
                                Button("Deactivate") { confirmingDeactivate = true }
                                    .controlSize(.small)
                                    .disabled(lockedFor > 0 || !model.isOnline)
                                    .help(lockedFor > 0 ? "Can be deactivated in \(Int(lockedFor.rounded(.up))) s (Entra enforces 5 minutes)" : "Deactivate this role; you confirm first")
                            }
                        }
                    }
                }
            }
        case .scheduled:
            let start = assignment?.startDateTime ?? .now
            TimelineView(.periodic(from: .now, by: 30)) { ctx in
                HStack(spacing: 8) {
                    Text("in \(Countdown.until(start, now: ctx.date))").font(.caption).foregroundStyle(.secondary).fixedSize()
                        .accessibilityLabel("Starts in \(Countdown.until(start, now: ctx.date))")
                    if let assignment, start > ctx.date {
                        callOffButton("Cancel schedule…", assignment, help: "Cancel this scheduled activation; you confirm first. Nothing that is active is affected")
                    }
                }
            }
        case .pendingApproval:
            Text("awaiting approval").font(.caption).foregroundStyle(.secondary).fixedSize()
            if let assignment {
                callOffButton("Withdraw…", assignment, help: "Withdraw this request; you confirm first. Nothing that is active is affected")
            }
        case .pendingProvisioning:
            ProgressView().controlSize(.small)
            Text("provisioning").font(.caption).foregroundStyle(.secondary)
        case .failed(let m):
            Text(m).font(.caption).foregroundStyle(PanelTheme.danger).lineLimit(1)
        case nil:
            if let viewOnlyReason {
                Text("cannot activate").font(.caption).foregroundStyle(.secondary).help(viewOnlyReason)
            } else if expandedHere {
                collapseButton
            } else if allowActivate && !model.selectMode {
                // A collapsed card whose activation failed: the row says so; opening it shows why.
                if model.activationSessions[key]?.failed == true {
                    Text("failed").font(.caption).foregroundStyle(PanelTheme.danger)
                }
                Button(PolicyNotes.actionTitle(for: policy)) {
                    if NSEvent.modifierFlags.contains(.option) {
                        Task { if await !model.quickActivate(key) { model.expandActivation(key, in: place) } }
                    } else { model.expandActivation(key, in: place) }
                }
                .controlSize(.small).disabled(!model.isOnline)
                .help(policy.requiresApproval
                      ? "Request activation; an approver must accept it first. Option-click to request with the last reason and duration"
                      : "Activate this role. Option-click to activate with the last reason and duration")
                .modifier(ActivationHighlight(highlighted: model.highlightedRole == key, enabled: model.isOnline))
            }
        }
    }

    /// Withdraw or Cancel schedule: asked under the row, where account, tenant, role and scope fit (`RequestRowFooter`).
    private func callOffButton(_ title: String, _ assignment: ActiveAssignment, help: String) -> some View {
        Button(title) { model.confirmingRequest = assignment.id }
            .controlSize(.small).fixedSize()
            .disabled(!model.canAct(on: model.source(of: assignment)))
            .help(help)
            .accessibilityLabel("\(title.dropLast()), \(model.summaryName(for: key))")
    }

    /// Extend ends the current access first, so it always opens its review: no one-click path.
    @ViewBuilder private func extendButtons(_ key: RoleKey) -> some View {
        let extend = Button("Extend") { model.expandActivation(key, in: place) }
            .controlSize(.small).disabled(!model.isOnline)
            .help("Review ending this access and requesting it again")
        if hero { extend.buttonStyle(.borderedProminent) } else { extend }
    }
}

/// Keep hover tracking on a stable container when the native button style changes.
private struct ActivationHighlight: ViewModifier {
    let highlighted: Bool
    let enabled: Bool
    @State private var hovering = false

    func body(content: Content) -> some View {
        HStack(spacing: 0) {
            if highlighted || (enabled && hovering) {
                content.buttonStyle(.borderedProminent)
            } else {
                content.buttonStyle(.bordered)
            }
        }
        .onHover { hovering = $0 }
    }
}
