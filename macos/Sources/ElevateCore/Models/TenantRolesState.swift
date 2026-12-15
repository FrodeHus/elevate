import Foundation

/// What a tenant's role view says about how far its roles can be trusted: before the first read,
/// after a read that found nothing, after one that failed in part, and offline. Pure, so "no roles"
/// is never claimed from a read that did not finish or a source that failed.
public struct TenantRolesState: Equatable, Sendable {
    /// Stands in for the list.
    public enum Body: Equatable, Sendable {
        /// Never read, and a read is under way: "Checking your roles".
        case checking
        /// Never read and not reading: offline, or the read failed. Says nothing about how many roles there are.
        case notChecked(offline: Bool)
        /// Every applicable source answered, and none has a role for this account.
        case noRoles
    }

    /// Sits above the list, which stays usable.
    public enum Banner: Equatable, Sendable {
        /// Saved rows only; changes wait for the connection.
        case offline(lastRead: Date?)
        /// These sources failed this time; the others are current.
        case partial([RoleScopeKind])
    }

    public let body: Body?
    public let banner: Banner?

    /// - Parameters:
    ///   - everRead: the tenant has rows from a read, this session or saved from the last one.
    ///   - failed: sources whose last read failed (not ones the account may not read at all).
    ///   - narrowing: a search or filter is set, so an empty list is the filter's doing, not the tenant's.
    public init(everRead: Bool, reading: Bool, online: Bool, roleCount: Int, failed: [RoleScopeKind],
                narrowing: Bool, lastRead: Date?) {
        let failed = failed.sorted { $0.rawValue < $1.rawValue }
        if !everRead {
            body = reading ? .checking : .notChecked(offline: !online)
            banner = nil
            return
        }
        if !online {
            banner = .offline(lastRead: lastRead)
        } else if !failed.isEmpty {
            banner = .partial(failed)
        } else {
            banner = nil
        }
        // Zero only when every source answered, online, and nothing narrows the list.
        body = roleCount == 0 && failed.isEmpty && online && !narrowing ? .noRoles : nil
    }
}
