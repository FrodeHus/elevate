import Foundation
import ElevateCore

enum TenantMark: Equatable { case active(Int), error, none }

@MainActor
extension AppModel {
    /// Whether the row's Extend button is offered: past Entra's five minute lock, inside the extend
    /// window, and the role does not need approval.
    func canExtendNow(_ key: RoleKey, now: Date = .now) -> Bool {
        guard let a = assignment(for: key), 300 - now.timeIntervalSince(a.startDateTime) <= 0 else { return false }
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
