import SwiftUI
import ElevateCore

struct RoleRow: View {
    @Environment(AppModel.self) private var model
    let role: EligibleRole
    var subscriptionHeader = false
    var subscriptionID: String? = nil

    private var assignment: ActiveAssignment? { model.assignment(for: role.key) }
    private var viewOnlyReason: String? {
        role.key.scope.kind == .entraDirectory ? model.entraViewOnlyReason(for: role.key.tenantKey) : nil
    }

    var body: some View {
        let policyNotes = assignment == nil ? PolicyNotes.caption(for: role.policy) : nil
        let favorite = model.isFavorite(role.key)
        let favoritesFull = !favorite && !model.canPinAnotherProfile
        let actionTitle = favorite ? "Remove from favorites" : "Add to favorites"
        HStack(spacing: 8) {
            if model.selectMode {
                Toggle("", isOn: Binding(get: { model.selection.contains(role.key) }, set: { _ in model.toggleSelection(role.key) }))
                    .labelsHidden()
                    .accessibilityLabel("Select \(role.displayName)")
                    .disabled(viewOnlyReason != nil)
                    .help(viewOnlyReason ?? "")
            }
            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 6) {
                    RoleNameLabel(role.displayName, isPrivileged: model.isPrivileged(role.key)).font(.body)
                        .help(scopeTooltip ?? role.displayName)
                        .accessibilityHint(subscriptionHeader ? (role.detail ?? scopeTooltip ?? "") : "")
                    if model.isNewRole(role.key) {
                        Text("new").font(.caption2.weight(.medium))
                            .padding(.horizontal, 5).padding(.vertical, 1)
                            .background(Color.accentColor.opacity(0.18), in: Capsule())
                            .accessibilityLabel("New role")
                    }
                }
                if let subscriptionID {
                    Text((role.detail ?? "Subscription") + " · " + subscriptionID).font(.caption2).foregroundStyle(.secondary)
                        .lineLimit(1).truncationMode(.middle).help(scopeTooltip ?? role.detail ?? subscriptionID)
                } else if !subscriptionHeader, let detail = role.detail {
                    Text(detail).font(.caption2).foregroundStyle(.secondary).lineLimit(1).help(scopeTooltip ?? detail)
                }
                if let via = role.viaGroup {
                    Text(via == "group" ? "via group" : "via \(via)").font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                        .help("This eligibility is granted through a group; activating it activates the role for you")
                }
                if model.panelTab == .all, let caption = model.groupCaption(role.key) {
                    Text(caption).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                }
                if role.source == .manual { Text("manual").font(.caption2).foregroundStyle(.secondary) }
                if let notes = policyNotes {
                    Label(notes, systemImage: "lock").font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                        .help(PolicyNotes.explanation(for: role.policy) ?? "")
                        .accessibilityLabel("Policy: \(notes)")
                }
            }
            Spacer()
            AssignmentControls(key: role.key, assignment: assignment, viewOnlyReason: viewOnlyReason, policy: role.policy, place: .roleList)
            Button { toggleFavorite() } label: {
                Image(systemName: favorite ? "star.fill" : "star")
                    .foregroundStyle(favorite ? Color.orange : Color.secondary)
                    .frame(width: 20, height: 22).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .disabled(favoritesFull)
            .help(favoritesFull ? "The sidebar holds \(ProfilePins.limit) favorites and pinned profiles in total. Remove one first." : actionTitle)
            .accessibilityLabel(actionTitle + ", " + role.displayName)
        }
        .frame(minHeight: 26)
        .padding(.vertical, policyNotes == nil ? 2 : 5)
        .padding(.leading, 16)
        .padding(.trailing, 8)
        // In the gutter, not in the row: an active role's name starts where every other name does.
        .overlay(alignment: .leading) {
            if assignment != nil || model.deactivationProgress[role.key] != nil { statusDot.frame(width: 16) }
        }
        .background(Color.accentColor.opacity(expanded ? 0 : highlighted ? 0.25 : model.isNewRole(role.key) ? 0.08 : 0), in: RoundedRectangle(cornerRadius: 6))
        .padding(.horizontal, 4)
        .accessibilityAddTraits(highlighted ? .isSelected : [])
        .id(role.key) // the arrow keys scroll the highlighted row into view
        .contentShape(Rectangle())
        .activationCard(for: role.key, place: .roleList)
    }

    private func toggleFavorite() {
        let name = role.detail.map { "\(role.displayName) · \($0)" } ?? role.displayName
        model.setFavorite(role.key, name: name, !model.isFavorite(role.key))
    }

    private var highlighted: Bool { model.highlightedRole == role.key }
    private var expanded: Bool { model.expandedActivation == ActivationCardHost(key: role.key, place: .roleList) }

    private var statusDot: some View {
        RoleStatusIndicator(status: assignment?.status, deactivation: model.deactivationProgress[role.key],
                            propagating: model.isPropagating(role.key))
    }

    /// Azure captions are shortened to the scope's display name; the full ARM path is one hover away.
    private var scopeTooltip: String? {
        if case .azureResource(let scope, _) = role.key.scope { return scope }
        return nil
    }
}
