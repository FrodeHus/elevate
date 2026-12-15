import Foundation

/// Every current assignment, several per `RoleKey` when the provider reports several instances of
/// one entitlement. The `RoleKey` subscript keeps the entitlement-level questions ("is this role
/// active?") one lookup; anything that acts on an assignment goes through its `AssignmentID`.
public struct ActiveStore: Sendable, Equatable {
    private var items: [RoleKey: [ActiveAssignment]] = [:]

    public init() {}
    public init(_ assignments: some Sequence<ActiveAssignment>) { for a in assignments { upsert(a) } }

    public var values: [ActiveAssignment] { items.values.flatMap { $0 } }
    public var keys: [RoleKey] { Array(items.keys) }
    public var isEmpty: Bool { items.isEmpty }

    public func instances(for key: RoleKey) -> [ActiveAssignment] { items[key] ?? [] }

    /// The one instance with this identity; nil when it is gone or when two cannot be told apart.
    public func instance(_ id: AssignmentID) -> ActiveAssignment? {
        let found = instances(for: id.roleKey).filter { $0.id == id }
        return found.count == 1 ? found[0] : nil
    }

    /// A deactivation names its target by schedule. Without one, a sibling on the same entitlement
    /// could be the one the service ends, so the action is withheld.
    public static let extendNeedsOneAssignment =
        "This role is active through more than one assignment. Deactivate the one you mean, then activate it again."

    /// Extend ends the role's assignment before asking again; with several it cannot say which.
    public func hasSeveralActive(_ key: RoleKey) -> Bool { instances(for: key).count { $0.status == .active } > 1 }

    public func isAmbiguous(_ a: ActiveAssignment) -> Bool {
        let siblings = instances(for: a.roleKey)
        return siblings.count > 1 && (a.scheduleId == nil || siblings.count { $0.id == a.id } > 1)
    }

    /// The entitlement's answer: the active instance that lasts longest, else whatever is waiting.
    public subscript(key: RoleKey) -> ActiveAssignment? {
        get {
            let all = instances(for: key)
            return all.filter { $0.status == .active }.max { ($0.endDateTime ?? .distantFuture) < ($1.endDateTime ?? .distantFuture) } ?? all.first
        }
        set {
            if let newValue { upsert(newValue) } else { items[key] = nil }
        }
    }

    /// Replaces the same provider instance, else adds a sibling. Rows that are not access
    /// (a failed or waiting request) give way to the new one: a retry replaces its failure.
    public mutating func upsert(_ a: ActiveAssignment) {
        var list = items[a.roleKey] ?? []
        if let i = list.firstIndex(where: { $0.isSameInstance(as: a) }) {
            list[i] = a
        } else {
            list.removeAll { if case .failed = $0.status { true } else { false } }
            list.append(a)
        }
        items[a.roleKey] = list
    }

    /// What a fresh read says about one entitlement: its instances, all of them, replace the old ones.
    public mutating func replace(_ key: RoleKey, with assignments: [ActiveAssignment]) {
        items[key] = nil
        for a in assignments where a.roleKey == key { upsert(a) }
    }

    /// One assignment per entitlement, for callers that plan by `RoleKey`.
    public func primaries(where include: (ActiveAssignment) -> Bool = { _ in true }) -> [RoleKey: ActiveAssignment] {
        var out: [RoleKey: ActiveAssignment] = [:]
        for key in items.keys { if let a = self[key], include(a) { out[key] = a } }
        return out
    }

    public mutating func remove(_ id: AssignmentID) {
        removeAll { $0.id == id }
    }

    public mutating func removeAll(where shouldRemove: (ActiveAssignment) -> Bool) {
        for (key, list) in items {
            let kept = list.filter { !shouldRemove($0) }
            items[key] = kept.isEmpty ? nil : kept
        }
    }
}

extension ActiveStore: ExpressibleByDictionaryLiteral {
    public init(dictionaryLiteral elements: (RoleKey, ActiveAssignment)...) { self.init(elements.map(\.1)) }
}
