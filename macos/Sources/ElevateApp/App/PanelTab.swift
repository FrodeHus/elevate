import Foundation

/// Which list the panel shows. Persisted so the panel reopens where it was left.
enum PanelTab: String, CaseIterable, Codable, Sendable {
    case all, roles, azure, groups, apps
    static let categories = allCases.filter { $0 != .all }

    var title: String {
        switch self { case .all: "All"; case .roles: "Entra"; case .azure: "Azure"; case .groups: "Groups"; case .apps: "Apps" }
    }
}
