import SwiftUI
import ElevateCore

/// Ends roles one recorded run activated. The list is that run's snapshot, never today's profile
/// entries: a role the run found already active was never its own and is not offered here.
struct DeactivateProfileView: View {
    @Environment(AppModel.self) private var model
    let profileId: UUID
    /// Back to the profile.
    let close: () -> Void
    @State private var selectedRun: UUID?
    @State private var running = false
    @State private var attempted = false
    /// Roles left unchecked for this pass; they stay in the run for a later one.
    @State private var excluded: Set<RoleKey> = []

    private var runs: [ProfileRun] { model.profileRunHistory(for: profileId) }
    private var run: ProfileRun? { runs.first { $0.id == selectedRun } }

    private var tenantKeys: [TenantKey] {
        var seen: [TenantKey] = []
        for e in run?.entries ?? [] where !seen.contains(e.assignment.roleKey.tenantKey) { seen.append(e.assignment.roleKey.tenantKey) }
        return seen
    }

    /// The run as it was captured: its name then, and when it started, in local time with the zone.
    private func label(_ run: ProfileRun) -> String {
        "\(run.profileName) · \(run.startedAt.formatted(.dateTime.day().month(.abbreviated).hour().minute().timeZone()))"
    }

    // A page over the profile in the panel: the run's roles scroll, the count and the buttons stay below.
    var body: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    Picker("Run", selection: $selectedRun) {
                        ForEach(runs) { run in Text(label(run)).tag(Optional(run.id)) }
                    }.disabled(running)
                    Text("Only roles activated by this run can be ended here. Roles that were already active when it ran stay active.")
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    if let run {
                        ForEach(tenantKeys, id: \.self) { tk in
                            TenantGroup(tenantKey: tk) {
                                ForEach(run.entries.filter { $0.assignment.roleKey.tenantKey == tk }, id: \.assignment.roleKey) { row($0, run: run) }
                            }
                        }
                    }
                    if !model.isOnline {
                        Label("You are offline. Nothing can be deactivated until the connection is back.", systemImage: "wifi.slash")
                            .font(.caption).foregroundStyle(PanelTheme.attention)
                    }
                }
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            // The count follows the clock: a role inside its minimum period joins once it may end.
            TimelineView(.periodic(from: .now, by: 1)) { context in
                let targets = run.map { model.profileRunTargets($0, excluding: excluded, now: context.date) } ?? []
                // Already ended or replaced: verified and marked handled in the same pass, never written to.
                let ended = run.map { model.profileRunEnded($0, excluding: excluded, now: context.date) } ?? []
                RunFooterBar(text: "\(targets.count) selected") {
                    // Escape already steps back through the panel; a second handler would fight it.
                    Button(attempted ? "Done" : "Cancel") { close() }.controlSize(.large).disabled(running)
                    Button(targets.isEmpty ? (ended.isEmpty ? "Deactivate roles" : "Clear ended roles")
                           : "\(attempted ? "Retry" : "Deactivate") \(Plural.count(targets.count, "role"))") {
                        guard let id = selectedRun else { return }
                        running = true; attempted = true
                        Task { await model.deactivateProfileRun(id, only: targets.union(ended)); running = false }
                    }
                    .buttonStyle(.borderedProminent).controlSize(.large).tint(targets.isEmpty ? PanelTheme.primary : PanelTheme.critical)
                    .disabled(running || !model.isOnline || (targets.isEmpty && ended.isEmpty))
                }
            }
        }
        .onAppear { selectedRun = runs.first(where: { $0.entries.contains(where: { !$0.completed }) })?.id ?? runs.first?.id }
        .onChange(of: selectedRun, initial: true) { _, _ in
            attempted = false
            excluded = run.map { model.profileRunSharedEntries($0) } ?? []
        }
    }

    private func row(_ entry: ProfileRun.Entry, run: ProfileRun) -> some View {
        let key = entry.assignment.roleKey
        let included = !excluded.contains(key)
        let shared = model.sharedProfileNames(for: key, excluding: profileId)
        return HStack(alignment: .top, spacing: 8) {
            if !entry.completed {
                Toggle("End \(entry.displayName)", isOn: Binding(
                    get: { included },
                    set: { on in if on { excluded.remove(key) } else { excluded.insert(key) } }))
                    .toggleStyle(.checkbox).labelsHidden().disabled(running)
            }
            VStack(alignment: .leading, spacing: 2) {
                RoleNameLabel(entry.displayName, isPrivileged: model.isPrivileged(key))
                if let role = model.role(for: key) {
                    Text(RoleCaption.text(role: role, parent: model.subscriptionName(for: key)))
                        .font(.caption).foregroundStyle(.secondary).lineLimit(2)
                }
                if !shared.isEmpty {
                    // Sharing a definition is not ownership: this still ends only this run's assignment.
                    Label("Also used by \(shared). Ending this assignment can interrupt other work.", systemImage: "exclamationmark.triangle")
                        .font(.caption).foregroundStyle(PanelTheme.attention).fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 8)
            Group {
                if attempted, let phase = model.profileDeactivationProgress[run.id]?[key] {
                    VStack(alignment: .trailing, spacing: 1) {
                        DeactivationProgressLabel(phase: phase)
                        // Why and when, in text: a tooltip alone would hide it from the keyboard.
                        switch phase {
                        case .failed(let message), .blocked(let message):
                            Text(message).font(.caption2).foregroundStyle(.secondary).multilineTextAlignment(.trailing)
                        default: EmptyView()
                        }
                    }
                } else if entry.completed {
                    Text("Already handled").foregroundStyle(.secondary)
                } else if !included {
                    Text("Keep active").foregroundStyle(.secondary)
                } else {
                    TimelineView(.periodic(from: .now, by: 1)) { context in preview(entry, now: context.date) }
                }
            }
            .font(.caption).frame(maxWidth: 220, alignment: .trailing)
        }
    }

    @ViewBuilder private func preview(_ entry: ProfileRun.Entry, now: Date) -> some View {
        switch model.profileRunReadiness(entry, now: now) {
        case .ready: Label("Active", systemImage: "circle").foregroundStyle(PanelTheme.active)
        case .completed: Text("Already handled").foregroundStyle(.secondary)
        case .blocked(let reason): Text(reason).foregroundStyle(PanelTheme.attention).multilineTextAlignment(.trailing)
        case .skipped(let reason): Text(reason).foregroundStyle(.secondary)
        case nil: Text("Will verify assignment").foregroundStyle(.secondary)
        }
    }
}
