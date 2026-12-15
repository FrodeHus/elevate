import Foundation

/// Names one incoming request. The service's request id alone does not: the same id can come back
/// under another account, tenant or provider, so everything that remembers a request uses this.
public struct ApprovalKey: Codable, Hashable, Sendable {
    public let tenantKey: TenantKey
    public let kind: RoleScopeKind
    public let requestId: String
    public init(tenantKey: TenantKey, kind: RoleScopeKind, requestId: String) {
        self.tenantKey = tenantKey
        self.kind = kind
        self.requestId = requestId
    }
}

/// One activation request waiting for the signed-in user's decision as an approver.
public struct ApprovalRequest: Codable, Hashable, Sendable {
    /// What the requester asked for. Only `activate` can be decided through the APIs;
    /// extend and renew requests are listed with a pointer to the portal.
    public enum Action: String, Codable, Sendable { case activate, extend, renew, other }

    /// Request id (Graph) or request name (ARM).
    public var id: String
    public var tenantKey: TenantKey
    public var kind: RoleScopeKind
    public var action: Action
    /// Role or group display name; falls back to the id when the service did not expand it.
    public var targetName: String
    /// Azure scope display, or "member"/"owner" for a group request.
    public var scopeCaption: String?
    /// The role definition, group or app role id as the service gave it; nil when it named none.
    public var targetId: String?
    /// Where the role applies, exactly as the service wrote it: the ARM scope, the directory scope,
    /// the group's access id or the application's id. Nil when it did not say.
    public var scopePath: String?
    /// Display name or UPN of the requester; falls back to their principal id.
    public var requesterName: String
    public var justification: String?
    public var requestedDuration: Duration?
    public var createdAt: Date?
    /// Graph: the approval id (equal to the request id). ARM: `properties.approvalId`.
    public var decisionRef: String?

    public var key: ApprovalKey { ApprovalKey(tenantKey: tenantKey, kind: kind, requestId: id) }

    /// Whether the service said exactly what is being asked for. Without both halves two requests
    /// can read the same here, so the portal has to settle it.
    public var isTargetKnown: Bool { targetId?.isEmpty == false && scopePath?.isEmpty == false }

    /// Whether Elevate can send a decision: an activation, a target that can be told apart and a
    /// reference to decide on. Everything else is inspected here and decided in the portal.
    public var canDecide: Bool { action == .activate && isTargetKnown && decisionRef?.isEmpty == false }

    /// The subscription in the scope path; nil outside one. Never worked out from a name.
    public var subscriptionId: String? {
        guard kind == .azureResource else { return nil }
        return ArmScope.segments(scopePath).first { $0.kind == .subscription }?.name
    }

    /// Why this request has to be settled in the portal; nil when Elevate can decide it.
    public var portalReason: String? {
        switch action {
        case .extend: "Extensions are decided in the portal. Use the account above."
        case .renew: "Renewals are decided in the portal. Use the account above."
        case .other: "Elevate does not know this kind of request. Review it in the portal, using the account above."
        case .activate:
            if !isTargetKnown {
                "The service did not say exactly what this request covers. Check it in the portal, using the account above."
            } else if !canDecide {
                "The service gave no approval reference for this request, so it can only be decided in the portal, using the account above."
            } else { nil }
        }
    }

    /// The identifier that tells this target from another with the same name: the ARM path, the
    /// directory scope, the group's id or the application's.
    public var exactReference: String? { kind == .group ? targetId : scopePath == "/" ? nil : scopePath }

    /// Kind, scope and scope type in words: "Azure · Production / rg-payments · Resource group".
    /// `subscriptionName` is the name some role told us for `subscriptionId`; the id stands in for it.
    public func scopeText(subscriptionName: String? = nil) -> String {
        switch kind {
        case .entraDirectory:
            guard let scopePath, !scopePath.isEmpty else { return "Entra ID · Scope not reported" }
            return "Entra ID · " + (scopePath == "/" ? "Tenant-wide" : "Scoped to \(scopePath)")
        case .azureResource:
            let last = ArmScope.segments(scopePath).last
            guard let name = ArmScope.displayName(detail: scopeCaption) ?? (last?.kind == .subscription ? subscriptionName : nil) ?? last?.name ?? scopePath, !name.isEmpty else { return "Azure · Scope not reported" }
            let nested = last?.kind == .resourceGroup || last?.kind == .resource
            let parent = nested ? (subscriptionName ?? subscriptionId).map { "\($0) / " } ?? "" : ""
            let type = ArmScope.label(last?.kind ?? .unknown)
            return "Azure · \(parent)\(name) · \(type.prefix(1).uppercased() + type.dropFirst())"
        case .group:
            guard let access = scopePath ?? scopeCaption, !access.isEmpty else { return "Group · Access not reported" }
            return "Group · \(access.prefix(1).uppercased() + access.dropFirst())"
        case .appRole:
            return "Application · " + (scopeCaption ?? scopePath ?? "Not reported")
        }
    }

    public init(id: String, tenantKey: TenantKey, kind: RoleScopeKind, action: Action,
                targetName: String, scopeCaption: String? = nil, targetId: String? = nil, scopePath: String? = nil, requesterName: String,
                justification: String? = nil, requestedDuration: Duration? = nil,
                createdAt: Date? = nil, decisionRef: String? = nil) {
        self.id = id
        self.tenantKey = tenantKey
        self.kind = kind
        self.action = action
        self.targetName = targetName
        self.scopeCaption = scopeCaption
        self.targetId = targetId
        self.scopePath = scopePath
        self.requesterName = requesterName
        self.justification = justification
        self.requestedDuration = requestedDuration
        self.createdAt = createdAt
        self.decisionRef = decisionRef
    }
}

/// Which pending requests have not been notified about yet.
public enum ApprovalDiff {
    /// Requests in `current` that are not in `seen`, in input order. `legacyIds` are the bare
    /// request ids older versions stored: one of those was announced then and is not again.
    public static func newRequests(seen: Set<ApprovalKey>, legacyIds: Set<String> = [], current: [ApprovalRequest]) -> [ApprovalRequest] {
        current.filter { !seen.contains($0.key) && !legacyIds.contains($0.id) }
    }
}
