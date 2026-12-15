import Foundation
import ElevateCore

@MainActor
extension AppModel {
    func profileRuns(for profileId: UUID) -> [ProfileRun] {
        state.profileRuns.filter { $0.profileId == profileId && $0.entries.contains(where: { !$0.completed }) }
            .sorted { $0.startedAt > $1.startedAt }
    }

    /// Includes a run after its final result so an open results window can retain confirmation.
    func profileRunHistory(for profileId: UUID) -> [ProfileRun] {
        state.profileRuns.filter { $0.profileId == profileId && !$0.entries.isEmpty }
            .sorted { $0.startedAt > $1.startedAt }
    }

    func recordProfileOutcome(_ outcome: ActivationOutcome, runId: UUID) {
        guard let index = state.profileRuns.firstIndex(where: { $0.id == runId }) else { return }
        let assignment: ActiveAssignment
        switch outcome.result {
        case .activated(let a), .pendingApproval(let a), .scheduled(let a): assignment = a
        case .failed: return
        }
        guard !state.profileRuns[index].entries.contains(where: { $0.assignment.roleKey == assignment.roleKey }) else { return }
        state.profileRuns[index].entries.append(.init(assignment: assignment, displayName: summaryName(for: outcome.roleKey)))
        persist()
    }

    /// Names here describe shared access, not ownership: a skipped role in another profile remains
    /// owned only by the run that activated it.
    func sharedProfileNames(for key: RoleKey, excluding profileId: UUID) -> String {
        profiles.filter { $0.id != profileId && $0.entries.contains(where: { $0.roleKey == key }) }
            .map(\.name).joined(separator: ", ")
    }

    /// What the panel's last read says about a run's entry, picking the instance as the write does.
    /// Nil when that read holds nothing to judge by; the write verifies with the provider first.
    func profileRunReadiness(_ entry: ProfileRun.Entry, now: Date = .now) -> ProfileRun.Disposition? {
        if entry.completed { return .completed }
        let candidates = active.instances(for: entry.assignment.roleKey)
        guard let current = candidates.first(where: { entry.matches($0) }) ?? (candidates.count == 1 ? candidates[0] : nil)
        else { return nil }
        return entry.disposition(current: current, now: now)
    }

    /// The entries of a run a pass may target: checked, not handled, and not known to be blocked.
    func profileRunTargets(_ run: ProfileRun, excluding excluded: Set<RoleKey>, now: Date = .now) -> Set<RoleKey> {
        Set(run.entries.filter { entry in
            guard !entry.completed, !excluded.contains(entry.assignment.roleKey) else { return false }
            let readiness = profileRunReadiness(entry, now: now)
            return readiness == nil || readiness == .ready
        }.map(\.assignment.roleKey))
    }

    /// Checked entries the last read says have already ended or been replaced. A pass verifies
    /// them with the provider and marks them handled, so a run does not linger on them; nothing is written.
    func profileRunEnded(_ run: ProfileRun, excluding excluded: Set<RoleKey>, now: Date = .now) -> Set<RoleKey> {
        Set(run.entries.filter { entry in
            guard !entry.completed, !excluded.contains(entry.assignment.roleKey) else { return false }
            if case .skipped? = profileRunReadiness(entry, now: now) { return true }
            return false
        }.map(\.assignment.roleKey))
    }

    /// Opens the profile's run history for deactivation, as a page over its run form.
    func openProfileDeactivation(_ id: UUID) {
        showProfile(id)
        deactivatingProfile = id
    }

    /// Whether a pass over one of this profile's runs is still ending roles.
    func profileDeactivationBusy(_ profileId: UUID) -> Bool {
        state.profileRuns.contains { $0.profileId == profileId && profileDeactivationProgress[$0.id]?.values.contains(.working) == true }
    }

    /// Entries another profile also lists start unchecked: ending one can interrupt other work.
    func profileRunSharedEntries(_ run: ProfileRun) -> Set<RoleKey> {
        Set(run.entries.map(\.assignment.roleKey).filter { !sharedProfileNames(for: $0, excluding: run.profileId).isEmpty })
    }

    /// Re-read the provider immediately before each write. A stale panel must never make a later
    /// activation the target of an old run. Read failures remain retryable, never look like expiry.
    /// `only` restricts one pass to the roles the user kept selected; entries left out are
    /// untouched and remain available to a later pass.
    func deactivateProfileRun(_ runId: UUID, only: Set<RoleKey>? = nil) async {
        guard let run = state.profileRuns.first(where: { $0.id == runId }) else { return }
        let generation = configGeneration
        func report(_ key: RoleKey, _ phase: DeactivationPhase) {
            deactivationProgress[key] = phase
            profileDeactivationProgress[runId, default: [:]][key] = phase
        }
        for entry in run.entries where !entry.completed && only?.contains(entry.assignment.roleKey) != false {
            if state.profileRuns.first(where: { $0.id == runId })?.entries.first(where: { $0.assignment.roleKey == entry.assignment.roleKey })?.completed == true { continue }
            guard generation == configGeneration else { return }
            let key = entry.assignment.roleKey
            guard !inFlight.contains(key) else { continue }
            guard isOnline, let identity = identity(key.identityId), let tenant = tenant(key.tenantKey),
                  let provider = coordinator.provider(for: key.scope.kind) else {
                report(key, .blocked("Account unavailable or offline"))
                continue
            }
            // Hold the row while the verification read yields to other requests.
            inFlight.insert(key)
            report(key, .working)
            do {
                let assignments = try await provider.activeAssignments(identity: identity, tenant: tenant)
                guard generation == configGeneration else { inFlight.remove(key); return }
                let candidates = assignments.filter { $0.roleKey == key && !Self.isStaleRead($0, deactivated: deactivated[key]) }
                // The run's own instance; with a single candidate the entry decides whether it is a later activation.
                let current = candidates.first { entry.matches($0) } ?? (candidates.count == 1 ? candidates.first : nil)
                let disposition = entry.disposition(current: current, now: .now)
                switch disposition {
                case .ready:
                    // The provider's truth for this entitlement, siblings included; the write names `current` alone.
                    active.replace(key, with: candidates)
                    inFlight.remove(key)
                    let result = if let current { await deactivate(current.id) } else { await deactivate(key) }
                    guard generation == configGeneration else { return }
                    report(key, result)
                    if result == .succeeded { completeProfileEntry(runId: runId, key: key) }
                case .completed:
                    inFlight.remove(key)
                case .skipped(let reason):
                    // Skips are not successful deactivations: show static explanatory text.
                    report(key, .blocked(reason))
                    active.replace(key, with: candidates)
                    completeProfileEntry(runId: runId, key: key)
                    inFlight.remove(key)
                case .blocked(let reason):
                    report(key, .blocked(reason))
                    active.replace(key, with: candidates)
                    inFlight.remove(key)
                }
            } catch {
                inFlight.remove(key)
                guard generation == configGeneration else { return }
                report(key, .failed((error as? PIMError)?.userMessage ?? error.localizedDescription))
            }
        }
    }

    private func completeProfileEntry(runId: UUID, key: RoleKey) {
        guard let index = state.profileRuns.firstIndex(where: { $0.id == runId }),
              let row = state.profileRuns[index].entries.firstIndex(where: { $0.assignment.roleKey == key }) else { return }
        state.profileRuns[index].entries[row].completed = true
        persist()
    }
}
