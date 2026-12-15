import SwiftUI
import ElevateCore

/// Above a tenant's roles: offline with saved rows, or the sources that failed, each with its own
/// retry. The list below stays usable.
struct TenantRolesBanner: View {
    @Environment(AppModel.self) private var model
    let tenant: TenantKey

    var body: some View {
        switch model.rolesState(for: tenant).banner {
        case .offline(let lastRead):
            note("wifi.slash", "Offline · Showing saved roles",
                 lastRead.map { "Last updated \($0.formatted(date: .omitted, time: .shortened)). Reconnect before requesting access." }
                    ?? "Reconnect before requesting access.")
        case .partial(let kinds):
            VStack(alignment: .leading, spacing: 0) {
                ForEach(kinds, id: \.self) { kind in
                    HStack(alignment: .firstTextBaseline) {
                        note("exclamationmark.triangle", "\(AppModel.label(kind)) roles couldn't load",
                             model.readFailures[tenant]?[kind] ?? "")
                        Button("Retry \(AppModel.label(kind))") { Task { await model.refresh(tenant, kinds: [kind]) } }
                            .controlSize(.small).disabled(model.busy.contains(tenant))
                        .padding(.trailing, 12)
                    }
                }
            }
        case nil:
            EmptyView()
        }
    }

    private func note(_ symbol: String, _ title: String, _ detail: String) -> some View {
        Label {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.callout.weight(.semibold))
                if !detail.isEmpty {
                    Text(detail).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        } icon: {
            Image(systemName: symbol).foregroundStyle(PanelTheme.attention)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 12).padding(.vertical, 8)
    }
}

/// In place of a tenant's roles when there are none to show yet, or none at all. "No roles" is
/// said only after every source answered; before that, or offline, it never is.
struct TenantRolesBody: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    let tenant: TenantContext
    let state: TenantRolesState.Body

    private var upn: String { model.identity(tenant.identityId)?.upn ?? tenant.identityId }
    /// The tenant ID stands in when its name could not be read.
    private var name: String { tenant.displayName.isEmpty ? tenant.tenantId : tenant.displayName }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            switch state {
            case .checking:
                Text("Checking your roles").font(.headline).accessibilityAddTraits(.isHeader)
                step("checkmark.circle", "Account connected", upn)
                step("checkmark.circle", "Tenant found", name)
                HStack(spacing: 8) {
                    ProgressView().controlSize(.small).accessibilityHidden(true)
                    Text("Loading assignments…").font(.callout)
                }
            case .notChecked(let offline):
                Text(offline ? "Roles not checked yet" : "Roles couldn't be checked").font(.headline)
                    .accessibilityAddTraits(.isHeader)
                Text(offline
                     ? "Elevate is offline and has no saved roles for \(name). Your roles will load when the connection is back."
                     : (model.tenantErrors[tenant.id] ?? "Elevate could not read \(name) for \(upn)."))
                    .font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
                checkAgain.disabled(offline)
            case .noRoles:
                Text("No roles found in \(name)").font(.headline).accessibilityAddTraits(.isHeader)
                Text("\(upn) has no eligible or active roles here. Check another tenant or ask your administrator about eligible assignments for this account.")
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                HStack {
                    Button("Discover tenants…") {
                        openWindow(value: PanelRoute.discoverTenants(tenant.identityId))
                        NSApp.activate(ignoringOtherApps: true)
                    }
                    checkAgain
                }
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private var checkAgain: some View {
        Button("Check again") { Task { await model.refresh(tenant.id) } }
            .disabled(model.busy.contains(tenant.id) || !model.isOnline)
    }

    private func step(_ symbol: String, _ title: String, _ detail: String) -> some View {
        Label {
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.callout)
                Text(detail).font(.caption).foregroundStyle(.secondary)
            }
        } icon: {
            Image(systemName: symbol).foregroundStyle(PanelTheme.active)
        }
        .accessibilityElement(children: .combine)
    }
}
