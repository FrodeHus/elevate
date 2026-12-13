import SwiftUI
import ElevateCore

/// Pinned "Active access" summary across all accounts and tenants, or one tenant's.
struct ActiveSection: View {
    @Environment(AppModel.self) private var model
    var tenant: TenantKey?
    /// Home draws its first row as the extend card.
    var showsHero = false

    var body: some View {
        // Rows come straight from the model, including ones just deactivated: a view-held copy
        // synced by a task never populated inside the panel's LazyVStack, which does not realise
        // an empty conditional (or a zero-height sibling), so the section stayed hidden.
        let rows = model.activeRows(in: tenant)
        if !rows.isEmpty {
            Section {
                if !model.collapsedActive {
                    ForEach(rows) { a in
                        if showsHero && a.id == rows.first?.id {
                            // On the clock: the card appears the second Extend applies, not at the next refresh.
                            TimelineView(.periodic(from: .now, by: 1)) { ctx in
                                if model.canExtendNow(a.roleKey, now: ctx.date) { ActiveHeroCard(assignment: a) } else { ActiveRow(assignment: a) }
                            }
                        } else {
                            ActiveRow(assignment: a)
                        }
                    }
                }
            } header: {
                ActiveHeader(count: model.activeAssignments(in: tenant).count)
            }
        }
    }
}

struct ActiveHeader: View {
    @Environment(AppModel.self) private var model
    let count: Int
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    var body: some View {
        PinnedSectionHeader(title: "Active access", accessibilityName: "active access", count: count, tint: .green,
                            expanded: !model.collapsedActive, onToggle: { withAnimation(reduceMotion ? nil : .snappy) { model.toggleActive() } })
    }
}

struct ActiveRow: View {
    @Environment(AppModel.self) private var model
    let assignment: ActiveAssignment

    var body: some View {
        let key = assignment.roleKey
        HStack(spacing: 8) {
            statusDot
            VStack(alignment: .leading, spacing: 1) {
                RoleNameLabel(model.summaryName(for: key), isPrivileged: model.isPrivileged(key)).font(.body)
                Text("\(model.tenant(key.tenantKey)?.displayName ?? key.tenantId) · \(model.identity(key.identityId)?.upn ?? key.identityId)")
                    .font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                if assignment.status == .active, let end = assignment.endDateTime, end > assignment.startDateTime {
                    TimelineView(.periodic(from: .now, by: 15)) { context in
                        let seconds = end.timeIntervalSince(context.date)
                        let fraction = min(1, max(0, seconds / end.timeIntervalSince(assignment.startDateTime)))
                        ProgressView(value: fraction)
                            .progressViewStyle(.linear).controlSize(.mini)
                            .tint(seconds <= 600 ? .orange : .green)
                            .frame(maxWidth: 160).accessibilityLabel("Time remaining")
                    }
                }
            }
            Spacer()
            AssignmentControls(key: key, assignment: assignment, policy: model.role(for: key)?.policy ?? .manualDefault, allowActivate: false, place: .activeNow)
        }
        .frame(minHeight: 28)
        .padding(.vertical, 3)
        .padding(.leading, PanelMetrics.headerInset)
        .padding(.trailing, PanelMetrics.trailingInset)
        .activationCard(for: key, place: .activeNow)
    }

    private var statusDot: some View {
        RoleStatusIndicator(status: assignment.status, deactivation: model.deactivationProgress[assignment.roleKey],
                            propagating: model.isPropagating(assignment.roleKey))
    }
}

/// The soonest-expiring role when Extend applies: the time left up front, Extend as the primary action.
struct ActiveHeroCard: View {
    @Environment(AppModel.self) private var model
    let assignment: ActiveAssignment

    var body: some View {
        let key = assignment.roleKey
        VStack(alignment: .leading, spacing: 4) {
        HStack(alignment: .center, spacing: 8) {
            VStack(alignment: .leading, spacing: 2) {
                RoleNameLabel(model.summaryName(for: key), isPrivileged: model.isPrivileged(key)).font(.body.weight(.semibold))
                Text("\(model.tenant(key.tenantKey)?.displayName ?? key.tenantId) · \(model.identity(key.identityId)?.upn ?? key.identityId)")
                    .font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                TimelineView(.periodic(from: .now, by: 1)) { ctx in
                    Text(assignment.endDateTime.flatMap { Countdown.remaining(until: $0, now: ctx.date) }.map(Countdown.label) ?? "")
                        .font(.title2.monospacedDigit().weight(.semibold))
                }
            }
            Spacer(minLength: 4)
            AssignmentControls(key: key, assignment: assignment, policy: model.role(for: key)?.policy ?? .manualDefault,
                               allowActivate: false, hero: true, place: .activeNow)
                // Three buttons: the captions beside them give way, never a button's own label.
                .fixedSize().layoutPriority(1)
        }
            // Under the row, at the card's full width: beside three buttons there is no room for a reason.
            if let summary = model.extendSummary(for: key) {
                Text("Extend re-uses \(summary)").font(.caption).foregroundStyle(.secondary)
                    .lineLimit(1).truncationMode(.tail).help(summary)
            }
        }
        .padding(10)
        .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(.orange, lineWidth: 1.5))
        .padding(.horizontal, PanelMetrics.headerInset).padding(.vertical, 6)
        .activationCard(for: key, place: .activeNow)
    }
}

/// The 8 pt status glyph shared by role rows and the "Active access" summary. Colour is the cue for
/// sighted users; VoiceOver gets the state as a label instead of silence.
struct StatusDot: View {
    let status: ActiveAssignment.Status?
    /// Active as far as PIM is concerned, but the access is not confirmed to work yet.
    var propagating = false

    var body: some View {
        Group {
            switch status {
            // Hollow while it propagates: the same green, because it is active, but open because
            // the access behind it is not there yet. Filling it would be the lie this removes.
            case .active: propagating ? AnyView(Circle().strokeBorder(.green, lineWidth: 1.5)) : AnyView(Circle().fill(.green))
            case .scheduled: Circle().fill(.blue)
            // Orange, not yellow: system yellow is close to invisible on a light ground.
            case .pendingApproval, .pendingProvisioning: Circle().fill(.orange)
            case .failed: Circle().fill(.red)
            case nil: Circle().stroke(.secondary)
            }
        }
        .frame(width: 8, height: 8)
        .accessibilityLabel(label)
    }

    private var label: String {
        switch status {
        case .active: propagating ? "Active, not in effect yet" : "Active"
        case .scheduled: "Scheduled"
        case .pendingApproval: "Awaiting approval"
        case .pendingProvisioning: "Provisioning"
        case .failed: "Failed"
        case nil: "Eligible"
        }
    }
}
