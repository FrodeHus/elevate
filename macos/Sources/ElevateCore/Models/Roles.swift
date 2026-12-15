import Foundation

public struct RolePolicy: Codable, Hashable, Sendable {
    public var defaultDuration: Duration
    public var maximumDuration: Duration
    public var requiresJustification: Bool
    public var requiresTicket: Bool
    public var requiresMFA: Bool
    public var requiresApproval: Bool
    /// Conditional Access authentication context id (e.g. "c1") the activation token must carry,
    /// from the `AuthenticationContext_EndUser_Assignment` rule. nil when the role has none.
    public var authenticationContext: String?

    public init(defaultDuration: Duration, maximumDuration: Duration, requiresJustification: Bool,
                requiresTicket: Bool, requiresMFA: Bool, requiresApproval: Bool, authenticationContext: String? = nil) {
        self.defaultDuration = defaultDuration
        self.maximumDuration = maximumDuration
        self.requiresJustification = requiresJustification
        self.requiresTicket = requiresTicket
        self.requiresMFA = requiresMFA
        self.requiresApproval = requiresApproval
        self.authenticationContext = authenticationContext
    }

    public static let manualDefault = RolePolicy(
        defaultDuration: .seconds(3600), maximumDuration: .seconds(8 * 3600),
        requiresJustification: true, requiresTicket: false, requiresMFA: false, requiresApproval: false)
}

public enum RoleSource: String, Codable, Hashable, Sendable { case discovered, manual }

public struct EligibleRole: Codable, Hashable, Sendable, Identifiable {
    public let key: RoleKey
    public var displayName: String
    /// Secondary caption, e.g. the Azure scope's display name and type. Nil for Entra roles.
    public var detail: String?
    public var source: RoleSource
    public var policy: RolePolicy
    /// Name of the group that grants this eligibility (or "group" when only the member type is known);
    /// nil for a direct eligibility. Shown as a caption; activation is unaffected.
    public var viaGroup: String?
    /// Microsoft's privileged classification (Entra) or one of the four privileged Azure roles; false when unknown.
    public var isPrivileged: Bool
    public var id: RoleKey { key }

    public init(key: RoleKey, displayName: String, detail: String? = nil, source: RoleSource, policy: RolePolicy, viaGroup: String? = nil, isPrivileged: Bool = false) {
        self.isPrivileged = isPrivileged
        self.key = key
        self.displayName = displayName
        self.detail = detail
        self.source = source
        self.policy = policy
        self.viaGroup = viaGroup
    }

    public init(from decoder: any Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        key = try c.decode(RoleKey.self, forKey: .key)
        displayName = try c.decode(String.self, forKey: .displayName)
        detail = try c.decodeIfPresent(String.self, forKey: .detail)
        source = try c.decode(RoleSource.self, forKey: .source)
        policy = try c.decode(RolePolicy.self, forKey: .policy)
        viaGroup = try c.decodeIfPresent(String.self, forKey: .viaGroup)
        isPrivileged = try c.decodeIfPresent(Bool.self, forKey: .isPrivileged) ?? false   // caches written before the crown
    }
}

/// How an assignment reaches the account, when the provider said so. Never guessed: nil means unknown.
public enum AssignmentSource: Codable, Hashable, Sendable {
    case direct
    /// Through a group; the name when the provider supplied it.
    case group(String?)

    /// From a PIM `memberType`; anything but Direct or Group is left unknown.
    public init?(memberType: String?, groupName: String? = nil) {
        switch memberType?.lowercased() {
        case "direct": self = .direct
        case "group": self = .group(groupName)
        default: return nil
        }
    }
}

/// One row's identity: the entitlement plus the provider's instance. Two activations of the same
/// `RoleKey` (direct and through a group, say) are different rows.
public struct AssignmentID: Hashable, Sendable {
    public let roleKey: RoleKey
    public let instance: String
    public init(roleKey: RoleKey, instance: String) { self.roleKey = roleKey; self.instance = instance }
}

public struct ActiveAssignment: Codable, Hashable, Sendable, Identifiable {
    public enum Status: Codable, Hashable, Sendable {
        case active, pendingApproval, pendingProvisioning, scheduled, failed(String)
    }
    public let roleKey: RoleKey
    public var assignmentId: String?
    /// Stable schedule identity shared by activation requests and refreshed instances.
    public var scheduleId: String?
    /// The originating activation request, retained when the service creates an instance.
    public var activationRequestId: String?
    public var startDateTime: Date
    public var endDateTime: Date?
    public var status: Status
    /// Direct or through a group, as the provider reported it; nil when it did not say.
    public var source: AssignmentSource?
    /// The role's name and its scope's caption as the provider's own answer gave them, so an
    /// assignment with no eligibility behind it (a row from another path, an empty catalogue) still reads.
    public var roleName: String?
    public var scopeCaption: String?
    /// The request id first: it is the one identifier an activation's answer and the refreshed
    /// instance both carry, so the row keeps its identity when the request becomes an instance.
    public var id: AssignmentID { AssignmentID(roleKey: roleKey, instance: activationRequestId ?? scheduleId ?? assignmentId ?? "") }

    /// Whether `other` is this same provider instance, by an identifier both carry. Never by
    /// label, position or time.
    public func isSameInstance(as other: ActiveAssignment) -> Bool {
        guard roleKey == other.roleKey else { return false }
        func shared(_ a: String?, _ b: String?) -> Bool { a != nil && a == b }
        return shared(activationRequestId, other.activationRequestId) || shared(scheduleId, other.scheduleId)
            || shared(assignmentId, other.assignmentId)
    }

    public init(roleKey: RoleKey, assignmentId: String?, startDateTime: Date, endDateTime: Date?, status: Status, scheduleId: String? = nil, activationRequestId: String? = nil, source: AssignmentSource? = nil,
                roleName: String? = nil, scopeCaption: String? = nil) {
        self.source = source
        self.roleName = roleName
        self.scopeCaption = scopeCaption
        self.roleKey = roleKey
        self.assignmentId = assignmentId
        self.scheduleId = scheduleId
        self.activationRequestId = activationRequestId
        self.startDateTime = startDateTime
        self.endDateTime = endDateTime
        self.status = status
    }

    /// Whether this activation's window is over by `now`, whatever the last read said. A refresh
    /// that cannot reach a tenant keeps its known rows; this is what lets the app drop the ones
    /// that have ended meanwhile. Requests and failures have no window of their own and never lapse.
    public func hasLapsed(at now: Date) -> Bool {
        guard status == .active || status == .scheduled, let endDateTime else { return false }
        return endDateTime <= now
    }
}

public struct TicketInfo: Codable, Hashable, Sendable {
    public var number: String
    public var system: String
    public init(number: String, system: String) { self.number = number; self.system = system }
}

public struct ActivationRequest: Codable, Hashable, Sendable, Identifiable {
    public let roleKey: RoleKey
    public var duration: Duration
    public var justification: String
    public var ticket: TicketInfo?
    /// Authentication context the role's policy demands; the coordinator asks for a token carrying it.
    public var authenticationContext: String?
    /// When the activation should begin; nil means immediately.
    public var startDateTime: Date?
    public var id: RoleKey { roleKey }

    public init(roleKey: RoleKey, duration: Duration, justification: String, ticket: TicketInfo? = nil,
                authenticationContext: String? = nil, startDateTime: Date? = nil) {
        self.roleKey = roleKey
        self.duration = duration
        self.justification = justification
        self.ticket = ticket
        self.authenticationContext = authenticationContext
        self.startDateTime = startDateTime
    }
}
