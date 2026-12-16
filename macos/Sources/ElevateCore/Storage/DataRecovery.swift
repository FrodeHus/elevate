import Foundation
import Synchronization

// MARK: Reset steps and marker

/// The cleanup steps of Reset Elevate, in the order they run. The raw values are the ids the
/// marker stores; the Windows app uses the same ones.
public enum ResetStep: String, CaseIterable, Codable, Sendable {
    case stopWork, credentials, notifications, integrations, files, preferences, verify

    /// Steps that must be done first. Files and preferences hold what credential cleanup needs to
    /// find every registration again on retry, so they wait for it.
    var requires: [ResetStep] {
        switch self {
        case .files, .preferences: [.credentials]
        case .verify: ResetStep.allCases.filter { $0 != .verify }
        default: []
        }
    }
}

public enum ResetStepStatus: String, Codable, Sendable { case pending, done, failed }

/// Why a step did not finish, in terms the user can act on. Never carries account data or paths.
public enum ResetProblem: Equatable, Sendable {
    case keychainLocked
    /// Access was denied, or something in the way is not Elevate's (a link, a folder).
    case notOwned
    case failed
    /// The marker could not be written, so nothing was deleted.
    case markerUnwritable
}

/// `reset-in-progress.json`: step ids and their status, nothing else. Written before anything is
/// deleted and removed only once every step is verified, so a crash resumes the reset at launch.
public struct ResetMarker: Codable, Equatable, Sendable {
    public static let fileName = "reset-in-progress.json"
    public var version = 1
    public var steps: [String: ResetStepStatus]

    public init(steps: [ResetStep: ResetStepStatus] = [:]) {
        self.steps = Dictionary(uniqueKeysWithValues: ResetStep.allCases.map { ($0.rawValue, steps[$0] ?? .pending) })
    }

    public func status(_ step: ResetStep) -> ResetStepStatus { steps[step.rawValue] ?? .pending }
    public mutating func set(_ step: ResetStep, _ status: ResetStepStatus) { steps[step.rawValue] = status }

    public static func url(in directory: URL) -> URL { directory.appendingPathComponent(fileName) }

    public static func exists(in directory: URL) -> Bool {
        FileManager.default.fileExists(atPath: url(in: directory).path)
    }

    /// The marker in `directory`, or nil when there is none. One that cannot be read still means a
    /// reset was under way: every step is treated as pending rather than trusting a broken file.
    public static func read(in directory: URL) -> ResetMarker? {
        guard exists(in: directory) else { return nil }
        guard let data = try? Data(contentsOf: url(in: directory)),
              let marker = try? JSONDecoder().decode(ResetMarker.self, from: data), marker.version == 1 else { return ResetMarker() }
        return marker
    }

    public func write(in directory: URL) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        try encoder.encode(self).write(to: Self.url(in: directory), options: .atomic)
    }

    public static func remove(in directory: URL) throws {
        try AppDataFiles.remove(fileName, in: directory)
    }
}

/// What a reset run achieved, step by step.
public struct ResetReport: Equatable, Sendable {
    public var marker: ResetMarker
    public var problems: [ResetStep: ResetProblem] = [:]
    /// Set when no step could run because the marker could not be written.
    public var markerProblem: ResetProblem?

    public init(marker: ResetMarker, problems: [ResetStep: ResetProblem] = [:], markerProblem: ResetProblem? = nil) {
        self.marker = marker
        self.problems = problems
        self.markerProblem = markerProblem
    }

    public var succeeded: Bool { markerProblem == nil && marker.status(.verify) == .done && problems.isEmpty }
}

/// Runs the reset steps in order against the marker in `directory`, resuming one left by an
/// earlier run. Steps already done are skipped, so a retry only does what is unfinished; a step
/// whose prerequisite is not done stays pending. `verify` checks every step again and names the
/// ones whose data is still there: those are marked failed, so a retry runs them again. The
/// marker is removed only after a clean verify.
public enum ResetRun {
    public static func run(in directory: URL, isolation: isolated (any Actor)? = #isolation,
                           perform: (ResetStep) async -> ResetProblem?,
                           verify: () async -> [ResetStep: ResetProblem] = { [:] }) async -> ResetReport {
        var marker = ResetMarker.read(in: directory) ?? ResetMarker()
        do { try marker.write(in: directory) } catch {
            return ResetReport(marker: marker, markerProblem: .markerUnwritable)
        }
        var report = ResetReport(marker: marker)
        for step in ResetStep.allCases where marker.status(step) != .done {
            guard step.requires.allSatisfy({ marker.status($0) == .done }) else { continue }
            if step == .verify {
                let failures = await verify()
                for (failed, problem) in failures {
                    marker.set(failed, .failed)
                    report.problems[failed] = problem
                }
                marker.set(.verify, failures.isEmpty ? .done : .failed)
            } else {
                let problem = await perform(step)
                marker.set(step, problem == nil ? .done : .failed)
                report.problems[step] = problem
            }
            report.marker = marker
            do { try marker.write(in: directory) } catch {
                report.markerProblem = .markerUnwritable
                return report
            }
        }
        if marker.status(.verify) == .done {
            do { try ResetMarker.remove(in: directory) } catch { report.markerProblem = .failed }
        }
        return report
    }
}

// MARK: Owned files

/// The files Elevate keeps in its storage directory. Only these names are ever deleted: never the
/// directory itself (removing it would re-arm the PimTray folder move) and never anything else in it.
public enum AppDataFiles {
    public static let rolesCache = ["roles-cache.json", "roles-cache.json.tmp"]
    public static let all = ["state.json", "state.json.bak", "state.json.tmp", ImportJournal.fileName,
                             "managed-profiles.json", "managed-profiles.json.tmp"] + rolesCache

    /// Removes `name` from `directory`. Absent is success. Anything but a plain file (a link, a
    /// folder) is refused, so a redirected path can never take something else with it.
    public static func remove(_ name: String, in directory: URL) throws {
        let url = directory.appendingPathComponent(name)
        // attributesOfItem does not follow a final symlink.
        guard let attributes = try? FileManager.default.attributesOfItem(atPath: url.path) else { return }
        guard attributes[.type] as? FileAttributeType == .typeRegular else {
            throw CocoaError(.fileWriteNoPermission, userInfo: [NSFilePathErrorKey: name])
        }
        try FileManager.default.removeItem(at: url)
    }

    /// Removes each of `names`; returns the problem of the first one that stays.
    public static func remove(_ names: [String], in directory: URL) -> ResetProblem? {
        var problem: ResetProblem?
        for name in names {
            do { try remove(name, in: directory) } catch {
                problem = problem ?? (Self.isPermission(error) ? .notOwned : .failed)
            }
        }
        return problem
    }

    /// Names in `names` still present, links and folders included.
    public static func remaining(_ names: [String], in directory: URL) -> [String] {
        names.filter { (try? FileManager.default.attributesOfItem(atPath: directory.appendingPathComponent($0).path)) != nil }
    }

    private static func isPermission(_ error: Error) -> Bool {
        let code = (error as? CocoaError)?.code
        return code == .fileWriteNoPermission || code == .fileReadNoPermission
    }
}

/// An off switch shared by the background writers of the storage directory. A write runs under the
/// lock, so once `close()` returns nothing can still land: a late callback cannot recreate a file
/// a reset just removed.
public final class WriteGate: Sendable {
    private let open = Mutex(true)
    public init() {}

    public var isOpen: Bool { open.withLock { $0 } }
    public func close() { open.withLock { $0 = false } }

    /// Runs `write` only while the gate is open.
    public func ifOpen(_ write: () throws -> Void) rethrows {
        try open.withLock { isOpen in if isOpen { try write() } }
    }
}

// MARK: Review summary

/// What Reset Elevate would remove, as the review counts it. No names, addresses or ids.
public struct ResetInventory: Equatable, Sendable {
    public var accounts = 0
    /// Account–tenant pairs: a tenant tracked under two accounts counts twice.
    public var trackedTenants = 0
    public var personalProfiles = 0
    public var favorites = 0
    /// The saved state could not be read, so there is nothing honest to count.
    public var unreadable = false

    public init(accounts: Int = 0, trackedTenants: Int = 0, personalProfiles: Int = 0, favorites: Int = 0, unreadable: Bool = false) {
        self.accounts = accounts
        self.trackedTenants = trackedTenants
        self.personalProfiles = personalProfiles
        self.favorites = favorites
        self.unreadable = unreadable
    }

    /// Counts `state`. Favorites follow the sidebar: a personal pinned one-role profile, once per
    /// role; a second one for the same role is a stale duplicate and counts as neither. Published
    /// profiles never reach `state`.
    public init(state: AppState, unreadable: Bool = false) {
        guard !unreadable else { self.init(unreadable: true); return }
        let personal = state.profiles.filter { $0.source == .user }
        var seen: Set<RoleKey> = []
        let favorites = personal.filter { $0.isSidebarFavorite && seen.insert($0.entries[0].roleKey).inserted }
        self.init(accounts: Set(state.identities.map(\.id)).count,
                  trackedTenants: Set(state.tenants.map(\.id)).count,
                  personalProfiles: personal.count { !$0.isSidebarFavorite },
                  favorites: favorites.count)
    }

    public static let unreadableNote = "Some data is unreadable. Counts are unavailable. Reset also removes local recovery copies."

    /// The "What will be removed" lines, with a symbol for each. Empty count groups are left out.
    public var lines: [(symbol: String, text: String)] {
        func count(_ n: Int, _ noun: String) -> String? { n == 0 ? nil : "\(n) \(noun)\(n == 1 ? "" : "s")" }
        func pair(_ a: String?, _ b: String?) -> String? {
            [a, b].compactMap { $0 }.isEmpty ? nil : [a, b].compactMap { $0 }.joined(separator: " and ")
        }
        let accounts = unreadable ? "Accounts and tracked tenants"
            : pair(count(self.accounts, "account"), count(trackedTenants, "tracked tenant"))
        let profiles = unreadable ? "Personal profiles and favorites"
            : pair(count(personalProfiles, "personal profile"), count(favorites, "favorite"))
        return [("person", accounts), ("star", profiles),
                ("lock", "Saved sign-ins and app registration settings"),
                ("archivebox", "Preferences, shortcuts, history and cached data")]
            .compactMap { symbol, text in text.map { (symbol, $0) } }
    }
}

extension ActivationProfile {
    /// Personal single-role pins are favorites. Published profiles stay under Profiles.
    public var isSidebarFavorite: Bool { source == .user && pinned && entries.count == 1 }
}
