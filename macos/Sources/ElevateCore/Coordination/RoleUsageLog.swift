import Foundation

/// What this machine has seen of one role: when it first appeared, when it was last activated,
/// and the last few direct activations (not via a profile) that drive favourite suggestions.
public struct RoleUsage: Codable, Hashable, Sendable {
    public var roleKey: RoleKey
    public var firstSeen: Date
    public var lastUsed: Date?
    /// Newest first, at most 3.
    public var recentDirect: [Date]
    public var dismissed: Bool
}

/// Local per-role usage record. Pure state: the model calls `observe` after each discovery and
/// `markUsed` after each activation. Encodes as a bare array so the Windows port reads the same file.
/// Dates in the future (a clock set backwards) never count as unused or suggested.
public struct RoleUsageLog: Codable, Hashable, Sendable {
    public static let unusedAfter: TimeInterval = 90 * 86_400
    public static let suggestWindow: TimeInterval = 30 * 86_400
    public static let suggestCount = 3
    public static let maxSuggestions = 2
    public static let minimumGroup = 3

    public private(set) var entries: [RoleUsage] = []

    public init() {}

    public init(from decoder: Decoder) throws {
        entries = try decoder.singleValueContainer().decode([RoleUsage].self)
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        try c.encode(entries)
    }

    public func entry(_ key: RoleKey) -> RoleUsage? { entries.first { $0.roleKey == key } }

    /// Stamps firstSeen = now on keys not yet recorded; drops entries of `tenant` that are not in
    /// `discovered` unless dismissed. An empty `discovered` changes nothing.
    public mutating func observe(tenant: TenantKey, discovered: Set<RoleKey>, now: Date) {
        guard !discovered.isEmpty else { return }
        entries.removeAll { $0.roleKey.tenantKey == tenant && !discovered.contains($0.roleKey) && !$0.dismissed }
        let known = Set(entries.map(\.roleKey))
        for key in discovered where !known.contains(key) {
            entries.append(RoleUsage(roleKey: key, firstSeen: now, lastUsed: nil, recentDirect: [], dismissed: false))
        }
    }

    /// Sets lastUsed = now (creating the entry with firstSeen = now if missing); when `direct`,
    /// also pushes now onto recentDirect, keeping the newest 3.
    public mutating func markUsed(_ key: RoleKey, direct: Bool, now: Date) {
        update(key, now: now) {
            $0.lastUsed = now
            if direct { $0.recentDirect = Array(([now] + $0.recentDirect).prefix(Self.suggestCount)) }
        }
    }

    /// Forgets every entry of `tenant`, dismissed ones too: a removed tenant starts over.
    public mutating func removeTenant(_ tenant: TenantKey) {
        entries.removeAll { $0.roleKey.tenantKey == tenant }
    }

    public mutating func dismiss(_ key: RoleKey, now: Date) {
        update(key, now: now) { $0.dismissed = true }
    }

    /// Clock only: firstSeen is at least 90 days before now, and lastUsed is nil or at least 90 days
    /// before now. No entry means false.
    public func isUnused(_ key: RoleKey, now: Date) -> Bool {
        guard let e = entry(key) else { return false }
        let cutoff = now.addingTimeInterval(-Self.unusedAfter)
        return e.firstSeen <= cutoff && (e.lastUsed.map { $0 <= cutoff } ?? true)
    }

    /// Keys with exactly 3 recentDirect dates, all within 30 days before now (none after now), not
    /// dismissed; ordered by newest recentDirect, newest first. Not capped.
    public func suggestionCandidates(now: Date) -> [RoleKey] {
        let earliest = now.addingTimeInterval(-Self.suggestWindow)
        return entries
            .filter { !$0.dismissed && $0.recentDirect.count == Self.suggestCount
                && $0.recentDirect.allSatisfy { $0 >= earliest && $0 <= now } }
            .sorted { $0.recentDirect[0] > $1.recentDirect[0] }
            .map(\.roleKey)
    }

    private mutating func update(_ key: RoleKey, now: Date, _ change: (inout RoleUsage) -> Void) {
        if let i = entries.firstIndex(where: { $0.roleKey == key }) {
            change(&entries[i])
        } else {
            var e = RoleUsage(roleKey: key, firstSeen: now, lastUsed: nil, recentDirect: [], dismissed: false)
            change(&e)
            entries.append(e)
        }
    }
}
