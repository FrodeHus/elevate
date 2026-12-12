import Foundation

public struct RoleMemory: Codable, Hashable, Sendable {
    public var roleKey: RoleKey
    public var justification: String
    public var lastDuration: Duration?
}

/// The last poll of one tenant's access packages, kept so the next poll can diff against it.
public struct AccessPackageRecord: Codable, Hashable, Sendable {
    public var tenantKey: TenantKey
    public var snapshot: AccessPackageSnapshot
    public var polledAt: Date

    public init(tenantKey: TenantKey, snapshot: AccessPackageSnapshot, polledAt: Date) {
        self.tenantKey = tenantKey
        self.snapshot = snapshot
        self.polledAt = polledAt
    }
}

/// Per-tenant new-role bookkeeping. An array of records, not a dictionary keyed by a struct, so
/// the Windows port can read the same file.
public struct RoleTrackingRecord: Codable, Hashable, Sendable {
    public var tenantKey: TenantKey
    public var tracker: NewRoleTracker

    public init(tenantKey: TenantKey, tracker: NewRoleTracker) {
        self.tenantKey = tenantKey
        self.tracker = tracker
    }
}

public struct AppState: Codable, Hashable, Sendable {
    public var identities: [Identity] = []
    public var tenants: [TenantContext] = []
    public var manualRoles: [ManualRole] = []
    public var memory: [RoleMemory] = []
    public var profiles: [ActivationProfile] = []
    public var profileRuns: [ProfileRun] = []
    public var accessPackages: [AccessPackageRecord] = []
    public var roleTracking: [RoleTrackingRecord] = []
    public var roleUsage = RoleUsageLog()

    private enum CodingKeys: String, CodingKey {
        case identities, tenants, manualRoles, memory, profiles, profileRuns, accessPackages, roleTracking, roleUsage
    }

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        identities = try c.decodeIfPresent([Identity].self, forKey: .identities) ?? []
        tenants = try c.decodeIfPresent([TenantContext].self, forKey: .tenants) ?? []
        manualRoles = try c.decodeIfPresent([ManualRole].self, forKey: .manualRoles) ?? []
        memory = try c.decodeIfPresent([RoleMemory].self, forKey: .memory) ?? []
        profiles = try c.decodeIfPresent([ActivationProfile].self, forKey: .profiles) ?? []
        profileRuns = try c.decodeIfPresent([ProfileRun].self, forKey: .profileRuns) ?? []
        accessPackages = try c.decodeIfPresent([AccessPackageRecord].self, forKey: .accessPackages) ?? []
        roleTracking = try c.decodeIfPresent([RoleTrackingRecord].self, forKey: .roleTracking) ?? []
        roleUsage = try c.decodeIfPresent(RoleUsageLog.self, forKey: .roleUsage) ?? RoleUsageLog()
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(identities, forKey: .identities)
        try c.encode(tenants, forKey: .tenants)
        try c.encode(manualRoles, forKey: .manualRoles)
        try c.encode(memory, forKey: .memory)
        try c.encode(profiles, forKey: .profiles)
        if !profileRuns.isEmpty { try c.encode(profileRuns, forKey: .profileRuns) }
        try c.encode(accessPackages, forKey: .accessPackages)
        try c.encode(roleTracking, forKey: .roleTracking)
        try c.encode(roleUsage, forKey: .roleUsage)
    }

    public func profile(id: UUID) -> ActivationProfile? { profiles.first { $0.id == id } }
    public mutating func upsertProfile(_ p: ActivationProfile) {
        if let i = profiles.firstIndex(where: { $0.id == p.id }) { profiles[i] = p } else { profiles.append(p) }
    }
    public mutating func removeProfile(id: UUID) { profiles.removeAll { $0.id == id } }
    /// Pinned profiles in list order; what the panel shows as chips.
    public var pinnedProfiles: [ActivationProfile] { profiles.filter(\.pinned) }
    /// Pins or unpins a profile. Returns false, changing nothing, when pinning would exceed
    /// `ProfilePins.limit`; unpinning always succeeds.
    @discardableResult
    public mutating func setPinned(id: UUID, _ pinned: Bool) -> Bool {
        guard let i = profiles.firstIndex(where: { $0.id == id }) else { return false }
        if pinned, !profiles[i].pinned, pinnedProfiles.count >= ProfilePins.limit { return false }
        profiles[i].pinned = pinned
        return true
    }
    public mutating func moveProfile(fromOffsets: IndexSet, toOffset: Int) {
        let moving = fromOffsets.map { profiles[$0] }
        var remaining = profiles
        for index in fromOffsets.sorted(by: >) { remaining.remove(at: index) }
        let adjustedOffset = toOffset - fromOffsets.filter { $0 < toOffset }.count
        remaining.insert(contentsOf: moving, at: max(0, min(adjustedOffset, remaining.count)))
        profiles = remaining
    }

    public func tenants(for identityId: String) -> [TenantContext] {
        tenants.filter { $0.identityId == identityId }
    }

    public mutating func upsertTenant(_ tenant: TenantContext) {
        if let i = tenants.firstIndex(where: { $0.id == tenant.id }) { tenants[i] = tenant } else { tenants.append(tenant) }
    }

    public mutating func removeTenant(_ key: TenantKey) {
        tenants.removeAll { $0.id == key }
        manualRoles.removeAll { $0.tenantKey == key }
        memory.removeAll { $0.roleKey.tenantKey == key }
        for i in profiles.indices { profiles[i].entries.removeAll { $0.roleKey.tenantKey == key } }
        for i in profileRuns.indices { profileRuns[i].entries.removeAll { $0.assignment.roleKey.tenantKey == key } }
        profileRuns.removeAll { $0.entries.isEmpty }
        accessPackages.removeAll { $0.tenantKey == key }
        roleTracking.removeAll { $0.tenantKey == key }
        roleUsage.removeTenant(key)
    }

    public mutating func removeIdentity(_ identityId: String) {
        identities.removeAll { $0.id == identityId }
        for t in tenants where t.identityId == identityId { removeTenant(t.id) }
        for i in profiles.indices { profiles[i].entries.removeAll { $0.roleKey.identityId == identityId } }
        for i in profileRuns.indices { profileRuns[i].entries.removeAll { $0.assignment.roleKey.identityId == identityId } }
        profileRuns.removeAll { $0.entries.isEmpty }
    }

    public func memory(for key: RoleKey) -> RoleMemory? {
        memory.first { $0.roleKey == key }
    }

    public mutating func remember(roleKey: RoleKey, justification: String, duration: Duration?) {
        let entry = RoleMemory(roleKey: roleKey, justification: justification, lastDuration: duration)
        if let i = memory.firstIndex(where: { $0.roleKey == roleKey }) { memory[i] = entry } else { memory.append(entry) }
    }

    public func accessPackageRecord(_ key: TenantKey) -> AccessPackageRecord? {
        accessPackages.first { $0.tenantKey == key }
    }

    public mutating func setAccessPackages(_ key: TenantKey, snapshot: AccessPackageSnapshot, polledAt: Date) {
        let record = AccessPackageRecord(tenantKey: key, snapshot: snapshot, polledAt: polledAt)
        if let i = accessPackages.firstIndex(where: { $0.tenantKey == key }) { accessPackages[i] = record } else { accessPackages.append(record) }
    }

    public func roleTracker(_ key: TenantKey) -> NewRoleTracker {
        roleTracking.first { $0.tenantKey == key }?.tracker ?? NewRoleTracker()
    }

    public mutating func setRoleTracker(_ key: TenantKey, _ tracker: NewRoleTracker) {
        let record = RoleTrackingRecord(tenantKey: key, tracker: tracker)
        if let i = roleTracking.firstIndex(where: { $0.tenantKey == key }) { roleTracking[i] = record } else { roleTracking.append(record) }
    }
}
