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
    var duration: Duration
    var justification: String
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

    /// An Extend deactivates first, so a scheduled start would revoke access now: scheduling is ignored there.
    func canSubmit(isExtend: Bool, now: Date = .now) -> Bool {
        !running
            && ManagedPolicy.justificationAccepted(justification, required: justificationRequired, minimum: minimumJustification)
            && (!needsTicket || !ticketNumber.trimmingCharacters(in: .whitespaces).isEmpty)
            // A start that has slipped into the past while the panel sat closed is not submittable.
            && !(scheduleStart && !isExtend && startAt <= now)
    }
}
