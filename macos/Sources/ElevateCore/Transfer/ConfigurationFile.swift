import Foundation

// The portable configuration file, v1: shared/configuration-v1 in the repository is the contract
// (schemas, sample files and README). Both apps read each other's files, so every name and limit
// here matches it exactly.

/// Why a file could not be read. Never carries file content, paths or ids: the categories are what
/// a log or the user may see.
public enum TransferError: Error, Equatable, Sendable {
    /// Over 20 MiB on disk or 10 MiB of plaintext.
    case tooLarge
    /// Not strict UTF-8 JSON: a BOM, a syntax error, a duplicate key or nesting deeper than 24.
    case malformed
    /// An Elevate file of a version this build does not read.
    case unsupportedVersion
    /// Valid JSON, but not an Elevate configuration or envelope.
    case notConfiguration
    /// The schema rejects it: an unknown or missing field, a wrong type, a bad id or scope, a limit.
    case invalid
    /// A tenant, role or profile refers to an account or tenant the file does not contain.
    case brokenReference
    /// Wrong password, or a changed envelope: the two are deliberately indistinguishable.
    case cannotUnlock
}

/// One account–tenant–scope reference, exactly as the file carries it. Azure role definitions are
/// bare GUIDs here; `ConfigurationTransfer` maps them to and from the ARM ids the providers use.
public struct ConfigurationRoleRef: Hashable, Sendable {
    public var account: String
    public var tenantId: String
    public var scope: RoleScope

    public init(account: String, tenantId: String, scope: RoleScope) {
        self.account = account
        self.tenantId = tenantId
        self.scope = scope
    }
}

public struct ConfigurationFile: Equatable, Sendable {
    public enum Platform: String, Sendable { case macOS, windows = "Windows" }

    /// The method as the file names it. `ownApp` never carries the destination's id.
    public enum Method: Hashable, Sendable {
        case ownApp, azureCLI, azurePowerShell
        case pinnedApp(clientId: String)
        case custom(clientId: String)

        public var clientId: String? {
            switch self {
            case .pinnedApp(let id), .custom(let id): id
            default: nil
            }
        }
    }

    public struct Account: Equatable, Sendable {
        public var homeAccountId: String
        public var homeTenantId: String
        public var upn: String
        public var method: Method
        public init(homeAccountId: String, homeTenantId: String, upn: String, method: Method) {
            self.homeAccountId = homeAccountId
            self.homeTenantId = homeTenantId
            self.upn = upn
            self.method = method
        }
    }

    public struct Tenant: Equatable, Sendable {
        public var account: String
        public var tenantId: String
        public var displayName: String
        public var discoveryMode: TenantContext.DiscoveryMode
        public init(account: String, tenantId: String, displayName: String, discoveryMode: TenantContext.DiscoveryMode) {
            self.account = account
            self.tenantId = tenantId
            self.displayName = displayName
            self.discoveryMode = discoveryMode
        }
    }

    public struct ManualRole: Equatable, Sendable {
        public var key: ConfigurationRoleRef
        public var displayName: String
        public init(key: ConfigurationRoleRef, displayName: String) {
            self.key = key
            self.displayName = displayName
        }
    }

    public struct Profile: Equatable, Sendable {
        /// Lower-case UUID text, as the file carries it.
        public var id: String
        public var name: String
        public var pinned: Bool
        public var entries: [ConfigurationRoleRef]
        public init(id: String, name: String, pinned: Bool, entries: [ConfigurationRoleRef]) {
            self.id = id
            self.name = name
            self.pinned = pinned
            self.entries = entries
        }

        /// The sidebar's favorite predicate, applied to the file: one pinned single-role profile.
        public var isFavorite: Bool { pinned && entries.count == 1 }
    }

    /// Null means absent or managed, never "erase what is there".
    public struct Preferences: Equatable, Sendable {
        public var hideNotificationDetails: Bool?
        public var personalClientId: String?
        public init(hideNotificationDetails: Bool? = nil, personalClientId: String? = nil) {
            self.hideNotificationDetails = hideNotificationDetails
            self.personalClientId = personalClientId
        }
    }

    /// The timestamp exactly as written, and parsed.
    public var exportedAt: Date
    public var platform: Platform
    public var accounts: [Account] = []
    public var tenants: [Tenant] = []
    public var manualRoles: [ManualRole] = []
    public var profiles: [Profile] = []
    public var preferences = Preferences()

    public init(exportedAt: Date, platform: Platform, accounts: [Account] = [], tenants: [Tenant] = [],
                manualRoles: [ManualRole] = [], profiles: [Profile] = [], preferences: Preferences = Preferences()) {
        self.exportedAt = exportedAt
        self.platform = platform
        self.accounts = accounts
        self.tenants = tenants
        self.manualRoles = manualRoles
        self.profiles = profiles
        self.preferences = preferences
    }

    public static let format = "elevate.configuration"
    public static let maxFileBytes = 20 * 1024 * 1024
    public static let maxPlaintextBytes = 10 * 1024 * 1024
    public static let maxDepth = 24
    public static let maxArrayItems = 10_000
    public static let maxRoleReferences = 10_000
}

// MARK: Strict JSON

/// A parsed JSON value that keeps object member order, so a file can be validated without losing
/// duplicates (they are refused while parsing) and written back in the contract's field order.
indirect enum JSONValue: Equatable {
    case object([(String, JSONValue)])
    case array([JSONValue])
    case string(String)
    /// The number's text, so `1` and `1.0` stay distinguishable.
    case number(String)
    case bool(Bool)
    case null

    static func == (a: JSONValue, b: JSONValue) -> Bool {
        switch (a, b) {
        case (.object(let x), .object(let y)): x.count == y.count && zip(x, y).allSatisfy { $0.0 == $1.0 && $0.1 == $1.1 }
        case (.array(let x), .array(let y)): x == y
        case (.string(let x), .string(let y)): x == y
        case (.number(let x), .number(let y)): x == y
        case (.bool(let x), .bool(let y)): x == y
        case (.null, .null): true
        default: false
        }
    }

    /// Parses strict UTF-8 JSON: no BOM, no duplicate keys, no deeper nesting than `maxDepth`,
    /// nothing after the value but whitespace.
    static func parse(_ data: Data, maxDepth: Int = ConfigurationFile.maxDepth) throws -> JSONValue {
        guard !data.starts(with: [0xEF, 0xBB, 0xBF]), String(validating: data, as: UTF8.self) != nil else {
            throw TransferError.malformed
        }
        var parser = Parser(bytes: [UInt8](data), maxDepth: maxDepth)
        let value = try parser.value(depth: 0)
        parser.skipWhitespace()
        guard parser.index == parser.bytes.count else { throw TransferError.malformed }
        return value
    }

    private struct Parser {
        let bytes: [UInt8]
        let maxDepth: Int
        var index = 0

        init(bytes: [UInt8], maxDepth: Int) {
            self.bytes = bytes
            self.maxDepth = maxDepth
        }

        mutating func skipWhitespace() {
            while index < bytes.count, [0x20, 0x09, 0x0A, 0x0D].contains(bytes[index]) { index += 1 }
        }

        mutating func expect(_ literal: String) throws {
            for byte in literal.utf8 {
                guard index < bytes.count, bytes[index] == byte else { throw TransferError.malformed }
                index += 1
            }
        }

        mutating func value(depth: Int) throws -> JSONValue {
            skipWhitespace()
            guard index < bytes.count else { throw TransferError.malformed }
            switch bytes[index] {
            case UInt8(ascii: "{"):
                guard depth < maxDepth else { throw TransferError.malformed }
                index += 1
                var members: [(String, JSONValue)] = []
                var keys = Set<String>()
                skipWhitespace()
                if index < bytes.count, bytes[index] == UInt8(ascii: "}") { index += 1; return .object(members) }
                while true {
                    skipWhitespace()
                    let key = try string()
                    guard keys.insert(key).inserted else { throw TransferError.malformed }
                    skipWhitespace()
                    try expect(":")
                    members.append((key, try value(depth: depth + 1)))
                    skipWhitespace()
                    guard index < bytes.count else { throw TransferError.malformed }
                    if bytes[index] == UInt8(ascii: ",") { index += 1; continue }
                    try expect("}")
                    return .object(members)
                }
            case UInt8(ascii: "["):
                guard depth < maxDepth else { throw TransferError.malformed }
                index += 1
                var items: [JSONValue] = []
                skipWhitespace()
                if index < bytes.count, bytes[index] == UInt8(ascii: "]") { index += 1; return .array(items) }
                while true {
                    items.append(try value(depth: depth + 1))
                    skipWhitespace()
                    guard index < bytes.count else { throw TransferError.malformed }
                    if bytes[index] == UInt8(ascii: ",") { index += 1; continue }
                    try expect("]")
                    return .array(items)
                }
            case UInt8(ascii: "\""): return .string(try string())
            case UInt8(ascii: "t"): try expect("true"); return .bool(true)
            case UInt8(ascii: "f"): try expect("false"); return .bool(false)
            case UInt8(ascii: "n"): try expect("null"); return .null
            default: return .number(try number())
            }
        }

        mutating func number() throws -> String {
            let start = index
            func digits() -> Int {
                let from = index
                while index < bytes.count, (0x30...0x39).contains(bytes[index]) { index += 1 }
                return index - from
            }
            if index < bytes.count, bytes[index] == UInt8(ascii: "-") { index += 1 }
            guard index < bytes.count else { throw TransferError.malformed }
            if bytes[index] == UInt8(ascii: "0") { index += 1 } else if digits() == 0 { throw TransferError.malformed }
            if index < bytes.count, bytes[index] == UInt8(ascii: ".") {
                index += 1
                guard digits() > 0 else { throw TransferError.malformed }
            }
            if index < bytes.count, bytes[index] == UInt8(ascii: "e") || bytes[index] == UInt8(ascii: "E") {
                index += 1
                if index < bytes.count, bytes[index] == UInt8(ascii: "+") || bytes[index] == UInt8(ascii: "-") { index += 1 }
                guard digits() > 0 else { throw TransferError.malformed }
            }
            return String(decoding: bytes[start..<index], as: UTF8.self)
        }

        mutating func string() throws -> String {
            try expect("\"")
            var out: [UInt8] = []
            while true {
                guard index < bytes.count else { throw TransferError.malformed }
                let byte = bytes[index]
                index += 1
                switch byte {
                case UInt8(ascii: "\""): return String(decoding: out, as: UTF8.self)
                case 0..<0x20: throw TransferError.malformed
                case UInt8(ascii: "\\"):
                    guard index < bytes.count else { throw TransferError.malformed }
                    let escape = bytes[index]
                    index += 1
                    switch escape {
                    case UInt8(ascii: "\""), UInt8(ascii: "\\"), UInt8(ascii: "/"): out.append(escape)
                    case UInt8(ascii: "b"): out.append(0x08)
                    case UInt8(ascii: "f"): out.append(0x0C)
                    case UInt8(ascii: "n"): out.append(0x0A)
                    case UInt8(ascii: "r"): out.append(0x0D)
                    case UInt8(ascii: "t"): out.append(0x09)
                    case UInt8(ascii: "u"):
                        var code = try hex4()
                        if (0xD800...0xDBFF).contains(code) {
                            try expect("\\u")
                            let low = try hex4()
                            guard (0xDC00...0xDFFF).contains(low) else { throw TransferError.malformed }
                            code = 0x10000 + ((code - 0xD800) << 10) + (low - 0xDC00)
                        }
                        guard let scalar = Unicode.Scalar(code) else { throw TransferError.malformed }
                        out.append(contentsOf: Array(String(Character(scalar)).utf8))
                    default: throw TransferError.malformed
                    }
                default: out.append(byte)
                }
            }
        }

        mutating func hex4() throws -> UInt32 {
            guard index + 4 <= bytes.count, let value = UInt32(String(decoding: bytes[index..<index + 4], as: UTF8.self), radix: 16)
            else { throw TransferError.malformed }
            index += 4
            return value
        }
    }

    /// Two-space indented JSON with a trailing LF, members in the order given: the layout of the
    /// contract's sample.json.
    func serialized() -> Data {
        var out = ""
        write(into: &out, indent: 0)
        out += "\n"
        return Data(out.utf8)
    }

    private func write(into out: inout String, indent: Int) {
        let pad = String(repeating: "  ", count: indent + 1), close = String(repeating: "  ", count: indent)
        switch self {
        case .object(let members):
            guard !members.isEmpty else { out += "{}"; return }
            out += "{\n"
            for (i, (key, value)) in members.enumerated() {
                out += pad + Self.quoted(key) + ": "
                value.write(into: &out, indent: indent + 1)
                out += i == members.count - 1 ? "\n" : ",\n"
            }
            out += close + "}"
        case .array(let items):
            guard !items.isEmpty else { out += "[]"; return }
            out += "[\n"
            for (i, item) in items.enumerated() {
                out += pad
                item.write(into: &out, indent: indent + 1)
                out += i == items.count - 1 ? "\n" : ",\n"
            }
            out += close + "]"
        case .string(let s): out += Self.quoted(s)
        case .number(let n): out += n
        case .bool(let b): out += b ? "true" : "false"
        case .null: out += "null"
        }
    }

    private static func quoted(_ s: String) -> String {
        var out = "\""
        for scalar in s.unicodeScalars {
            switch scalar {
            case "\"": out += "\\\""
            case "\\": out += "\\\\"
            case "\n": out += "\\n"
            case "\r": out += "\\r"
            case "\t": out += "\\t"
            case _ where scalar.value < 0x20 || scalar.value == 0x7F: out += String(format: "\\u%04x", scalar.value)
            default: out.unicodeScalars.append(scalar)
            }
        }
        return out + "\""
    }
}

// MARK: Reading

extension ConfigurationFile {
    /// Reads plaintext bytes: strict JSON, the schema enforced in code, then every cross-reference.
    /// Nothing is trusted or partially kept: any problem rejects the whole file.
    public static func decode(_ data: Data) throws -> ConfigurationFile {
        guard data.count <= maxPlaintextBytes else { throw TransferError.tooLarge }
        let root = try JSONValue.parse(data)
        try Header.check(root, format: format)
        let file = try Reader.file(root)
        try file.checkReferences()
        return file
    }

    /// What the outer object claims to be, before anything else is read: `format` and `version`.
    enum Header {
        static func check(_ root: JSONValue, format expected: String) throws {
            guard case .object(let members) = root else { throw TransferError.notConfiguration }
            let fields = Dictionary(members, uniquingKeysWith: { a, _ in a })
            guard case .string(let format)? = fields["format"], format == expected else { throw TransferError.notConfiguration }
            guard case .number(let version)? = fields["version"] else { throw TransferError.invalid }
            guard version == "1" else { throw TransferError.unsupportedVersion }
        }

        /// `elevate.configuration`, `elevate.encrypted`, or nil for anything else.
        static func format(of root: JSONValue) -> String? {
            guard case .object(let members) = root, case .string(let format)? = members.first(where: { $0.0 == "format" })?.1 else { return nil }
            return format
        }
    }

    private enum Reader {
        typealias Fields = [String: JSONValue]

        static func object(_ value: JSONValue, required: [String], optional: [String] = []) throws -> Fields {
            guard case .object(let members) = value else { throw TransferError.invalid }
            let allowed = Set(required + optional)
            guard members.allSatisfy({ allowed.contains($0.0) }) else { throw TransferError.invalid }
            let fields = Dictionary(members, uniquingKeysWith: { a, _ in a })
            guard required.allSatisfy({ fields[$0] != nil }) else { throw TransferError.invalid }
            return fields
        }

        static func array(_ value: JSONValue?, minItems: Int = 0) throws -> [JSONValue] {
            guard case .array(let items)? = value, items.count >= minItems, items.count <= ConfigurationFile.maxArrayItems
            else { throw TransferError.invalid }
            return items
        }

        /// A string of 1...`max` characters without control characters.
        static func text(_ value: JSONValue?, max: Int) throws -> String {
            guard case .string(let s)? = value, ConfigurationText.isValid(s, max: max) else { throw TransferError.invalid }
            return s
        }

        static func guid(_ value: JSONValue?) throws -> String {
            guard case .string(let s)? = value, ConfigurationText.isGUID(s) else { throw TransferError.invalid }
            return s
        }

        static func bool(_ value: JSONValue?) throws -> Bool {
            guard case .bool(let b)? = value else { throw TransferError.invalid }
            return b
        }

        static func file(_ root: JSONValue) throws -> ConfigurationFile {
            let f = try object(root, required: ["format", "version", "exportedAt", "platform", "accounts", "tenants",
                                                "manualRoles", "profiles", "preferences"])
            guard case .string(let stamp)? = f["exportedAt"], let exportedAt = ConfigurationText.date(stamp) else { throw TransferError.invalid }
            guard case .string(let platformName)? = f["platform"], let platform = Platform(rawValue: platformName) else { throw TransferError.invalid }
            var file = ConfigurationFile(exportedAt: exportedAt, platform: platform)
            file.accounts = try array(f["accounts"]).map(account)
            file.tenants = try array(f["tenants"]).map { v in
                let t = try object(v, required: ["account", "tenantId", "displayName", "discoveryMode"])
                guard case .string(let mode)? = t["discoveryMode"], let discovery = TenantContext.DiscoveryMode(rawValue: mode)
                else { throw TransferError.invalid }
                return Tenant(account: try text(t["account"], max: 256), tenantId: try guid(t["tenantId"]),
                              displayName: try text(t["displayName"], max: 256), discoveryMode: discovery)
            }
            file.manualRoles = try array(f["manualRoles"]).map { v in
                let m = try object(v, required: ["key", "displayName"])
                return ManualRole(key: try roleRef(m["key"]!), displayName: try text(m["displayName"], max: 256))
            }
            file.profiles = try array(f["profiles"]).map { v in
                let p = try object(v, required: ["id", "name", "pinned", "entries"])
                return Profile(id: try guid(p["id"]), name: try text(p["name"], max: 256), pinned: try bool(p["pinned"]),
                               entries: try array(p["entries"], minItems: 1).map(roleRef))
            }
            let prefs = try object(f["preferences"]!, required: ["hideNotificationDetails", "personalClientId"])
            switch prefs["hideNotificationDetails"]! {
            case .null: break
            case .bool(let b): file.preferences.hideNotificationDetails = b
            default: throw TransferError.invalid
            }
            switch prefs["personalClientId"]! {
            case .null: break
            default: file.preferences.personalClientId = try guid(prefs["personalClientId"])
            }
            return file
        }

        static func account(_ value: JSONValue) throws -> Account {
            let a = try object(value, required: ["homeAccountId", "homeTenantId", "upn", "method"])
            guard case .object(let methodMembers)? = a["method"], case .string(let kind)? = methodMembers.first(where: { $0.0 == "kind" })?.1
            else { throw TransferError.invalid }
            let method: Method
            switch kind {
            case "ownApp", "azureCLI", "azurePowerShell":
                _ = try object(a["method"]!, required: ["kind"])
                method = kind == "ownApp" ? .ownApp : kind == "azureCLI" ? .azureCLI : .azurePowerShell
            case "pinnedApp", "custom":
                let m = try object(a["method"]!, required: ["kind", "clientId"])
                let id = try guid(m["clientId"])
                method = kind == "pinnedApp" ? .pinnedApp(clientId: id) : .custom(clientId: id)
            default: throw TransferError.invalid
            }
            return Account(homeAccountId: try text(a["homeAccountId"], max: 256), homeTenantId: try guid(a["homeTenantId"]),
                           upn: try text(a["upn"], max: 512), method: method)
        }

        static func roleRef(_ value: JSONValue) throws -> ConfigurationRoleRef {
            let r = try object(value, required: ["account", "tenantId", "scope"])
            guard case .object(let scopeMembers)? = r["scope"], case .string(let kind)? = scopeMembers.first(where: { $0.0 == "kind" })?.1
            else { throw TransferError.invalid }
            let s = r["scope"]!
            let scope: RoleScope
            switch kind {
            case "entraDirectory":
                let e = try object(s, required: ["kind", "roleDefinitionId", "directoryScopeId"])
                let directory = try text(e["directoryScopeId"], max: 2048)
                guard ConfigurationText.isDirectoryScope(directory) else { throw TransferError.invalid }
                scope = .entraDirectory(roleDefinitionId: try guid(e["roleDefinitionId"]), directoryScopeId: directory)
            case "azureResource":
                let e = try object(s, required: ["kind", "scope", "roleDefinitionId"])
                let path = try text(e["scope"], max: 2048)
                guard ConfigurationText.isAzureScope(path) else { throw TransferError.invalid }
                scope = .azureResource(scope: path, roleDefinitionId: try guid(e["roleDefinitionId"]))
            case "group":
                let e = try object(s, required: ["kind", "groupId", "accessId"])
                guard case .string(let access)? = e["accessId"], let accessId = GroupAccess(rawValue: access) else { throw TransferError.invalid }
                scope = .group(groupId: try guid(e["groupId"]), accessId: accessId)
            case "appRole":
                let e = try object(s, required: ["kind", "servicePrincipalId", "appRoleId"])
                scope = .appRole(servicePrincipalId: try guid(e["servicePrincipalId"]), appRoleId: try guid(e["appRoleId"]))
            default: throw TransferError.invalid
            }
            return ConfigurationRoleRef(account: try text(r["account"], max: 256), tenantId: try guid(r["tenantId"]), scope: scope)
        }
    }

    /// Every reference resolves inside the file, and nothing that must be unique repeats.
    func checkReferences() throws {
        guard manualRoles.count + profiles.reduce(0, { $0 + $1.entries.count }) <= Self.maxRoleReferences else { throw TransferError.invalid }
        let accountIds = accounts.map(\.homeAccountId)
        guard Set(accountIds).count == accountIds.count else { throw TransferError.invalid }
        let pairs = tenants.map { TenantKey(identityId: $0.account, tenantId: $0.tenantId) }
        guard Set(pairs).count == pairs.count else { throw TransferError.invalid }
        guard tenants.allSatisfy({ accountIds.contains($0.account) }) else { throw TransferError.brokenReference }
        let known = Set(pairs)
        func resolves(_ ref: ConfigurationRoleRef) -> Bool { known.contains(TenantKey(identityId: ref.account, tenantId: ref.tenantId)) }
        guard manualRoles.allSatisfy({ resolves($0.key) }), profiles.allSatisfy({ $0.entries.allSatisfy(resolves) })
        else { throw TransferError.brokenReference }
        guard Set(manualRoles.map(\.key)).count == manualRoles.count else { throw TransferError.invalid }
        guard Set(profiles.map(\.id)).count == profiles.count,
              Set(profiles.map { ConfigurationText.profileNameKey($0.name) }).count == profiles.count,
              profiles.allSatisfy({ Set($0.entries).count == $0.entries.count }) else { throw TransferError.invalid }
    }
}

// MARK: Writing

extension ConfigurationFile {
    /// The file's bytes: the contract's field order, two-space indent, trailing LF.
    public func encoded() -> Data { json.serialized() }

    var json: JSONValue {
        func ref(_ r: ConfigurationRoleRef) -> JSONValue {
            let scope: [(String, JSONValue)] = switch r.scope {
            case .entraDirectory(let def, let dir):
                [("kind", .string("entraDirectory")), ("roleDefinitionId", .string(def)), ("directoryScopeId", .string(dir))]
            case .azureResource(let path, let def):
                [("kind", .string("azureResource")), ("scope", .string(path)), ("roleDefinitionId", .string(def))]
            case .group(let gid, let access):
                [("kind", .string("group")), ("groupId", .string(gid)), ("accessId", .string(access.rawValue))]
            case .appRole(let sp, let role):
                [("kind", .string("appRole")), ("servicePrincipalId", .string(sp)), ("appRoleId", .string(role))]
            }
            return .object([("account", .string(r.account)), ("tenantId", .string(r.tenantId)), ("scope", .object(scope))])
        }
        func method(_ m: Method) -> JSONValue {
            switch m {
            case .ownApp: .object([("kind", .string("ownApp"))])
            case .azureCLI: .object([("kind", .string("azureCLI"))])
            case .azurePowerShell: .object([("kind", .string("azurePowerShell"))])
            case .pinnedApp(let id): .object([("kind", .string("pinnedApp")), ("clientId", .string(id))])
            case .custom(let id): .object([("kind", .string("custom")), ("clientId", .string(id))])
            }
        }
        return .object([
            ("format", .string(Self.format)),
            ("version", .number("1")),
            ("exportedAt", .string(ConfigurationText.stamp(exportedAt))),
            ("platform", .string(platform.rawValue)),
            ("accounts", .array(accounts.map { a in
                .object([("homeAccountId", .string(a.homeAccountId)), ("homeTenantId", .string(a.homeTenantId)),
                         ("upn", .string(a.upn)), ("method", method(a.method))])
            })),
            ("tenants", .array(tenants.map { t in
                .object([("account", .string(t.account)), ("tenantId", .string(t.tenantId)),
                         ("displayName", .string(t.displayName)), ("discoveryMode", .string(t.discoveryMode.rawValue))])
            })),
            ("manualRoles", .array(manualRoles.map { m in .object([("key", ref(m.key)), ("displayName", .string(m.displayName))]) })),
            ("profiles", .array(profiles.map { p in
                .object([("id", .string(p.id)), ("name", .string(p.name)), ("pinned", .bool(p.pinned)),
                         ("entries", .array(p.entries.map(ref)))])
            })),
            ("preferences", .object([
                ("hideNotificationDetails", preferences.hideNotificationDetails.map(JSONValue.bool) ?? .null),
                ("personalClientId", preferences.personalClientId.map(JSONValue.string) ?? .null),
            ])),
        ])
    }
}

// MARK: Text rules

/// The contract's string rules, shared by reading and by the export builder (which must never
/// write a file it would itself refuse).
public enum ConfigurationText {
    /// 1...`max` Unicode scalars, none of them a control character.
    public static func isValid(_ s: String, max: Int) -> Bool {
        let scalars = s.unicodeScalars
        return !scalars.isEmpty && scalars.count <= max && !scalars.contains { $0.value < 0x20 || $0.value == 0x7F }
    }

    /// The schema's GUID: lower-case hex in 8-4-4-4-12 groups.
    public static func isGUID(_ s: String) -> Bool {
        let bytes = Array(s.utf8)
        guard bytes.count == 36 else { return false }
        for (i, b) in bytes.enumerated() {
            if [8, 13, 18, 23].contains(i) { guard b == UInt8(ascii: "-") else { return false } }
            else { guard (0x30...0x39).contains(b) || (0x61...0x66).contains(b) else { return false } }
        }
        return true
    }

    /// A full ARM scope: a path under /subscriptions/<GUID> or /providers (management groups),
    /// spelled as given. No URL, traversal, empty segment, query, backslash or surrounding space.
    public static func isAzureScope(_ s: String) -> Bool {
        guard s.hasPrefix("/"), !s.hasSuffix("/"), s.trimmingCharacters(in: .whitespaces) == s,
              !s.contains("://"), !s.contains("\\"), !s.contains("?"), !s.contains("#"), !s.contains("%") else { return false }
        let segments = s.dropFirst().split(separator: "/", omittingEmptySubsequences: false)
        guard !segments.contains(where: { $0.isEmpty || $0 == "." || $0 == ".." }) else { return false }
        switch segments.first?.lowercased() {
        case "subscriptions": return segments.count >= 2 && UUID(uuidString: String(segments[1])) != nil
        case "providers": return segments.count >= 2
        default: return false
        }
    }

    /// An Entra directory scope: the root, an administrative unit, or an object id.
    public static func isDirectoryScope(_ s: String) -> Bool {
        if s == "/" { return true }
        let parts = s.split(separator: "/", omittingEmptySubsequences: false)
        if parts.count == 2, parts[0].isEmpty { return UUID(uuidString: String(parts[1])) != nil }
        return parts.count == 3 && parts[0].isEmpty && parts[1] == "administrativeUnits" && UUID(uuidString: String(parts[2])) != nil
    }

    /// How two personal profile names are compared: trimmed, canonical, case-insensitive.
    public static func profileNameKey(_ name: String) -> String {
        name.trimmingCharacters(in: .whitespacesAndNewlines).precomposedStringWithCanonicalMapping.lowercased()
    }

    /// RFC 3339, UTC only, with or without fractional seconds.
    static func date(_ s: String) -> Date? {
        guard s.hasSuffix("Z") else { return nil }
        let whole = ISO8601DateFormatter()
        whole.formatOptions = [.withInternetDateTime]
        if let date = whole.date(from: s) { return date }
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return fractional.date(from: s)
    }

    static func stamp(_ date: Date) -> String {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime]
        return f.string(from: date)
    }
}
