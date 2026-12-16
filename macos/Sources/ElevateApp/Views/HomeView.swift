import SwiftUI
import ElevateCore

/// Active access: what is in effect now, by account and tenant; this user's own open requests; and
/// the requests that wait on them. One list at a time, each with its own search and scroll area.
struct HomeView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        Group {
            switch model.accessView {
            case .active: activeList
            case .mine: MyRequestsList()
            case .review: ReviewList()
            }
        }
        .onChange(of: model.accessOutcome) { _, outcome in
            // The review window announces its own; this is for what is done on a row.
            if let outcome, model.panelIsOpen { AccessibilityNotification.Announcement(outcome).post() }
        }
    }

    private var activeList: some View {
        let groups = model.activeAccessGroups
        return ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0, pinnedViews: [.sectionHeaders]) {
                    AccessNotices()
                    ForEach(groups, id: \.tenant) { group in
                        Section {
                            if model.isFiltering || !model.collapsedActiveGroups.contains(group.tenant) {
                                ForEach(group.rows) { ActiveRow(assignment: $0) }
                            }
                        } header: {
                            groupHeader(group.tenant, count: group.rows.count)
                        }
                    }
                    if groups.isEmpty { AccessEmpty(view: .active) }
                }
            }
            // After this pass, when the card exists. No anchor: scroll only as far as needed.
            .onChange(of: model.expandedActivation) { _, host in
                if let host { DispatchQueue.main.async { proxy.scrollTo(host) } }
            }
        }
    }

    private func groupHeader(_ key: TenantKey, count: Int) -> some View {
        let name = model.tenant(key)?.displayName ?? key.tenantId
        let account = model.identity(key.identityId)?.upn ?? key.identityId
        let expanded = model.isFiltering || !model.collapsedActiveGroups.contains(key)
        return Button {
            withAnimation(reduceMotion ? nil : .snappy) {
                if !model.collapsedActiveGroups.insert(key).inserted { model.collapsedActiveGroups.remove(key) }
            }
        } label: {
            HStack(spacing: 8) {
                TenantMonogram(name: name, tenantId: key.tenantId, size: 22, logo: model.tenant(key)?.logoURL, darkLogo: model.tenant(key)?.darkLogoURL)
                Text(name).font(.headline).lineLimit(1).layoutPriority(1)
                Text("·").foregroundStyle(.tertiary)
                Text(account).font(.callout).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                Spacer(minLength: 4)
                Image(systemName: "chevron.right").rotationEffect(.degrees(expanded ? 90 : 0))
                    .font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                Text("\(count)").font(.callout.monospacedDigit()).foregroundStyle(.secondary)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(model.isFiltering)
        .padding(.horizontal, 12).padding(.vertical, 7)
        .background(PanelTheme.surface)
        .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.divider).frame(height: 1) }
        .accessibilityLabel("\(name), \(account), \(count) active")
        .accessibilityValue(expanded ? "Expanded" : "Collapsed")
        .accessibilityAddTraits(.isHeader)
    }
}
