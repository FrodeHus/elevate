import Foundation

/// The second line of a role row: scope name, scope type and how the assignment is held —
/// "Production · Subscription · via Ops". Only what is known is said: a missing source is left out,
/// never shown as direct.
public enum RoleCaption {
    /// `parent` is the subscription's name for a scope beneath one; pass nil while a heading
    /// above the row already names it.
    public static func text(role: EligibleRole, assignment: ActiveAssignment? = nil, parent: String? = nil) -> String {
        var parts: [String] = []
        switch role.key.scope {
        case .entraDirectory(_, let directoryScopeId):
            parts = ["Entra ID", directoryScopeId == "/" ? "Tenant-wide" : "Scoped to \(directoryScopeId)"]
        case .azureResource(let scope, _):
            let last = ArmScope.segments(scope).last
            let name = ArmScope.displayName(detail: role.detail ?? assignment?.scopeCaption) ?? last?.name ?? scope
            let under = last?.kind == .subscription || last?.kind == .managementGroup ? nil : parent
            parts = [under.map { "\($0) / \(name)" } ?? name, capitalized(ArmScope.label(last?.kind ?? .unknown))]
        case .group(_, let access):
            parts = [access == .owner ? "Group ownership" : "Group membership"]
        case .appRole:
            parts = [(role.detail ?? assignment?.scopeCaption).map { "Application · \($0)" } ?? "Application"]
        }
        if let source = source(role: role, assignment: assignment) { parts.append(source) }
        return parts.joined(separator: " · ")
    }

    /// An assignment speaks for itself; an eligibility says how it is granted. A hand-listed role
    /// has no provenance to report.
    public static func source(role: EligibleRole, assignment: ActiveAssignment?) -> String? {
        if let assignment {
            switch assignment.source {
            case .direct: return "Direct"
            case .group(let name?): return "via \(name)"
            case .group(nil): return "via group"
            case nil: return nil
            }
        }
        if role.source == .manual { return "manual" }
        guard let via = role.viaGroup else { return "Direct" }
        return via == "group" ? "via group" : "via \(via)"
    }

    private static func capitalized(_ text: String) -> String { text.prefix(1).uppercased() + text.dropFirst() }
}
