import Foundation
import Observation
import ElevateCore

/// Which row hosts a role's activation card: a role can be on screen twice (under "Active now", as a
/// row or as the expiring-soon card, and in the eligible list), and the card opens only under the one
/// clicked. The expiring-soon card is `activeNow` too: the first active row turns into it and back
/// on the clock, and an open form must stay put across that.
enum ActivationCardPlace: Hashable { case roleList, activeNow }

struct ActivationCardHost: Hashable {
    let key: RoleKey
    let place: ActivationCardPlace
}

/// One role's activation form, kept in the app model rather than a view: the panel closes whenever
/// it loses focus (an MFA step opens the browser) and neither a typed reason nor a result may go
/// with it. Never persisted.
@MainActor @Observable
final class ActivationSession {
    let roleKey: RoleKey
    var role: EligibleRole
    /// Changing the terms withdraws the extension acknowledgement.
    var duration: Duration { didSet { if duration != oldValue { acknowledged = nil } } }
    var justification: String
    /// The exact assignment the user agreed to end for an extension; nil until they tick the box.
    /// Compared with the live one, so a target that changed is unacknowledged again.
    var acknowledged: AssignmentID?
    var ticketNumber = ""
    var ticketSystem = ""
    var scheduleStart = false
    var startAt = Date.now.addingTimeInterval(3600)
    var running = false
    /// True while the form is holding for the first propagation probe.
    var checking = false
    var result: ActivationOutcome.Result?
    /// The assignment an Extend is replacing. Activation deactivates it first, which takes the role
    /// out of the active list: "Active now" keeps its row from this while the form runs.
    var extending: ActiveAssignment?
    /// Set when the form is opened; the form takes the keyboard once and clears it, so a row that
    /// scrolls back into the lazy list does not pull focus again.
    var wantsFocus = false
    /// The organization's floor for the reason's length; 0 when not managed.
    var minimumJustification = 0

    init(role: EligibleRole, duration: Duration, justification: String) {
        self.roleKey = role.key
        self.role = role
        self.duration = duration
        self.justification = justification
    }

    var needsTicket: Bool { role.policy.requiresTicket }
    var justificationRequired: Bool { role.policy.requiresJustification }
    var failed: Bool { if case .failed = result { true } else { false } }

    /// Why the form cannot be sent, said beside its button; nil when it can. `extending` is the live
    /// assignment an Extend would end: it has no scheduling (a later start would revoke access now).
    func problem(extending: AssignmentID? = nil, now: Date = .now, zone: TimeZone = .current) -> String? {
        if !ManagedPolicy.justificationAccepted(justification, required: justificationRequired, minimum: minimumJustification) {
            return minimumJustification > 0 ? "Enter a justification of at least \(minimumJustification) characters." : "Enter a justification."
        }
        if needsTicket && ticketNumber.trimmingCharacters(in: .whitespaces).isEmpty { return "Enter a ticket number." }
        if let extending { return acknowledged == extending ? nil : "Confirm that access may be interrupted." }
        // A start that has slipped into the past while the panel sat closed is not submittable.
        guard scheduleStart else { return nil }
        return LocalStart.problem(startAt, in: zone) ?? (startAt <= now ? "Choose a future start." : nil)
    }

    func canSubmit(extending: AssignmentID? = nil, now: Date = .now) -> Bool {
        !running && problem(extending: extending, now: now) == nil
    }
}
