# 04 · Activation experience

Implement the approved interaction patterns in native macOS and Windows views. Compare your branch with the reviewed checkout f8ef36e. The proposed behaviors below include changes to the existing app. No live activation, access removal or tenant change is needed to test them.

## Review findings

| Existing experience | Design decision |
| --- | --- |
| The tutorial screenshots show short inline forms with a start toggle, a reason and a duration. The surrounding list carries most of the context. | Keep the inline editor. Keep tenant, account, exact scope and source visible when the list scrolls. Repeat them in a detached form. Add a persistent justification label and requested end time. |
| The bulk example has mixed policy requirements and an Activate all button. | Keep per-role durations. Distinguish requests that require approval and entries skipped. Use a counted verb that describes what will actually happen. |
| The app can lose focus during authentication. | Preserve the existing session per target and restore its state on return. Do not move the window, restart the request or steal focus on scroll. |
| Existing extension ends the assignment before requesting a replacement. | Explain loss of access and get deliberate confirmation. Distinguish failure before removal from failure after removal. |
| Both activation coordinators can treat a current assignment as an extension. | Make explicit extension intent a prerequisite at the final dispatch boundary. Recheck the reviewed set after asynchronous preflight. |

The visual review used the repository tutorial images activate-single.png, windows-activate-single.png and activate-bulk.png alongside the implementation. Verify the live builds before sign-off.

## Design references

Open [Elevate-UI.html](Elevate-UI.html) locally. Select Single role, Scheduled request, Bulk review, Mixed results, Extend access or Deactivate. All actions are local simulations with a fixed 15 December 2026 clock. Reset example restores the fixture. The simulator demonstrates isolated states, not actual authorization, authentication, provider timing or persistent drafts.

- [Inline single role](Inline.png) · Show one expanded row. In production use “Requested end” until the provider confirms actual dates. The illustration shows the space available with Development collapsed. Never collapse unrelated scopes automatically.
- [Extension warning](Extend.png) · Illustration shows the acknowledged state. Start unchecked. Do not style the action as a routine blue activation. Place initial focus on Cancel. Reset acknowledgement if the target or terms change.

## Implement in this order

### 1. Separate activation intent from extension

- [ ] Add explicit intent or equivalent separate paths for ordinary activation and replacement. For replacement, bind the previously confirmed identity, tenant, typed scope, assignment path and exact provider instance. Use stable identifiers. If the target changed or cannot be resolved uniquely, stop and ask for a refreshed review.
- [ ] At dispatch, ordinary single, quick, profile, scheduled and bulk flows must never deactivate a role. Re-read state after policy and eligibility checks. Exclude active, pending, provisioning, scheduled and in-flight targets. If the reviewed set changes, explain the change and reconfirm. Do not silently add newly eligible targets.
- [ ] Keep the existing profile rule. Save all selected eligible roles including active ones. Run only eligible actionable entries. Keep the previous selection handoff’s one-click path into review. Avoid duplicating the review step.
- [ ] Test against fake providers before UI changes. Assert zero deactivation calls from all ordinary paths including keyboard shortcuts, duplicate clicks, retries and races.

### 2. One activation form

- [ ] Share the same session and validation between inline and detached single-role forms. Reuse duration, time, justification, ticket and policy components for bulk and profiles. Show only the fields relevant to the current policies.
- [ ] Place Duration then Start (Now / Later). Use policy-valid durations and clamp remembered values to the current limit. Never silently extend a remembered duration. Preview local date, time and time zone. Include the date across midnight. Reject past, nonexistent or ambiguous local times until resolved. Recheck on submit and return from sleep. Follow actual scheduling support.
- [ ] Label Justification, indicate optional fields, and show the organization’s character minimum when applicable. Trim for validation using the existing policy rules. Place ticket number and system fields together when required. Preserve existing provider-specific constraints. Use inline feedback and focus the first invalid field.
- [ ] Display applicable MFA, Conditional Access and approval information immediately above the actions. Use Activate for immediate activation, Schedule activation for a future start, and Request approval when approval gates access. Show requested timing for scheduled approvals. Do not guarantee when the service will grant access.
- [ ] Keep the quick path only for supported, unambiguous requests with all required inputs present. Otherwise open the prefilled form. Enter in a multiline field adds a line. No shortcut can bypass review or run an extension. Keep active drafts in memory across scroll, panel dismissal for sign-in and focus return. Clear them on account removal or explicit cancellation.

### 3. Bulk and results

- [ ] Group by account and tenant. Show the source and complete scope on each row, including parent subscription for resource groups. Keep skipped roles visible with a reason. Exclude them from policy aggregation. Shared inputs must satisfy each submitted role. Show exceptions per row if a common value cannot apply.
- [ ] Keep the summary and actions pinned. Use “Activate 2 roles” when both are direct or “Submit 2 requests” for a mixed set. Include how many need approval. Zero actionable rows disables submission. Saving a profile remains available from selection where applicable.
- [ ] While submitting, freeze committed targets and prevent repeat actions. Show per-entry progress. Do not dismiss mixed, pending or failed outcomes before users can inspect them. Let users close results without cancelling accepted requests.
- [ ] Distinguish scheduled, awaiting approval, provisioning, granted but checking availability, usable and failed. An unavailable propagation check does not prove a failed grant. Offer Refresh for unknown outcomes. Retry only confirmed failures after revalidation. Never rerun successful siblings.

### 4. Extension, deactivation and cancellation

- [ ] Show current remaining time and new duration. A new duration begins on replacement, not at the old expiry. No scheduling or quick extension. Use the acknowledgement and End and request again button only for the existing two-step operation.
- [ ] If removal fails, do not submit the replacement. Verify prior state. If removal succeeds and the new request fails, show “Access ended · Replacement failed” with a route to a new activation. If pending, explain that access ended and approval is outstanding. Do not restore a stale active row after refresh.
- [ ] Deactivate identifies the exact assignment, scope and remaining time. Preserve siblings. Cancel request, Cancel scheduled activation and Deactivate are separate actions. Confirm the selected target. Respect provider support and offline states. Profile deactivation remains scoped to the selected run and retains warnings for shared access.

## Code ownership

Paths below are relative to macos/Sources/ElevateApp and windows/src. Verify names on the working branch.

| Slice | macOS | Windows |
| --- | --- | --- |
| Single | Views/ActivationCard.swift, ActivationForm.swift, App/ActivationSession.swift, AppModel+ActivationSession.swift | Elevate.App/Views/ActivationForm.xaml and code-behind, Elevate.App.Model/ViewModels/ActivationSession.cs, AppModel.ActivationSession.cs |
| Multi and profile | Views/ActivationView.swift, ProfileRunContent.swift, App/AppModel+ProfileRun.swift | Elevate.App/Views/ActivationWindow.xaml, RunProfileContent.xaml and code-behind, DurationPicker.cs |
| Dispatch and state | App/AppModel+Activation.swift, AppModel+Propagation.swift, AppModel+Panel.swift | Elevate.App.Model/ViewModels/AppModel.Activation.cs, AppModel.Panel.cs |
| Feedback and removal | Views/AssignmentControls.swift, ActivationStatusIcon.swift, DeactivateProfileView.swift | Elevate.App/Views/PanelItems.cs, ActivationStatusIcon.cs, DeactivationWindow.cs |

## Acceptance fixture

At 09:00 CET, sam@example.com has Owner active in Reothor Lab / Production and a separate Owner in Development. Production Contributor is eligible. ops@example.com has an eligible Lyse AS Security Administrator requiring approval. The two illustration times represent separate snapshots.

1. Select Production Owner, Contributor and Security Administrator. Save contains three entries. Submit contains two. Both Owners remain unchanged. Contributor fails, Administrator awaits approval. Retry sends only Contributor. Distinguish checking from confirmed active.
2. During bulk review, Contributor becomes active elsewhere. Submission cannot issue any removal call. Recompute and display the new target set.
3. Schedule Administrator with a ticket. Missing justification, missing required ticket, past start, offline state and policy limit changes each prevent invalid submission. Preserve the draft on browser return.
4. Exercise all four extension outcomes in the simulator and fake-provider tests. Reject changed or expired assignment IDs before removal. Confirm that neither the Development Owner nor a different account is affected.
5. Deactivate Production Owner alone. Repeat with a similarly named assignment via a group. Cancel a scheduled request and verify no active assignment was targeted.

Extend AppModelActivationSessionTests and ActivationCoordinatorTests on each host, plus ProfileDeactivationTests and selection/profile suites. Run (cd macos && swift test) on macOS and dotnet test windows/Elevate.sln -c Release on Windows. Follow README.md for native accessibility and regression checks. Deliver test output, screenshots, skipped checks and any data-model gaps. No deployment is included.
