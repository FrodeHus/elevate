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

    var body: some View {
        // Read, never created, here: a session is made by whoever opens the form.
        if let session = model.activationSessions[key] { form(session) }
    }

    @ViewBuilder private func form(_ session: ActivationSession) -> some View {
        @Bindable var session = session
        let role = session.role
        let isExtend = model.isExtend(key)
        VStack(alignment: .leading, spacing: compact ? 8 : 12) {
            if !compact, let detail = role.detail {
                Text(detail).font(.caption).foregroundStyle(.secondary).lineLimit(2).help(scopeTooltip ?? detail)
            }
            if case .failed(let error) = shownResult(session) {
                Label(error.userMessage, systemImage: "exclamationmark.triangle")
                    .font(.caption).foregroundStyle(.red).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
            }
            HStack(spacing: 12) {
                DurationPicker(duration: $session.duration, maximum: role.policy.maximumDuration).fixedSize()
                // Extend re-activates by deactivating first, so a scheduled start would revoke access now.
                if !isExtend {
                    Toggle("Start at", isOn: $session.scheduleStart)
                        // A start that passed while the form sat open is no start: begin an hour out again.
                        .onChange(of: session.scheduleStart) { _, on in
                            if on, session.startAt <= .now { session.startAt = Date.now.addingTimeInterval(3600) }
                        }
                    if session.scheduleStart {
                        // The lower bound is "now", so it is recomputed on every render rather than captured once.
                        DatePicker("", selection: $session.startAt, in: Date.now..., displayedComponents: [.date, .hourAndMinute])
                            .labelsHidden()
                    }
                }
            }
            TextField("Reason", text: $session.justification, axis: .vertical).lineLimit(2...4)
                .focused($reasonFocused)
                .onSubmit { submit() }
            JustificationCounter(text: session.justification)
            if session.needsTicket {
                HStack {
                    TextField("Ticket number", text: $session.ticketNumber)
                    TextField("Ticket system", text: $session.ticketSystem)
                }
            }
            if role.policy.requiresApproval {
                note("Requires approval before it becomes active", "person.badge.clock")
            }
            if role.policy.requiresMFA {
                note("Requires MFA; you may be asked to sign in again", "lock.shield")
            }
            if let ctx = role.policy.authenticationContext {
                note("Conditional Access applies (context \(ctx)); a step-up sign-in may follow", "checkmark.shield")
            }
            HStack {
                // The failure label above already presents the full, selectable message.
                if case .failed = shownResult(session) { EmptyView() } else {
                    ActivationProgressLabel(result: shownResult(session), running: session.running,
                                            propagation: model.propagation[key], checking: session.checking,
                                            showsWorking: !compact)
                }
                Spacer()
                if !session.running {
                    if compact { Button("Cancel") { cancel() } }
                    else { Button("Cancel") { cancel() }.keyboardShortcut(.cancelAction) }
                }
                if compact { submitButton(session, isExtend: isExtend) }
                else { submitButton(session, isExtend: isExtend).keyboardShortcut(.defaultAction) }
            }
        }
        // One switch for every input; the buttons carry their own rule.
        .disabled(session.running)
        // Once per opening: a row that scrolls back into the lazy list must not pull focus again.
        .onAppear {
            if session.wantsFocus {
                session.wantsFocus = false
                reasonFocused = true
            }
        }
    }

    private func submitButton(_ session: ActivationSession, isExtend: Bool) -> some View {
        Button(PolicyNotes.actionTitle(for: session.role.policy)) { submit() }
            .buttonStyle(.borderedProminent)
            .disabled(!session.canSubmit(isExtend: isExtend) || !model.isOnline)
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
