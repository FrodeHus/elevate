import Foundation
import ElevateCore

/// Which list the panel shows. Persisted so the panel reopens where it was left.
enum PanelTab: String, CaseIterable, Codable, Sendable {
    case all, roles, azure, groups, apps
    static let categories = allCases.filter { $0 != .all }

    var title: String {
        switch self { case .all: "All"; case .roles: "Entra"; case .azure: "Azure"; case .groups: "Groups"; case .apps: "Apps" }
    }
}

/// The Status dropdown: which rows of the chosen place and kind are listed.
enum StatusFilter: String, CaseIterable, Sendable {
    case all = "All", eligible = "Eligible", active = "Active"
}

/// One Azure subscription of one account and tenant. Chosen and compared by these ids, never by name.
struct SubscriptionChoice: Hashable, Identifiable, Sendable {
    let tenant: TenantKey
    /// "/subscriptions/{id}", lowercased.
    let scope: String
    var id: SubscriptionChoice { self }
}

struct SubscriptionInfo: Hashable, Identifiable, Sendable {
    let choice: SubscriptionChoice
    let subscriptionId: String
    let name: String?
    var id: SubscriptionChoice { choice }
    var title: String { name ?? subscriptionId }
}

/// One line of a browse list: an eligibility, or one assignment instance standing in its place.
struct BrowseRow: Hashable, Identifiable {
    enum ID: Hashable { case role(RoleKey), instance(AssignmentID) }
    let role: EligibleRole
    let assignment: ActiveAssignment?
    var id: ID { assignment.map { .instance($0.id) } ?? .role(role.key) }
}
