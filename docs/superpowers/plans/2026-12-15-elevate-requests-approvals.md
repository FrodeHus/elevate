# Elevate 07 · Requests and approvals

Implement a focused review flow for macOS and Windows. Open Elevate-Requests.html offline. It shows the detail pane of Active access within the existing panel. Theme, Reset and Scenario belong to the prototype only. Follow the included design-system reference. Reuse the original app artwork and platform icons.

## Why change this view

The current macOS approval row puts the reason in a tooltip, truncates identity and offers two decisions before the details open. Both clients can retain an earlier list after a read failure. The new flow puts Review first, keeps the full request visible while deciding, and makes the freshness of each source explicit. Preserve the existing approval services and authentication rules.

## Navigation and counting

| View | Includes | Main action |
| --- | --- | --- |
| Active | Currently active assignments under existing domain rules | Retain package 01 active controls and propagation feedback. The prototype shows context only. |
| My requests | Personal pending approvals, scheduled activations and provisioning | Withdraw while pending, cancel a schedule before start, or show progress. |
| To review | Incoming requests for this approver, including portal-only requests | Review one activation or inspect portal instructions. |

Default to Active on normal entry. The prototype opens To review to demonstrate the new flow. Keep the sidebar Active access total tied to active assignments only. Add a separately labeled review indicator when decisions await. Route the existing approval notification and tenant approval summary to To review with the relevant account and tenant selected. Show the scope filter and a clear way back to all tenants. Keep pending and scheduled status in role browsing. Use the same item model wherever a request appears. Keep package requests under Packages → Requested.

Scope the three counts to the selected account and tenant before text search. Preserve the global tray badge independent of either filter. Search requester, role, scope, tenant and account. Keep the oldest incoming first and tie-break deterministically. For missing time, show “Time unavailable”. Restore search, focus and offset on return from review. Use one scrolling region, stable window height, keyboard navigation and visible focus. No right-click dependency, hover-only detail, automatic decision on Return or bulk approval.

## Implementation sequence

1. **Identity and freshness.** Build an immutable incoming key from identity ID, tenant ID, provider kind and request ID. Carry it through list reconciliation, routing, draft, errors, in-flight locks and notification deduplication. Keep provider decision references separate. Existing ID-only lookups and seen sets need collision tests and a migration that avoids replaying old notifications. Use existing assignment keys plus schedule/request identity for personal items. Preserve the raw Azure scope and subscription ID through both mapping layers if captions lose them. Never infer a subscription from a role name. Show exact paths and IDs for duplicate labels. Tenant and signed-in account must be distinct from requester identity.
2. **List projection.** Keep active totals independent of the two queues. Derive status from authoritative assignment state. Separate loading, current empty, filtered empty, sign-in required, failed read and offline. Record last successful read per account, tenant and kind. Preserve stale items and explicitly mark affected rows. Allow inspection, require fresh data for mutation and let healthy sources continue. The prototype simulates one global source and uses illustrative local times.
3. **Review.** Open a single native sheet or dialog with requester, target, typed scope, deciding identity, tenant, requested duration, localized submission time and full selectable reason. Treat the reason as plain text. Show group member versus owner, app name and role, or Azure subscription and subordinate scope. Display missing fields honestly and fall back to provider identifiers. Where the target cannot be distinguished, require verification in the portal. Use existing supported portal destinations only. When no verified link exists, display instructions. The prototype portal button makes no external call.
4. **Decide.** Resolve the live item outside filtered results. Offer Approve… and Deny… only for supported activations with usable provider references. Azure requires its approval reference. Keep extend, renew and unknown actions on the portal path. Use distinct final verbs and start with a blank reason for each decision. This changes the existing last-reason prefill to avoid carrying comments between people or tenants. Trim and require a nonblank denial reason. Approval comments remain optional. Preserve the draft during refresh and recoverable errors. Clear on dismissal, account change or completion. Keep requester text separate from reviewer input.
5. **Submit and reconcile.** Recheck key, stage, identity, freshness and unchanged material details before sending. Block repeated submission across windows. Preserve native sign-in prompts and restore focus. If another reviewer acted, show “This request is no longer pending.” If the outcome is uncertain, refresh before retrying. On accepted decisions remove only the matching item, announce “Approval submitted” or “Denial submitted” and refresh that tenant and provider. A later approval stage may reappear. Never claim the requester already has usable access.
6. **Personal requests.** Confirm withdrawal with account, tenant, role and scope. Use cancelPending / CancelPendingAsync for pending requests. Route scheduled cancellation through the existing schedule cancellation path. Recheck state before sending so a schedule that has started cannot turn into unintended deactivation. Offer no cancellation while provisioning. On confirmed grant, update role browsing, Active and My requests together. Keep failure and propagation feedback consistent with activation.

## Source map

| Work | macOS under macos/Sources | Windows under windows/src |
| --- | --- | --- |
| List and routing | ElevateApp/Views/{HomeView,RoleListView,ApprovalsSection,ActiveSection}.swift | Elevate.App/Views/PanelView.xaml, PanelView.xaml.cs, PanelItems.cs |
| Review and personal actions | ElevateApp/Views/{DecisionView,AssignmentControls}.swift | Elevate.App/Views/DecisionWindow.xaml.cs, PanelView.xaml.cs |
| State | ElevateApp/App/AppModel+Approvals.swift and AppModel+Refresh.swift | Elevate.App.Model/ViewModels/AppModel.Approvals.cs and refresh logic |
| Provider contracts | ElevateCore/Models/ApprovalRequest.swift and Providers/*ApprovalProvider.swift | Elevate.Core/Models/ApprovalRequest.cs and Providers/*ApprovalProvider.cs |

## Acceptance walkthrough

- Compare Maya Chen’s two Owner requests. Verify Production with sam@example.com and Sandbox with ops@example.com. Decide one. The other remains. Repeat with identical request IDs under different tenants and different providers in native tests.
- Review the extension. Verify the empty reason fallback and portal guidance. Test an Azure activation without its approval reference and a group owner request.
- Choose Decision fails, deny with spaces and confirm submission stays disabled. Enter a reason. The first attempt fails and preserves the draft. Retry once. Confirm one accepted decision. Repeat with double-click, two windows, expired identity and changed scope.
- Choose Already handled and submit. Confirm the stale item disappears without success messaging. Test offline and stale scenarios, then Refresh in the stale scenario. Native tests must also cover partial provider failure and a second approval stage.
- Withdraw a pending request, cancel a schedule and inspect provisioning. Active count stays at two. Test a real state transition in fixtures and verify role lists and counts agree.
- Verify VoiceOver and Narrator announce requester, acting account, target, status and outcome. Check both themes, long identifiers, narrow widths, scaling, Escape, keyboard-only operation, scrolling after focus changes, and unchanged panel height.
- Run swift test from macos and dotnet test windows/Elevate.sln -c Release from repository root on supported hosts. Extend ApprovalDiffTests, provider tests and AppModelApprovalTests. Record native manual checks separately. Use fixtures for decisions.

The prototype uses synthetic data and local state. It does not implement provider calls, notification routing, persistent storage or an audit history.
