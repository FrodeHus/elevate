import SwiftUI
import ElevateCore

/// Adds one tenant, by id or verified domain, to one account. A page of Settings → Accounts;
/// `close` backs out of it.
struct AddTenantView: View {
    @Environment(AppModel.self) private var model
    let identityId: String
    let close: () -> Void
    @State private var input = ""
    @State private var error: String?
    @State private var working = false
    @FocusState private var focused: Bool

    private var trimmed: String { input.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    Text(model.identity(identityId)?.upn ?? identityId).font(.callout).foregroundStyle(.secondary)
                        .textSelection(.enabled)
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Tenant ID or verified domain")
                        TextField("Tenant ID or verified domain", text: $input, prompt: Text("fabrikam.com"))
                            .labelsHidden().textFieldStyle(.roundedBorder)
                            .focused($focused)
                            .onSubmit { Task { await add() } }
                        // Beside the input it is about, and kept until the input changes.
                        if let error {
                            Text(error).font(.caption).foregroundStyle(PanelTheme.danger).textSelection(.enabled)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            HStack {
                if working { ProgressView().controlSize(.small).accessibilityLabel("Adding tenant") }
                Spacer()
                // In the panel Escape already backs out of this page; a second handler would fight it.
                Button("Cancel") { close() }.disabled(working)
                Button("Add tenant") { Task { await add() } }
                    .buttonStyle(.borderedProminent)
                    .disabled(working || trimmed.isEmpty)
            }
            .padding(12)
        }
        .onAppear { focused = true }
        .onChange(of: input) { error = nil }
    }

    private func add() async {
        guard !working, !trimmed.isEmpty else { return }
        working = true
        defer { working = false }
        do {
            try await model.addTenant(identityId: identityId, domainOrId: trimmed)
            // Only if this page is still the one on screen: never back out of something opened meanwhile.
            if model.accountPage == .addTenant(identityId) { close() }
        } catch {
            self.error = (error as? PIMError)?.userMessage ?? error.localizedDescription
        }
    }
}

/// The tenants one account can reach, and which of them to track for that account only.
/// Shown as a page of Settings → Accounts; `close` backs out of it.
struct DiscoverTenantsView: View {
    @Environment(AppModel.self) private var model
    let identityId: String
    let close: () -> Void
    @State private var found: [DiscoveredTenant] = []
    /// Every ticked tenant, whatever the search shows right now.
    @State private var chosen: Set<String> = []
    /// Why a tenant was not tracked on the last attempt, by tenant id.
    @State private var failures: [String: String] = [:]
    @State private var error: String?
    @State private var loading = true
    @State private var working = false
    @State private var query = ""

    private func tracked(_ t: DiscoveredTenant) -> TenantContext? {
        model.tenant(TenantKey(identityId: identityId, tenantId: t.tenantId))
    }

    private func matches(_ t: DiscoveredTenant) -> Bool {
        let q = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return q.isEmpty || [t.displayName, t.defaultDomain ?? "", t.tenantId].contains { $0.lowercased().contains(q) }
    }

    /// A name alone is ambiguous when two tenants share it: those rows show the id as well.
    private func caption(_ t: DiscoveredTenant) -> String {
        let duplicate = found.count { $0.displayName == t.displayName } > 1
        guard let domain = t.defaultDomain else { return t.tenantId }
        return duplicate ? "\(domain) · \(t.tenantId)" : domain
    }

    private var commitTitle: String {
        if chosen.isEmpty { return "Track tenants" }
        if chosen.isSubset(of: Set(failures.keys)) { return "Retry \(chosen.count) failed" }
        return "Track \(Plural.count(chosen.count, "tenant"))"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    Text(model.identity(identityId)?.upn ?? identityId).font(.callout).foregroundStyle(.secondary)
                    content
                }
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            HStack {
                if working { ProgressView().controlSize(.small) }
                Spacer()
                // In the panel Escape already backs out of this page; a second handler would fight it.
                Button("Cancel") { close() }
                Button(commitTitle) { Task { await track() } }
                    .buttonStyle(.borderedProminent)
                    .disabled(chosen.isEmpty || working)
            }
            .padding(12)
        }
        .navigationTitle("Tenants for \(model.identity(identityId)?.upn ?? identityId)")
        .task { await load() }
    }

    @ViewBuilder private var content: some View {
        if loading {
            ProgressView("Reading this account's tenants…")
        } else if let error {
            Label(error, systemImage: "exclamationmark.triangle").foregroundStyle(PanelTheme.danger)
                .fixedSize(horizontal: false, vertical: true)
            Button("Try again") { Task { await load() } }
        } else if found.isEmpty {
            Text("No tenants were found for this account.").foregroundStyle(.secondary)
        } else {
            let shown = found.filter(matches)
            let available = shown.filter { tracked($0) == nil }
            let already = shown.filter { tracked($0) != nil }
            SettingsSearchField(prompt: "Search tenants", text: $query)
            Text("Available").font(.headline)
            if available.isEmpty {
                Text(found.allSatisfy { tracked($0) != nil } ? "All of this account's tenants are tracked."
                     : "No matches. Try another search.")
                    .font(.callout).foregroundStyle(.secondary)
            }
            ForEach(available) { availableRow($0) }
            if !already.isEmpty {
                Text("Already tracked").font(.headline).padding(.top, 6)
                ForEach(already) { t in
                    HStack {
                        VStack(alignment: .leading) {
                            Text(t.displayName)
                            Text(caption(t)).font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        let context = tracked(t)
                        PanelPill(text: context?.source == .home ? "Home"
                                  : context.map { model.isPinnedTenant($0.id) } == true ? "Pinned" : "Tracked")
                    }
                    .accessibilityElement(children: .combine)
                }
            }
        }
    }

    private func availableRow(_ t: DiscoveredTenant) -> some View {
        // A tenant the organization does not allow cannot be tracked; the row says why
        // instead of quietly doing nothing when it is ticked.
        let allowed = model.isTenantAllowed(t.tenantId)
        return Toggle(isOn: Binding(get: { chosen.contains(t.tenantId) },
                                    set: { on in if on { chosen.insert(t.tenantId) } else { chosen.remove(t.tenantId) } })) {
            VStack(alignment: .leading) {
                Text(t.displayName)
                Text(allowed ? caption(t) : "Not permitted by your organization")
                    .font(.caption).foregroundStyle(.secondary)
                if let failure = failures[t.tenantId] {
                    Label(failure, systemImage: "exclamationmark.triangle")
                        .font(.caption).foregroundStyle(PanelTheme.danger).fixedSize(horizontal: false, vertical: true)
                }
            }
        }
        .toggleStyle(.checkbox)
        .disabled(!allowed || working)
    }

    private func load() async {
        loading = true
        error = nil
        defer { loading = false }
        guard model.isOnline else { error = AppModel.offlineDiscoveryMessage; return }
        do {
            let result = try await model.discoverTenants(identityId: identityId)
            // A page that has moved on to another account takes no late answer.
            guard !Task.isCancelled else { return }
            found = result
        } catch {
            self.error = (error as? PIMError)?.userMessage ?? error.localizedDescription
        }
    }

    /// Tracks what is ticked. What failed stays ticked with its reason, so the next press retries
    /// those alone; what went through moves to Already tracked.
    private func track() async {
        working = true
        defer { working = false }
        failures = await model.trackDiscovered(identityId: identityId, tenantIds: chosen)
        chosen = Set(failures.keys)
        if failures.isEmpty { close() }
    }
}
