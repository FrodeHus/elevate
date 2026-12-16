import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// Background refreshes (timer, wake, launch, panel open) never open a browser or an auth sheet.
/// A tenant whose silent token acquisition fails is flagged instead, and only a user-initiated
/// refresh may prompt for it.
@MainActor
struct AppModelSilentRefreshTests {
    private static func stateWithTenant(accessPackages: Bool = false) -> AppState {
        var state = AppState()
        state.identities = [Sample.identity()]
        var tenant = Sample.tenant()
        tenant.accessPackagesAvailable = accessPackages
        state.tenants = [tenant]
        return state
    }

    @Test func appRolesAreReadUnlessTheTenantRefusedTheGroupPermissions() async {
        for refused in [false, true] {
            var state = Self.stateWithTenant()
            if refused { state.tenants[0].groupsUnavailableReason = "no consent" }
            let http = StubHTTPClient()
            let model = await makeModel(state: state, http: http, online: true)
            await model.refreshAll()
            let asked = await !http.requests(matching: "privilegedAccess/appRole").isEmpty
            #expect(asked == !refused)
            cleanup(model)
        }
    }

    @Test func onlyTheRefreshButtonAsksARefusedTenantForGroupsAgain() async {
        for userInitiated in [false, true] {
            var state = Self.stateWithTenant()
            state.tenants[0].groupsUnavailableReason = "no consent"
            let http = StubHTTPClient()
            let model = await makeModel(state: state, http: http, online: true)
            await model.refreshAll(userInitiated: userInitiated)
            let asked = await !http.requests(matching: "privilegedAccess/group").isEmpty
            #expect(asked == userInitiated)
            cleanup(model)
        }
    }

    @Test func refreshOnATenantViewReadsOnlyThatTenant() async {
        var state = Self.stateWithTenant()
        let other = Sample.tenant(tenantId: "other-tenant", name: "Fabrikam")
        state.tenants.append(other)
        let model = await makeModel(state: state)
        let before = model.lastRefresh
        await model.refreshAll(userInitiated: true, only: other.id)
        #expect(model.roles[other.id] != nil)
        #expect(model.roles[Sample.tenantKey] == nil)
        // The timer still owes the other tenants their refresh.
        #expect(model.lastRefresh == before)
        cleanup(model)
    }

    @Test func theGroupsOffNoteBlamesConsentOnlyWhenGraphDid() {
        let consent = AppModel.groupsOffReason(.consentRequired, ownApp: true)
        #expect(consent.contains("until an admin consents"))
        #expect(AppModel.groupsOffReason(.forbidden("Licence missing."), ownApp: true) == "PIM for Groups is off in this tenant: Licence missing.")
        // A first-party sign-in keeps the note it had.
        #expect(AppModel.groupsOffReason(.forbidden("x"), ownApp: false) == consent)
    }

    @Test func aRefreshThatNeverAnswersEndsWithAnErrorInsteadOfSpinning() async {
        let http = StubHTTPClient()
        await http.hang("GET", "https://")
        // Offline at launch: bootstrap must not refresh against the default deadline first.
        let model = await makeModel(state: Self.stateWithTenant(), http: http)
        model.refreshDeadline = .milliseconds(100)
        await model.refresh(Sample.tenantKey, interactive: false)
        #expect(model.busy.isEmpty)
        #expect(model.tenantErrors[Sample.tenantKey]?.contains("timed out") == true)
        cleanup(model)
    }

    @Test func aSlowRefreshThatKeepsReadingIsNotTimedOut() async {
        let http = StubHTTPClient()
        await http.slow("GET", "https://", delay: .milliseconds(20), body: Data(#"{"value":[]}"#.utf8))
        let model = await makeModel(state: Self.stateWithTenant(), http: http)
        model.refreshDeadline = .milliseconds(200)
        let started = ContinuousClock.now
        await model.refresh(Sample.tenantKey, interactive: false)
        // Longer than the deadline in all, yet never a whole deadline without something read.
        #expect(ContinuousClock.now - started > model.refreshDeadline)
        #expect(model.tenantErrors[Sample.tenantKey]?.contains("timed out") != true)
        #expect(model.roles[Sample.tenantKey] != nil)
        cleanup(model)
    }

    @Test func backgroundRefreshNeverPromptsWhenSilentAcquisitionFails() async {
        let tokens = FakeTokenProvider()
        await tokens.setSilentError(.interactionRequired)
        let model = await makeModel(state: Self.stateWithTenant(), online: true, tokens: tokens)
        await model.refreshAll()
        #expect(await tokens.interactiveCalls.isEmpty)
        #expect(await !tokens.silentCalls.isEmpty)
        #expect(model.tenantsAwaitingSignIn.contains(Sample.tenantKey))
        // Not a failure the user can do anything about from the error glyph; it is a pending sign-in.
        #expect(model.tenantErrors.isEmpty)
        cleanup(model)
    }

    @Test func backgroundRefreshTreatsAClaimsChallengeAsAPendingSignIn() async {
        let tokens = FakeTokenProvider()
        await tokens.setSilentError(.claimsChallenge("{\"access_token\":{}}"))
        let model = await makeModel(state: Self.stateWithTenant(), online: true, tokens: tokens)
        await model.refreshAll()
        #expect(await tokens.interactiveCalls.isEmpty)
        #expect(model.tenantsAwaitingSignIn.contains(Sample.tenantKey))
        #expect(model.tenantErrors.isEmpty)
        cleanup(model)
    }

    @Test func userRefreshPromptsAndClearsThePendingSignIn() async {
        let tokens = FakeTokenProvider()
        await tokens.setSilentError(.interactionRequired)
        let model = await makeModel(state: Self.stateWithTenant(), online: true, tokens: tokens)
        await model.refreshAll()
        #expect(model.tenantsAwaitingSignIn.contains(Sample.tenantKey))
        await model.refreshAll(userInitiated: true)
        #expect(await !tokens.interactiveCalls.isEmpty)
        #expect(!model.tenantsAwaitingSignIn.contains(Sample.tenantKey))
        cleanup(model)
    }

    @Test func backgroundRefreshThatSucceedsClearsThePendingSignIn() async {
        let tokens = FakeTokenProvider()
        await tokens.setSilentError(.interactionRequired)
        let model = await makeModel(state: Self.stateWithTenant(), online: true, tokens: tokens)
        await model.refreshAll()
        #expect(model.tenantsAwaitingSignIn.contains(Sample.tenantKey))
        // The session recovered on its own (e.g. the refresh token became usable again).
        await tokens.setSilentError(nil)
        await model.refreshAll()
        #expect(await tokens.interactiveCalls.isEmpty)
        #expect(!model.tenantsAwaitingSignIn.contains(Sample.tenantKey))
        cleanup(model)
    }

    @Test func backgroundAccessPackagePollNeverPrompts() async {
        let tokens = FakeTokenProvider()
        await tokens.setSilentError(.interactionRequired)
        let model = await makeModel(state: Self.stateWithTenant(accessPackages: true), online: true, tokens: tokens)
        await model.pollAccessPackagesIfDue(force: true)
        #expect(await tokens.interactiveCalls.isEmpty)
        #expect(await !tokens.silentCalls.isEmpty)
        cleanup(model)
    }

    @Test func openingAccessPackagesMayPrompt() async {
        let tokens = FakeTokenProvider()
        await tokens.setSilentError(.interactionRequired)
        let model = await makeModel(state: Self.stateWithTenant(accessPackages: true), online: true, tokens: tokens)
        await model.pollAccessPackages(Sample.tenantKey)
        #expect(await !tokens.interactiveCalls.isEmpty)
        cleanup(model)
    }
}
