import SwiftUI
import ElevateCore

/// Saves the whole selection as a profile. Each row keeps what is true now (its status) apart from
/// what the next run would ask for (its duration). Saving changes no access.
struct SaveProfileView: View {
    @Environment(AppModel.self) private var model
    let keys: [RoleKey]
    /// Backs out to where the step was opened from, checks as they were.
    let close: () -> Void
    @State private var name = ""
    /// Why the last Save was refused; shown under the name until it is edited.
    @State private var refusal: String?
    /// Durations changed in this form only; untouched rows keep the default resolution.
    @State private var durations: [RoleKey: Duration] = [:]
    @State private var pin = false
    @FocusState private var nameFocused: Bool

    private var grouped: [(TenantKey, [RoleKey])] {
        var order: [TenantKey] = []; var map: [TenantKey: [RoleKey]] = [:]
        for k in keys { if map[k.tenantKey] == nil { order.append(k.tenantKey) }; map[k.tenantKey, default: []].append(k) }
        return order.map { ($0, map[$0]!) }
    }

    private var summary: String {
        [Plural.count(keys.count, "role"), Plural.count(grouped.count, "tenant"),
         Plural.count(Set(keys.map(\.identityId)).count, "account")].joined(separator: " · ")
    }

    private func policy(for k: RoleKey) -> RolePolicy { model.role(for: k)?.policy ?? .manualDefault }

    /// What running the profile would ask for today: the remembered duration, else the policy
    /// default, never above the maximum. Never the time an active assignment has left.
    private func resolvedDuration(for k: RoleKey) -> Duration {
        min(model.remembered(for: k)?.lastDuration ?? policy(for: k).defaultDuration, policy(for: k).maximumDuration)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    Text(summary).font(.callout).foregroundStyle(.secondary)
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Profile name").font(.subheadline.weight(.medium))
                        TextField("Profile name", text: $name).textFieldStyle(.roundedBorder).labelsHidden()
                            .focused($nameFocused)
                            .onSubmit(save)
                            .onChange(of: name) { refusal = nil }
                        if let refusal {
                            Label(refusal, systemImage: "exclamationmark.triangle.fill")
                                .font(.caption).foregroundStyle(PanelTheme.danger).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                    HStack { Spacer(); Text("Next run").font(.caption).foregroundStyle(.secondary) }
                    ForEach(grouped, id: \.0) { tk, tkeys in
                        TenantGroup(tenantKey: tk) { ForEach(tkeys, id: \.self) { row($0) } }
                    }
                    Label("Saving includes all \(Plural.count(keys.count, "role")) and does not change current access.", systemImage: "info.circle")
                        .font(.subheadline).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    VStack(alignment: .leading, spacing: 2) {
                        Toggle("Pin to Quick access", isOn: $pin).toggleStyle(.checkbox).disabled(!model.canPinAnotherProfile)
                        if !model.canPinAnotherProfile {
                            Text("Quick access already holds \(ProfilePins.limit) pinned profiles. Save without pinning, or unpin one first.")
                                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            HStack {
                Spacer()
                // In the panel Escape already backs out of this page; a second handler would fight it.
                Button("Cancel") { close() }
                Button("Save profile", action: save)
                    .buttonStyle(.borderedProminent)
                    .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
            .padding(12)
        }
        .onAppear { nameFocused = true }
    }

    /// Leaves select mode only once the profile exists; a refusal keeps the draft and the checks.
    private func save() {
        guard !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
        refusal = model.saveSelectedProfile(name: name, keys: keys, durations: durations,
                                            pin: pin && model.canPinAnotherProfile)
        if refusal != nil { nameFocused = true }
    }

    private func row(_ k: RoleKey) -> some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 0) {
                RoleNameLabel(model.summaryName(for: k), isPrivileged: model.isPrivileged(k))
                Text(model.role(for: k).map { RoleCaption.text(role: $0, parent: model.subscriptionName(for: k)) } ?? "Scope not loaded")
                    .font(.caption).foregroundStyle(.secondary).lineLimit(2)
            }
            Spacer(minLength: 8)
            if let status = ProfileRowStatus.text(model.active[k]) {
                Text(status.text).font(.caption.weight(.medium)).foregroundStyle(status.color)
            }
            DurationPicker(duration: Binding(get: { durations[k] ?? resolvedDuration(for: k) }, set: { durations[k] = $0 }),
                           maximum: policy(for: k).maximumDuration)
                .labelsHidden().frame(width: 110)
                .accessibilityLabel("Next run duration for \(model.summaryName(for: k))")
        }
    }
}

/// "3 roles", "1 role": the counts the profile forms spell out.
enum Plural {
    static func count(_ n: Int, _ noun: String) -> String { "\(n) \(noun)\(n == 1 ? "" : "s")" }
}

/// What a role is doing right now, in words, for forms that only inform about it.
enum ProfileRowStatus {
    static func text(_ assignment: ActiveAssignment?) -> (text: String, color: Color)? {
        guard let assignment, !assignment.hasLapsed(at: .now) else { return nil }
        switch assignment.status {
        case .active: return ("Active now", PanelTheme.active)
        case .pendingApproval: return ("Pending approval", PanelTheme.attention)
        case .pendingProvisioning: return ("Activating", PanelTheme.accent)
        case .scheduled: return ("Scheduled", PanelTheme.accent)
        case .failed: return nil
        }
    }
}
