import Foundation

/// Decides whether an activation can go ahead without the dialog, and builds the requests when it can.
public enum QuickActivate {
    public enum Decision: Equatable, Sendable { case ready([ActivationRequest]), needsDialog(String) }

    public static func decide(role: EligibleRole, memory: RoleMemory?, minimumJustification: Int = 0) -> Decision {
        let p = role.policy
        if p.requiresTicket { return .needsDialog("ticket required") }
        if p.requiresApproval { return .needsDialog("approval required") }
        let reason = memory?.justification.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !ManagedPolicy.justificationAccepted(reason, required: p.requiresJustification, minimum: minimumJustification) {
            return .needsDialog(reason.isEmpty ? "no remembered reason" : "reason too short")
        }
        let duration = min(memory?.lastDuration ?? p.defaultDuration, p.maximumDuration)
        return .ready([ActivationRequest(roleKey: role.key, duration: duration, justification: reason, ticket: nil,
                                         authenticationContext: p.authenticationContext)])
    }

    public static func decide(items: [ProfilePlanItem], justification: String?, minimumJustification: Int = 0) -> Decision {
        if items.contains(where: { $0.disposition == .notLoaded }) { return .needsDialog("roles still loading") }
        let toRun = items.filter { $0.disposition == .activate }
        if toRun.isEmpty { return .needsDialog("nothing to activate") }
        if toRun.contains(where: { $0.role?.policy.requiresTicket == true }) { return .needsDialog("ticket required") }
        let reason = justification?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let required = toRun.contains(where: { ($0.role?.policy.requiresJustification ?? true) })
        if !ManagedPolicy.justificationAccepted(reason, required: required, minimum: minimumJustification) {
            return .needsDialog(reason.isEmpty ? "no remembered reason" : "reason too short")
        }
        return .ready(toRun.map { ActivationRequest(roleKey: $0.roleKey, duration: $0.duration, justification: reason, ticket: nil,
                                                    authenticationContext: $0.role?.policy.authenticationContext) })
    }
}
