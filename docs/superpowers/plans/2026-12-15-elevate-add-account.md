# Elevate • Add account implementation handoff

**Assignment for the implementing agent** — Replace nested radio groups with a native, policy-aware sign-in flow on macOS and Windows. Deliver the dialog and its tests first. Treat changes to supported privileges as a separate investigation with its own evidence and review. Work from the current checkout, compare with baseline f8ef36e and preserve unrelated changes. This is independent of the role-panel redesign.

## Visual references

1. [Default sign-in](../../../generated_images/exec-93afaacb-0521-476e-9cf4-5262c5d3b4f2.png)
2. [Other sign-in options, revised](../../../generated_images/exec-02977309-da35-4f9c-8c12-edada241e2eb.png)
3. [Custom Elevate registration](../../../generated_images/exec-3b74ad0a-3071-4a9a-aae3-3e8cb066a0e5.png)

Follow these layouts with native controls, the existing Elevate assets and supported Microsoft branding. The illustrations show the shared default on macOS. Use actual configured names and policy on each host. Treat the sample GUID as illustrative. Never prefill it. Keep Windows window chrome, keyboard behavior and scaling native.

## 1 • Define routes and eligibility first

- [ ] Write tests for a small route model on each platform. Inputs include permitted methods, configured registration, availability, permission to pin, custom-method policy, and any existing explicit preselection. Reuse model checks. Distinguish methods that need input from methods forbidden by policy.
- [ ] Honor valid preselection. Otherwise lead with the usable configured registration. Only show the shared-app wording when that is the actual registration. Explain when Settings needs configuration. Never silently switch to another app or launch a browser on open.
- [ ] Show only allowed alternatives. With just one usable route, open its appropriate screen directly and omit the options link. With several alternatives and no usable default, open the options list. With no permitted routes, show the existing organization notice and Close. Offer Settings only when changing it can help.
- [ ] Recheck eligibility immediately before submitting. Handle a policy change during navigation without falling back to another client. Use one in-flight operation and preserve the existing consent, broker, browser, redirect, account storage and token-cache behavior.

## 2 • Native screens and copy

| Screen | Interaction and required information |
| --- | --- |
| Default | Show the actual registration, supported features and admin consent requirement. The checks describe supported role types, never permissions already granted. “Sign in with Microsoft” invokes the configured flow. Keep existing shared-app disclosure and consent steps. “Other sign-in options” opens the next page in this window. |
| Options | Use the revised mockup. Make each entire row keyboard accessible. Exclude any route already shown as the default. Back returns to the previous step and restores focus. Cancel exits. |
| Azure CLI or Azure PowerShell | Open a brief method-specific confirmation. Show “With this sign-in method, Elevate currently supports Azure resource roles only. Entra roles and PIM for Groups are unavailable.” Then Back, Cancel and Sign in. This describes current Elevate behavior. Avoid claims about every permission the client can receive. |
| Custom Elevate registration | Use the existing pinned-registration path. Collect Application (client) ID as a GUID. Explain that this account retains its ID when Settings changes. Keep the matching-ID notice. “View setup requirements” reveals build-specific redirect instructions, Graph configuration and consent. |
| Other application | Use the existing custom browser path. Show “Available features depend on the app’s permissions.” Collect a separate client ID. Explain the localhost redirect requirement under setup details. Preserve existing capability checks. |
| Working / error | Show progress, prevent duplicate submission and preserve existing cancellation behavior. Keep errors selectable and actionable, restore controls on failure and preserve form input for retry. Close only on success or dismissal. |

Keep remembered pinned and custom values separate. Trim input and use existing validation. Disable submit for invalid values. No client secret field. Do not persist draft changes on Back or Cancel. Keep a single dialog footprint across transitions at normal size, roughly 460 logical units wide. At large text sizes scroll the content and keep the footer reachable. Preserve keyboard shortcuts, focus order, reduced motion, accessibility labels, high contrast and light/dark appearance. Return on an options row navigates only.

## 3 • Implementation map

Paths are relative to the repository root. Check callers and current tests before editing.

| Area | macOS | Windows |
| --- | --- | --- |
| Dialog | macos/Sources/ElevateApp/Views/AddAccountView.swift | windows/src/Elevate.App/Views/AddAccountWindow.xaml and .xaml.cs |
| Account setup | macos/Sources/ElevateApp/App/AppModel+Accounts.swift | windows/src/Elevate.App.Model/ViewModels/AppModel.Accounts.cs |
| Method and copy | macos/Sources/ElevateCore/Models/SignInMethod.swift | windows/src/Elevate.Core/Models/SignInMethod.cs |
| Tests | macos/Tests/ElevateCoreTests/SignInMethodTests.swift and ElevateAppTests | windows/tests/Elevate.Core.Tests/SignInMethodTests.cs and Elevate.App.Tests |

Preserve the existing macOS preview and visual-check initializer or migrate its callers. On Windows review autoHeight and the default button binding when replacing Continue. Preserve pinned preselection and WAM where configured. Audit limitation strings in Settings, headers, help and docs/entra-app-registration.md for consistency. Leave serialized methods, client IDs and scopes unchanged in this phase.

## 4 • Permission investigation, separate from the dialog

The current model classifies both built-in tool clients as unavailable for Entra activation. Trace isPreauthorisedForEntraActivation and its C# equivalent through refresh, activation, account status, groups, app roles and access packages. Changing a caption or removing a check alone cannot establish support.

| Client | Application ID | Evidence and decision |
| --- | --- | --- |
| Azure CLI | 04b07795-8ddb-461a-bbee-02f9e1bf7b46 | Microsoft maintainers describe a preauthorized delegated set. Avoid freezing a historical permission list into the UI. |
| Azure PowerShell (Az) | 1950a258-227b-4e31-a9cf-717495945fc2 | Microsoft documents preauthorized scopes and the role of user permissions. Arbitrary additional Graph PIM grants for this client remain unverified. |
| Microsoft Graph PowerShell | 14d82eec-204b-4c2f-b7e8-296a70dab67e | Distinct Microsoft Graph Command Line Tools client. Connect-MgGraph supports requesting scopes. Keep this outside the existing dialog. Any new integration needs separate feasibility and authorization review. |

- [ ] Produce a matrix of actual operations and required permissions. Separate Graph from ARM, discovery from activation and deactivation, and directory, group, app and package operations. Verify each endpoint against current documentation. For example, the least-privileged delegated permission for creating a directory role assignment schedule request is RoleAssignmentSchedule.ReadWrite.Directory. This alone does not establish eligibility or all other operations.
- [ ] Assess reliable evidence per account, tenant, client and resource using existing authentication library results, documented metadata and ordinary service responses. Treat access tokens as opaque. Do not introduce token parsing, log tokens, request broader scopes or perform a privilege change as a capability probe.
- [ ] Model available, unavailable and unknown separately. Missing evidence, offline errors or conditional access challenges must not be recorded as permanent denial. Invalidate stale evidence on account, tenant, registration or consent changes. Preserve service authorization and policy checks. A successful read does not demonstrate write access.
- [ ] Report findings and limitations separately. Only after verified implementation and tests should dynamic capability copy replace the current confirmation. A future summary can show supported operations per tenant. Keep the initial sign-in flow free of extra mandatory steps.

### Reference material

- [Microsoft application IDs for Azure tools](https://learn.microsoft.com/en-us/entra/identity/authentication/concept-mandatory-multifactor-authentication)
- [Azure PowerShell FAQ on preauthorized scopes](https://learn.microsoft.com/en-us/powershell/azure/faq)
- [Azure CLI maintainer discussion on Graph scopes](https://github.com/Azure/azure-cli/issues/30878)
- [Microsoft first-party application identities](https://learn.microsoft.com/en-us/troubleshoot/azure/entra/entra-id/governance/verify-first-party-apps-sign-in)
- [Microsoft Graph PowerShell authentication](https://learn.microsoft.com/en-us/powershell/microsoftgraph/authentication-commands)
- [Directory role assignment schedule request permissions](https://learn.microsoft.com/en-us/graph/api/rbacapplication-post-roleassignmentschedulerequests?view=graph-rest-1.0)
- [Microsoft identity platform access tokens](https://learn.microsoft.com/en-us/entra/identity-platform/access-tokens)

## 5 • Acceptance and delivery

Use synthetic fixtures and a fake authentication boundary. No tenant grants or live privilege changes are needed.

- [ ] Shared default starts sign-in with one click. Managed registration shows its real label and cannot be overridden when pinning is prohibited. Missing default, pinned-only, custom-only, CLI-only, PowerShell-only and all-blocked configurations each resolve to the correct screen.
- [ ] Both Azure tools show their own name and current limitations before sign-in. Verify exact method passed once. Test valid and forbidden preselection, policy changes, invalid GUID, whitespace, same ID as Settings, remembered values, backtracking and cancellation.
- [ ] Simulate repeated Return, browser cancellation, consent denied, network failure, retry and success. Verify no duplicate account, stuck spinner, lost draft, cross-method ID leakage or change to saved account decoding.
- [ ] Verify keyboard-only navigation, VoiceOver/Narrator, minimum usable size and enlarged text. Confirm the window stays stable across steps. Capture sanitized screenshots of the three reference states plus an Azure confirmation and a policy-restricted state on each native platform.
- [ ] Run the following commands from the repository root on their respective hosts. Report results, skipped checks and any differences from the designs. Deliver UI changes and capability findings separately.

macOS

```sh
(cd macos && swift test)
```

Windows

```powershell
dotnet restore windows/Elevate.sln
dotnet build windows/Elevate.sln --no-restore -c Release
dotnet test windows/Elevate.sln --no-build -c Release
```
