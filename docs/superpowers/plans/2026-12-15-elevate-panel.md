# Elevate desktop panel implementation plan

Implement the redesigned panel on macOS (SwiftUI) and Windows (WinUI). Start from the current checkout and review changes since main f8ef36e. Work in small, reviewable steps. Leave unrelated work untouched. Use synthetic data for demos and tests. Do not perform real role activations or deactivations to verify the UI.

## Product contract

**A user must be able to tell which account has which privilege, in which tenant, at which scope, and for how long, before taking action.** Keep active assignments visible in Active access and in their natural place in All tenants and individual tenant lists. Render each assignment once per view. Never collapse rows by role name.

Visual references in the handoff bundle, relative to this document:

- [Active access](../../../generated_images/exec-221ba7c6-eb42-4e3c-b978-89ed0d20006b.png)
- [All tenants · All tab](../../../generated_images/exec-f43d6520-22c8-44be-b4f8-7ca738daad83.png)
- [Single tenant · Azure tab](../../../generated_images/exec-bf555cf5-6138-449d-9302-3c54cc906a85.png)
- [Profile activation](../../../generated_images/exec-dcdb01ba-872e-407b-a565-0e03554dc5a9.png)

**Use the images for layout and the rules below for behavior.** They show illustrative inventories. The Azure example includes an additional RG-Networking Reader. In the app, show that row in both tabs for the same inventory and matching filters. Use one native chevron per dropdown. Include assignment paths and counts even where the illustrations omit them. Keep favorite and privilege indicators independent. Use the existing Elevate assets and native controls. Match density to the real tray window. Colors, durations and sample identities are illustrative.

## 1. Prove assignment identity before changing the views

- [ ] Write equivalent failing tests on both platforms using the fixture below. Trace provider output through refresh, storage, row reconciliation, selection, inline activation, profile resolution and deactivation.
- [ ] Inspect macos/Sources/ElevateCore/Models/{RoleScope,Roles}.swift and windows/src/Elevate.Core/Models/{RoleScope,Roles}.cs. RoleKey contains identity, tenant and typed scope (including the role definition where applicable). It identifies an entitlement. Both AppModel stores currently allow one active value per RoleKey. Swift ActiveAssignment.id also returns RoleKey. A view-only fix cannot recover overwritten instances.
- [ ] Preserve existing RoleKey serialization for profiles and favorites. Where multiple instances exist, retain all of them before dictionary insertion. Use a separate stable row identity scoped to RoleKey and provider instance or schedule identity. Track request-to-instance transitions using proven links from provider data. Never match by label, list index or timestamp alone. Preserve distinct direct and group paths when supplied. Inspect provider mappings for dropped source IDs. Do not invent provenance or label missing data as direct.
- [ ] Bind deactivation to the exact instance, including account, tenant, scope and provider identifier. Revalidate after refresh. If two targets cannot be distinguished, show the available context and explain why the action is unavailable. Never pick the first match. Document any provider limitation and failing scenario before claiming parity.
- [ ] Prove that refreshing, expiring or deactivating one instance leaves siblings intact, including stale responses and request-to-instance reconciliation. Keep credentials, policy checks, provider permissions and activation semantics unchanged.

## 2. Build one tested list model per platform

Use the same projection for the summary and browse views. Each row needs stable identity, tenant/account, role, typed scope and readable path, assignment source when known, actual state, policy requirements, timestamps, favorite state and allowed actions.

| Screen or filter | Expected behavior |
| --- | --- |
| Active access | Group current active instances by account + tenant. Keep existing approvals and in-flight requests accessible in separate sections, outside active counts. Search within this view. |
| Browse · Status All (default) | Combine eligible and active data. Replace an exactly corresponding eligible action with active state in place. Include active-only instances even if the eligible catalogue is empty. Preserve unrelated eligible paths. No second active block above the list. |
| Eligible | Show eligible rows with no matching current or in-flight assignment. Preserve policy requirements and existing availability rules. |
| Active | Same active instances as Active access, restricted to the selected account/tenant, type and search. No pending, future, failed or expired instances in active totals. |
| Other states | Preserve scheduled, pending, provisioning, propagation, failed and recent deactivation feedback. Never imply usable access while propagation is outstanding. Use existing domain rules for whether a granted assignment counts as active. |

### Navigation and filters

- [ ] Separate **where** (All tenants or a specific account + tenant in the sidebar), **kind** (All, Entra, Azure, Groups, Apps in a segmented control) and **status** (All, Eligible, Active in one labeled dropdown). Keep search and filters above the scroll area. At narrow widths move Status to a second line. Leave Active access as a dedicated summary.
- [ ] Default to All kinds and Status All. Remember the last kind per identity + tenant with a separate preference for All tenants. Keep search and status when changing kind. Clear the subscription restriction when leaving Azure or changing account/tenant. Never let an invisible filter suppress rows. Reset filters restores both All values, all subscriptions and an empty query in the current destination.
- [ ] Intersect destination, kind, status, subscription and query. Search role, account, tenant, subscription name or ID, full scope path and available source group. Include descendant matches when their parent subscription matches. Provide a reset action on no matches. Never broaden scope silently.

### All and Azure layouts

- [ ] **All** groups by account + tenant under one combined header, then collapsible Entra roles, Azure resources, Groups and Apps sections. Hide empty sections. Within Azure resources, show expandable subscription headings with name, scope type, matching role count and active count. Include the matching subscription count in the Azure category. Keep active and eligible rows together. In a single tenant, use its existing page header once.
- [ ] **Azure** removes the redundant category heading. Show the subscription picker beside Status below the tabs, only for Azure. Default “All subscriptions” includes management-group and other non-subscription assignments. Expose those separately under their actual scopes. Choosing a subscription limits results to that subscription and its descendants. Never reclassify a management-group assignment as subscription-scoped. In All tenants retain account + tenant headings and group picker choices by that same pair. Use identity, tenant and subscription ID for selection, with visible disambiguation for duplicate names.
- [ ] Reuse the scope tree on both tabs. Show management groups, subscriptions, resource groups and individual resources at the correct scope. Show a lone child scope inline, e.g. Reader · RG-Networking · Resource group. Group multiple assignments sharing a child scope under a heading when helpful. Preserve parent context and direct or via-group paths. Keep unresolved scopes visible with their available identifiers.
- [ ] Keep the current account, tenant and subscription visible while scrolling. Prefer a single pinned context strip or existing safe header mechanism. Avoid nested sticky layout feedback. Suppress repeated parent names only while their context is visible. Always include full context in accessible labels and action review. Other dedicated tabs also omit redundant category headings.

### Expansion defaults to validate with real inventories

Apply these defaults per account + tenant based on the full, unfiltered subscription inventory. Reuse manual expansion choices across All and Azure, keyed by account, tenant and stable scope ID. Do not reset choices on refresh, countdown updates or a change in inventory size.

| Subscriptions | First visit without a saved choice |
| --- | --- |
| 1–3 | Expand all subscriptions. |
| 4–10 | Expand subscriptions with active assignments. Collapse the others. |
| 11+ | Same active-first behavior. Make subscription search prominent in the Azure picker and keep the main search available in All. |

- [ ] A query or explicit subscription choice temporarily reveals matching branches without writing manual preferences. Restore saved state on clear. Do not auto-collapse a focused row on expiry. Keep counts visible when collapsed.
- [ ] Derive headers, counts and keyboard order from the same results. Count matches before collapse. Keep global sidebar totals independent of search. Expand matching branches temporarily and restore prior collapse state on clear. Keep selection and focus stable across updates. Return must never activate a hidden or newly substituted row.
- [ ] Retain existing expiration and stale-read safeguards. Update remaining text and rings with a shared clock. Avoid full list rebuilds on every tick. Use text for missing or indefinite end times and omit misleading rings.

## 3. Implement native views in parallel feature slices

Paths below are relative to macos/Sources/ElevateApp and windows/src respectively. Inspect current call sites before editing.

| Area | macOS | Windows |
| --- | --- | --- |
| State, ordering, search | App/AppModel.swift, App/AppModel+Panel.swift, App/PanelTab.swift, ElevateCore/Support/PanelFilter.swift in sibling module | Elevate.App.Model/ViewModels/AppModel.cs, AppModel.Panel.cs, AppModel.PanelBlocks.cs, AppModel.Refresh.cs, Elevate.Core/Support/PanelFilter.cs |
| Navigation and layout | Views/PanelView.swift, PanelSidebar.swift, PanelHeader.swift | Elevate.App/Views/PanelSidebar.xaml and PanelView.xaml plus code-behind, Elevate.App/Shell/FlyoutWindow.xaml.cs |
| Summary and lists | Views/HomeView.swift, ActiveSection.swift, RoleListView.swift, TenantSection.swift, RoleRow.swift, ScopeRow.swift, AssignmentControls.swift | Elevate.App/Views/PanelItems.cs, PanelView.xaml and code-behind, Widgets.cs |
| Profile form | Views/ProfilePanelView.swift, ProfileRunContent.swift, RunProfileView.swift | Elevate.App/Views/RunProfileContent.xaml and code-behind, RunProfileWindow.xaml.cs, ProfileActions.cs |

Before styling, connect the new state to the existing scope tree, category collapse and keyboard traversal. On macOS inspect azureTree, scopeNodeKey, listRows and navigableRoles in AppModel+Panel.swift. On Windows review PanelBlocks, PanelItems and PanelView reconciliation. Remove the extra active block from tenant browsing without removing pending decisions or changing Active access.

### A. Shell and navigation

- [ ] Keep the user-resized window stable across routes. Use a cool slate sidebar, opaque graphite content, subtle separators, native fonts, adaptive light/dark colors and a tinted selection. Retain account management, settings, refresh, sign-in recovery, profile management and Quit through accessible controls.
- [ ] Order sidebar as Active access with count, All tenants, Quick access (starred roles and lightning profiles), then Tenants grouped by account. Render a favorite backed by a profile only once. Preserve deliberately created single-role profiles. Keep Add account and Settings anchored below the scrollable sidebar.
- [ ] Give tenants stable monograms and show the full account alongside the tenant in the content header. Keep that context visible while scrolling. Use existing safe pinned headers or a fixed header outside the scroller. For collisions, display distinguishing tenant/subscription IDs or enough of the resource path to disambiguate. Wrap long identifiers. Never require hover to identify a target.

### B. Role rows and Active access

- [ ] Show role title, privilege indicator, then scope name, scope type and source. Example: Owner / Security · Subscription · via Security Admins. Include the parent subscription for resource groups and resources, directory scope for scoped Entra roles, group membership vs ownership and target application for app roles. Preserve Azure hierarchy and subtree selection.
- [ ] Use restrained Activate buttons with blue hover and visible keyboard focus. Active rows show remaining time, a small ring where duration is known and Deactivate when supported. Honor existing disabled states. Use existing expiry thresholds. Pair urgency color with readable text.
- [ ] Show filled favorite stars persistently. Reveal an empty star on hover or focus without shifting layout. Provide keyboard and screen-reader access. No role right-click action or tooltip-dependent controls. Keep existing inline activation, quick activation, multiselect and approval flows.
- [ ] Use accurate labels for mixed counts. Do not label the default list Eligible. Keep sync/error indicators tied to actual refresh state. Distinguish no access, no filter matches, stale data and authentication failure.

### C. Profile activation

- [ ] Group by tenant and account, with checkboxes, full scope, assignment path and per-role duration. Keep scheduling, justification, tickets and policy-specific requirements. Use concise contextual messages for skipped, pending and approval-required entries.
- [ ] Anchor the footer with the actionable count and Activate N roles. Preserve per-entry outcomes and retry behavior. Disable double submission. Retain the existing validation and skip logic. Recheck eligibility at submission, including partial refreshes. A favorite must resolve to its intended account and scope.

## 4. Acceptance fixture and regression checks

Use a fixed clock. All rows below are synthetic. A and B are separate signed-in accounts. T1 and T2 are different tenant IDs. P and D are separate subscription IDs.

| Account / tenant | Role | Scope / path | State |
| --- | --- | --- | --- |
| A / T1 | Owner | P Production, direct | Active, 42 min |
| A / T1 | Owner | P Production, via Ops | Active, 18 min |
| A / T1 | Owner | D Development, direct | Eligible |
| B / T1 | Owner | P Production, direct | Active, 65 min |
| A / T2 | Owner | Security subscription, direct | Active, 28 min |
| A / T1 | Global Reader | Entra tenant-wide | Eligible, MFA |

- [ ] Also feed a second representation of the first instance from a refresh and its matching eligibility. Expected totals remain 6 All, 4 Active, 2 Eligible, 5 Azure and 1 Entra. A/T1 has 4 rows, 2 active. Searching Production under Active returns 3. Deactivating the first only targets its direct instance. Recalculate eligibility from authoritative data.
- [ ] For A/T1, All shows Entra (1) and Azure (3) with Production (2 active) and Development (1 eligible). Azure with All subscriptions shows those same three Azure identities. Production + Active returns two, Production + Eligible returns zero. Switching to All clears Production and leaves Eligible, showing Development Owner and Global Reader. Switching to B/T1 must never reuse A’s selection.
- [ ] In a separate fixture add RG-Networking Reader under Production and a management-group role. Confirm All and Azure have identical Azure row IDs under equivalent filters, scoped search finds the child, and Production excludes the management-group role. Verify a second subscription named Production cannot be selected by name alone.
- [ ] Exercise 1, 3, 4, 10, 11 and 100 subscriptions. Check expansion defaults, manual overrides across restart, temporary search expansion and restoration, independent tab recall per account/tenant, keyboard order, counts and sticky context during rapid scrolling. Verify reset recovers from an empty filter intersection.
- [ ] Test same display names with different IDs, absent metadata, active-only rows, scheduled start, missing expiry, failed refresh, propagation, lapse, pending approval, partial profile success and keyboard navigation after filtering. Verify favorites survive reload and never duplicate under profiles.
- [ ] Extend AppModelPanelTests, PanelFilterTests, AppModelPanelBlocksTests and PanelHelperTests where applicable. Add instance reconciliation tests in the appropriate model suites. Run from the repository root on the indicated hosts.

macOS:

```sh
(cd macos && swift test)
```

Windows with the SDK selected by windows/global.json:

```powershell
dotnet restore windows/Elevate.sln
dotnet build windows/Elevate.sln --no-restore -c Release
dotnet test windows/Elevate.sln --no-build -c Release
```

- [ ] On both native hosts, rapidly scroll a long list, favorite then scroll, right-click then scroll, expand Azure scopes, switch routes, resize, refresh and sleep/wake. Repeat with keyboard focus and an inline form open. No hangs, layout feedback, clipped actions, duplicate rows or window height jumps. Avoid feeding lazy content measurements back into the macOS window.
- [ ] Inspect light/dark mode, high contrast, keyboard-only use, VoiceOver/Narrator, Windows scaling and minimum supported size. Verify accessible names include role and scope. Capture sanitized screenshots of Active access, mixed All tenants, single-tenant Azure with multiple subscriptions, a filtered subscription and profile activation on both platforms.

## Delivery

Report changed files, identity strategy, any provider limits, automated results and native checks by platform. Include the screenshots and any outstanding failures. Mark untested hosts explicitly. Keep commits separable by model/tests, shell, role views and profiles. No release or deployment is part of this task.
