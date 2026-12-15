import Foundation

/// PIM for Groups through Microsoft Graph: eligibility for, and activation of, group membership or ownership.
public struct GroupProvider: PIMProvider {
    public let kind: RoleScopeKind = .group
    public let scopes = GroupScopes.all
    let transport: GraphTransport

    public init(http: any HTTPClient, tokens: any TokenProviding) {
        transport = GraphTransport(http: http, tokens: tokens)
    }

    // MARK: Wire models

    struct GroupRef: Decodable { let id: String?; let displayName: String? }
    struct Instance: Decodable {
        let id: String
        let principalId: String?
        let groupId: String
        let accessId: String
        let memberType: String?
        let assignmentScheduleId: String?
        let assignmentType: String?
        let startDateTime: Date?
        let endDateTime: Date?
        let group: GroupRef?
    }
    struct ScheduleRequest: Decodable {
        let id: String
        let status: String
        let targetScheduleId: String?
        let action: String?
        let groupId: String
        let accessId: String
        let createdDateTime: Date?
        let scheduleInfo: ScheduleInfo?
    }
    static let base = "/identityGovernance/privilegedAccess/group"

    static func access(_ raw: String) -> GroupAccess { raw.caseInsensitiveCompare("owner") == .orderedSame ? .owner : .member }
    static func isGroupMember(_ memberType: String?) -> Bool { memberType?.caseInsensitiveCompare("group") == .orderedSame }

    // MARK: Reads

    public func eligibleRoles(identity: Identity, tenant: TenantContext) async throws -> [EligibleRole] {
        let items = try await transport.listAll(Instance.self, identity: identity, tenantId: tenant.tenantId,
                                      url: try transport.graphURL("\(Self.base)/eligibilityScheduleInstances/filterByCurrentUser(on='principal')?$expand=group($select=id,displayName)"), scopes: scopes)
        var seen = Set<RoleScope>()
        var roles: [EligibleRole] = []
        for i in items {
            let access = Self.access(i.accessId)
            let scope = RoleScope.group(groupId: i.groupId, accessId: access)
            guard seen.insert(scope).inserted else { continue }
            roles.append(EligibleRole(key: RoleKey(identityId: identity.id, tenantId: tenant.tenantId, scope: scope),
                                      displayName: i.group?.displayName ?? i.groupId,
                                      detail: access == .owner ? "owner" : "member",
                                      source: .discovered, policy: .manualDefault,
                                      viaGroup: Self.isGroupMember(i.memberType) ? "group" : nil))
        }
        return roles.sorted { ($0.displayName, $0.detail ?? "") < ($1.displayName, $1.detail ?? "") }
    }

    public func activeAssignments(identity: Identity, tenant: TenantContext) async throws -> [ActiveAssignment] {
        let instances = try await transport.listAll(Instance.self, identity: identity, tenantId: tenant.tenantId,
                                          url: try transport.graphURL("\(Self.base)/assignmentScheduleInstances/filterByCurrentUser(on='principal')?$expand=group($select=id,displayName)"), scopes: scopes)
        // Widened past PendingApproval so a booked-ahead request, which the service has already
        // turned into a schedule, is the source for the `.scheduled` rows below.
        let requests = try await transport.listAll(ScheduleRequest.self, identity: identity, tenantId: tenant.tenantId,
                                         url: try transport.graphURL("\(Self.base)/assignmentScheduleRequests/filterByCurrentUser(on='principal')?$filter=status eq 'PendingApproval' or status eq 'ScheduleCreated' or status eq 'Provisioned'"), scopes: scopes)
        // Every activated instance is kept: two of one entitlement (direct and through a group) are two rows.
        var result: [ActiveAssignment] = []
        for i in instances where i.assignmentType?.caseInsensitiveCompare("activated") == .orderedSame {
            let key = RoleKey(identityId: identity.id, tenantId: tenant.tenantId, scope: .group(groupId: i.groupId, accessId: Self.access(i.accessId)))
            let originatingRequest = requests.first {
                i.assignmentScheduleId != nil && $0.targetScheduleId == i.assignmentScheduleId
                    && $0.action == "selfActivate"
            }
            result.append(ActiveAssignment(roleKey: key, assignmentId: i.id, startDateTime: i.startDateTime ?? .now,
                                           endDateTime: i.endDateTime, status: .active, scheduleId: i.assignmentScheduleId, activationRequestId: originatingRequest?.id, source: AssignmentSource(memberType: i.memberType), roleName: i.group?.displayName))
        }
        for r in requests where r.status == "PendingApproval" {
            let key = RoleKey(identityId: identity.id, tenantId: tenant.tenantId, scope: .group(groupId: r.groupId, accessId: Self.access(r.accessId)))
            guard !result.contains(where: { $0.roleKey == key }) else { continue }
            result.append(ActiveAssignment(roleKey: key, assignmentId: r.id,
                                           startDateTime: r.scheduleInfo?.startDateTime ?? r.createdDateTime ?? .now,
                                           endDateTime: nil, status: .pendingApproval, scheduleId: r.targetScheduleId, activationRequestId: r.id))
        }
        for u in requests where !ScheduledStart.isSettledOrPending(u.status) {
            guard let start = u.scheduleInfo?.startDateTime, ScheduledStart.isFuture(start) else { continue }
            let key = RoleKey(identityId: identity.id, tenantId: tenant.tenantId, scope: .group(groupId: u.groupId, accessId: Self.access(u.accessId)))
            guard !result.contains(where: { $0.roleKey == key }) else { continue }
            let end = ScheduledStart.end(explicit: u.scheduleInfo?.expiration?.endDateTime,
                                         duration: u.scheduleInfo?.expiration?.duration, start: start, fallback: nil)
            result.append(ActiveAssignment(roleKey: key, assignmentId: u.id, startDateTime: start,
                                           endDateTime: end, status: .scheduled, scheduleId: u.targetScheduleId, activationRequestId: u.id))
        }
        return result
    }

    // MARK: Policy

    struct Policy: Decodable { let id: String; let rules: [PolicyRules.Rule]? }
    struct PolicyAssignment: Decodable { let id: String; let roleDefinitionId: String?; let policy: Policy? }

    public func policy(for role: EligibleRole, identity: Identity) async throws -> RolePolicy {
        guard case .group(let groupId, let access) = role.key.scope else { throw PIMError.notEligible }
        let filter = "scopeId eq '\(GraphTransport.odataEscaped(groupId))' and scopeType eq 'Group' and roleDefinitionId eq '\(access == .owner ? "owner" : "member")'"
        let encoded = filter.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? filter
        let r = try await transport.get(identity: identity, tenantId: role.key.tenantId,
                                        url: try transport.graphURL("/policies/roleManagementPolicyAssignments?$filter=\(encoded)&$expand=policy($expand=rules)"),
                                        scopes: scopes)
        let assignments = try GraphJSON.decoder.decode(GraphTransport.Page<PolicyAssignment>.self, from: r.body).value
        guard let rules = assignments.first?.policy?.rules else { return .manualDefault }
        return PolicyRules.apply(rules)
    }

    // MARK: Activate / deactivate

    /// The eligibility's own principal id (a group when inherited), used only when the token hides the caller's oid.
    func eligibilityPrincipalId(groupId: String, access: GroupAccess, identity: Identity, tenantId: String) async throws -> String? {
        let items = try await transport.listAll(Instance.self, identity: identity, tenantId: tenantId,
                                      url: try transport.graphURL("\(Self.base)/eligibilityScheduleInstances/filterByCurrentUser(on='principal')?$expand=group($select=id,displayName)"), scopes: scopes)
        return items.first { $0.groupId == groupId && Self.access($0.accessId) == access }?.principalId
    }

    /// Always the caller: an eligibility inherited through another group names that group, which Graph refuses.
    func requestPrincipalId(groupId: String, access: GroupAccess, identity: Identity, tenantId: String) async throws -> String {
        if let token = try? await transport.tokens.accessToken(identity: identity, tenantId: tenantId, scopes: scopes),
           let oid = AccessTokenClaims.objectId(token) { return oid }
        guard let fallback = try await eligibilityPrincipalId(groupId: groupId, access: access, identity: identity, tenantId: tenantId) else {
            throw PIMError.notEligible
        }
        return fallback
    }

    static func status(_ raw: String) -> ActiveAssignment.Status {
        switch raw {
        case "PendingApproval", "PendingAdminDecision": .pendingApproval
        case "PendingProvisioning", "PendingScheduleCreation", "ScheduleCreated": .pendingProvisioning
        case "Denied", "Failed", "Canceled", "Revoked": .failed(raw)
        default: .active
        }
    }

    public func activate(_ request: ActivationRequest, identity: Identity) async throws -> ActiveAssignment {
        guard case .group(let groupId, let access) = request.roleKey.scope else { throw PIMError.notEligible }
        let tenantId = request.roleKey.tenantId
        let principal = try await requestPrincipalId(groupId: groupId, access: access, identity: identity, tenantId: tenantId)
        var body: [String: Any] = [
            "action": "selfActivate",
            "principalId": principal,
            "groupId": groupId,
            "accessId": access == .owner ? "owner" : "member",
            "justification": request.justification,
            "scheduleInfo": [
                "startDateTime": GraphJSON.encoderDateString(request.startDateTime ?? .now),
                "expiration": ["type": "afterDuration", "duration": ISO8601Duration.format(request.duration)],
            ],
        ]
        if let t = request.ticket { body["ticketInfo"] = ["ticketNumber": t.number, "ticketSystem": t.system] }
        let r = try await transport.post(identity: identity, tenantId: tenantId,
                                         url: try transport.graphURL("\(Self.base)/assignmentScheduleRequests"),
                                         scopes: scopes, body: try JSONSerialization.data(withJSONObject: body))
        let created = try GraphJSON.decoder.decode(ScheduleRequest.self, from: r.body)
        let start = ScheduledStart.effective(response: created.scheduleInfo?.startDateTime, requested: request.startDateTime)
        let end = ScheduledStart.end(explicit: created.scheduleInfo?.expiration?.endDateTime,
                                     duration: created.scheduleInfo?.expiration?.duration, start: start, fallback: request.duration)
        // A future start only masks an outcome that would otherwise read as active; pending/failed still win.
        let reported = Self.status(created.status)
        let status: ActiveAssignment.Status = (reported == .active && ScheduledStart.isFuture(start)) ? .scheduled : reported
        return ActiveAssignment(roleKey: request.roleKey, assignmentId: created.id, startDateTime: start,
                                endDateTime: status == .active || status == .scheduled ? end : nil, status: status, scheduleId: created.targetScheduleId, activationRequestId: created.id)
    }

    public func deactivate(_ assignment: ActiveAssignment, identity: Identity) async throws {
        guard case .group(let groupId, let access) = assignment.roleKey.scope else { throw PIMError.notEligible }
        let tenantId = assignment.roleKey.tenantId
        let principal = try await requestPrincipalId(groupId: groupId, access: access, identity: identity, tenantId: tenantId)
        var body: [String: Any] = [
            "action": "selfDeactivate",
            "principalId": principal,
            "groupId": groupId,
            "accessId": access == .owner ? "owner" : "member",
        ]
        if let scheduleId = assignment.scheduleId { body["targetScheduleId"] = scheduleId }
        let response = try await transport.post(identity: identity, tenantId: tenantId,
                                     url: try transport.graphURL("\(Self.base)/assignmentScheduleRequests"),
                                     scopes: scopes, body: try JSONSerialization.data(withJSONObject: body))
        let outcome = try GraphJSON.decoder.decode(ScheduleRequest.self, from: response.body).status
        // Graph reports a completed selfDeactivate as Revoked; Provisioned covers the older shape.
        guard outcome == "Provisioned" || outcome == "Revoked" else {
            throw PIMError.unexpected(status: 0, body: "Deactivation has not completed: \(outcome)")
        }
    }

    // MARK: Effective access

    struct IdCollection: Decodable { let value: [String]? }

    /// Membership is only ever enforced from a token, so the token is what gets asked: a freshly
    /// minted one whose `groups` claim names the group means every service will see it too. Most
    /// registrations do not emit group claims, and then Graph's own transitive check stands in — it
    /// is the store that mints those claims, so it turns true first.
    ///
    /// Ownership is not a claim and Graph reports it as soon as the assignment exists, so there is
    /// nothing here to observe and the answer is that we cannot tell.
    public func effectiveAccess(_ assignment: ActiveAssignment, identity: Identity) async throws -> EffectiveAccess {
        guard case let .group(groupId, accessId) = assignment.roleKey.scope else {
            return .unknown("Not a group assignment.")
        }
        guard accessId == .member else {
            return .unknown("Group ownership is not carried in a token, so Elevate cannot see when it takes effect.")
        }
        let tenantId = assignment.roleKey.tenantId
        if let token = await transport.freshToken(identity: identity, tenantId: tenantId, scopes: scopes),
           let carried = AccessTokenClaims.carriesGroup(token, groupId: groupId) {
            return carried ? .confirmed : .notYet
        }
        do {
            let body = try JSONSerialization.data(withJSONObject: ["ids": [groupId]])
            let response = try await transport.post(
                identity: identity, tenantId: tenantId,
                url: try transport.graphURL("/me/checkMemberObjects"), scopes: scopes, body: body)
            let ids = (try? GraphJSON.decoder.decode(IdCollection.self, from: response.body))?.value ?? []
            return ids.contains { $0.caseInsensitiveCompare(groupId) == .orderedSame } ? .confirmed : .notYet
        } catch let error as PIMError {
            return .unknown("The membership could not be checked: \(error.userMessage)")
        }
    }

    /// Withdraws a request still awaiting approval. Graph answers 204 with no body.
    public func cancelPendingRequest(_ assignment: ActiveAssignment, identity: Identity) async throws {
        guard let requestId = assignment.assignmentId else { throw PIMError.notEligible }
        _ = try await transport.post(identity: identity, tenantId: assignment.roleKey.tenantId,
                                     url: try transport.graphURL("\(Self.base)/assignmentScheduleRequests/\(requestId)/cancel"),
                                     scopes: scopes, body: Data())
    }
}
