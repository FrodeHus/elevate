import Foundation

/// Writes an exported file the user chose: whole or not at all, readable by this user only, and
/// never into Elevate's own storage, which Reset deletes.
public enum ExportWriter {
    public enum Failure: Error, Equatable, Sendable {
        /// The destination is inside app storage.
        case insideAppStorage
        case writeFailed
    }

    /// `Elevate-Configuration-YYYY-MM-DD.elevate` (or `.json`), in the local date: no names in paths.
    public static func suggestedName(encrypted: Bool, now: Date = .now, calendar: Calendar = .current) -> String {
        let c = calendar.dateComponents([.year, .month, .day], from: now)
        return String(format: "Elevate-Configuration-%04d-%02d-%02d.%@", c.year ?? 0, c.month ?? 0, c.day ?? 0, encrypted ? "elevate" : "json")
    }

    public static func isInside(_ url: URL, _ root: URL) -> Bool {
        let path = url.resolvingSymlinksInPath().standardizedFileURL.path
        let base = root.resolvingSymlinksInPath().standardizedFileURL.path
        return path == base || path.hasPrefix(base.hasSuffix("/") ? base : base + "/")
    }

    /// Stages `data` in a private replacement folder on the destination's volume with mode 0600,
    /// then renames it over `url`. A failure leaves `url` as it was.
    public static func write(_ data: Data, to url: URL, forbidden roots: [URL]) throws {
        guard !roots.contains(where: { isInside(url, $0) || isInside(url.deletingLastPathComponent(), $0) }) else {
            throw Failure.insideAppStorage
        }
        let fm = FileManager.default
        guard let staging = try? fm.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: url, create: true)
        else { throw Failure.writeFailed }
        defer { try? fm.removeItem(at: staging) }
        let temp = staging.appendingPathComponent(UUID().uuidString)
        let fd = open(temp.path, O_WRONLY | O_CREAT | O_EXCL, 0o600)
        guard fd >= 0 else { throw Failure.writeFailed }
        let handle = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        do {
            try handle.write(contentsOf: data)
            try handle.synchronize()
            try handle.close()
        } catch {
            throw Failure.writeFailed
        }
        guard rename(temp.path, url.path) == 0 else { throw Failure.writeFailed }
        // An existing file keeps its inode's mode through rename; make sure it is the user's only.
        _ = chmod(url.path, 0o600)
    }

    /// Reads at most the file size limit, so a huge file is refused without loading it.
    public static func read(_ url: URL) throws -> Data {
        guard let handle = try? FileHandle(forReadingFrom: url) else { throw TransferError.malformed }
        defer { try? handle.close() }
        guard let data = try? handle.read(upToCount: ConfigurationFile.maxFileBytes + 1) else { return Data() }
        guard data.count <= ConfigurationFile.maxFileBytes else { throw TransferError.tooLarge }
        return data
    }
}

/// `import-journal.json`: the state and preference an import is about to replace, written before
/// anything changes and removed once the import is in place. Holds no tokens (state.json has
/// none). Found at launch it means an import was interrupted: the previous configuration comes back.
public struct ImportJournal: Codable, Sendable {
    public static let fileName = "import-journal.json"
    public var version = 1
    public var state: AppState
    public var hideNotificationDetails: Bool

    public init(state: AppState, hideNotificationDetails: Bool) {
        self.state = state
        self.hideNotificationDetails = hideNotificationDetails
    }

    public static func url(in directory: URL) -> URL { directory.appendingPathComponent(fileName) }

    public func write(in directory: URL) throws {
        try GraphJSON.encoder.encode(self).write(to: Self.url(in: directory), options: .atomic)
    }

    /// The journal in `directory`, or nil. One that cannot be read is reported as an error, so the
    /// caller never mistakes it for "no import was interrupted".
    public static func read(in directory: URL) throws -> ImportJournal? {
        guard FileManager.default.fileExists(atPath: url(in: directory).path) else { return nil }
        return try GraphJSON.decoder.decode(ImportJournal.self, from: Data(contentsOf: url(in: directory)))
    }

    public static func remove(in directory: URL) throws {
        try AppDataFiles.remove(fileName, in: directory)
    }
}

extension ConfigurationFile {
    /// What a chosen file turned out to be.
    public enum Opened: Sendable {
        case plain(ConfigurationFile)
        /// Needs a password; `envelope` is the file's bytes.
        case encrypted(Data)
    }

    /// Classifies and, for plaintext, fully validates `data`. Run off the main thread.
    public static func open(_ data: Data) throws -> Opened {
        guard data.count <= maxFileBytes else { throw TransferError.tooLarge }
        let root = try JSONValue.parse(data)
        switch Header.format(of: root) {
        case ConfigurationEnvelope.format:
            try Header.check(root, format: ConfigurationEnvelope.format)
            return .encrypted(data)
        case format:
            return .plain(try decode(data))
        default:
            throw TransferError.notConfiguration
        }
    }

    /// Decrypts and validates an envelope. Run off the main thread.
    public static func unlock(_ envelope: Data, password: String) throws -> ConfigurationFile {
        try decode(ConfigurationEnvelope.open(envelope, password: password))
    }
}
