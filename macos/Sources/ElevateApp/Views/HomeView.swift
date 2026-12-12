import SwiftUI
import ElevateCore

/// Home: what needs a decision, what is active, and a way into the full role list.
struct HomeView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0, pinnedViews: [.sectionHeaders]) {
                    if model.homeIsEmpty {
                        Label("No active access", systemImage: "clock").foregroundStyle(.secondary).padding()
                    }
                    ApprovalsSection()
                    ActiveSection(showsHero: true)
                    browseRow
                }
            }
            // After this pass, when the card exists. No anchor: scroll only as far as needed.
            .onChange(of: model.expandedActivation) { _, host in
                if let host { DispatchQueue.main.async { proxy.scrollTo(host) } }
            }
        }
    }

    private var browseRow: some View {
        let roles = model.roles.values.reduce(0) { $0 + $1.count }
        let tenants = model.state.tenants.count
        return Button { model.browsing = true } label: {
            HStack {
                VStack(alignment: .leading, spacing: 1) {
                    Text("Browse all roles").font(.body)
                    Text("\(roles) in \(tenants) \(tenants == 1 ? "tenant" : "tenants")").font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                Image(systemName: "chevron.right").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
            }
            .padding(.horizontal, PanelMetrics.headerInset).padding(.vertical, 8)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}
