import Testing
import Foundation
@testable import ElevateCore

/// The shared v1 contract: both apps read these exact files.
private let contract = URL(fileURLWithPath: #filePath)
    .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    .appendingPathComponent("shared/configuration-v1")

private func fixture(_ name: String) throws -> Data { try Data(contentsOf: contract.appendingPathComponent(name)) }

private let samplePassword = "Demo only – blå fjord"
private let sampleAccount = "8de719f0-415c-5906-8322-6c1a7abaf847.c9be0051-eae4-587f-9396-77467d8fac5e"
private let sampleTenant = "c9be0051-eae4-587f-9396-77467d8fac5e"
private let contributor = "b24988ac-6180-42a0-ab88-20f7382dd24c"
private let sub1 = "725ae7d5-bd42-5d86-a5e6-f3aabe3fe00d"
private let sub2 = "e66971d1-1290-5c27-9a7e-72929dd0360c"

@Suite struct ConfigurationTransferTests {
    // MARK: Fixtures

    @Test func sampleJsonPlansAsTheContractSays() throws {
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        let plan = ConfigurationTransfer.plan(file, into: .init(state: AppState()))
        #expect(plan.accounts.count == 1 && plan.accounts[0].outcome == .review)
        #expect(plan.accounts[0].registration?.clientId == "ba65140f-39b7-4dce-8c6d-e57cd32bac13")
        #expect(plan.accounts[0].registration?.method == .custom(clientId: "ba65140f-39b7-4dce-8c6d-e57cd32bac13"))
        #expect(plan.tenants.map(\.outcome) == [.new])
        #expect(plan.manualRoles.map(\.outcome) == [.new, .new])
        #expect(plan.manualRoles.map(\.file.displayName) == ["Contributor", "Contributor"])
        #expect(Set(plan.manualRoles.map(\.file.key.scope)).count == 2)
        let personal = file.profiles.filter { !$0.isFavorite }, favorites = file.profiles.filter(\.isFavorite)
        #expect(personal.count == 1 && favorites.count == 1)
        #expect(personal[0].entries.count == 5)
        #expect(Set(personal[0].entries.map(\.scope.kind)) == Set(RoleScopeKind.allCases))

        let (state, result) = ConfigurationTransfer.apply(plan, decisions: .init(), to: AppState())
        #expect(state.identities.count == 1)
        #expect(state.identities[0].state == .setupRequired)   // Choose a method later is the default
        #expect(result.accountsAdded == 1 && result.tenantsAdded == 1 && result.manualRolesAdded == 2)
        #expect(result.profilesAdded == 1 && result.favoritesAdded == 1 && result.unresolved == 1)
        // Azure definitions are keyed as the provider keys them; the full scope string is kept.
        #expect(state.manualRoles[0].scope == .azureResource(
            scope: "/subscriptions/\(sub1)",
            roleDefinitionId: "/subscriptions/\(sub1)/providers/Microsoft.Authorization/roleDefinitions/\(contributor)"))
    }

    @Test func keepingTheCustomClientIdStoresItDisconnected() throws {
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        let plan = ConfigurationTransfer.plan(file, into: .init(state: AppState()))
        var decisions = ConfigurationTransfer.Decisions()
        decisions.registrations[sampleAccount] = .keep
        let (state, _) = ConfigurationTransfer.apply(plan, decisions: decisions, to: AppState())
        #expect(state.identities[0].signInMethod == .custom(clientId: "ba65140f-39b7-4dce-8c6d-e57cd32bac13"))
        #expect(state.identities[0].state == .disconnected)
    }

    @Test func sampleJsonReEncodesByteForByte() throws {
        let data = try fixture("sample.json")
        #expect(try ConfigurationFile.decode(data).encoded() == data)
    }

    @Test func sampleElevateDecryptsToTheExactSampleBytes() throws {
        let envelope = try fixture("sample.elevate"), plain = try fixture("sample.json")
        let nfc = samplePassword.precomposedStringWithCanonicalMapping
        let nfd = samplePassword.decomposedStringWithCanonicalMapping
        #expect(Array(nfc.utf8) != Array(nfd.utf8))
        #expect(try ConfigurationEnvelope.open(envelope, password: nfc) == plain)
        #expect(try ConfigurationEnvelope.open(envelope, password: nfd) == plain)
        guard case .encrypted = try ConfigurationFile.open(envelope) else { Issue.record("not classified as encrypted"); return }
        #expect(try ConfigurationFile.unlock(envelope, password: nfd) == ConfigurationFile.decode(plain))
    }

    @Test func fixedSaltAndNonceReproduceTheVector() throws {
        let salt = Data(0..<16), nonce = Data(16..<28)
        let sealed = try ConfigurationEnvelope.seal(fixture("sample.json"), password: samplePassword, salt: salt, nonce: nonce)
        #expect(sealed == (try fixture("sample.elevate")))
    }

    @Test func wrongPasswordAndTamperingFailAlike() throws {
        let envelope = try fixture("sample.elevate")
        #expect(throws: TransferError.cannotUnlock) { try ConfigurationEnvelope.open(envelope, password: "Demo only - blå fjord") }
        #expect(throws: TransferError.cannotUnlock) { try ConfigurationEnvelope.open(envelope, password: samplePassword + " ") }
        for field in ["tag", "nonce", "ciphertext"] {
            var root = try JSONValue.parse(envelope)
            guard case .object(var members) = root, let i = members.firstIndex(where: { $0.0 == field }),
                  case .string(let text) = members[i].1, var bytes = Data(base64Encoded: text) else { Issue.record("\(field)"); continue }
            bytes[0] ^= 0x01
            members[i].1 = .string(bytes.base64EncodedString())
            root = .object(members)
            #expect(throws: TransferError.cannotUnlock) { try ConfigurationEnvelope.open(root.serialized(), password: samplePassword) }
        }
    }

    @Test func rejectFixturesFailBeforeAnyPlan() throws {
        #expect(throws: TransferError.invalid) { try ConfigurationFile.decode(fixture("reject-token.json")) }
        #expect(throws: TransferError.invalid) { try ConfigurationFile.decode(fixture("reject-history.json")) }
        #expect(throws: TransferError.brokenReference) { try ConfigurationFile.decode(fixture("reject-broken-reference.json")) }
    }

    // MARK: Invalid input

    private func sampleText() throws -> String { String(decoding: try fixture("sample.json"), as: UTF8.self) }

    private func rejects(_ text: String, _ error: TransferError, sourceLocation: SourceLocation = #_sourceLocation) {
        #expect(throws: error, sourceLocation: sourceLocation) { try ConfigurationFile.decode(Data(text.utf8)) }
    }

    @Test func invalidInputIsRejected() throws {
        let sample = try sampleText()
        rejects(sample.replacingOccurrences(of: "\"version\": 1", with: "\"version\": 2"), .unsupportedVersion)
        rejects(sample.replacingOccurrences(of: "\"platform\": \"Windows\",", with: "\"platform\": \"Windows\",\n  \"platform\": \"macOS\","), .malformed)
        rejects(sample.replacingOccurrences(of: "\"discoveryMode\": \"manualRoles\"", with: "\"discoveryMode\": \"manualRoles\", \"extra\": 1"), .invalid)
        rejects(sample.replacingOccurrences(of: "\"scope\": \"/subscriptions/\(sub2)\"", with: "\"scope\": \"https://management.azure.com/subscriptions/\(sub2)\""), .invalid)
        rejects(sample.replacingOccurrences(of: "\"scope\": \"/subscriptions/\(sub2)\"", with: "\"scope\": \"/subscriptions/\(sub2)/../x\""), .invalid)
        rejects(sample.replacingOccurrences(of: "\"kind\": \"custom\"", with: "\"kind\": \"deviceCode\""), .invalid)
        rejects(sample.replacingOccurrences(of: "\"exportedAt\": \"2026-12-16T09:00:00Z\"", with: "\"exportedAt\": \"yesterday\""), .invalid)
        rejects(sample.replacingOccurrences(of: "\"tenantId\": \"c9be0051", with: "\"tenantId\": \"C9BE0051"), .invalid)
        rejects(sample.replacingOccurrences(of: "\"Contoso\"", with: "\"Con\\u0007toso\""), .invalid)
        rejects("\u{FEFF}" + sample, .malformed)
        rejects(String(repeating: "[", count: 30) + String(repeating: "]", count: 30), .malformed)
        rejects("{\"format\": \"something.else\", \"version\": 1}", .notConfiguration)
        #expect(throws: TransferError.tooLarge) { try ConfigurationFile.decode(Data(count: ConfigurationFile.maxPlaintextBytes + 1)) }
        #expect(throws: TransferError.tooLarge) { try ConfigurationFile.open(Data(count: ConfigurationFile.maxFileBytes + 1)) }
        #expect(throws: TransferError.malformed) { try ConfigurationFile.decode(Data([0x7B, 0xFF, 0x7D])) }
    }

    @Test func invalidEnvelopesAreRejectedBeforeDerivingAKey() throws {
        let envelope = String(decoding: try fixture("sample.elevate"), as: UTF8.self)
        for (from, to) in [("\"tag\": \"+viSiWjoIN+dhD1XiFEbLQ==\"", "\"tag\": \"+viSiWjoIN+dhD1XiFEbLQ\""),    // not canonical
                           ("\"nonce\": \"EBESExQVFhcYGRob\"", "\"nonce\": \"EBESExQVFhcY\""),              // wrong length
                           ("\"salt\": \"AAECAwQFBgcICQoLDA0ODw==\"", "\"salt\": \"!!!\""),                // not Base64
                           ("\"version\": 1,", "\"version\": 1, \"iterations\": 1,")] {                   // attacker cost factor
            #expect(throws: TransferError.invalid) { try ConfigurationEnvelope.open(Data(envelope.replacingOccurrences(of: from, with: to).utf8), password: samplePassword) }
        }
        #expect(throws: TransferError.unsupportedVersion) {
            try ConfigurationEnvelope.open(Data(envelope.replacingOccurrences(of: "\"version\": 1", with: "\"version\": 2").utf8), password: samplePassword)
        }
    }

    // MARK: Export

    /// Fictional state seeded with values that must never leave the device.
    static func seededState() -> AppState {
        var state = AppState()
        let a = "11111111-2222-3333-4444-555555555555.aaaaaaaa-0000-4000-8000-000000000001"
        let home = "aaaaaaaa-0000-4000-8000-000000000001", guest = "bbbbbbbb-0000-4000-8000-000000000002"
        state.identities = [Identity(id: a, upn: "alex@contoso.example", displayName: "Alex", homeTenantId: home, signInMethod: .ownApp),
                            Identity(id: "b.\(guest)", upn: "ops@fabrikam.example", displayName: "Ops", homeTenantId: guest,
                                     signInMethod: .pinned("CCCCCCCC-0000-4000-8000-000000000003"))]
        state.tenants = [TenantContext(identityId: a, tenantId: home, displayName: "Contoso", source: .home,
                                       principalObjectId: "SENTINEL-PRINCIPAL", lastDiscoveryError: "SENTINEL-ERROR"),
                         TenantContext(identityId: a, tenantId: guest, displayName: "Fabrikam", source: .discovered, discoveryMode: .manualRoles),
                         TenantContext(identityId: "b.\(guest)", tenantId: guest, displayName: "Fabrikam", source: .home)]
        let azure = RoleKey(identityId: a, tenantId: home, scope: .azureResource(
            scope: "/subscriptions/\(sub1)/resourceGroups/rg-ops/providers/Microsoft.Web/sites/app1",
            roleDefinitionId: "/subscriptions/\(sub1)/providers/Microsoft.Authorization/roleDefinitions/\(contributor)"))
        let entra = RoleKey(identityId: a, tenantId: home, scope: .entraDirectory(roleDefinitionId: "62e90394-69f5-4237-9190-012177145e10",
                                                                                  directoryScopeId: "/administrativeUnits/dddddddd-0000-4000-8000-000000000004"))
        let group = RoleKey(identityId: a, tenantId: guest, scope: .group(groupId: "eeeeeeee-0000-4000-8000-000000000005", accessId: .owner))
        state.manualRoles = [ManualRole(tenantKey: group.tenantKey, scope: group.scope, displayName: "Break glass"),
                             // Saved by name: the format cannot carry it.
                             ManualRole(tenantKey: group.tenantKey, scope: .azureResource(scope: "/subscriptions/\(sub2)", roleDefinitionId: "Reader"),
                                        displayName: "Reader")]
        state.profiles = [ActivationProfile(name: "Ops", entries: [.init(roleKey: azure, lastDuration: .seconds(4321)), .init(roleKey: entra)],
                                            lastJustification: "SENTINEL-JUSTIFICATION"),
                          ActivationProfile(name: "Group", entries: [.init(roleKey: group)], pinned: true),
                          ActivationProfile(name: "Published", entries: [.init(roleKey: entra)], source: .managed)]
        state.remember(roleKey: azure, justification: "SENTINEL-MEMORY", duration: .seconds(7777))
        state.roleUsage = RoleUsageLog()
        return state
    }

    @Test func exportCarriesOnlyTheAllowlist() throws {
        let state = Self.seededState()
        let (file, summary) = ConfigurationTransfer.export(state: state, hideNotificationDetails: true, personalClientId: nil,
                                                           now: Date(timeIntervalSince1970: 1_800_000_000))
        let data = file.encoded()
        let text = String(decoding: data, as: UTF8.self)
        for sentinel in ["SENTINEL", "4321", "7777", "Published", "principal", "lastDuration", "justification", "Reader"] {
            #expect(!text.contains(sentinel), "export contains \(sentinel)")
        }
        #expect(summary.accounts == 2 && summary.trackedTenants == 3 && summary.personalProfiles == 1 && summary.favorites == 1)
        #expect(summary.manualRoles == 1 && summary.skippedManualRoles == 1 && summary.skippedProfiles == 0)
        #expect(file.accounts[1].method == .pinnedApp(clientId: "cccccccc-0000-4000-8000-000000000003"))
        // The writer never produces a file the reader refuses, and the full resource path survives.
        let read = try ConfigurationFile.decode(data)
        #expect(read == file)
        #expect(read.profiles[0].entries[0].scope == .azureResource(
            scope: "/subscriptions/\(sub1)/resourceGroups/rg-ops/providers/Microsoft.Web/sites/app1", roleDefinitionId: contributor))
        // And encrypted, the same plaintext comes back.
        let sealed = try ConfigurationEnvelope.seal(data, password: samplePassword)
        #expect(!String(decoding: sealed, as: UTF8.self).contains("contoso"))
        #expect(try ConfigurationEnvelope.open(sealed, password: samplePassword) == data)
    }

    @Test func twoEncryptedWritesDiffer() throws {
        let data = try fixture("sample.json")
        let a = try JSONValue.parse(ConfigurationEnvelope.seal(data, password: samplePassword))
        let b = try JSONValue.parse(ConfigurationEnvelope.seal(data, password: samplePassword))
        guard case .object(let x) = a, case .object(let y) = b else { Issue.record("not objects"); return }
        for field in ["salt", "nonce", "ciphertext"] {
            #expect(x.first { $0.0 == field }!.1 != y.first { $0.0 == field }!.1)
        }
    }

    /// Writes one plaintext and one encrypted export of fictional data, for the Windows tests to
    /// read. `ELEVATE_XPLAT_DIR` picks the folder; otherwise a temp folder.
    @Test func nativeRoundTripThroughBothFileTypes() throws {
        let state = Self.seededState()
        let (file, _) = ConfigurationTransfer.export(state: state, hideNotificationDetails: false, personalClientId: "F0F0F0F0-0000-4000-8000-000000000006",
                                                     now: Date(timeIntervalSince1970: 1_800_000_000))
        let dir = ProcessInfo.processInfo.environment["ELEVATE_XPLAT_DIR"].map { URL(fileURLWithPath: $0) }
            ?? FileManager.default.temporaryDirectory.appendingPathComponent("elevate-xplat-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let plain = dir.appendingPathComponent("mac-export.json"), sealed = dir.appendingPathComponent("mac-export.elevate")
        try ExportWriter.write(file.encoded(), to: plain, forbidden: [])
        try ExportWriter.write(ConfigurationEnvelope.seal(file.encoded(), password: samplePassword), to: sealed, forbidden: [])
        guard case .plain(let fromPlain) = try ConfigurationFile.open(ExportWriter.read(plain)) else { Issue.record("plain"); return }
        let fromSealed = try ConfigurationFile.unlock(ExportWriter.read(sealed), password: samplePassword)
        #expect(fromPlain == file && fromSealed == file)
        #expect(fromPlain.platform == .macOS && fromPlain.preferences.personalClientId == "f0f0f0f0-0000-4000-8000-000000000006")

        // Into an empty device and back out: the same allowed values and exact scopes.
        var decisions = ConfigurationTransfer.Decisions()
        for item in ConfigurationTransfer.plan(fromPlain, into: .init(state: AppState())).registrations { decisions.registrations[item.file.homeAccountId] = .keep }
        let plan = ConfigurationTransfer.plan(fromPlain, into: .init(state: AppState()))
        let (imported, _) = ConfigurationTransfer.apply(plan, decisions: decisions, to: AppState())
        let (again, _) = ConfigurationTransfer.export(state: imported, hideNotificationDetails: false, personalClientId: "f0f0f0f0-0000-4000-8000-000000000006",
                                                      now: file.exportedAt)
        #expect(again.tenants == file.tenants && again.manualRoles == file.manualRoles && again.profiles == file.profiles)
        #expect(again.accounts.map(\.homeAccountId) == file.accounts.map(\.homeAccountId))
    }

    @Test func exportWriterRefusesAppStorageAndWritesUserOnly() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("elevate-export-\(UUID().uuidString)")
        let storage = dir.appendingPathComponent("Elevate")
        try FileManager.default.createDirectory(at: storage, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        #expect(throws: ExportWriter.Failure.insideAppStorage) { try ExportWriter.write(Data("x".utf8), to: storage.appendingPathComponent("a.json"), forbidden: [storage]) }
        let target = dir.appendingPathComponent("a.json")
        try Data("old".utf8).write(to: target)
        try ExportWriter.write(Data("new".utf8), to: target, forbidden: [storage])
        #expect(try Data(contentsOf: target) == Data("new".utf8))
        let mode = try FileManager.default.attributesOfItem(atPath: target.path)[.posixPermissions] as? Int
        #expect(mode == 0o600)
        #expect(ExportWriter.suggestedName(encrypted: true, now: Date(timeIntervalSince1970: 1_797_400_000), calendar: Calendar(identifier: .gregorian))
                .hasPrefix("Elevate-Configuration-2026-12-"))
    }

    // MARK: Merge

    private func sampleState() throws -> AppState {
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        var decisions = ConfigurationTransfer.Decisions()
        decisions.registrations[sampleAccount] = .keep
        return ConfigurationTransfer.apply(ConfigurationTransfer.plan(file, into: .init(state: AppState())), decisions: decisions, to: AppState()).state
    }

    @Test func reimportIsIdempotent() throws {
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        let state = try sampleState()
        let plan = ConfigurationTransfer.plan(file, into: .init(state: state))
        #expect(!plan.hasChanges)
        #expect(ConfigurationTransfer.apply(plan, decisions: .init(), to: state).state == state)
    }

    @Test func conflictsOfferKeepSaveAsAndReplace() throws {
        var state = try sampleState()
        // Same name, another subscription.
        let i = state.profiles.firstIndex { $0.name == "Production" }!
        state.profiles[i].id = UUID()
        state.profiles[i].entries = [.init(roleKey: RoleKey(identityId: sampleAccount, tenantId: sampleTenant, scope: .azureResource(
            scope: "/subscriptions/\(sub2)", roleDefinitionId: "/subscriptions/\(sub2)/providers/Microsoft.Authorization/roleDefinitions/\(contributor)")))]
        state.profiles[i].lastJustification = "old"
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        let plan = ConfigurationTransfer.plan(file, into: .init(state: state))
        let item = try #require(plan.profiles.first { $0.file.name == "Production" })
        #expect(item.outcome == .review && item.conflict?.canReplace == true)
        #expect(item.conflict?.why == "Same name, different Azure scope.")
        #expect(item.conflict?.suggestedName == "Production (imported)")

        var decisions = ConfigurationTransfer.Decisions()
        let kept = ConfigurationTransfer.apply(plan, decisions: decisions, to: state)
        #expect(kept.state == state && kept.result.kept > 0)

        decisions.profiles[item.file.id] = .saveAs("Production (imported)")
        let renamed = ConfigurationTransfer.apply(plan, decisions: decisions, to: state)
        #expect(renamed.result.renamed == 1)
        let copy = try #require(renamed.state.profiles.first { $0.name == "Production (imported)" })
        #expect(copy.id != state.profiles[i].id && copy.id.uuidString.lowercased() != item.file.id)
        // A repeat import recognises the copy instead of adding another.
        #expect(ConfigurationTransfer.plan(file, into: .init(state: renamed.state)).profiles.first { $0.file.name == "Production" }?.outcome == .same)

        decisions.profiles[item.file.id] = .replace
        let replaced = ConfigurationTransfer.apply(plan, decisions: decisions, to: state)
        let target = try #require(replaced.state.profiles.first { $0.id == state.profiles[i].id })
        #expect(replaced.result.replaced == 1 && target.lastJustification == nil && target.pinned == state.profiles[i].pinned)
        #expect(target.entries.map(\.roleKey) == item.entries)
        #expect(replaced.state.profiles.count == state.profiles.count)
    }

    @Test func idAndNameOnDifferentProfilesAllowOnlyKeepOrSaveAs() throws {
        var state = try sampleState()
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        let incident = state.profiles.firstIndex { $0.name == "Incident response" }!
        state.profiles[incident].name = "Renamed"
        state.profiles.append(ActivationProfile(name: "Incident response", entries: [state.profiles[incident].entries[0]]))
        let plan = ConfigurationTransfer.plan(file, into: .init(state: state))
        #expect(plan.profiles.first { $0.file.name == "Incident response" }?.conflict?.canReplace == false)
    }

    @Test func publishedNamesAreReservedAndPinsNeverOverflow() throws {
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        var state = AppState()
        let key = RoleKey(identityId: "x", tenantId: "t", scope: .group(groupId: "g", accessId: .member))
        state.profiles = (1...4).map { ActivationProfile(name: "Pin \($0)", entries: [.init(roleKey: key)], pinned: true) }
        let published = ActivationProfile(name: "incident RESPONSE", entries: [.init(roleKey: key)], source: .managed)
        let plan = ConfigurationTransfer.plan(file, into: .init(state: state, managedProfiles: [published]))
        let item = try #require(plan.profiles.first { $0.file.name == "Incident response" })
        #expect(item.conflict?.canReplace == false && item.outcome == .review)
        #expect(plan.pinCapacity == 0 && plan.pinOverflow(.init()))
        var decisions = ConfigurationTransfer.Decisions()
        decisions.profiles[item.file.id] = .replace     // refused for a published profile: kept instead
        let (next, _) = ConfigurationTransfer.apply(plan, decisions: decisions, to: state)
        #expect(next.profiles.filter(\.pinned).count == 4)
        #expect(next.profiles.first { $0.name == "Production" }?.pinned == false)
    }

    @Test func policyBlocksTenantsWholeProfilesAndRegistrations() throws {
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        let plan = ConfigurationTransfer.plan(file, into: .init(state: AppState(), allowedMethods: [.ownApp], allowedTenantIds: ["00000000-0000-4000-8000-000000000000"]))
        #expect(plan.tenants.map(\.outcome) == [.blocked])
        #expect(plan.manualRoles.allSatisfy { $0.outcome == .blocked })
        #expect(plan.profiles.allSatisfy { $0.outcome == .blocked && $0.reason != nil })
        #expect(plan.accounts[0].registration?.keepRefusal == "Your organization doesn't allow this sign-in method.")
        var decisions = ConfigurationTransfer.Decisions()
        decisions.registrations[sampleAccount] = .keep
        let (state, result) = ConfigurationTransfer.apply(plan, decisions: decisions, to: AppState())
        #expect(state.identities[0].state == .setupRequired && state.tenants.isEmpty && state.profiles.isEmpty)
        #expect(result.blocked == 5)
        let managed = ConfigurationTransfer.plan(file, into: .init(state: AppState(), clientIdManaged: true))
        #expect(managed.accounts[0].registration?.keepRefusal == nil)   // custom is not the managed registration
    }

    @Test func aDifferentHomeTenantNeverClaimsTheAccount() throws {
        let file = try ConfigurationFile.decode(fixture("sample.json"))
        var state = AppState()
        state.identities = [Identity(id: sampleAccount, upn: "sam@contoso.example", displayName: "Sam", homeTenantId: "99999999-0000-4000-8000-000000000009")]
        let plan = ConfigurationTransfer.plan(file, into: .init(state: state))
        #expect(plan.accounts[0].outcome == .blocked)
        #expect(plan.tenants.allSatisfy { $0.outcome == .blocked } && plan.profiles.allSatisfy { $0.outcome == .blocked })
        // Never linked by email: the same UPN under another id is another account.
        var other = AppState()
        other.identities = [Identity(id: "someone-else", upn: "sam@contoso.example", displayName: "Sam", homeTenantId: sampleTenant)]
        #expect(ConfigurationTransfer.plan(file, into: .init(state: other)).accounts[0].outcome == .review)
    }

    @Test func personalDefaultIsAProposalNeverTheDeviceDefault() throws {
        var text = try sampleText()
        text = text.replacingOccurrences(of: "\"kind\": \"custom\",\n        \"clientId\": \"ba65140f-39b7-4dce-8c6d-e57cd32bac13\"", with: "\"kind\": \"ownApp\"")
        text = text.replacingOccurrences(of: "\"personalClientId\": null", with: "\"personalClientId\": \"ba65140f-39b7-4dce-8c6d-e57cd32bac13\"")
        let file = try ConfigurationFile.decode(Data(text.utf8))
        let plan = ConfigurationTransfer.plan(file, into: .init(state: AppState(), defaultClientId: "11111111-0000-4000-8000-000000000001"))
        #expect(plan.accounts[0].registration?.deviceDefault == "11111111-0000-4000-8000-000000000001")
        var decisions = ConfigurationTransfer.Decisions()
        decisions.registrations[sampleAccount] = .keep
        #expect(ConfigurationTransfer.apply(plan, decisions: decisions, to: AppState()).state.identities[0].signInMethod == .pinned("ba65140f-39b7-4dce-8c6d-e57cd32bac13"))
        decisions.registrations[sampleAccount] = .deviceDefault
        #expect(ConfigurationTransfer.apply(plan, decisions: decisions, to: AppState()).state.identities[0].signInMethod == .ownApp)
        // The same id as the device's default needs no review.
        #expect(ConfigurationTransfer.plan(file, into: .init(state: AppState(), defaultClientId: "BA65140F-39B7-4DCE-8C6D-E57CD32BAC13")).accounts[0].registration == nil)
    }

    @Test func privacyIsKeptUnlessTheUserOptsIn() throws {
        let file = try ConfigurationFile.decode(fixture("sample.json"))   // hides details
        let plan = ConfigurationTransfer.plan(file, into: .init(state: AppState(), hideNotificationDetails: false))
        #expect(plan.privacy?.device == false && plan.privacy?.file == true)
        #expect(!ConfigurationTransfer.apply(plan, decisions: .init(), to: AppState()).result.privacyChanged)
    }

    // MARK: State compatibility

    @Test func accountStateIsOptionalInStateJson() throws {
        let old = #"{"identities":[{"id":"a","upn":"a@x","displayName":"A","homeTenantId":"t","signInMethod":"azureCLI"}]}"#
        let state = try GraphJSON.decoder.decode(AppState.self, from: Data(old.utf8))
        #expect(state.identities[0].state == nil)
        #expect(!String(decoding: try GraphJSON.encoder.encode(state), as: UTF8.self).contains("\"state\""))
        var imported = state
        imported.identities[0].state = .setupRequired
        let data = try GraphJSON.encoder.encode(imported)
        #expect(String(decoding: data, as: UTF8.self).contains("\"state\":\"setupRequired\""))
        #expect(try GraphJSON.decoder.decode(AppState.self, from: data).identities[0].state == .setupRequired)
    }
}
