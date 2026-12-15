import SwiftUI
import ElevateCore

/// Active access: what is in effect now, by account and tenant, with what needs a decision and
/// what is still on its way listed apart. The search filters this view only.
struct HomeView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let groups = model.activeAccessGroups
        let requests = model.requestRows
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0, pinnedViews: [.sectionHeaders]) {
                    ApprovalsSection()
                    ForEach(groups, id: \.tenant) { group in
                        Section {
                            if model.isFiltering || !model.collapsedActiveGroups.contains(group.tenant) {
                                ForEach(group.rows) { ActiveRow(assignment: $0) }
                            }
                        } header: {
                            groupHeader(group.tenant, count: group.rows.count)
                        }
                    }
                    if !requests.isEmpty {
                        Section {
                            ForEach(requests) { ActiveRow(assignment: $0) }
                        } header: {
                            // Not access yet, so not in the active counts.
                            Text("Requests · \(requests.count)").font(.subheadline.weight(.semibold)).foregroundStyle(.secondary)
                                .padding(.horizontal, 12).padding(.vertical, 7)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .background(PanelTheme.content)
                                .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.separator).frame(height: 1) }
                                .accessibilityAddTraits(.isHeader)
                        }
                    }
                    if groups.isEmpty && requests.isEmpty { empty }
                }
            }
            // After this pass, when the card exists. No anchor: scroll only as far as needed.
            .onChange(of: model.expandedActivation) { _, host in
                if let host { DispatchQueue.main.async { proxy.scrollTo(host) } }
            }
        }
    }

    @ViewBuilder private var empty: some View {
        VStack(alignment: .leading, spacing: 6) {
            if model.isFiltering {
                Text("Nothing active matches").font(.headline)
                Text("The search covers active access only.").font(.caption).foregroundStyle(.secondary)
                Button("Search all roles") { model.browsing = true }.controlSize(.small)
            } else {
                Text("No active access").font(.headline)
                Text("You hold no elevated access right now.").font(.caption).foregroundStyle(.secondary)
                Button("Browse all roles") { model.browsing = true }.controlSize(.small)
            }
        }
        .padding(12)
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
                TenantMonogram(name: name, tenantId: key.tenantId, size: 22)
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
        .background(PanelTheme.content)
        .overlay(alignment: .bottom) { Rectangle().fill(PanelTheme.separator).frame(height: 1) }
        .accessibilityLabel("\(name), \(account), \(count) active")
        .accessibilityValue(expanded ? "Expanded" : "Collapsed")
        .accessibilityAddTraits(.isHeader)
    }
}
