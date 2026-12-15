# Elevate • Sign-in method capabilities: findings

Investigation for section 4 of the Add account handoff (`docs/superpowers/plans/2026-12-15-elevate-add-account.md`). Read-only: no code changed, no tenant touched, no token requested. Documentation was read on 2026-12-15.

Each claim is marked **Doc** (read on a Microsoft page), **Code** (read in this repository), **Maintainer** (one person's statement on GitHub) or **Inferred** (my reading).

## 1. Conclusion

- Keep the current confirmation copy. Nothing found supports telling the user that the Azure CLI or Azure PowerShell client can do more than Azure resource roles.
- No Microsoft page lists the Graph permissions either client is preauthorized for. The only list found is one Azure CLI contributor's comment, and none of its four scopes is an accepted permission on any Entra PIM, PIM for Groups or access package operation Elevate calls.
- The model is still wrong in kind: it records "unavailable" where the evidence is "unknown". A tenant that grants extra delegated Graph permissions to either client would be skipped without being asked.
- Elevate already reads access tokens to learn scopes and the caller's object id. Microsoft's guidance says clients should not. The documented alternative is the `scope` field of the token response, which the code decodes and never uses.

## 2. How the code decides today

One hard-coded property decides everything for the two tool clients: `isPreauthorisedForEntraActivation` (Swift) / `IsPreauthorisedForEntraActivation` (C#). It is true for the Settings registration, a pinned one and another application, false for Azure CLI and Azure PowerShell. (Code)

| Surface | What the flag does when false | Where |
| --- | --- | --- |
| Refresh | Entra, Groups and app role providers are not called at all | `AppModel+Refresh.swift:144`, `AppModel.Refresh.cs:192`, `ElevateSession.Refresh.cs:76` |
| Activation | Entra rows are view-only with the method's fixed reason | `AppModel+Activation.swift:15` |
| Groups | Fixed "supports Azure resource roles only" reason | `AppModel.swift:550`, `AppModel.cs:457` |
| Access packages | Recorded as unavailable (`false`), not unknown | `AppModel+Activation.swift:42`, `AppModel.AccessPackages.cs:60`, `ElevateSession.AccessPackages.cs:28,124` |
| Account status | "Azure roles only" wording | `Views.cs:143`, `AccountCommands.cs:115` |

For every other method there is a second, per-tenant layer (Code):

- After an Entra read, `probeEntraActivation` decodes the cached Graph access token and looks for one of three scopes in `scp`. The result is stored on the tenant as `EntraActivationSupport` (`supported` / `unsupported(reason)`), with `nil` meaning not known.
- `probeAccessPackages` does the same for `EntitlementMgmt-SubjectAccess.ReadWrite`.
- An Entra activation refused with 403 for a non-Elevate registration stores `unsupported` with Graph's message (`AppModel+Activation.swift:137`).
- Stored state is cleared only by `resetDiscoveryFlags`: when the account's registration changes and on "Retry discovery" (`AppModel+Accounts.swift:313,433`).
- The two tool clients never reach this layer for Graph, because their Graph providers are skipped.

Sign-in for the tool clients requests `https://<resource>/.default` (`AuthorizationCodeClient.swift:151`). (Code)

## 3. Operations and the permissions they need

Least-privileged delegated permission from each operation's API reference page. "Admin consent" is from the Graph permissions reference. All rows are **Doc**.

### Microsoft Graph: Entra directory roles

| Operation | Elevate use | Least privileged | Admin consent |
| --- | --- | --- | --- |
| GET `roleEligibilitySchedules/filterByCurrentUser` | Discover eligible roles | RoleEligibilitySchedule.Read.Directory | Yes |
| GET `roleAssignmentScheduleInstances/filterByCurrentUser` | Discover active roles | RoleAssignmentSchedule.Read.Directory | Yes |
| GET `roleAssignmentScheduleRequests/filterByCurrentUser` (principal, approver) | Pending requests, approvals inbox | RoleAssignmentSchedule.ReadWrite.Directory (no read-only form listed) | Yes |
| POST `roleAssignmentScheduleRequests` | Activate, deactivate, extend | RoleAssignmentSchedule.ReadWrite.Directory | Yes |
| POST `roleAssignmentScheduleRequests/{id}/cancel` | Cancel a request | RoleAssignmentSchedule.ReadWrite.Directory | Yes |
| GET `policies/roleManagementPolicyAssignments` (DirectoryRole) | Duration, reason, MFA rules | RoleManagementPolicy.Read.Directory | Yes |
| GET / PATCH `roleAssignmentApprovals/{id}/steps` | Approve or deny | Read: RoleAssignmentSchedule.Read.Directory. Write: RoleAssignmentSchedule.ReadWrite.Directory | Yes |

Notes from the pages:

- The approval `steps` operations for directory roles exist in beta only. The v1.0 `stages` pages cover PIM for Groups and entitlement management, not directory roles.
- The activation page says self-activation needs MFA enforced and an MFA-challenged session.
- Every page except approvals says the signed-in user must hold a supported Entra role (Global Reader, Security Reader, Privileged Role Administrator and similar), with no stated exemption for the user's own eligibilities. Elevate's ordinary use contradicts a literal reading; the pages do not settle it either way.

### Microsoft Graph: PIM for Groups and app roles

| Operation | Elevate use | Least privileged | Admin consent |
| --- | --- | --- | --- |
| GET `group/eligibilityScheduleInstances/filterByCurrentUser` | Discover eligible memberships | PrivilegedEligibilitySchedule.Read.AzureADGroup | Yes |
| GET `group/assignmentScheduleInstances/filterByCurrentUser` | Discover active memberships | PrivilegedAssignmentSchedule.Read.AzureADGroup | Yes |
| GET `group/assignmentScheduleRequests/filterByCurrentUser` | Pending requests, approvals inbox | PrivilegedAssignmentSchedule.ReadWrite.AzureADGroup | Yes |
| POST `group/assignmentScheduleRequests`, `.../cancel` | Activate, deactivate, cancel | PrivilegedAssignmentSchedule.ReadWrite.AzureADGroup | Yes |
| GET `policies/roleManagementPolicyAssignments` (Group) | Policy rules | RoleManagementPolicy.Read.AzureADGroup | Yes |
| GET / PATCH `group/assignmentApprovals/{id}/stages` | Approve or deny | Read: PrivilegedAssignmentSchedule.Read.AzureADGroup. Write: ...ReadWrite.AzureADGroup | Yes |

- The pages require the user to be an owner or member of the group, or to hold a listed Entra role.
- App roles (`identityGovernance/privilegedAccess/appRole`, preview) were not looked up. Elevate calls them with the PIM for Groups scopes, which the code itself marks as a shortcut (`TokenProviding.swift:27`). (Code)

### Microsoft Graph: access packages

| Operation | Elevate use | Least privileged | Admin consent |
| --- | --- | --- | --- |
| GET `accessPackages/filterByCurrentUser(on='allowedRequestor')` | List requestable packages | EntitlementMgmt-SubjectAccess.ReadWrite | No |
| GET `assignmentRequests` and `assignments` `/filterByCurrentUser` | Follow own requests and assignments | EntitlementMgmt-SubjectAccess.ReadWrite | No |
| POST `assignmentRequests`, `.../cancel`, `getApplicablePolicyRequirements` | Request, cancel, read requirements | EntitlementMgmt-SubjectAccess.ReadWrite | No |

- This scope is user-consentable. That does not help the tool clients: a `.default` request returns what is already granted and cannot ask for a new scope (see section 4).

### Microsoft Graph: other

| Operation | Elevate use | Least privileged | Admin consent |
| --- | --- | --- | --- |
| GET `/me` | Caller's object id | User.Read | No |
| POST `/me/checkMemberObjects` | Group membership check | User.Read | No |
| GET `/organization` | Tenant display name | User.Read | No |

### Azure Resource Manager

| Operation | Elevate use | Authorization |
| --- | --- | --- |
| GET `roleEligibilityScheduleInstances`, `roleAssignmentScheduleInstances` | Discover eligible and active roles | ARM token, `user_impersonation` |
| PUT `roleAssignmentScheduleRequests/{name}`, POST `.../cancel` | Activate, deactivate, cancel | ARM token, `user_impersonation` |
| GET `roleManagementPolicyAssignments`, `roleDefinitions`, `permissions` | Policy, names | ARM token |
| GET / PATCH `roleAssignmentApprovals` | Approvals | ARM token |
| GET `/tenants` | Tenant discovery | ARM token |

- Microsoft's PIM API overview says PIM for Azure resources needs consent to Azure Resource Manager and no Microsoft Graph permissions. Self-activation requires an eligible assignment on the scope. (Doc)
- The exact Azure RBAC action strings were not on any page read.

## 4. What is documented about each client

| Client | What a page establishes | What it does not |
| --- | --- | --- |
| Azure CLI `04b07795-…` | The MFA page maps the id to Azure CLI. (Doc) | No page lists its Graph scopes. |
| Azure PowerShell `1950a258-…` | The MFA page maps the id. The FAQ says tokens carry "the preauthorized scopes for Azure PowerShell" and that access still depends on the user's own permissions. (Doc) | No scope list, and Graph is not named. |
| Microsoft Graph Command Line Tools `14d82eec-…` | `Connect-MgGraph -Scopes` requests named scopes, with consent recorded in the tenant. (Doc) | Whether any scope may be requested. |

Azure CLI's Graph scopes, from one comment on [Azure/azure-cli#30878](https://github.com/Azure/azure-cli/issues/30878) (Maintainer, June 2025, one tenant):

- Preauthorized delegated permissions: `AuditLog.Read.All`, `Directory.AccessAsUser.All`, `Group.ReadWrite.All`, `User.ReadWrite.All`.
- `.default` returns all of them; asking for one named scope returns the same set.

Measured against section 3:

- None of those four is listed as an accepted permission on any Entra PIM, PIM for Groups or access package operation. (Doc)
- `User.ReadWrite.All` is accepted for `/me` and `checkMemberObjects`. None of the four is listed for `/organization`. (Doc)
- So for Azure CLI the documented answer is: no supported permission for any Graph PIM operation. For Azure PowerShell the answer is unknown, because its set is undocumented. (Inferred)

How `.default` behaves (Doc, `scopes-oidc`):

- In a delegated flow it returns every scope already granted for that resource for the signed-in user, whoever granted it.
- Preauthorized permissions always appear, and not all can be granted in all tenants.
- It cannot be combined with named scopes.

Not established anywhere: whether an administrator can add a delegated grant to the Azure CLI or Azure PowerShell service principal in their tenant, and whether `.default` would then return it. The general rule suggests it would. (Inferred)

## 5. Evidence Elevate could rely on

| Source | Documented | Suitable |
| --- | --- | --- |
| `scope` field of the token response | Yes: "the scopes that the access_token is valid for". Optional on code redemption. (Doc) | Yes. This is the documented way to learn granted scopes without reading the token. Elevate decodes the field and drops it. (Code) |
| `scp` claim inside the access token | Microsoft says clients should treat access tokens as opaque and not depend on their contents; Graph tokens are a proprietary format. (Doc) | No. This is what Elevate does today, on both platforms. |
| `oid`, `wids`, `groups` claims | Same guidance. (Doc) | No. Used for the request principal id (Graph and ARM tokens) and for role and group checks. `/me?$select=id` is the documented source for the object id and is already called. (Code) |
| `GET /oauth2PermissionGrants` | Needs `Directory.Read.All` and a directory role; returns consent records, not preauthorization. (Doc) | No. |
| A 403 from Graph | Ordinary service response. | Partly. It shows this call was refused now. It does not separate a missing scope from a missing role, policy or Conditional Access. |
| A successful read | Ordinary service response. | Shows read access to that operation only. Says nothing about writes. |

## 6. Where the current model falls short of the handoff's rules

| Rule | Today | Gap |
| --- | --- | --- |
| Available, unavailable and unknown are separate | `EntraActivationSupport` has two cases plus `nil`; the tool clients bypass it through a boolean | Unknown is stored as unavailable for both tool clients, for Entra, Groups, app roles and access packages |
| Missing evidence is not a permanent denial | A 403 on an Entra activation stores `unsupported` until the registration changes or discovery is retried | A refusal for a role, policy or Conditional Access reason is kept as a capability denial |
| | `probeAccessPackages` returns `false`, not `nil`, for the tool clients | Denial by construction |
| Stale evidence is invalidated on account, tenant, registration or consent change | Cleared on registration change and Retry discovery | Not cleared when consent is granted in the tenant; the probe corrects it only on a later successful Entra read |
| Tokens are opaque | Graph and ARM access tokens are decoded for `scp`, `oid`, `wids`, `groups`, `exp` | Predates this work; the handoff forbids adding more, and the guidance argues for removing what exists |
| A successful read does not show write access | The scope probe looks for write scopes specifically | Met, though by reading the token |
| No privilege change as a probe | None is made | Met |

## 7. Limitations of this investigation

- Nothing was tested against a tenant. Every statement about what a client receives comes from pages or the one GitHub comment.
- The Azure CLI scope list is one contributor's observation, not a published contract, and may differ by tenant or date.
- Azure PowerShell's Graph scope set was not found anywhere.
- Beta pages for the directory role and group operations were not read; only v1.0, plus the beta-only approval pages.
- App role (preview) operations were not looked up.
- The Graph pages' Entra role requirement for reading one's own schedules is unresolved.
- Whether the token response `scope` field is always present for these clients is not documented; it is marked optional on code redemption.
- The Windows and CLI call sites were located by search and matched to the macOS ones by name; I read the macOS logic in full and the other two only at those sites.

## 8. What was implemented afterwards

Sections 1 to 7 describe the code before this change. Implemented on macOS, Windows and the CLI:

| Proposal | Status |
| --- | --- |
| Capability as available, unavailable or unknown | Done: `SignInCapabilities` in both cores, judged from reported scope names only |
| Fill it from what the token service reports | Done: the token response `scope` field on the macOS loopback path; the authentication library's result scopes (MSAL) elsewhere. A missing report is unknown |
| Tool clients use the evidence instead of the boolean | Done for refresh, Groups and the Entra view-only state. With no report nothing is requested, as before |
| A 403 is not a capability denial on its own | Done: stored only when the sign-in is also known to lack the write scope |
| Invalidate stale evidence | Evidence is kept in memory and read again on every refresh and after every launch; Retry discovery and a registration change clear it. A refresh that yields no evidence keeps the last answer |
| Remove scope reading from the access token | Done: `grantedScopes` / `permitsEntraActivation` / `permitsEntitlementSelfService` are gone |
| Replace the other token reads (`oid`, `exp`, `wids`, `groups`) | Not done |
| Change the Add account copy | Not done, deliberately: nothing is verified against a tenant |
| Microsoft Graph Command Line Tools as a method | Not done; needs its own review |

Known gaps:

- Access packages for an Azure CLI or PowerShell account are probed only after a successful Entra read on macOS and Windows, and the CLI still refuses them for those accounts outright.
- The evidence path for the tool clients has only been exercised with a fake token provider.

## Sources

- [Graph permissions reference](https://learn.microsoft.com/en-us/graph/permissions-reference)
- [Create roleAssignmentScheduleRequests](https://learn.microsoft.com/en-us/graph/api/rbacapplication-post-roleassignmentschedulerequests?view=graph-rest-1.0)
- [roleEligibilitySchedule: filterByCurrentUser](https://learn.microsoft.com/en-us/graph/api/unifiedroleeligibilityschedule-filterbycurrentuser?view=graph-rest-1.0)
- [roleAssignmentScheduleInstance: filterByCurrentUser](https://learn.microsoft.com/en-us/graph/api/unifiedroleassignmentscheduleinstance-filterbycurrentuser?view=graph-rest-1.0)
- [roleAssignmentScheduleRequest: filterByCurrentUser](https://learn.microsoft.com/en-us/graph/api/unifiedroleassignmentschedulerequest-filterbycurrentuser?view=graph-rest-1.0)
- [List roleManagementPolicyAssignments](https://learn.microsoft.com/en-us/graph/api/policyroot-list-rolemanagementpolicyassignments?view=graph-rest-1.0)
- [approval: list steps (beta)](https://learn.microsoft.com/en-us/graph/api/approval-list-steps?view=graph-rest-beta)
- [PIM for Groups: create assignmentScheduleRequest](https://learn.microsoft.com/en-us/graph/api/privilegedaccessgroup-post-assignmentschedulerequests?view=graph-rest-1.0)
- [accessPackage: filterByCurrentUser](https://learn.microsoft.com/en-us/graph/api/accesspackage-filterbycurrentuser?view=graph-rest-1.0)
- [Create accessPackageAssignmentRequest](https://learn.microsoft.com/en-us/graph/api/entitlementmanagement-post-assignmentrequests?view=graph-rest-1.0)
- [PIM APIs overview](https://learn.microsoft.com/en-us/entra/id-governance/privileged-identity-management/pim-apis)
- [ARM: role assignment schedule requests, create](https://learn.microsoft.com/en-us/rest/api/authorization/role-assignment-schedule-requests/create?view=rest-authorization-2020-10-01)
- [Scopes and permissions, `.default`](https://learn.microsoft.com/en-us/entra/identity-platform/scopes-oidc)
- [OAuth 2.0 authorization code flow](https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-auth-code-flow)
- [Access tokens](https://learn.microsoft.com/en-us/entra/identity-platform/access-tokens)
- [Azure PowerShell FAQ](https://learn.microsoft.com/en-us/powershell/azure/faq)
- [Mandatory MFA: application ids](https://learn.microsoft.com/en-us/entra/identity/authentication/concept-mandatory-multifactor-authentication)
- [Microsoft Graph PowerShell authentication](https://learn.microsoft.com/en-us/powershell/microsoftgraph/authentication-commands)
- [List oauth2PermissionGrants](https://learn.microsoft.com/en-us/graph/api/oauth2permissiongrant-list?view=graph-rest-1.0)
- [Azure/azure-cli#30878](https://github.com/Azure/azure-cli/issues/30878)
