# Elevate • Tenant toolbar, access packages and role selection

**Agent assignment** — Implement the six screens below in native SwiftUI and WinUI. Start with the current checkout, compare against baseline f8ef36e and preserve unrelated changes. This brief stands alone. If working alongside the panel redesign, reuse its identity headers, filters, row IDs and styling. This brief supersedes its toolbar and selection illustrations. Leave Add account, sign-in permissions and provider authorization unchanged.

**Primary acceptance rule** — An eligible role remains selectable while active. Saving a profile includes that role. Activating the selection skips it. Both actions must clearly show which assignments they affect, including selections hidden by the current view.

## Reference screens

| Screen | What to reproduce |
| --- | --- |
| [01 Tenant toolbar](../../../generated_images/exec-18267206-eb55-4f1f-bbfd-c1b189d45d1a.png) | Labeled Packages and Select controls, account context, refresh and overflow |
| [02 Available](../../../generated_images/exec-87131d49-61ce-4ce7-adc0-4f7fc58265d0.png) | Tenant-scoped catalogue, descriptions and Request |
| [03 Requested](../../../generated_images/exec-9584aeaa-7047-451c-a633-90195e9d1916.png) | Pending approval versus delivery and conditional cancellation |
| [04 Assigned](../../../generated_images/exec-e89a50a6-ab43-41fd-99e3-b44bbed47588.png) | Assigned versus expiring and conditional re-request |
| [05 Multi-select](../../../generated_images/exec-676a82fa-c40f-4ead-8f9e-04e9b213af61.png) | Active Production Owner checked, Development Owner unchecked, one selection elsewhere |
| [06 Review selection](../../../generated_images/exec-5120ecf3-1d26-4809-860b-3db7d42ae72f.png) | Three selections across two accounts and tenants, two ready for activation |

Use actual data, platform typography and native icons. The examples use synthetic identities. Use one chevron per dropdown even where the illustration repeats it. Retain privilege indicators in selection mode. Show package details or approval times only when data exists. Provide a Declined view consistent with Requested. Do not add an inactive disclosure arrow.

## 1. Establish state and action tests first

- [ ] Trace current selection, profile save, activation, keyboard shortcuts and tenant routing before changing the views. Add failing tests for the fixture below on both platforms. Keep one selection model shared by browse, review and footer.
- [ ] The search setters in macOS AppModel.swift and Windows AppModel.cs currently clear selection. Preserve the selection during query edits and clearing, kind/status filters, subscription changes, scrolling, collapse, tenant switches and review navigation. Reset stale keyboard highlights separately. Inspect any other selection-clearing paths and update tests that assert the superseded behavior. Never restore a selection across a new sign-in session.
- [ ] Preserve RoleKey identity including signed-in identity, tenant, typed scope and role definition. Use stable provider identifiers to distinguish multiple paths to the same scope. Save the underlying eligible target rather than a temporary active assignment or its remaining time. If the model cannot resolve distinct paths safely, expose that limitation and prevent ambiguous submission. Never choose by display name or list position.
- [ ] Derive the full saveable selection and the immediately actionable subset separately. Reuse existing selectionToActivate / SelectionToActivate and eligibility rules. Revalidate before submission. Neither action may silently substitute a new role or add a newly actionable target after review. If the set changes, update counts and require review again.
- [ ] On a stale refresh, keep unresolved entries visible for review. Explain unavailable targets and allow removal. Block the affected submission until resolved. Remove invalid account references on sign-out. Never treat an active-only, permanent or view-only assignment as evidence of repeatable eligibility.

| Eligible target state | Save in profile | Activate now |
| --- | --- | --- |
| Idle | Yes | Yes, subject to existing policy |
| Active | Yes | Skip, leave remaining time untouched |
| Scheduled, pending approval or provisioning | Yes | Skip, explain state |
| Failed, still eligible and retryable | Yes | Allow retry |
| View-only or no reusable eligibility | No | No |

## 2. Tenant toolbar and package navigation

- [ ] Show the tenant monogram, name and signed-in account. Place icon-and-label Packages and Select controls alongside Refresh and More. Keep tenant actions in More. At narrow widths move labeled controls to a second line before truncating identity. Avoid tooltip-only interactions.
- [ ] Respect the existing availability gate for Packages. Bind each All tenants entry point to its own account and tenant. Do not invent an aggregated package catalogue. Preserve prior role query, filters, scroll position and focus when returning. Keep the window footprint stable across routes.
- [ ] In Access packages use Back, page title, Info, Refresh and More. Show tenant and account above a persistent package search and four counted tabs. Move the explanatory Entra text to Info. Keep errors, missing consent and access restrictions visible. Show real last-successful sync information in the footer. Avoid duplicate refresh controls.
- [ ] Use the existing per-tenant catalogue, request and assignment data. Compute counts from the same unfiltered tab collections as the rows. Search within the selected tab. Distinguish loading, genuinely empty, no matches, restricted access and stale results. An unavailable count must not display as zero. Ignore responses arriving after a tenant change. Preserve polling, pagination and cancellation safety.

| Tab | Required behavior |
| --- | --- |
| Available | Show name and short description. Offer Request only where allowed. Keep held or in-flight state labels where the catalogue already includes those packages. Open the existing policy and questions form. |
| Requested | Show current state and available timestamps. Use amber for pending approval and blue for delivery. Allow Cancel request only for cancellable states. Disable while pending and surface failures. |
| Assigned | Show delivered assignments and actual expiry, including indefinite access. Reuse the existing expiring-soon rule. Offer Request again only when supported and the exact requestable package can be resolved. |
| Declined | Preserve denied, failed and canceled outcomes as distinct labels. Show reasons when available. Follow existing retry rules, including no retry on canceled rows where currently disallowed. |

- [ ] On successful request show Requested. Back from an unsubmitted form restores the previous tab. Escape clears the focused query before stepping back through form, package list and roles. Keep package requests separate from role activation and profile selection. Test errors and double-clicks with fake providers.

## 3. Selection and review

- [ ] Select replaces tenant actions with a global count, Clear and Done. Clear unchecks everything and remains in selection mode. Done exits without saving or activating. As a proposed safeguard, confirm discarding a nonempty selection on exit. Back from review always restores the prior selection and list position.
- [ ] Hide favorite controls and per-row actions while selecting. Retain privilege, MFA, policy, active state, duration and scope. Use legible empty checkboxes, blue checks and a subtle selected surface. Click a row or press Space to toggle exactly once. Disable quick activation and Return-to-activate in selection mode. Keep disclosure and checkbox actions separate.
- [ ] Parent checkboxes use unchecked, mixed and checked states. Apply bulk changes to selectable descendants matching the current filters, including collapsed matching descendants. Preserve other selections. Expose the affected count and retain labels for subscription, resource group and source path.
- [ ] Anchor the selection footer. Show selected, ready and skipped totals by reason. Indicate offscreen selections hidden by another tenant or filter without double-counting. Offer Review selection. Keep Save as profile and Activate N roles similar in width. With zero selections disable both. With only active eligible roles, emphasize Save as profile and disable activation. Do not show a misleading Activate 0 roles label.
- [ ] Review lists every selected target grouped by account and tenant with full scope, source, status and policy requirements. Users can deselect rows and see totals update. Keep title and action bar fixed. Screen readers should announce role, account, scope, status and selection. Saving opens the existing profile form with all selected eligible entries. Never send an activation request while saving.
- [ ] For cross-tenant activation include review in the existing confirmation flow. Do not submit from the browse screen on the first click. Keep existing justification, duration, MFA and approval checks. Show per-entry outcomes and preserve retryable failures. Do not repeat a submission on refresh or navigation.

## 4. Code map

Paths are relative to macos/Sources/ElevateApp and windows/src. Inspect the current checkout for renamed files. Extend existing routes and models to avoid duplicating selection state.

| Area | macOS | Windows |
| --- | --- | --- |
| Toolbar, routing and footer | Views/PanelHeader.swift, PanelView.swift, TenantSection.swift, App/PanelSelection.swift | Elevate.App/Views/PanelView.xaml and code-behind, PanelItems.cs, Elevate.App.Model/ViewModels/PanelSelection.cs |
| Package flows | Views/AccessPackagesView.swift, RequestPackageView.swift, App/AppModel+AccessPackages.swift | Elevate.App/Views/AccessPackagesContent.xaml and RequestPackageContent.xaml with code-behind, Elevate.App.Model/ViewModels/AppModel.AccessPackages.cs |
| Selection and navigation | App/AppModel.swift, AppModel+Panel.swift, AppModel+Selection.swift, Views/RoleRow.swift, ScopeRow.swift, AssignmentControls.swift | Elevate.App.Model/ViewModels/AppModel.cs, AppModel.Panel.cs, AppModel.Selection.cs and Elevate.App/Views/PanelView.xaml.cs |
| Profile and activation | Views/SaveProfileView.swift, App/AppModel+Profiles.swift, AppModel+Activation.swift | Elevate.App/Views/SaveProfileWindow.xaml and code-behind, Elevate.App.Model/ViewModels/AppModel.Profiles.cs and AppModel.Activation.cs |

## 5. Reproducible acceptance fixture

Use fake providers and a fixed clock. Give every account, tenant and subscription distinct IDs. Each listed role has an eligible record. Active entries also have a matching assignment.

| Account and tenant | Role and scope | State | Selected |
| --- | --- | --- | --- |
| sam@example.com · Reothor Lab | Owner · Production subscription | Active 2h 15m | Yes |
| sam@example.com · Reothor Lab | Contributor · Production subscription | Eligible | Yes |
| sam@example.com · Reothor Lab | Reader · Production / RG-Networking | Eligible | No |
| sam@example.com · Reothor Lab | Owner · Development subscription | Active 3h 20m | No |
| sam@example.com · Reothor Lab | Reader · Development subscription | Eligible | No |
| ops@example.com · Lyse AS | Security Administrator · Entra tenant-wide | Eligible, MFA | Yes |

- [ ] Select the Lyse entry, switch to Reothor Lab and check both Production roles shown in screen 05. Expect 3 selected, 2 ready, 1 already active and 1 selected in another tenant. Search Contributor. Expect 1 visible selection and 2 hidden. Clear search and open review. Verify the exact three entries from screen 06.
- [ ] Save, reopen and verify three profile entries, including Production Owner and excluding Development Owner. Assert zero provider activation calls. In a separate run, activate and verify only Contributor and Security Administrator reach the normal flow. Both Owner timers remain untouched.
- [ ] Select both active Owners alone. Verify profile creation works, the two subscriptions stay distinct and activation is disabled. Repeat with scheduled, pending, view-only and retryable roles. Test same labels across accounts, refresh during review, removed tenant, collapsed branches and cancellation.
- [ ] Package fixture has three requestable catalogue rows, two in-flight requests (one cancellable), two delivered assignments (one near expiry) and no declined requests. Verify visible counts and actions. Then add denied, failed and canceled cases. Exercise search, request form return, successful submission, cancellation failure, unavailable catalogue and late results from another account.

## 6. Verification and delivery

Extend AppModelSelectionStateTests, AppModelProfileTests, AppModelPanelTests and package model tests on both platforms. Include macOS AppModelSelectionTests and AppModelAccessPackagesTests, and Windows AppModelAccessPackageTests. Run from the repository root on the corresponding host.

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

Verify rapid scrolling after hovering, favoriting, right-clicking, selecting, filtering and returning from review. Preserve the previous freeze fixes. Avoid feeding scrolling content measurements into window sizing. Test light/dark appearance, keyboard-only use, high contrast, VoiceOver/Narrator, minimum width and enlarged text. Use synthetic data and mocked operations throughout.

Deliver a file summary, native screenshots for all six states plus all-active selection, test results by platform, and explicit gaps. Keep changes separable by selection model, toolbar/packages and review UI. No release, deployment or live access changes.
