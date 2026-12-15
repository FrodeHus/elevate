import Testing
import Foundation
@testable import ElevateCore

@Suite struct RoleCaptionTests {
    func key(_ scope: RoleScope) -> RoleKey { RoleKey(identityId: "A", tenantId: "T1", scope: scope) }
    func role(_ scope: RoleScope, detail: String? = nil, via: String? = nil, source: RoleSource = .discovered) -> EligibleRole {
        EligibleRole(key: key(scope), displayName: "Owner", detail: detail, source: source, policy: .manualDefault, viaGroup: via)
    }
    func active(_ scope: RoleScope, source: AssignmentSource?) -> ActiveAssignment {
        ActiveAssignment(roleKey: key(scope), assignmentId: "a", startDateTime: .now, endDateTime: nil, status: .active, source: source)
    }
    let sub = RoleScope.azureResource(scope: "/subscriptions/P", roleDefinitionId: "owner")
    let rg = RoleScope.azureResource(scope: "/subscriptions/P/resourceGroups/RG-Networking", roleDefinitionId: "reader")

    @Test func namesScopeTypeAndSource() {
        #expect(RoleCaption.text(role: role(sub, detail: "Production · subscription")) == "Production · Subscription · Direct")
        #expect(RoleCaption.text(role: role(sub, detail: "Security · subscription", via: "Security Admins")) == "Security · Subscription · via Security Admins")
        #expect(RoleCaption.text(role: role(.entraDirectory(roleDefinitionId: "r", directoryScopeId: "/"))) == "Entra ID · Tenant-wide · Direct")
        #expect(RoleCaption.text(role: role(.entraDirectory(roleDefinitionId: "r", directoryScopeId: "/administrativeUnits/au1"), via: "group"))
                == "Entra ID · Scoped to /administrativeUnits/au1 · via group")
        #expect(RoleCaption.text(role: role(.group(groupId: "g", accessId: .owner))) == "Group ownership · Direct")
    }

    @Test func aChildScopeNamesItsParentOnlyWhenAsked() {
        let reader = role(rg, detail: "RG-Networking · resource group")
        #expect(RoleCaption.text(role: reader) == "RG-Networking · Resource group · Direct")
        #expect(RoleCaption.text(role: reader, parent: "Production") == "Production / RG-Networking · Resource group · Direct")
        // A subscription is its own context.
        #expect(RoleCaption.text(role: role(sub, detail: "Production · subscription"), parent: "Production") == "Production · Subscription · Direct")
    }

    @Test func anAssignmentsSourceIsNeverGuessed() {
        let r = role(sub, detail: "Production · subscription")
        #expect(RoleCaption.text(role: r, assignment: active(sub, source: .group("Ops"))) == "Production · Subscription · via Ops")
        #expect(RoleCaption.text(role: r, assignment: active(sub, source: nil)) == "Production · Subscription")
        #expect(RoleCaption.text(role: role(sub, source: .manual)) == "P · Subscription · manual")
    }
}
