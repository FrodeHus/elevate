import SwiftUI
import ElevateCore

/// The single-role activation form over the model's `ActivationSession`. The card under a role row
/// and the single-role activation window both show it, so the two cannot drift. `onDone` runs after
/// a submit that ended the session and after Cancel; the window dismisses on it.
struct ActivationForm: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let key: RoleKey
    /// In the panel: tighter, and no default or cancel shortcut, which belong to the panel there.
    var compact = false
    var onDone: (() -> Void)?
    @FocusState private var reasonFocused: Bool
    @FocusState private var cancelFocused: Bool

    var body: some View {
        // Read, never created, here: a session is made by whoever opens the form.
        if let session = model.activationSessions[key] { form(session) }
    }

    @ViewBuilder private func form(_ session: ActivationSession) -> some View {
        @Bindable var session = session
        let role = session.role
        // The live assignment, not a flag from when the form opened: a role that became active
        // under an open form turns into an extension review, unacknowledged.
        let extending = model.extensionTarget(key)
        VStack(alignment: .leading, spacing: compact ? 8 : 12) {
            target(role, extending: extending)
            if case .failed(let error) = shownResult(session) {
                Label(error.userMessage, systemImage: "exclamationmark.triangle")
                    .font(.caption).foregroundStyle(PanelTheme.danger).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
            }
            if extending != nil {
                VStack(alignment: .leading, spacing: 2) {
                    Label("Your current access will end first", systemImage: "exclamationmark.triangle")
                        .font(.caption.weight(.semibold)).foregroundStyle(PanelTheme.attention)
                    Text("Elevate will then request a new activation. You may lose access if approval is delayed or the request fails. The new duration starts at the replacement, not when the current access would have expired.")
                        .font(.caption).fixedSize(horizontal: false, vertical: true)
                }
            }
            HStack(spacing: 12) {
                LabeledContent(extending == nil ? "Duration" : "New duration") {
                    DurationPicker(duration: $session.duration, maximum: role.policy.maximumDuration).labelsHidden().fixedSize()
                }
                .fixedSize()
                // Extend re-activates by deactivating first, so a scheduled start would revoke access now.
                if extending == nil {
                    Picker("Start", selection: $session.scheduleStart) {
                        Text("Now").tag(false)
                        Text("Later").tag(true)
                    }
                    .pickerStyle(.segmented).fixedSize()
                    // A start that passed while the form sat open is no start: begin an hour out again.
                    .onChange(of: session.scheduleStart) { _, on in
                        if on, session.startAt <= .now { session.startAt = Date.now.addingTimeInterval(3600) }
                    }
                }
            }
            if extending == nil, session.scheduleStart {
                // The lower bound is "now", so it is recomputed on every render rather than captured once.
                // A DatePicker yields an instant, so a local time that does not exist or occurs twice cannot be entered.
                DatePicker("Requested start", selection: $session.startAt, in: Date.now..., displayedComponents: [.date, .hourAndMinute])
                    .fixedSize()
            }
            // The preview follows the clock: "now" moves while the form sits open.
            TimelineView(.periodic(from: .now, by: 30)) { context in
                let start = extending == nil && session.scheduleStart ? session.startAt : context.date
                Text("Requested end · \(Self.timing(start.addingTimeInterval(TimeInterval(session.duration.components.seconds))))")
                    .font(.caption).foregroundStyle(.secondary)
            }
            VStack(alignment: .leading, spacing: 4) {
                Text(session.justificationRequired || session.minimumJustification > 0 ? "Justification" : "Justification (optional)")
                    .font(.caption).foregroundStyle(.secondary)
                // A text editor, so Return adds a line; only the button sends.
                TextEditor(text: $session.justification)
                    .font(.body).frame(height: 44).scrollContentBackground(.hidden)
                    .padding(4)
                    .background(PanelTheme.surface, in: RoundedRectangle(cornerRadius: 6))
                    .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(PanelTheme.border))
                    .focused($reasonFocused)
                    .accessibilityLabel("Justification")
                JustificationCounter(text: session.justification)
            }
            if session.needsTicket {
                HStack {
                    LabeledContent("Ticket number") { TextField("", text: $session.ticketNumber) }
                    LabeledContent("Ticket system (optional)") { TextField("", text: $session.ticketSystem) }
                }
                .font(.caption)
            }
            if role.policy.requiresApproval {
                note("Requires approval. \(extending == nil && session.scheduleStart ? "The requested start is not guaranteed." : "Access starts only after approval.")", "person.badge.clock")
            }
            if role.policy.requiresMFA {
                note("Requires MFA; you may need to sign in again. Your draft stays here.", "lock.shield")
            }
            if let ctx = role.policy.authenticationContext {
                note("Conditional Access applies (context \(ctx)); a step-up sign-in may follow", "checkmark.shield")
            }
            if let extending {
                Toggle("I understand access may be interrupted.", isOn: Binding(
                    get: { session.acknowledged == extending.id },
                    set: { session.acknowledged = $0 ? extending.id : nil }))
                    .toggleStyle(.checkbox).font(.callout)
            }
            HStack {
                // The failure label above already presents the full, selectable message.
                if case .failed = shownResult(session) { EmptyView() } else if session.running || session.result != nil {
                    ActivationProgressLabel(result: shownResult(session), running: session.running,
                                            propagation: model.propagation[key], checking: session.checking,
                                            showsWorking: !compact)
                } else if let problem = !model.isOnline ? "Offline. Reconnect to submit." : session.problem(extending: extending?.id) {
                    // A disabled button says why, beside it.
                    Text(problem).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Spacer()
                if !session.running {
                    if compact { Button("Cancel") { cancel() }.focused($cancelFocused) }
                    else { Button("Cancel") { cancel() }.keyboardShortcut(.cancelAction).focused($cancelFocused) }
                }
                // An extension is never the default action: Return must not end access.
                if compact || extending != nil { submitButton(session, extending: extending) }
                else { submitButton(session, extending: extending).keyboardShortcut(.defaultAction) }
            }
        }
        // One switch for every input; the buttons carry their own rule.
        .disabled(session.running)
        // Once per opening: a row that scrolls back into the lazy list must not pull focus again.
        .onAppear {
            if session.wantsFocus {
                session.wantsFocus = false
                // A review that ends access opens on Cancel.
                if extending != nil { cancelFocused = true } else { reasonFocused = true }
            }
        }
    }

    /// Tenant, account, exact scope and source, repeated in the form: the list around an inline
    /// card can scroll, and a detached window has no list at all.
    @ViewBuilder private func target(_ role: EligibleRole, extending: ActiveAssignment?) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            if !compact { Text(extending == nil ? role.displayName : "Extend \(role.displayName)").font(.headline) }
            Text("\(model.tenant(key.tenantKey)?.displayName ?? key.tenantId) · \(model.identity(key.identityId)?.upn ?? key.identityId)")
                .lineLimit(1).truncationMode(.middle)
            // Under a row the row itself names the scope, the source and the time left.
            if !compact {
                HStack(spacing: 6) {
                    Text(RoleCaption.text(role: role, assignment: extending, parent: model.subscriptionName(for: key)))
                        .lineLimit(2).help(scopeTooltip ?? "")
                    if let extending { RemainingTime(assignment: extending) }
                }
            }
        }
        .font(.caption).foregroundStyle(.secondary)
        .accessibilityElement(children: .combine)
    }

    /// Local date, time and zone; the date is always there, so an end past midnight reads as tomorrow.
    static func timing(_ date: Date) -> String {
        date.formatted(.dateTime.weekday(.abbreviated).day().month(.abbreviated).year().hour().minute().timeZone())
    }

    @ViewBuilder private func submitButton(_ session: ActivationSession, extending: ActiveAssignment?) -> some View {
        let button = Button(PolicyNotes.submitTitle(for: session.role.policy, scheduled: session.scheduleStart, extending: extending != nil)) { submit() }
            .disabled(!session.canSubmit(extending: extending?.id) || !model.isOnline)
        // Ending access is not styled as a routine activation.
        if extending != nil { button.buttonStyle(.bordered).tint(PanelTheme.critical) } else { button.buttonStyle(.borderedProminent) }
    }

    private func note(_ text: String, _ symbol: String) -> some View {
        Label(text, systemImage: symbol).font(.caption).fixedSize(horizontal: false, vertical: true)
    }

    /// While running the model's progress is the news; afterwards the session holds the result.
    private func shownResult(_ session: ActivationSession) -> ActivationOutcome.Result? {
        session.result ?? (session.running ? model.progress[key] : nil)
    }

    /// Azure captions are the scope's display name; the full ARM path is one hover away.
    private var scopeTooltip: String? {
        if case .azureResource(let scope, _) = key.scope { return scope }
        return nil
    }

    private func cancel() {
        model.cancelActivation(key)
        onDone?()
    }

    private func submit() {
        Task {
            await model.submitActivation(key, reduceMotion: reduceMotion)
            if model.activationSessions[key] == nil { onDone?() }
        }
    }
}

/// Under a reason field while the organization's minimum length is not met.
struct JustificationCounter: View {
    @Environment(AppModel.self) private var model
    let text: String

    var body: some View {
        let minimum = model.managed.minimumJustificationLength
        let count = text.trimmingCharacters(in: .whitespacesAndNewlines).count
        if count < minimum {
            Text("\(count) / \(minimum) characters. Your organization requires at least \(minimum).")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
    }
}
