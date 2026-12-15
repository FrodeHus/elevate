import Foundation

/// PIM for Azure resource roles through Azure Resource Manager.
public struct AzureResourceProvider: PIMProvider {
    public let kind: RoleScopeKind = .azureResource
    public let scopes = ArmScopes.all
    let transport: GraphTransport

    public init(http: any HTTPClient, tokens: any TokenProviding) {
        transport = GraphTransport(http: http, tokens: tokens, mapper: GraphTransport.mapArmError)
    }

    // MARK: Wire models

    struct Named: Decodable { let displayName: String?; let type: String?; let id: String? }
    struct Expanded: Decodable { let scope: Named?; let roleDefinition: Named?; let principal: Named? }
    struct Properties: Decodable {
        let scope: String
        let roleDefinitionId: String
        let principalId: String?
        let status: String?
        let assignmentType: String?
        let roleAssignmentScheduleId: String?
        let targetRoleAssignmentScheduleId: String?
        let requestType: String?
        let roleEligibilityScheduleId: String?
        let linkedRoleEligibilityScheduleId: String?
        let startDateTime: Date?
        let endDateTime: Date?
        let createdOn: Date?
        let scheduleInfo: ScheduleInfo?
        let expandedProperties: Expanded?
        let memberType: String?
    }
    struct Instance: Decodable { let name: String; let id: String; let properties: Properties }
    struct Page<T: Decodable>: Decodable { let value: [T]; let nextLink: String? }

    static let pendingStatuses: Set<String> = ["PendingApproval", "PendingAdminDecision", "PendingApprovalProvisioning"]

    static func armURL(_ path: String, apiVersion: String = "2020-10-01", query: [String: String] = [:]) throws -> URL {
        guard var components = URLComponents(url: GraphTransport.armBase.appendingPathComponent(path), resolvingAgainstBaseURL: false) else {
            throw PIMError.unexpected(status: 0, body: "Bad ARM path \(path)")
        }
        var items = [URLQueryItem(name: "api-version", value: apiVersion)]
        for (k, v) in query.sorted(by: { $0.key < $1.key }) { items.append(URLQueryItem(name: k, value: v)) }
        components.queryItems = items
        guard let url = components.url else { throw PIMError.unexpected(status: 0, body: "Bad ARM URL \(path)") }
        return url
    }

    /// A scope's path form for an ARM URL: no leading or trailing slash.
    static func trimmed(_ scope: String) -> String {
        scope.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
    }

    /// GET every page of an ARM list, following `nextLink`.
    func listAll<T: Decodable>(_ type: T.Type, identity: Identity, tenantId: String, url: URL) async throws -> [T] {
        var next: URL? = url
        var out: [T] = []
        while let current = next {
            let r = try await transport.get(identity: identity, tenantId: tenantId, url: current, scopes: scopes)
            let page = try GraphJSON.decoder.decode(Page<T>.self, from: r.body)
            out += page.value
            next = page.nextLink.flatMap(URL.init(string:))
        }
        return out
    }

    static func caption(_ e: Expanded?) -> String? {
        guard let scope = e?.scope, let name = scope.displayName else { return nil }
        let type: String?
        switch scope.type?.lowercased() {
        case "subscription": type = "subscription"
        case "resourcegroup": type = "resource group"
        case "managementgroup": type = "management group"
        case let other?: type = other
        case nil: type = nil
        }
        return type.map { "\(name) · \($0)" } ?? name
    }

    // MARK: Reads

    public func eligibleRoles(identity: Identity, tenant: TenantContext) async throws -> [EligibleRole] {
        let url = try Self.armURL("providers/Microsoft.Authorization/roleEligibilityScheduleInstances", query: ["$filter": "asTarget()"])
        let items = try await listAll(Instance.self, identity: identity, tenantId: tenant.tenantId, url: url)
        var seen = Set<RoleScope>()
        var roles: [EligibleRole] = []
        for i in items {
            let scope = RoleScope.azureResource(scope: i.properties.scope, roleDefinitionId: i.properties.roleDefinitionId)
            guard seen.insert(scope).inserted else { continue }
            let viaGroup: String? = i.properties.memberType?.caseInsensitiveCompare("Group") == .orderedSame
                ? (i.properties.expandedProperties?.principal?.displayName ?? "group") : nil
            roles.append(EligibleRole(key: RoleKey(identityId: identity.id, tenantId: tenant.tenantId, scope: scope),
                                      displayName: i.properties.expandedProperties?.roleDefinition?.displayName ?? i.properties.roleDefinitionId,
                                      detail: Self.caption(i.properties.expandedProperties),
                                      source: .discovered, policy: .manualDefault, viaGroup: viaGroup,
                                      isPrivileged: PrivilegedRoles.isAzure(roleDefinitionId: i.properties.roleDefinitionId)))
        }
        return roles.sorted { ($0.displayName, $0.detail ?? "") < ($1.displayName, $1.detail ?? "") }
    }

    public func activeAssignments(identity: Identity, tenant: TenantContext) async throws -> [ActiveAssignment] {
        let instances = try await listAll(Instance.self, identity: identity, tenantId: tenant.tenantId,
                                          url: try Self.armURL("providers/Microsoft.Authorization/roleAssignmentScheduleInstances", query: ["$filter": "asTarget()"]))
        let requests = try await listAll(Instance.self, identity: identity, tenantId: tenant.tenantId,
                                         url: try Self.armURL("providers/Microsoft.Authorization/roleAssignmentScheduleRequests", query: ["$filter": "asTarget()"]))
        // Every activated instance is kept: two of one entitlement (direct and through a group) are two rows.
        var result: [ActiveAssignment] = []
        for i in instances where i.properties.assignmentType == "Activated" {
            let key = RoleKey(identityId: identity.id, tenantId: tenant.tenantId, scope: .azureResource(scope: i.properties.scope, roleDefinitionId: i.properties.roleDefinitionId))
            let originatingRequest = requests.first {
                i.properties.roleAssignmentScheduleId != nil && $0.properties.targetRoleAssignmentScheduleId == i.properties.roleAssignmentScheduleId
                    && $0.properties.requestType == "SelfActivate"
            }
            result.append(ActiveAssignment(roleKey: key, assignmentId: i.name, startDateTime: i.properties.startDateTime ?? .now,
                                           endDateTime: i.properties.endDateTime, status: .active, scheduleId: i.properties.roleAssignmentScheduleId, activationRequestId: originatingRequest?.name, source: AssignmentSource(memberType: i.properties.memberType, groupName: i.properties.expandedProperties?.principal?.displayName), roleName: i.properties.expandedProperties?.roleDefinition?.displayName, scopeCaption: Self.caption(i.properties.expandedProperties)))
        }
        for r in requests where Self.pendingStatuses.contains(r.properties.status ?? "") {
            let key = RoleKey(identityId: identity.id, tenantId: tenant.tenantId, scope: .azureResource(scope: r.properties.scope, roleDefinitionId: r.properties.roleDefinitionId))
            guard !result.contains(where: { $0.roleKey == key }) else { continue }
            result.append(ActiveAssignment(roleKey: key, assignmentId: r.name,
                                           startDateTime: r.properties.scheduleInfo?.startDateTime ?? r.properties.createdOn ?? .now,
                                           endDateTime: nil, status: .pendingApproval, scheduleId: r.properties.targetRoleAssignmentScheduleId, activationRequestId: r.name, roleName: r.properties.expandedProperties?.roleDefinition?.displayName, scopeCaption: Self.caption(r.properties.expandedProperties)))
        }
        // The requests list is unfiltered, so a booked-ahead request is already in hand.
        for u in requests where !ScheduledStart.isSettledOrPending(u.properties.status) {
            let props = u.properties
            guard let start = props.scheduleInfo?.startDateTime, ScheduledStart.isFuture(start) else { continue }
            let key = RoleKey(identityId: identity.id, tenantId: tenant.tenantId, scope: .azureResource(scope: props.scope, roleDefinitionId: props.roleDefinitionId))
            guard !result.contains(where: { $0.roleKey == key }) else { continue }
            let end = ScheduledStart.end(explicit: props.scheduleInfo?.expiration?.endDateTime,
                                         duration: props.scheduleInfo?.expiration?.duration, start: start, fallback: nil)
            result.append(ActiveAssignment(roleKey: key, assignmentId: u.name, startDateTime: start,
                                           endDateTime: end, status: .scheduled, scheduleId: u.properties.targetRoleAssignmentScheduleId, activationRequestId: u.name, roleName: u.properties.expandedProperties?.roleDefinition?.displayName, scopeCaption: Self.caption(u.properties.expandedProperties)))
        }
        return result
    }

    // MARK: Policy

    struct PolicyProperties: Decodable { let roleDefinitionId: String?; let effectiveRules: [PolicyRules.Rule]? }
    struct PolicyAssignment: Decodable { let name: String; let properties: PolicyProperties }

    public func policy(for role: EligibleRole, identity: Identity) async throws -> RolePolicy {
        guard case .azureResource(let scope, let roleDefinitionId) = role.key.scope else { throw PIMError.notEligible }
        let url = try Self.armURL(scope.trimmingCharacters(in: CharacterSet(charactersIn: "/")) + "/providers/Microsoft.Authorization/roleManagementPolicyAssignments")
        let assignments = try await listAll(PolicyAssignment.self, identity: identity, tenantId: role.key.tenantId, url: url)
        guard let match = assignments.first(where: { $0.properties.roleDefinitionId?.caseInsensitiveCompare(roleDefinitionId) == .orderedSame }),
              let rules = match.properties.effectiveRules else { return .manualDefault }
        return PolicyRules.apply(rules)
    }

    // MARK: Activation

    struct RoleDefinition: Decodable { let id: String; let properties: Props; struct Props: Decodable { let roleName: String? } }

    /// Manual roles carry a role *name*; ARM wants the definition id at that scope.
    func resolveRoleDefinitionId(_ nameOrId: String, scope: String, identity: Identity, tenantId: String) async throws -> String {
        if nameOrId.contains("/") { return nameOrId }
        let url = try Self.armURL(scope.trimmingCharacters(in: CharacterSet(charactersIn: "/")) + "/providers/Microsoft.Authorization/roleDefinitions",
                             apiVersion: "2022-04-01", query: ["$filter": "roleName eq '\(GraphTransport.odataEscaped(nameOrId))'"])
        let defs = try await listAll(RoleDefinition.self, identity: identity, tenantId: tenantId, url: url)
        guard let id = defs.first?.id else { throw PIMError.notEligible }
        return id
    }

    /// Finds the caller's eligibility for a scope + role; ARM needs its principal id and schedule name to activate.
    func eligibility(scope: String, roleDefinitionId: String, identity: Identity, tenantId: String) async throws -> (principalId: String, scheduleName: String) {
        let url = try Self.armURL("providers/Microsoft.Authorization/roleEligibilityScheduleInstances", query: ["$filter": "asTarget()"])
        let items = try await listAll(Instance.self, identity: identity, tenantId: tenantId, url: url)
        guard let match = items.first(where: {
            $0.properties.scope.caseInsensitiveCompare(scope) == .orderedSame &&
            $0.properties.roleDefinitionId.caseInsensitiveCompare(roleDefinitionId) == .orderedSame
        }), let principal = match.properties.principalId, let schedule = match.properties.roleEligibilityScheduleId else {
            throw PIMError.notEligible
        }
        return (principal, schedule.components(separatedBy: "/").last ?? schedule)
    }

    /// The principal to put in a Self* request: always the caller. An eligibility inherited
    /// through a group carries the *group's* principal id, and ARM refuses a request naming it
    /// ("The requestor … does not have permissions for this request"). The caller's object id
    /// in this tenant comes from the ARM token; an opaque token falls back to the eligibility's id.
    func requestPrincipalId(eligibilityPrincipalId: String, identity: Identity, tenantId: String) async -> String {
        guard let token = try? await transport.tokens.accessToken(identity: identity, tenantId: tenantId, scopes: scopes),
              let oid = AccessTokenClaims.objectId(token) else { return eligibilityPrincipalId }
        return oid
    }

    func requestURL(scope: String) throws -> URL {
        try Self.armURL(scope.trimmingCharacters(in: CharacterSet(charactersIn: "/")) + "/providers/Microsoft.Authorization/roleAssignmentScheduleRequests/" + UUID().uuidString.lowercased())
    }

    public func activate(_ request: ActivationRequest, identity: Identity) async throws -> ActiveAssignment {
        guard case .azureResource(let scope, let nameOrId) = request.roleKey.scope else { throw PIMError.notEligible }
        let tenantId = request.roleKey.tenantId
        let roleDefinitionId = try await resolveRoleDefinitionId(nameOrId, scope: scope, identity: identity, tenantId: tenantId)
        let elig = try await eligibility(scope: scope, roleDefinitionId: roleDefinitionId, identity: identity, tenantId: tenantId)
        let principalId = await requestPrincipalId(eligibilityPrincipalId: elig.principalId, identity: identity, tenantId: tenantId)
        var props: [String: Any] = [
            "principalId": principalId,
            "roleDefinitionId": roleDefinitionId,
            "requestType": "SelfActivate",
            "linkedRoleEligibilityScheduleId": elig.scheduleName,
            "justification": request.justification,
            "scheduleInfo": [
                "startDateTime": GraphJSON.encoderDateString(request.startDateTime ?? .now),
                "expiration": ["type": "AfterDuration", "duration": ISO8601Duration.format(request.duration)],
            ],
        ]
        if let t = request.ticket { props["ticketInfo"] = ["ticketNumber": t.number, "ticketSystem": t.system] }
        let body = try JSONSerialization.data(withJSONObject: ["properties": props])
        let r = try await transport.put(identity: identity, tenantId: tenantId, url: try requestURL(scope: scope), scopes: scopes, body: body)
        let created = try GraphJSON.decoder.decode(Instance.self, from: r.body)
        let start = ScheduledStart.effective(response: created.properties.scheduleInfo?.startDateTime, requested: request.startDateTime)
        let end = ScheduledStart.end(explicit: created.properties.scheduleInfo?.expiration?.endDateTime,
                                     duration: created.properties.scheduleInfo?.expiration?.duration, start: start, fallback: request.duration)
        let reported: ActiveAssignment.Status = switch created.properties.status ?? "Provisioned" {
        case "PendingApproval", "PendingAdminDecision", "PendingApprovalProvisioning": .pendingApproval
        case "PendingProvisioning", "PendingScheduleCreation", "ScheduleCreated", "Accepted", "PendingEvaluation", "ProvisioningStarted", "PendingExternalProvisioning": .pendingProvisioning
        case "Denied", "Failed", "Canceled", "Revoked", "TimedOut", "Invalid", "AdminDenied", "FailedAsResourceIsLocked": .failed(created.properties.status ?? "Failed")
        default: .active
        }
        // A future start only masks an outcome that would otherwise read as active; pending/failed still win.
        let status: ActiveAssignment.Status = (reported == .active && ScheduledStart.isFuture(start)) ? .scheduled : reported
        // A manual role is keyed by role name; key the assignment by the id ARM resolved it to.
        let resolvedKey = RoleKey(identityId: request.roleKey.identityId, tenantId: tenantId,
                                  scope: .azureResource(scope: scope, roleDefinitionId: roleDefinitionId))
        return ActiveAssignment(roleKey: resolvedKey, assignmentId: created.name, startDateTime: start,
                                endDateTime: status == .active || status == .scheduled ? end : nil, status: status, scheduleId: created.properties.targetRoleAssignmentScheduleId, activationRequestId: created.name)
    }

    public func deactivate(_ assignment: ActiveAssignment, identity: Identity) async throws {
        guard case .azureResource(let scope, let nameOrId) = assignment.roleKey.scope else { throw PIMError.notEligible }
        let tenantId = assignment.roleKey.tenantId
        let roleDefinitionId = try await resolveRoleDefinitionId(nameOrId, scope: scope, identity: identity, tenantId: tenantId)
        let elig = try await eligibility(scope: scope, roleDefinitionId: roleDefinitionId, identity: identity, tenantId: tenantId)
        let principalId = await requestPrincipalId(eligibilityPrincipalId: elig.principalId, identity: identity, tenantId: tenantId)
        var props: [String: Any] = [
            "principalId": principalId,
            "roleDefinitionId": roleDefinitionId,
            "requestType": "SelfDeactivate",
            "linkedRoleEligibilityScheduleId": elig.scheduleName,
        ]
        if let scheduleId = assignment.scheduleId { props["targetRoleAssignmentScheduleId"] = scheduleId }
        let response = try await transport.put(identity: identity, tenantId: tenantId, url: try requestURL(scope: scope), scopes: scopes,
                                    body: try JSONSerialization.data(withJSONObject: ["properties": props]))
        let outcome = try GraphJSON.decoder.decode(Instance.self, from: response.body).properties.status
        // ARM reports a completed SelfDeactivate as Revoked; Provisioned covers the older shape.
        guard outcome == "Provisioned" || outcome == "Revoked" else {
            throw PIMError.unexpected(status: 0, body: "Deactivation has not completed: \(outcome ?? "Unknown")")
        }
    }

    // MARK: Effective access

    struct DefinitionProperties: Decodable { let roleName: String?; let permissions: [ArmPermission]? }
    struct FullRoleDefinition: Decodable { let id: String; let properties: DefinitionProperties }

    /// Asks ARM what the caller may do at the activated scope and compares it with what the role
    /// definition grants. ARM answers from its own replicated store, which is exactly the store an
    /// Azure request is authorised against — so unlike re-reading the PIM assignment, a yes here
    /// means the role works.
    public func effectiveAccess(_ assignment: ActiveAssignment, identity: Identity) async throws -> EffectiveAccess {
        guard case let .azureResource(scope, roleDefinitionId) = assignment.roleKey.scope else {
            return .unknown("Not an Azure resource role.")
        }
        let tenantId = assignment.roleKey.tenantId
        do {
            let definitionId = try await resolveRoleDefinitionId(roleDefinitionId, scope: scope, identity: identity, tenantId: tenantId)
            let response = try await transport.get(
                identity: identity, tenantId: tenantId,
                url: try Self.armURL(Self.trimmed(definitionId), apiVersion: "2022-04-01"), scopes: scopes)
            let granted = (try? GraphJSON.decoder.decode(FullRoleDefinition.self, from: response.body))?.properties.permissions ?? []
            guard granted.contains(where: { !$0.actions.isEmpty }) else {
                // Nothing to look for: a definition with no actions is a read that told us nothing,
                // not a role that grants nothing.
                return .unknown("The role definition did not say what it grants.")
            }
            let held = try await listAll(
                ArmPermission.self, identity: identity, tenantId: tenantId,
                url: try Self.armURL(Self.trimmed(scope) + "/providers/Microsoft.Authorization/permissions", apiVersion: "2022-04-01"))
            return ArmActions.covers(held, required: granted) ? .confirmed : .notYet
        } catch let error as PIMError {
            // A refusal at the scope is the propagation gap itself: until the assignment lands there,
            // ARM does not let the caller read its own permissions.
            switch error {
            case .policyViolation, .notEligible: return .notYet
            default: return .unknown("Azure could not be asked: \(error.userMessage)")
            }
        }
    }

    public func cancelPendingRequest(_ assignment: ActiveAssignment, identity: Identity) async throws {
        guard case .azureResource(let scope, _) = assignment.roleKey.scope, let name = assignment.assignmentId else { throw PIMError.notEligible }
        let url = try Self.armURL(scope.trimmingCharacters(in: CharacterSet(charactersIn: "/")) + "/providers/Microsoft.Authorization/roleAssignmentScheduleRequests/\(name)/cancel")
        _ = try await transport.post(identity: identity, tenantId: assignment.roleKey.tenantId, url: url, scopes: scopes, body: Data())
    }
}
