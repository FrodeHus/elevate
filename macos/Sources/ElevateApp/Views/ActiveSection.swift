import SwiftUI
import ElevateCore

/// One assignment instance in Active access: the role, where it applies and how it is held, the
/// time left and its own Deactivate. A request still on its way uses the same line.
struct ActiveRow: View {
    @Environment(AppModel.self) private var model
    let assignment: ActiveAssignment
    /// Name the account and tenant on the row, for a list with no headings above it.
    var showsOwner = false

    var body: some View {
        let key = assignment.roleKey
        let role = model.role(for: key) ?? model.standIn(for: assignment)
        // No heading above names the subscription here, so the line does.
        let caption = RoleCaption.text(role: role, assignment: assignment, parent: model.subscriptionName(for: key))
        let tenant = model.tenant(key.tenantKey)?.displayName ?? key.tenantId
        let account = model.identity(key.identityId)?.upn ?? key.identityId
        HStack(spacing: 8) {
            PrivilegeMark(isPrivileged: model.isPrivileged(key))
            VStack(alignment: .leading, spacing: 1) {
                Text(role.displayName).font(.body.weight(.medium)).lineLimit(1)
                    .accessibilityLabel("\(role.displayName)\(model.isPrivileged(key) ? ", privileged role" : ""), \(caption), \(tenant), \(account)")
                Text(caption).font(.caption).foregroundStyle(.secondary).lineLimit(showsOwner ? nil : 1).truncationMode(.middle)
                    .accessibilityHidden(true)
                if showsOwner {
                    Text("\(tenant) · \(account)").font(.caption).foregroundStyle(.secondary)
                        .fixedSize(horizontal: false, vertical: true).accessibilityHidden(true)
                    if assignment.status == .scheduled {
                        Text("Starts \(assignment.startDateTime.formatted(date: .abbreviated, time: .shortened))")
                            .font(.caption).foregroundStyle(PanelTheme.accent)
                    }
                }
            }
            Spacer(minLength: 6)
            AssignmentControls(key: key, assignment: assignment, policy: role.policy, allowActivate: false, place: .activeNow)
        }
        .frame(minHeight: 36)
        .padding(.vertical, 3)
        .padding(.leading, 22)
        .padding(.trailing, PanelMetrics.trailingInset)
        .overlay(alignment: .leading) { if showsStatus { statusDot.frame(width: 22) } }
        .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.divider).frame(height: 1).padding(.leading, 12) }
        .requestFooter(for: assignment)
        .activationCard(for: key, place: .activeNow)
    }

    private var deactivation: DeactivationPhase? { model.deactivationPhase(for: assignment) }
    private var showsStatus: Bool { deactivation != nil || assignment.status != .active || model.isPropagating(assignment.roleKey) }

    private var statusDot: some View {
        RoleStatusIndicator(status: assignment.status, deactivation: deactivation, propagating: model.isPropagating(assignment.roleKey))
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
            case .active: propagating ? AnyView(Circle().strokeBorder(PanelTheme.active, lineWidth: 1.5)) : AnyView(Circle().fill(PanelTheme.active))
            case .scheduled: Circle().fill(.blue)
            // Orange, not yellow: system yellow is close to invisible on a light ground.
            case .pendingApproval, .pendingProvisioning: Circle().fill(PanelTheme.attention)
            case .failed: Circle().fill(PanelTheme.danger)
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
