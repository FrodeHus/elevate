import SwiftUI
import ElevateCore

struct SaveProfileView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    let keys: [RoleKey]
    @State private var name = ""
    /// Why the last Save was refused; shown under the name until it is edited.
    @State private var refusal: String?

    private var grouped: [(TenantKey, [RoleKey])] {
        var order: [TenantKey] = []; var map: [TenantKey: [RoleKey]] = [:]
        for k in keys { if map[k.tenantKey] == nil { order.append(k.tenantKey) }; map[k.tenantKey, default: []].append(k) }
        return order.map { ($0, map[$0]!) }
    }

    /// What running the profile would ask for today: the remembered duration, else the policy
    /// default, never above the maximum. Shown for every row so an empty one is not a surprise.
    private func resolvedDuration(for k: RoleKey) -> Duration {
        let policy = model.role(for: k)?.policy ?? .manualDefault
        return min(model.remembered(for: k)?.lastDuration ?? policy.defaultDuration, policy.maximumDuration)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            TextField("Profile name", text: $name).textFieldStyle(.roundedBorder)
                .onChange(of: name) { refusal = nil }
            if let refusal {
                Label(refusal, systemImage: "exclamationmark.triangle.fill")
                    .font(.caption).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
            }
            VStack(alignment: .leading, spacing: 4) {
                ForEach(grouped, id: \.0) { tk, tkeys in
                    Text("\(model.identity(tk.identityId)?.upn ?? tk.identityId) · \(model.tenant(tk)?.displayName ?? tk.tenantId)")
                        .font(.caption.weight(.semibold)).foregroundStyle(.secondary).padding(.top, 4)
                    ForEach(tkeys, id: \.self) { k in
                        HStack {
                            VStack(alignment: .leading, spacing: 0) {
                                RoleNameLabel(model.summaryName(for: k), isPrivileged: model.isPrivileged(k))
                                if let role = model.role(for: k) {
                                    Text(RoleCaption.text(role: role, parent: model.subscriptionName(for: k)))
                                        .font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                                }
                            }
                            Spacer()
                            Text(Countdown.label(resolvedDuration(for: k))).font(.caption).foregroundStyle(.secondary)
                        }
                    }
                }
            }
            .padding(8).background(.quaternary.opacity(0.4), in: RoundedRectangle(cornerRadius: 8))
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                // Closes, and leaves select mode, only once the profile exists.
                Button("Save") {
                    refusal = model.saveSelectedProfile(name: name, keys: keys)
                    if refusal == nil { dismiss() }
                }
                    .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
                    .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .padding(16).frame(width: 420)
        .navigationTitle("Save as profile")
    }
}
