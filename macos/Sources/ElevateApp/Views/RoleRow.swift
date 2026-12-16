import SwiftUI
import ElevateCore

/// One line of a browse list: an eligibility with its Activate button, or one assignment instance
/// in its place with the time left and Deactivate. Title, then scope name, scope type and source.
struct RoleRow: View {
    @Environment(AppModel.self) private var model
    let row: BrowseRow
    /// The subscription's name for a scope beneath one, when no heading above the row says it.
    var parent: String? = nil
    /// The scope's own name is in the heading right above: the caption starts at its type.
    var underHeading = false
    /// Extra text for a subscription that shares its name with another.
    var subscriptionID: String? = nil
    /// The first line of its role: it carries the scroll anchor and hosts the activation card.
    var isFirst = true
    @State private var hovering = false

    init(row: BrowseRow, parent: String? = nil, underHeading: Bool = false, subscriptionID: String? = nil, isFirst: Bool = true) {
        self.row = row
        self.parent = parent
        self.underHeading = underHeading
        self.subscriptionID = subscriptionID
        self.isFirst = isFirst
    }

    init(role: EligibleRole) { self.init(row: BrowseRow(role: role, assignment: nil)) }

    private var role: EligibleRole { row.role }
    private var assignment: ActiveAssignment? { row.assignment }
    private var viewOnlyReason: String? {
        role.key.scope.kind == .entraDirectory ? model.entraViewOnlyReason(for: role.key.tenantKey) : nil
    }

    /// "Production · Subscription · Direct"; under its own heading, "Subscription · Direct".
    private var caption: String {
        var text = RoleCaption.text(role: role, assignment: assignment, parent: parent)
        if underHeading, let cut = text.range(of: " · ") { text = String(text[cut.upperBound...]) }
        if let subscriptionID { text += " · " + subscriptionID }
        return text
    }

    /// Everything a reader needs without the headings around the row.
    private var spokenContext: String {
        let tenant = model.tenant(role.key.tenantKey)?.displayName ?? role.key.tenantId
        let account = model.identity(role.key.identityId)?.upn ?? role.key.identityId
        return "\(RoleCaption.text(role: role, assignment: assignment, parent: model.subscriptionName(for: role.key))), \(tenant), \(account)"
    }

    var body: some View {
        let labels = assignment == nil ? PolicyNotes.labels(for: role.policy) : []
        HStack(spacing: 8) {
            if model.selectMode {
                SelectionCheckbox(state: selected ? .all : .none, label: "Select \(role.displayName), \(spokenContext)") { model.toggleSelection(role.key) }
                    .disabled(!selectable)
                    .opacity(selectable ? 1 : 0.35)
                    .help(viewOnlyReason ?? (selectable ? "" : "Active without an eligibility: there is nothing to activate again"))
            }
            PrivilegeMark(isPrivileged: model.isPrivileged(role.key))
            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 6) {
                    Text(role.displayName).font(.body.weight(.medium)).lineLimit(1)
                        .accessibilityLabel("\(role.displayName)\(model.isPrivileged(role.key) ? ", privileged role" : ""), \(spokenContext)")
                    ForEach(labels, id: \.self) { label in
                        PanelPill(text: label)
                            .help(PolicyNotes.explanation(for: role.policy) ?? "")
                            .accessibilityLabel("Requires \(label)")
                    }
                    if model.isNewRole(role.key) {
                        Text("new").font(.caption2.weight(.medium))
                            .padding(.horizontal, 5).padding(.vertical, 1)
                            .background(Color.accentColor.opacity(0.18), in: Capsule())
                            .accessibilityLabel("New role")
                    }
                }
                Text(caption).font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                    .help(scopePath ?? caption)
                    .accessibilityHidden(true)   // spoken with the title
            }
            Spacer(minLength: 6)
            if model.selectMode {
                // No per-row actions or star while selecting: only where the role stands.
                SelectionStateLabel(key: role.key, assignment: assignment, showsReady: false)
            } else {
                AssignmentControls(key: role.key, assignment: assignment, viewOnlyReason: viewOnlyReason, policy: role.policy, place: .roleList)
                FavoriteStar(role: role, rowHovered: hovering, context: spokenContext)
            }
        }
        .frame(minHeight: 34)
        .padding(.vertical, 2)
        .padding(.leading, 18)
        .padding(.trailing, 8)
        // In the gutter: a waiting, failed or just-deactivated state. Active access shows its ring instead.
        .overlay(alignment: .leading) { if showsStatus { statusDot.frame(width: 18) } }
        .background(Color.accentColor.opacity(expanded ? 0 : highlighted ? 0.25 : model.selectMode && selected ? 0.16 : hovering ? 0.06 : model.isNewRole(role.key) ? 0.08 : 0),
                    in: RoundedRectangle(cornerRadius: 6))
        .padding(.horizontal, 4)
        .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.divider).frame(height: 1).padding(.leading, 40) }
        .onHover { hovering = $0 }
        .accessibilityAddTraits(highlighted ? .isSelected : [])
        .requestFooter(for: assignment)
        .modifier(RoleAnchor(key: role.key, isFirst: isFirst))
        .contentShape(Rectangle())
        // The whole line is the checkbox while selecting; the checkbox itself takes its own clicks.
        // Only while selecting: outside it the row carries no gesture of its own, as before.
        .gesture(TapGesture().onEnded { model.toggleSelection(role.key) }, including: model.selectMode ? .all : .subviews)
    }

    private var selected: Bool { model.selection.contains(role.key) }
    /// A checked row can always be unchecked, whatever became of its eligibility.
    private var selectable: Bool { selected || model.canSelect(role.key) }

    private var deactivation: DeactivationPhase? {
        if let assignment { return model.deactivationPhase(for: assignment) }
        // The eligibility's own line confirms a deactivation only when no other instance is left to speak for it.
        return model.active.instances(for: role.key).isEmpty ? model.deactivationProgress[role.key] : nil
    }

    private var showsStatus: Bool {
        if deactivation != nil { return true }
        guard let assignment else { return false }
        return assignment.status != .active || model.isPropagating(role.key)
    }

    private var highlighted: Bool { isFirst && model.highlightedRole == role.key }
    private var expanded: Bool { isFirst && model.expandedActivation == ActivationCardHost(key: role.key, place: .roleList) }

    private var statusDot: some View {
        RoleStatusIndicator(status: assignment?.status, deactivation: deactivation, propagating: model.isPropagating(role.key))
    }

    /// Azure captions name the scope; the full ARM path is in the tooltip and in search.
    private var scopePath: String? {
        if case .azureResource(let scope, _) = role.key.scope { return scope }
        return nil
    }
}

/// The arrow keys scroll to a role and its activation card opens under it: once per role, on its first line.
private struct RoleAnchor: ViewModifier {
    let key: RoleKey
    let isFirst: Bool
    func body(content: Content) -> some View {
        if isFirst { content.id(key).activationCard(for: key, place: .roleList) } else { content }
    }
}
