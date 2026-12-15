import Foundation
import ElevateCore

@MainActor
extension AppModel {
    /// The role's form: the one in progress, else a fresh one from the remembered reason and
    /// duration. Nil when the role is not listed.
    func activationSession(for key: RoleKey) -> ActivationSession? {
        if let existing = activationSessions[key] { return existing }
        guard let role = role(for: key) else { return nil }
        let remembered = remembered(for: key)
        let duration = min(remembered?.lastDuration ?? role.policy.defaultDuration, role.policy.maximumDuration)
        let session = ActivationSession(role: role, duration: duration, justification: remembered?.justification ?? "")
        session.minimumJustification = managed.minimumJustificationLength
        activationSessions[key] = session
        clearProgress([key])
        return session
    }

    /// Opens the card under one row. One card at a time; another role's draft stays in its session.
    func expandActivation(_ key: RoleKey, in place: ActivationCardPlace) {
        // A role's form is in one place at a time: not under a row while its window is open.
        guard !selectMode, !activationWindowsOpen.contains(key), let session = activationSession(for: key) else { return }
        // A draft can sit collapsed for hours: a start that has passed moves forward, as a fresh form's would.
        if session.startAt <= .now { session.startAt = Date.now.addingTimeInterval(3600) }
        session.wantsFocus = true
        expandedActivation = ActivationCardHost(key: key, place: place)
    }

    func collapseActivation() { expandedActivation = nil }

    /// Cancel and Escape: the card goes, and the draft with it unless the activation is under way.
    func cancelActivation(_ key: RoleKey) {
        if expandedActivation?.key == key { expandedActivation = nil }
        if activationSessions[key]?.running != true { activationSessions[key] = nil }
    }

    /// The live assignment an Extend of this role would end; nil when the role is not active.
    func extensionTarget(_ key: RoleKey) -> ActiveAssignment? {
        assignment(for: key).flatMap { $0.status == .active ? $0 : nil }
    }

    // MARK: Window

    /// The role's form moves to its window: a role's form is in one place at a time.
    func activationWindowOpened(_ key: RoleKey) {
        activationWindowsOpen.insert(key)
        if expandedActivation?.key == key { expandedActivation = nil }
        activationSession(for: key)?.wantsFocus = true
    }

    /// The window went away, and a draft goes with it as it always has; a run under way finishes.
    func activationWindowClosed(_ key: RoleKey) {
        activationWindowsOpen.remove(key)
        dropActivationSession(key)
    }

    // MARK: Submit

    /// The role's window is open, or its card is expanded and drawn in the open panel.
    func activationIsOnScreen(_ key: RoleKey) -> Bool {
        activationWindowsOpen.contains(key)
            || (panelIsOpen && expandedActivation?.key == key && activationCardOnScreen == expandedActivation)
    }

    /// Activates from the role's session. Success ends the session and its card; a failure keeps
    /// both, with the draft, and never opens a card that was collapsed.
    func submitActivation(_ key: RoleKey, reduceMotion: Bool = false) async {
        // Return in the reason field and the default button can both land here.
        // Read once: what is sent is what the form showed when the button was pressed.
        let extending = extensionTarget(key)
        guard isOnline, let session = activationSessions[key], session.canSubmit(extending: extending?.id) else { return }
        session.result = nil
        session.extending = extending
        session.acknowledged = nil
        session.running = true
        let ticket = session.needsTicket && !session.ticketNumber.isEmpty
            ? TicketInfo(number: session.ticketNumber, system: session.ticketSystem) : nil
        // Two minutes of headroom: a start the service sees as "now" would activate immediately.
        let start: Date? = session.scheduleStart && extending == nil ? max(session.startAt, Date.now.addingTimeInterval(120)) : nil
        let request = ActivationRequest(roleKey: key, duration: session.duration, justification: session.justification,
                                        ticket: ticket, authenticationContext: session.role.policy.authenticationContext,
                                        startDateTime: start)
        let outcomes = if let extending { await extend(request, replacing: extending.id) } else { await activate([request]) }
        // A manual Azure role is rekeyed by its activation; the session stays under the key it was asked for.
        // `progress` first: activate rewrites some failures there (a failed deactivate-before-extend,
        // lost eligibility) that the outcomes do not carry.
        session.result = progress[key] ?? outcomes.first?.result
            // Left out at dispatch: the role gained access or a request while the form was open.
            ?? activationSkipReason(key).map { .failed(.unexpected(status: 0, body: "Not sent: \($0.lowercased()). Nothing was changed.")) }
            // Abandoned (the configuration changed under it): say so, not a silent return to idle.
            ?? .failed(.unexpected(status: 0, body: "Not completed. Try again."))
        if case .activated(let assignment) = session.result {
            try? await Task.sleep(for: .seconds(reduceMotion ? 0.4 : ActivationIconPlayback.morphDuration + 0.15))
            // Hold for the first probe rather than ending on the service's word. Whatever it says
            // the form ends: a role still propagating after this is the panel row's business.
            session.checking = true
            let inEffect = await settledInEffect([assignment.roleKey], within: activationInEffectHold)
            session.checking = false
            if inEffect { try? await Task.sleep(for: .seconds(0.5)) }
        }
        session.running = false
        session.extending = nil
        // An Extend deactivates first. If the re-activation then failed the role is no longer active, so
        // the "Active now" row or hero card that hosted the form is gone: the card is not on screen,
        // and the user, who just lost the access, must be told.
        if session.failed, let host = expandedActivation, host.key == key, host.place != .roleList, assignment(for: key) == nil {
            expandedActivation = nil
        }
        let onScreen = activationIsOnScreen(key)
        switch session.result {
        case .activated, .scheduled, .pendingApproval: dropActivationSession(key)
        case .failed, nil: break
        }
        if !onScreen { await notifyOutcome(title: session.role.displayName, outcomes: outcomes, attempted: 1) }
    }

    /// Ends a role's form wherever it is; one under way is left to finish.
    func dropActivationSession(_ key: RoleKey) {
        guard activationSessions[key]?.running != true else { return }
        activationSessions[key] = nil
        if expandedActivation?.key == key { expandedActivation = nil }
    }

    /// A role may have left the list: its card and draft go with it. After a refresh a failure that
    /// was still showing moves to the panel's notice, since "no longer eligible" is itself what
    /// triggers the refresh that removes the role.
    func pruneActivationSessions(reportingFailures: Bool = false) {
        for (key, session) in activationSessions where !session.running {
            guard let current = role(for: key) else {
                if reportingFailures, case .failed(let error) = session.result {
                    notice = "\(session.role.displayName): \(error.userMessage)"
                }
                dropActivationSession(key)
                continue
            }
            // A kept draft follows the role: its policy may have changed since the draft was made.
            if session.role != current {
                session.role = current
                session.duration = min(session.duration, current.policy.maximumDuration)
            }
        }
    }
}
