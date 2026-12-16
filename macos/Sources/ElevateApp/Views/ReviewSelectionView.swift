import SwiftUI
import ElevateCore

/// The select-mode checkbox: unchecked, mixed (a scope with part of its roles chosen) or checked.
/// Drawn as a glyph so the empty box stays legible on the dark panel; Space presses it when focused.
struct SelectionCheckbox: View {
    let state: AppModel.SubtreeSelection
    let label: String
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: state == .all ? "checkmark.square.fill" : state == .some ? "minus.square.fill" : "square")
                .font(.body)
                .foregroundStyle(state == .none ? AnyShapeStyle(.secondary) : AnyShapeStyle(Color.accentColor))
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(label)
        .accessibilityValue(state == .all ? "Selected" : state == .some ? "Partly selected" : "Not selected")
        .accessibilityAddTraits(state == .none ? [] : .isSelected)
    }
}

/// Where a checked role stands, at the end of its row: the time left when active, else the state in words.
struct SelectionStateLabel: View {
    @Environment(AppModel.self) private var model
    let key: RoleKey
    let assignment: ActiveAssignment?
    /// The browse list leaves an idle role's row bare; the review page says "Ready".
    var showsReady = true

    var body: some View {
        let state = model.selectionState(key)
        HStack(spacing: 6) {
            switch state {
            case .active:
                Text("Active").font(.caption.weight(.medium)).foregroundStyle(PanelTheme.active)
                if let a = assignment ?? model.assignment(for: key) { RemainingTime(assignment: a) }
            case .ready:
                if showsReady { Text(state.label).font(.caption).foregroundStyle(.secondary) }
            case .unavailable:
                // In the list an unselectable row says nothing more; a checked one that went stale does.
                if showsReady || model.selection.contains(key) {
                    Text(state.label).font(.caption.weight(.medium)).foregroundStyle(PanelTheme.attention)
                }
            case .retry:
                Text(state.label).font(.caption).foregroundStyle(PanelTheme.danger)
            case .scheduled, .pendingApproval, .provisioning:
                Text(state.label).font(.caption).foregroundStyle(.secondary)
            }
        }
        .fixedSize()
    }
}

/// Every checked role, grouped by tenant and account, with what saving and activating would do
/// with each. Unchecking a row takes it out of the selection; Back returns to the list.
struct ReviewSelectionView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                ForEach(model.reviewGroups, id: \.tenant) { group in
                    heading(group.tenant)
                    ForEach(group.keys, id: \.self) { row($0) }
                }
                note
            }
            .padding(.horizontal, 12)
        }
    }

    private func account(_ key: TenantKey) -> String { model.identity(key.identityId)?.upn ?? key.identityId }

    private func heading(_ key: TenantKey) -> some View {
        let name = model.tenant(key)?.displayName ?? key.tenantId
        return HStack(spacing: 8) {
            TenantMonogram(name: name, tenantId: key.tenantId, size: 24, logo: model.tenant(key)?.logoURL, darkLogo: model.tenant(key)?.darkLogoURL)
            Text(name).font(.callout.weight(.semibold)).lineLimit(1)
            Text("·").foregroundStyle(.tertiary)
            Text(account(key)).font(.callout).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
        }
        .padding(.top, 12).padding(.bottom, 6)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isHeader)
    }

    private func row(_ key: RoleKey) -> some View {
        let role = model.role(for: key)
        let state = model.selectionState(key)
        let name = role?.displayName ?? model.summaryName(for: key)
        let caption = role.map { RoleCaption.text(role: $0, assignment: model.assignment(for: key), parent: model.subscriptionName(for: key)) }
            ?? "This account is no longer offered the role. Uncheck it to continue."
        let labels = role.map { PolicyNotes.labels(for: $0.policy) } ?? []
        return HStack(spacing: 8) {
            SelectionCheckbox(state: .all, label: "\(name), \(account(key.tenantKey)), \(caption), \(state.label)") { model.toggleSelection(key) }
                .help("Remove from the selection")
            PrivilegeMark(isPrivileged: model.isPrivileged(key))
            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 6) {
                    Text(name).font(.body.weight(.medium)).lineLimit(1)
                    ForEach(labels, id: \.self) { PanelPill(text: $0).accessibilityLabel("Requires \($0)") }
                }
                Text(caption).font(.caption).foregroundStyle(state == .unavailable ? AnyShapeStyle(PanelTheme.attention) : AnyShapeStyle(.secondary))
                    .lineLimit(2).truncationMode(.middle)
            }
            Spacer(minLength: 6)
            SelectionStateLabel(key: key, assignment: nil)
        }
        .frame(minHeight: 36)
        .padding(.vertical, 2)
        .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.divider).frame(height: 1) }
    }

    @ViewBuilder private var note: some View {
        let summary = model.selectionSummary
        if summary.selected == 0 {
            Text("Nothing is selected. Go back to pick roles.").font(.caption).foregroundStyle(.secondary).padding(.vertical, 12)
        } else {
            let skipped = summary.active + summary.waiting
            let all = summary.selected == 1 ? "the 1 role" : "all \(summary.selected) roles"
            Label("A profile includes \(all)." + (skipped > 0 ? " Activation skips \(skipped) that \(skipped == 1 ? "is" : "are") already active or on \(skipped == 1 ? "its" : "their") way." : ""),
                  systemImage: "info.circle")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                .padding(.vertical, 12)
        }
    }
}

/// Anchored under the list and the review page while selecting: what is checked, what each
/// action takes, and the two actions.
struct SelectionBar: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let summary = model.selectionSummary
        let reviewing = model.panelContent == .reviewSelection
        let toActivate = model.selectionToActivate
        let blocked = model.selectionBlocked
        // Nothing to activate but something to save: the profile is the thing to do.
        let saveLeads = toActivate.isEmpty && summary.selected > 0 && !blocked
        VStack(alignment: .leading, spacing: 6) {
            if !reviewing && summary.selected > 0 {
                HStack(spacing: 8) {
                    // Checked roles the list is not showing, so neither action comes as a surprise.
                    Text(summary.offscreenText ?? "").font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    Spacer(minLength: 4)
                    Button { model.reviewingSelection = true } label: {
                        HStack(spacing: 2) { Text("Review selection"); Image(systemName: "chevron.right").font(.caption2) }
                    }
                    .buttonStyle(.link).font(.caption)
                }
            }
            Text(summary.text).font(.caption).foregroundStyle(.secondary).lineLimit(1)
            if blocked {
                Text("A selected role is no longer available. \(reviewing ? "Uncheck it" : "Review the selection and uncheck it") to continue.")
                    .font(.caption).foregroundStyle(PanelTheme.attention).fixedSize(horizontal: false, vertical: true)
            }
            HStack(spacing: 8) {
                Button { model.openSelectionStep(.saveProfile) } label: {
                    Label("Save as profile…", systemImage: "bolt").frame(maxWidth: .infinity)
                }
                .modifier(Prominence(on: saveLeads))
                .disabled(summary.selected == 0 || blocked)
                Button {
                    // A selection reaching beyond what the list shows is reviewed before its confirmation opens.
                    if !reviewing && (summary.hidden > 0 || Set(model.selection.map(\.tenantKey)).count > 1) {
                        model.reviewingSelection = true
                    } else { model.openSelectionStep(.activate) }
                } label: {
                    // Never "Activate 0 roles".
                    Text(toActivate.isEmpty ? "Activate" : "Activate \(toActivate.count) \(model.selectionNoun)\(toActivate.count == 1 ? "" : "s")")
                        .frame(maxWidth: .infinity)
                }
                .modifier(Prominence(on: !saveLeads))
                .disabled(toActivate.isEmpty)
                .help(summary.active + summary.waiting > 0 ? "Roles that are already active or on their way are skipped" : "")
            }
        }
        .padding(10)
    }
}

private struct Prominence: ViewModifier {
    let on: Bool
    func body(content: Content) -> some View {
        if on { content.buttonStyle(.borderedProminent) } else { content.buttonStyle(.bordered) }
    }
}
