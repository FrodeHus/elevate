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
            if let phase = model.deactivationProgress[key], phase != .succeeded || successVisible {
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
        .task(id: model.deactivationProgress[key]) {
            successVisible = true
            if model.deactivationProgress[key] == .succeeded {
                try? await Task.sleep(for: .seconds(3))
                if !Task.isCancelled { successVisible = false }
            }
        }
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
                    if !hero {
                        Text(assignment?.endDateTime.flatMap { Countdown.remaining(until: $0, now: ctx.date) }.map(Countdown.label) ?? "")
                            .font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                            // Hugs its text: "46 min" and "7 h 58 min" differ too much for one fixed
                            // column, and a wide one pushed Deactivate into truncation in select mode.
                            .fixedSize().frame(minWidth: PanelMetrics.countdownWidth, alignment: .trailing)
                    }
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
                            Text("failed").font(.caption).foregroundStyle(.red)
                        }
                        if model.canExtendNow(key, now: ctx.date) {
                            if hero { extendButton(key).buttonStyle(.borderedProminent) } else { extendButton(key) }
                        }
                        Button("Deactivate") { Task { await model.deactivate(key) } }
                            .controlSize(.small)
                            .disabled(lockedFor > 0 || !model.isOnline)
                            .help(lockedFor > 0 ? "Can be deactivated in \(Int(lockedFor.rounded(.up))) s (Entra enforces 5 minutes)" : "Deactivate this role now")
                    }
                }
            }
        case .scheduled:
            let start = assignment?.startDateTime ?? .now
            TimelineView(.periodic(from: .now, by: 30)) { ctx in
                HStack(spacing: 8) {
                    Text("starts in \(Countdown.until(start, now: ctx.date))").font(.caption).foregroundStyle(.secondary)
                    Button("Cancel") { Task { await model.deactivate(key) } }.controlSize(.small).disabled(!model.isOnline)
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
            Text(m).font(.caption).foregroundStyle(.red).lineLimit(1)
        case nil:
            if let viewOnlyReason {
                Text("cannot activate").font(.caption).foregroundStyle(.secondary).help(viewOnlyReason)
            } else if expandedHere {
                collapseButton
            } else if allowActivate && !model.selectMode {
                // A collapsed card whose activation failed: the row says so; opening it shows why.
                if model.activationSessions[key]?.failed == true {
                    Text("failed").font(.caption).foregroundStyle(.red)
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

    private func extendButton(_ key: RoleKey) -> some View {
        Button("Extend") {
            if NSEvent.modifierFlags.contains(.option) {
                Task { if await !model.quickActivate(key) { model.expandActivation(key, in: place) } }
            } else { model.expandActivation(key, in: place) }
        }
        .controlSize(.small)
        .disabled(!model.isOnline)
        .help("Extend by activating again; Option-click to extend with the last reason")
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
