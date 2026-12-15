import Testing
@testable import ElevateCore

@Suite struct SignInCapabilitiesTests {
    @Test func noEvidenceIsUnknownNotUnavailable() {
        #expect(SignInCapabilities(granted: nil) == .unknown)
        #expect(SignInCapabilities.unknown.entraRead == .unknown)
        #expect(SignInCapabilities.unknown.accessPackages == .unknown)
        // An empty report carries no evidence either.
        #expect(SignInCapabilities(granted: []) == .unknown)
    }

    @Test func azureCLIsReportedScopesLeaveEveryGraphFeatureUnavailable() {
        let c = SignInCapabilities(granted: SignInCapabilities.scopes(
            reported: "AuditLog.Read.All Directory.AccessAsUser.All email Group.ReadWrite.All openid profile User.ReadWrite.All"))
        #expect(c.entraRead == .unavailable)
        #expect(c.entraActivation == .unavailable)
        #expect(c.groups == .unavailable)
        #expect(c.accessPackages == .unavailable)
    }

    @Test func aReadScopeDoesNotShowWriteAccess() {
        let c = SignInCapabilities(granted: ["RoleEligibilitySchedule.Read.Directory", "User.Read"])
        #expect(c.entraRead == .available)
        #expect(c.entraActivation == .unavailable)
    }

    @Test func eachFeatureFollowsItsOwnScope() {
        #expect(SignInCapabilities(granted: ["RoleAssignmentSchedule.ReadWrite.Directory"]).entraActivation == .available)
        #expect(SignInCapabilities(granted: ["PrivilegedEligibilitySchedule.Read.AzureADGroup"]).groups == .available)
        #expect(SignInCapabilities(granted: ["EntitlementMgmt-SubjectAccess.ReadWrite"]).accessPackages == .available)
        #expect(SignInCapabilities(granted: ["EntitlementMgmt-SubjectAccess.ReadWrite"]).groups == .unavailable)
    }

    @Test func resourceQualifiedAndDifferentlyCasedNamesMatch() {
        let c = SignInCapabilities(granted: SignInCapabilities.scopes(
            reported: "https://graph.microsoft.com/roleeligibilityschedule.read.directory https://graph.microsoft.com/User.Read"))
        #expect(c.entraRead == .available)
    }

    @Test func aMissingScopeFieldStaysMissing() {
        #expect(SignInCapabilities.scopes(reported: nil) == nil)
        #expect(SignInCapabilities.scopes(reported: "a  b") == ["a", "b"])
    }
}
