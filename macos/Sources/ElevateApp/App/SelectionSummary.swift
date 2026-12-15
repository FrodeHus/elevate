/// Where one checked role stands. Saving a profile takes all but `unavailable`; activating takes
/// `ready` and `retry` and leaves the rest as they are.
enum SelectionState: Equatable {
    case ready, retry, active, scheduled, pendingApproval, provisioning, unavailable

    var activates: Bool { self == .ready || self == .retry }

    /// What the review page says on the row.
    var label: String {
        switch self {
        case .ready: "Ready"
        case .retry: "Failed · will retry"
        case .active: "Active"
        case .scheduled: "Scheduled"
        case .pendingApproval: "Pending approval"
        case .provisioning: "Provisioning"
        case .unavailable: "No longer available"
        }
    }
}

/// The bulk selection in numbers: what is checked, how much of it is out of view (in another
/// tenant, or kept out by the search and filters), and what a bulk activation would act on or skip.
struct SelectionSummary: Equatable {
    var selected: Int
    /// Checked but not listed right now, for either reason below.
    var hidden: Int
    var ready: Int
    var active = 0
    /// Scheduled, pending approval or provisioning.
    var waiting = 0
    var unavailable = 0
    /// The part of `hidden` that sits in a tenant other than the one shown.
    var elsewhere = 0

    var text: String {
        guard selected > 0 else { return "Nothing selected" }
        var parts = ["\(selected) selected", "\(ready) ready to activate"]
        if active > 0 { parts.append("\(active) already active") }
        if waiting > 0 { parts.append("\(waiting) scheduled or pending") }
        if unavailable > 0 { parts.append("\(unavailable) unavailable") }
        return parts.joined(separator: " · ")
    }

    /// Checked roles the list is not showing, each counted once. Nil when all of them are in view.
    var offscreenText: String? {
        var parts: [String] = []
        if elsewhere > 0 { parts.append("\(elsewhere) selected in \(elsewhere == hidden && elsewhere == 1 ? "another tenant" : "other tenants")") }
        if hidden - elsewhere > 0 { parts.append("\(hidden - elsewhere) hidden by search or filters") }
        return parts.isEmpty ? nil : parts.joined(separator: " · ")
    }
}
