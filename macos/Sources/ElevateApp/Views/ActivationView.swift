import SwiftUI
import ElevateCore

struct ActivationView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let keys: [RoleKey]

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

    /// Why a row is left out of this run; nil for a row this sheet sent, which shows its outcome.
    private func skipReason(_ key: RoleKey) -> String? {
        submitted.contains(key) ? nil : model.activationSkipReason(key)
    }

    /// What the button would send: before a run every row that can be asked for, afterwards only
    /// confirmed failures. A sibling that succeeded, waits or is unknown is never sent again.
    private var sendable: [Item] {
        items.filter { item in
            guard model.activationSkipReason(item.id) == nil else { return false }
            if submitted.isEmpty { return true }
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

    var body: some View {
        // One role: the form the panel's card shows, over the same session.
        if keys.count == 1, let key = keys.first {
            // A stack, not the bare form: the form draws nothing until its session exists, and a view
            // that draws nothing never appears, so the session would never be made.
            VStack(spacing: 0) { ActivationForm(key: key, onDone: { dismiss() }) }
                .padding(16)
                .frame(width: 380)
                .navigationTitle(model.role(for: key)?.displayName ?? "Activate role")
                .onAppear { model.activationWindowOpened(key) }
                .onDisappear { model.activationWindowClosed(key) }
        } else {
            bulk
        }
    }

    private var bulk: some View {
        VStack(alignment: .leading, spacing: 12) {
            // The rows scroll; the inputs, summary and actions below stay put.
            // A fixed height only when there are many: a scroll view has no height of its own to size the window by.
            if items.count > 6 { ScrollView { bulkTable }.frame(height: 340) } else { bulkTable }
            if (running || !rowResults.isEmpty) && items.count >= 3 {
                ActivationProgressBar(results: items.filter { submitted.contains($0.id) }.map { result(for: $0.id) }, running: running)
            }
            if submitted.isEmpty { inputs }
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
            HStack {
                Text(problem ?? summary).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                Spacer()
                // Closing never withdraws what the service already accepted.
                Button(submitted.isEmpty ? "Cancel" : "Done") { dismiss() }.keyboardShortcut(.cancelAction).disabled(running)
                if changedSinceReview {
                    Button("Confirm changes") { reviewed = Set(sendable.map(\.id)) }.buttonStyle(.borderedProminent)
                } else if submitted.isEmpty || !sendable.isEmpty {
                    Button(submitTitle) { Task { await submit() } }
                        .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent).disabled(!canSubmit)
                }
            }
        }
        .padding(16)
        .frame(width: 560)
        .navigationTitle(submitted.isEmpty ? "Review activation" : "Activation results")
        .onAppear(perform: load)
        .onChange(of: model.progress) { _, progress in
            for key in keys { if let result = progress[key] { rowResults[key] = result } }
        }
    }

    @ViewBuilder private var inputs: some View {
        HStack(spacing: 8) {
            Picker("Start", selection: $scheduleStart) {
                Text("Now").tag(false)
                Text("Later").tag(true)
            }
            .pickerStyle(.segmented).fixedSize()
            if scheduleStart {
                // The lower bound is "now", so it is recomputed on every render rather than captured once.
                DatePicker("Requested start", selection: $startAt, in: Date.now..., displayedComponents: [.date, .hourAndMinute]).fixedSize()
                Text(startAt.formatted(.dateTime.timeZone())).font(.caption).foregroundStyle(.secondary)
            }
        }
        VStack(alignment: .leading, spacing: 4) {
            Text(justificationRequired || model.managed.minimumJustificationLength > 0 ? "Justification" : "Justification (optional)")
                .font(.caption).foregroundStyle(.secondary)
            // A text editor, so Return adds a line; only the button sends.
            TextEditor(text: $justification)
                .font(.body).frame(height: 44).scrollContentBackground(.hidden).padding(4)
                .background(PanelTheme.surface, in: RoundedRectangle(cornerRadius: 6))
                .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(PanelTheme.border))
                .focused($reasonFocused).accessibilityLabel("Justification")
            JustificationCounter(text: justification)
        }
        if needsTicket {
            HStack {
                LabeledContent("Ticket number") { TextField("", text: $ticketNumber) }
                LabeledContent("Ticket system (optional)") { TextField("", text: $ticketSystem) }
            }
            .font(.caption)
        }
    }

    /// A counted verb for what the button will actually send.
    private var submitTitle: String {
        if !submitted.isEmpty { return "Retry \(sendable.count) failed" }
        return PolicyNotes.submitTitle(for: sendable.map(\.role.policy), scheduled: scheduleStart)
    }

    private var summary: String {
        if submitted.isEmpty { return PolicyNotes.submitSummary(for: sendable.map(\.role.policy), skipped: skippedCount) }
        return ["\(submitted.count) submitted", skippedCount > 0 ? "\(skippedCount) skipped" : nil].compactMap { $0 }.joined(separator: " · ")
    }

    /// A grid per tenant: the name column takes whatever the other three do not need, so a long
    /// role name is not truncated beside empty fixed-width columns. Every row emits all four cells
    /// (an empty cell is zero-sized) so the columns stay put when a label is absent.
    private var bulkTable: some View {
        VStack(alignment: .leading, spacing: 8) {
            ForEach(groupedTenantKeys, id: \.self) { tk in
                TenantGroup(tenantKey: tk) {
                    Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 6) {
                        ForEach($items) { $item in
                            if item.role.key.tenantKey == tk {
                                GridRow {
                                    VStack(alignment: .leading, spacing: 1) {
                                        Text(item.role.displayName).lineLimit(1)
                                        let caption = RoleCaption.text(role: item.role, parent: model.subscriptionName(for: item.role.key))
                                        Text(caption).font(.caption2).foregroundStyle(.secondary).lineLimit(2).help(scopeTooltip(item.role.key) ?? caption)
                                    }
                                    .frame(maxWidth: .infinity, alignment: .leading)
                                    if let reason = skipReason(item.id) {
                                        // Stays in view with its reason; it is not part of this run.
                                        emptyCell
                                        emptyCell
                                        Text("Skipped · \(reason)").font(.caption).foregroundStyle(.secondary).gridColumnAlignment(.trailing)
                                    } else {
                                        DurationPicker(duration: $item.duration, maximum: item.role.policy.maximumDuration)
                                            .labelsHidden().fixedSize().disabled(!submitted.isEmpty)
                                        approvalLabel(for: item.role)
                                        progressLabel(for: item.role.key).gridColumnAlignment(.trailing)
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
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

    @ViewBuilder private func approvalLabel(for role: EligibleRole) -> some View {
        if let caption = PolicyNotes.caption(for: role.policy) {
            Label(caption, systemImage: role.policy.requiresApproval ? "person.badge.clock" : "lock.shield")
                .font(.caption).lineLimit(1).fixedSize().help(PolicyNotes.explanation(for: role.policy) ?? "")
        } else {
            emptyCell
        }
    }

    @ViewBuilder private func progressLabel(for key: RoleKey) -> some View {
        if unknown.contains(where: { $0.id == key }) {
            Text("Unknown").font(.caption).foregroundStyle(PanelTheme.attention)
        } else {
            ActivationProgressLabel(result: result(for: key), running: running && model.inFlight.contains(key),
                                    propagation: model.propagation[key], checking: checking)
        }
    }

    // Manual Azure roles acquire a resolved ID during activation; the dialog keeps its original key.
    private func result(for key: RoleKey) -> ActivationOutcome.Result? {
        model.progress[key] ?? rowResults[key]
    }

    /// Keeps a grid cell occupied without taking space, so later cells stay in their columns.
    private var emptyCell: some View { Color.clear.frame(width: 0, height: 0) }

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
        // Only a run where every role was granted closes by itself: a pending, scheduled, failed
        // or unknown outcome stays up until the user has seen it.
        if activated.count == requests.count { dismiss() }
    }
}

/// 30-minute steps from 30 minutes up to `maximum`.
struct DurationPicker: View {
    @Binding var duration: Duration
    let maximum: Duration
    /// A small borderless menu showing just the value (`5 h ⌄`), for rows with little room.
    var compact = false

    private var options: [Duration] {
        let maxMinutes = max(30, Int(maximum.components.seconds / 60))
        return stride(from: 30, through: maxMinutes, by: 30).map { .seconds($0 * 60) }
    }

    var body: some View {
        Group {
            if compact {
                Menu {
                    Picker("Duration", selection: $duration) {
                        ForEach(options, id: \.self) { d in Text(label(d)).tag(d) }
                    }
                    .pickerStyle(.inline)
                } label: { Text(label(duration)).font(.caption) }
                .menuStyle(.borderlessButton).fixedSize()
                .accessibilityLabel("Duration")
                .accessibilityValue(label(duration))
            } else {
                Picker("Duration", selection: $duration) {
                    ForEach(options, id: \.self) { d in Text(label(d)).tag(d) }
                }
            }
        }
        .onAppear { if !options.contains(duration) { duration = nearestOption(to: duration) } }
    }

    /// Snaps to the closest 30-minute step, never past the policy maximum.
    private func nearestOption(to d: Duration) -> Duration {
        let options = options
        guard let first = options.first, let last = options.last else { return .seconds(1800) }
        let minutes = Double(d.components.seconds) / 60
        let snapped = Int((minutes / 30).rounded()) * 30
        return .seconds(min(max(snapped * 60, Int(first.components.seconds)), Int(last.components.seconds)))
    }

    private func label(_ d: Duration) -> String {
        let m = Int(d.components.seconds / 60)
        return m % 60 == 0 ? "\(m / 60) h" : "\(m / 60) h \(m % 60) min"
    }
}
