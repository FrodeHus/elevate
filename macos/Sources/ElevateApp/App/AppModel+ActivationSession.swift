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
        activationSessions[key] = session
        clearProgress([key])
        return session
    }

    /// Opens the card under one row. One card at a time; another role's draft stays in its session.
    func expandActivation(_ key: RoleKey, in place: ActivationCardPlace) {
        // A role's form is in one place at a time: not under a row while its window is open.
        guard !selectMode, !activationWindowsOpen.contains(key), activationSession(for: key) != nil else { return }
        expandedActivation = ActivationCardHost(key: key, place: place)
    }

    func collapseActivation() { expandedActivation = nil }

    /// Cancel and Escape: the card goes, and the draft with it unless the activation is under way.
    func cancelActivation(_ key: RoleKey) {
        if expandedActivation?.key == key { expandedActivation = nil }
        if activationSessions[key]?.running != true { activationSessions[key] = nil }
    }

    func isExtend(_ key: RoleKey) -> Bool { assignment(for: key)?.status == .active }
}
