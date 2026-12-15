import Testing
import Foundation
@testable import ElevateCore

@Suite struct ApprovalDiffTests {
    let tenant = TenantKey(identityId: "id1", tenantId: "t1")

    func request(_ id: String, tenant: String = "t1", kind: RoleScopeKind = .entraDirectory) -> ApprovalRequest {
        ApprovalRequest(id: id, tenantKey: TenantKey(identityId: "id1", tenantId: tenant), kind: kind, action: .activate,
                        targetName: "Reader", requesterName: "Ann")
    }

    @Test func returnsUnseenRequestsInInputOrder() {
        let current = [request("c"), request("a"), request("b")]
        let new = ApprovalDiff.newRequests(seen: [request("a").key], current: current)
        #expect(new.map(\.id) == ["c", "b"])
    }

    @Test func excludesEverythingAlreadySeen() {
        let current = [request("a"), request("b")]
        #expect(ApprovalDiff.newRequests(seen: [request("a").key, request("b").key], current: current).isEmpty)
    }

    @Test func emptyInputs() {
        #expect(ApprovalDiff.newRequests(seen: [], current: []).isEmpty)
        #expect(ApprovalDiff.newRequests(seen: [request("x").key], current: []).isEmpty)
        #expect(ApprovalDiff.newRequests(seen: [], current: [request("a")]).map(\.id) == ["a"])
    }

    @Test func oneIdUnderAnotherTenantOrProviderIsAnotherRequest() {
        let current = [request("a"), request("a", tenant: "t2"), request("a", kind: .group)]
        #expect(ApprovalDiff.newRequests(seen: [request("a").key], current: current).map(\.key) == [current[1].key, current[2].key])
        #expect(ApprovalDiff.newRequests(seen: [], legacyIds: ["a"], current: current + [request("b")]).map(\.id) == ["b"])
    }

    @Test func onlyAnActivationWithAKnownTargetAndAReferenceCanBeDecided() {
        func azure(scope: String? = "/subscriptions/s1/resourceGroups/rg-payments", ref: String? = "appr", action: ApprovalRequest.Action = .activate) -> ApprovalRequest {
            ApprovalRequest(id: "r", tenantKey: tenant, kind: .azureResource, action: action, targetName: "Owner", scopeCaption: "rg-payments · resource group",
                            targetId: "owner", scopePath: scope, requesterName: "Maya", decisionRef: ref)
        }
        #expect(azure().canDecide && azure().portalReason == nil)
        for r in [azure(scope: nil), azure(ref: nil), azure(ref: ""), azure(action: .extend), azure(action: .renew), azure(action: .other)] {
            #expect(!r.canDecide && r.portalReason != nil)
        }
        #expect(azure().subscriptionId == "s1")
        #expect(azure().scopeText(subscriptionName: "Production") == "Azure · Production / rg-payments · Resource group")
        // Without a name the id stands in; the name is never guessed.
        #expect(azure().scopeText() == "Azure · s1 / rg-payments · Resource group")
        #expect(azure(scope: nil).subscriptionId == nil)
    }

    @Test func scopeTextSaysWhatKindOfAccessItIs() {
        func text(_ kind: RoleScopeKind, caption: String? = nil, path: String?) -> String {
            ApprovalRequest(id: "r", tenantKey: tenant, kind: kind, action: .activate, targetName: "X", scopeCaption: caption, targetId: "t", scopePath: path, requesterName: "Y").scopeText()
        }
        #expect(text(.entraDirectory, path: "/") == "Entra ID · Tenant-wide")
        #expect(text(.entraDirectory, path: "/administrativeUnits/a") == "Entra ID · Scoped to /administrativeUnits/a")
        #expect(text(.entraDirectory, path: nil) == "Entra ID · Scope not reported")
        #expect(text(.group, path: "owner") == "Group · Owner")
        #expect(text(.group, path: "member") == "Group · Member")
        #expect(text(.appRole, caption: "Payroll", path: "sp-1") == "Application · Payroll")
    }

    @Test func modelDefaultsAndRoundTrip() throws {
        let r = ApprovalRequest(id: "r1", tenantKey: tenant, kind: .group, action: .extend,
                               targetName: "Ops Admins", scopeCaption: "member", requesterName: "Bo",
                               justification: "need it", requestedDuration: .seconds(3600),
                               createdAt: GraphJSON.parseDate("2026-09-04T09:00:00Z"), decisionRef: "appr-1")
        let data = try GraphJSON.encoder.encode(r)
        #expect(try GraphJSON.decoder.decode(ApprovalRequest.self, from: data) == r)
        let bare = ApprovalRequest(id: "r2", tenantKey: tenant, kind: .azureResource, action: .other,
                                   targetName: "Contributor", requesterName: "Cy")
        #expect(bare.scopeCaption == nil && bare.justification == nil && bare.requestedDuration == nil
                && bare.createdAt == nil && bare.decisionRef == nil)
    }
}
