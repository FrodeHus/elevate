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

    var body: some View {
        HStack(spacing: 8) {
            if let phase = deactivation, phase != .succeeded || successVisible {
                DeactivationProgressLabel(phase: phase, showsIcon: false)
                if phase != .working && phase != .succeeded { forStatus }
            } else if model.inFlight.contains(key) {
                ActivationStatusIcon(phase: .working, direction: requestCaption == "withdrawing" ? .downward : .upward)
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

    /// What the request in flight is doing. A pending row can only withdraw (the chevrons point
    /// down for it); an active one can only extend, since deactivation has its own label.
    private var requestCaption: String {
        switch assignment?.status {
        case .pendingApproval: "withdrawing"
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
                        if model.canExtendNow(key, now: ctx.date) {
                            extendButtons(key)
                        }
                        if let reason = assignment.flatMap(model.deactivationUnavailableReason) {
                            // Said on the row, not only on hover: the target cannot be named, so there is no button.
                            Label("Use the portal", systemImage: "info.circle").font(.caption).foregroundStyle(.secondary)
                                .help(reason).accessibilityLabel("Deactivate is unavailable. \(reason)")
                        } else {
                            Button("Deactivate") { Task { if let assignment { await model.deactivate(assignment.id) } } }
                                .controlSize(.small)
                                .disabled(lockedFor > 0 || !model.isOnline)
                                .help(lockedFor > 0 ? "Can be deactivated in \(Int(lockedFor.rounded(.up))) s (Entra enforces 5 minutes)" : "Deactivate this role now")
                        }
                    }
                }
            }
        case .scheduled:
            let start = assignment?.startDateTime ?? .now
            TimelineView(.periodic(from: .now, by: 30)) { ctx in
                HStack(spacing: 8) {
                    Text("starts in \(Countdown.until(start, now: ctx.date))").font(.caption).foregroundStyle(.secondary)
                    Button("Cancel") { Task { if let assignment { await model.deactivate(assignment.id) } } }.controlSize(.small).disabled(!model.isOnline)
                        .help("Cancel this scheduled activation")
                }
            }
        case .pendingApproval:
            Text("awaiting approval").font(.caption).foregroundStyle(.secondary)
            Button("Cancel") { Task { await model.cancelPending(key) } }
                .controlSize(.small).disabled(!model.isOnline).help("Withdraw this request")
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

    /// Extend re-uses the last duration and reason in one click, falling back to the form when
    /// they cannot be re-used; Change opens the form.
    @ViewBuilder private func extendButtons(_ key: RoleKey) -> some View {
        let summary = model.extendSummary(for: key)
        let extend = Button("Extend") {
            Task { if await !model.quickActivate(key) { model.expandActivation(key, in: place) } }
        }
        .controlSize(.small).disabled(!model.isOnline)
        .help(summary.map { "Extend with the last settings: \($0)" } ?? "Extend by activating again")
        if hero { extend.buttonStyle(.borderedProminent) } else { extend }
        // The form is the only way when nothing can be re-used: a second button would do the same.
        if summary != nil {
            Button { model.expandActivation(key, in: place) } label: {
                // A row has no room for a third word; the card does.
                if hero { Text("Change…") } else { Image(systemName: "slider.horizontal.3") }
            }
            .controlSize(.small).disabled(!model.isOnline)
            .accessibilityLabel("Change duration or reason").help("Extend with a different duration or reason")
        }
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
