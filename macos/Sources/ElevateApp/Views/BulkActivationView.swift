import SwiftUI
import ElevateCore

/// Activating the bulk selection: a step on the review page. Every target with its duration and
/// policy, the shared reason, then each row's outcome. Skipped rows stay in view with their reason,
/// and after a run only confirmed failures can be sent again.
struct BulkActivationView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let keys: [RoleKey]
    /// Back out of the step: to the checks before a run, out of select mode after one.
    let close: () -> Void

    struct Item: Identifiable {
        let role: EligibleRole
        var duration: Duration
        var id: RoleKey { role.key }
    }

    @State private var items: [Item] = []
    @State private var justification = ""
    @FocusState private var reasonFocused: Bool
    @State private var ticketNumber = ""
    @State private var ticketSystem = ""
    @State private var running = false
    /// True while the sheet is holding for the first propagation probe.
    @State private var checking = false

    @State private var rowResults: [RoleKey: ActivationOutcome.Result] = [:]
    @State private var scheduleStart = false
    @State private var startAt = Date.now.addingTimeInterval(3600)
    /// Every role this sheet has sent. Their rows show an outcome; only a failed one can be sent again.
    @State private var submitted: Set<RoleKey> = []
    /// The set the user last saw on the button. A set that moved since is confirmed before it is sent.
    @State private var reviewed: Set<RoleKey> = []
    /// Roles unchecked for this run only; the selection itself is left as it is.
    @State private var excluded: Set<RoleKey> = []

    /// Why a row is left out of this run; nil for a row this sheet sent, which shows its outcome.
    private func skipReason(_ key: RoleKey) -> String? {
        submitted.contains(key) ? nil : model.activationSkipReason(key)
    }

    /// What the button would send: before a run every row that can be asked for, afterwards only
    /// confirmed failures. A sibling that succeeded, waits or is unknown is never sent again.
    private var sendable: [Item] {
        items.filter { item in
            guard model.activationSkipReason(item.id) == nil else { return false }
            if submitted.isEmpty { return !excluded.contains(item.id) }
            if case .failed = result(for: item.id), submitted.contains(item.id) { return true }
            return false
        }
    }
    private var skippedCount: Int { items.count { skipReason($0.id) != nil } }
    /// Sent, finished, and the service never answered: neither a success nor a failure to retry.
    private var unknown: [Item] { running ? [] : items.filter { submitted.contains($0.id) && result(for: $0.id) == nil } }
    private var changedSinceReview: Bool { submitted.isEmpty && !running && Set(sendable.map(\.id)) != reviewed }

    // Policy is aggregated over what will be sent: a skipped role's ticket rule asks nothing of this run.
    private var needsTicket: Bool { sendable.contains { $0.role.policy.requiresTicket } }
    private var justificationRequired: Bool { sendable.contains { $0.role.policy.requiresJustification } }
    private var problem: String? {
        if !model.isOnline { return "Offline. Reconnect to submit." }
        if sendable.isEmpty { return submitted.isEmpty ? "Nothing to activate: every selected role is skipped." : nil }
        let minimum = model.managed.minimumJustificationLength
        if !ManagedPolicy.justificationAccepted(justification, required: justificationRequired, minimum: minimum) {
            return minimum > 0 ? "Enter a justification of at least \(minimum) characters." : "Enter a justification."
        }
        if needsTicket && ticketNumber.trimmingCharacters(in: .whitespaces).isEmpty { return "Enter a ticket number." }
        // A start that has slipped into the past while the sheet sat open is not submittable.
        if scheduleStart && startAt <= Date.now { return "Choose a future start." }
        return nil
    }
    private var canSubmit: Bool { !running && !sendable.isEmpty && problem == nil }

    // Laid out as a profile run in the panel (`ProfilePanelView`): the same rows, inputs and footer.
    var body: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    VStack(alignment: .leading, spacing: 8) {
                        ForEach(groupedTenantKeys, id: \.self) { tk in
                            TenantGroup(tenantKey: tk) {
                                ForEach($items) { $item in
                                    if item.role.key.tenantKey == tk { row($item) }
                                }
                            }
                        }
                    }
                    if submitted.isEmpty {
                        RunInputs(scheduleStart: $scheduleStart, startAt: $startAt, justification: $justification,
                                  needsTicket: needsTicket, ticketNumber: $ticketNumber, ticketSystem: $ticketSystem,
                                  reasonFocused: $reasonFocused) { Task { await submit() } }
                    }
                    // With one or two roles the rows already are the progress.
                    if (running || !rowResults.isEmpty) && submitted.count >= 3 {
                        ActivationProgressBar(results: items.filter { submitted.contains($0.id) }.map { result(for: $0.id) }, running: running)
                    }
                    Text(RunFormText.skipNote).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    if changedSinceReview {
                        Label("The roles that can be activated changed since you last reviewed them. Check the rows, then confirm.", systemImage: "exclamationmark.triangle")
                            .font(.caption).foregroundStyle(PanelTheme.attention).fixedSize(horizontal: false, vertical: true)
                    }
                    if !unknown.isEmpty {
                        HStack {
                            Text("\(unknown.count) outcome\(unknown.count == 1 ? " is" : "s are") unknown. Refresh before trying again.").font(.caption)
                            Button("Refresh") { for tk in Set(unknown.map(\.id.tenantKey)) { Task { await model.refresh(tk, interactive: false) } } }
                                .controlSize(.small)
                        }
                    }
                }
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            RunFooterBar(text: problem ?? summary) {
                // Closing never withdraws what the service already accepted. Escape already backs
                // out of this page in the panel; a second handler would fight it.
                Button(submitted.isEmpty ? "Cancel" : "Done") { close() }.controlSize(.large).disabled(running)
                if changedSinceReview {
                    Button("Confirm changes") { reviewed = Set(sendable.map(\.id)) }
                        .buttonStyle(.borderedProminent).controlSize(.large)
                } else if submitted.isEmpty || !sendable.isEmpty {
                    Button(submitTitle) { Task { await submit() } }
                        .buttonStyle(.borderedProminent).controlSize(.large).disabled(!canSubmit)
                }
            }
        }
        .onAppear(perform: load)
        .onChange(of: model.progress) { _, progress in
            for key in keys { if let result = progress[key] { rowResults[key] = result } }
        }
    }

    private func row(_ item: Binding<Item>) -> some View {
        let it = item.wrappedValue
        let key = it.id
        let skip = skipReason(key)
        let included = !excluded.contains(key)
        return RunRow(name: it.role.displayName, isPrivileged: model.isPrivileged(key),
                      caption: RoleCaption.text(role: it.role, parent: model.subscriptionName(for: key)),
                      tooltip: scopeTooltip(key), dimmed: skip != nil || !included,
                      included: skip == nil ? Binding(get: { included }, set: { on in
                          if on { excluded.remove(key) } else { excluded.insert(key) } }) : nil,
                      checkboxDisabled: running || !submitted.isEmpty) {
            if skip == nil && included {
                if submitted.isEmpty {
                    DurationPicker(duration: item.duration, maximum: it.role.policy.maximumDuration, compact: true).labelsHidden()
                        .accessibilityLabel("Duration for \(it.role.displayName)")
                } else {
                    Text(Countdown.label(it.duration)).font(.caption).foregroundStyle(.secondary)
                }
            }
        } trailing: {
            if let skip {
                // Stays in view with its reason; it is not part of this run.
                Text(RunFormText.skipped(skip)).font(.caption).foregroundStyle(.secondary)
            } else if !included {
                Text(submitted.isEmpty ? "unchecked" : "unchecked · skipped").font(.caption).foregroundStyle(.secondary)
            } else {
                progressLabel(for: it.role)
            }
        }
    }

    /// A counted verb for what the button will actually send.
    private var submitTitle: String {
        if !submitted.isEmpty { return "Retry \(sendable.count) failed" }
        return PolicyNotes.submitTitle(for: sendable.map(\.role.policy), scheduled: scheduleStart)
    }

    private var summary: String {
        if submitted.isEmpty { return "\(sendable.count) role\(sendable.count == 1 ? "" : "s") selected" }
        return ["\(submitted.count) submitted", skippedCount > 0 ? "\(skippedCount) skipped" : nil].compactMap { $0 }.joined(separator: " · ")
    }

    /// Azure captions are the scope's display name; the full ARM path is one hover away.
    private func scopeTooltip(_ key: RoleKey?) -> String? {
        if case .azureResource(let scope, _)? = key?.scope { return scope }
        return nil
    }

    private var groupedTenantKeys: [TenantKey] {
        var seen: [TenantKey] = []
        for i in items where !seen.contains(i.role.key.tenantKey) { seen.append(i.role.key.tenantKey) }
        return seen
    }

    @ViewBuilder private func progressLabel(for role: EligibleRole) -> some View {
        let key = role.key
        if unknown.contains(where: { $0.id == key }) {
            Text("Unknown").font(.caption).foregroundStyle(PanelTheme.attention)
        } else {
            let result = result(for: key)
            ActivationProgressLabel(result: result, running: running && model.inFlight.contains(key),
                                    propagation: model.propagation[key], checking: checking)
            if result == nil && !running, let caption = PolicyNotes.caption(for: role.policy) {
                Label(caption, systemImage: role.policy.requiresApproval ? "person.badge.clock" : "lock.shield")
                    .font(.caption).lineLimit(1).help(PolicyNotes.explanation(for: role.policy) ?? "")
            }
        }
    }

    // Manual Azure roles acquire a resolved ID during activation; the dialog keeps its original key.
    private func result(for key: RoleKey) -> ActivationOutcome.Result? {
        model.progress[key] ?? rowResults[key]
    }

    private func load() {
        rowResults.removeAll()
        submitted.removeAll()
        items = keys.compactMap { key in
            guard let role = model.role(for: key) else { return nil }
            let remembered = model.remembered(for: key)?.lastDuration
            let d = min(remembered ?? role.policy.defaultDuration, role.policy.maximumDuration)
            return Item(role: role, duration: d)
        }
        justification = keys.compactMap { model.remembered(for: $0)?.justification }.first ?? ""
        // The sheet is reused: a stale toggle or a start time from the last run must not carry over.
        scheduleStart = false
        startAt = Date.now.addingTimeInterval(3600)
        excluded.removeAll()
        model.clearProgress(sendable.map(\.id))
        reviewed = Set(sendable.map(\.id))
        reasonFocused = true
    }

    private func submit() async {
        // The default button and a second click can both land here.
        guard canSubmit, !changedSinceReview else { return }
        // Frozen here: what the button showed is what is asked for, and nothing joins it later.
        let sending = sendable
        for item in sending { rowResults[item.id] = nil }
        submitted.formUnion(sending.map(\.id))
        running = true
        model.selectionStepBusy = true
        model.selectionStepFinished = true
        let ticket = needsTicket && !ticketNumber.isEmpty ? TicketInfo(number: ticketNumber, system: ticketSystem) : nil
        // Two minutes of headroom: a start the service sees as "now" would activate immediately.
        let start: Date? = scheduleStart ? max(startAt, Date.now.addingTimeInterval(120)) : nil
        let requests = sending.map {
            ActivationRequest(roleKey: $0.role.key, duration: $0.duration, justification: justification, ticket: ticket,
                              authenticationContext: $0.role.policy.authenticationContext,
                              startDateTime: start)
        }
        let outcomes = await model.activate(requests)
        for outcome in outcomes { rowResults[outcome.roleKey] = outcome.result }
        // Left out at dispatch (it gained access or a request meanwhile): back to a skipped row with its reason.
        for request in requests where result(for: request.roleKey) == nil && model.activationSkipReason(request.roleKey) != nil {
            submitted.remove(request.roleKey)
        }
        let activated = requests.map(\.roleKey).filter {
            if case .activated = result(for: $0) { true } else { false }
        }
        if !activated.isEmpty {
            try? await Task.sleep(for: .seconds(reduceMotion ? 0.4 : ActivationIconPlayback.morphDuration + 0.15))
            // Hold for the first probe rather than ending on the service's word. A role still
            // propagating after this is the panel row's business.
            checking = true
            let inEffect = await model.settledInEffect(activated, within: model.activationInEffectHold)
            checking = false
            if inEffect { try? await Task.sleep(for: .seconds(0.5)) }
        }
        running = false
        model.selectionStepBusy = false
        // Only a run where every role was granted closes by itself: a pending, scheduled, failed
        // or unknown outcome stays up until the user has seen it.
        if activated.count == requests.count { close() }
    }
}

