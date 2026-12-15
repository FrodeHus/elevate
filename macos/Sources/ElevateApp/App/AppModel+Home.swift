import Foundation
import ElevateCore

enum TenantMark: Equatable { case active(Int), error, none }

@MainActor
extension AppModel {
    /// Whether the row's Extend button is offered: past Entra's five minute lock, inside the extend
    /// window, and the role does not need approval.
    func canExtendNow(_ key: RoleKey, now: Date = .now) -> Bool {
        guard let a = assignment(for: key), !active.hasSeveralActive(key), 300 - now.timeIntervalSince(a.startDateTime) <= 0 else { return false }
        return ExtendWindow.canExtend(a, policy: role(for: key)?.policy ?? .manualDefault, now: now)
    }

    /// What a one-click Extend would send ("4 h · the reason"); nil when Extend opens the form instead.
    func extendSummary(for key: RoleKey) -> String? {
        guard let role = role(for: key),
              case .ready(let requests) = QuickActivate.decide(role: role, memory: remembered(for: key),
                                                               minimumJustification: managed.minimumJustificationLength),
              let request = requests.first else { return nil }
        return [Countdown.label(request.duration), request.justification].filter { !$0.isEmpty }.joined(separator: " · ")
    }

    /// The soonest-expiring active row, when it is the one Extend applies to.
    var heroAssignment: ActiveAssignment? {
        activeAssignments(in: nil).first.flatMap { canExtendNow($0.roleKey) ? $0 : nil }
    }

    /// Whatever the search says: an overview that only looks empty because of a query is not empty.
    var homeIsEmpty: Bool { approvals(in: nil).isEmpty && active.values.isEmpty && recentlyDeactivated.isEmpty }

    /// The sidebar's counts: what "Active now" would list, whatever the filter says.
    var totalActiveCount: Int { activeNowCount() }

    enum SyncState { case synced, syncing, attention, offline }

    /// The footer's line, from what the refresh actually did: never "synced" over a failed or
    /// withheld read. `now` is the footer's own clock.
    func syncStatus(now: Date = .now) -> (state: SyncState, text: String) {
        if !isOnline { return (.offline, "Offline · showing what was last read") }
        if !busy.isEmpty { return (.syncing, "Syncing…") }
        if !signInNeeded.isEmpty { return (.attention, "Sign-in needed · some rows may be out of date") }
        let failed = state.tenants.count { hasError($0.id) }
        if failed > 0 { return (.attention, "\(failed) tenant\(failed == 1 ? "" : "s") could not be read · showing what was last read") }
        guard lastRefresh != .distantPast else { return (.syncing, "Not synced yet") }
        let minutes = Int(now.timeIntervalSince(lastRefresh) / 60)
        return (.synced, minutes < 1 ? "Synced just now" : "Synced \(minutes) min ago")
    }

    private func hasError(_ key: TenantKey) -> Bool { (tenantErrors[key] ?? tenant(key)?.lastDiscoveryError) != nil }

    /// What a collapsed TENANTS header warns about: an account that must sign in again, or any tenant with an error.
    var sidebarNeedsAttention: Bool {
        !signInNeeded.isEmpty || state.tenants.contains { hasError($0.id) }
    }

    func sidebarMark(for key: TenantKey) -> TenantMark {
        let n = activeNowCount(in: key)
        return n > 0 ? .active(n) : hasError(key) ? .error : .none
    }
}
