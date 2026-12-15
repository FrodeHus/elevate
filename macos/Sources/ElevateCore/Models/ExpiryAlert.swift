import Foundation

/// What an expiry alert may say and do, kept apart from the platform notifier so both clients
/// and the tests agree on it.
public enum ExpiryAlert {
    /// Text used when the user hides notification details: no role, tenant, account or package names.
    public static let privateWarningTitle = "Access expires in 5 minutes"
    public static let privateExpiredTitle = "Access expired"
    public static let privatePackageTitle = "Access package expired"
    public static let privateUpdateTitle = "Elevate has an update"
    public static let privateBody = "Open Elevate for details."

    /// A stable identity for an assignment's alerts, so a refresh replaces them instead of adding
    /// duplicates. Provider ids first; with none, the role key itself, which is deterministic.
    public static func identity(of a: ActiveAssignment) -> String {
        if let id = a.assignmentId ?? a.scheduleId ?? a.activationRequestId { return id }
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        return (try? encoder.encode(a.roleKey)).map { String(decoding: $0, as: UTF8.self) } ?? a.roleKey.tenantId
    }

    /// Whether a "expires in 5 minutes" alert no longer describes the assignment: it ended, or
    /// is no longer active. An extended assignment (later end) still matches. Opening an outdated
    /// alert must show what changed, never redirect to a same-named role or reactivate.
    public static func isOutdated(current: ActiveAssignment?, now: Date) -> Bool {
        guard let current, current.status == .active else { return true }
        if let end = current.endDateTime, end <= now { return true }
        return false
    }
}
