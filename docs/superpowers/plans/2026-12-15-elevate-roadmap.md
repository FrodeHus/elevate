# Elevate 10 · Integrated desktop roadmap

15 December 2026 · macOS and Windows · Design system 1.0

Start with the small 01 follow-up on the existing branch. Keep its assignment storage, scope tree, active and browse projections, Quick access and platform-specific work. Review the merged branch before building later changes. Older briefs refer to f8ef36e for historical context. Never reset the current checkout to that revision.

## Findings that change implementation

Review basis — main at 86ad241 and worktree-elevate-panel at 81d6b7d. Findings are from source inspection. Recheck paths after merge.

| Finding | Evidence | Action |
| --- | --- | --- |
| Filtering discards checked roles | Both AppModel search setters clear selection. Selecting another tenant already preserves it. | 01 keeps the set and invalidates stale highlights. Surface hidden counts and review all targets together. 03 owns the full selection UI. |
| A rejected save appears successful | Both SaveProfile methods return an optional result for a managed-name refusal. SaveProfileView.swift and SaveProfileWindow.xaml.cs close unconditionally. | 01 checks the result and retains the draft. 05 extends that behavior to durations and pinning. |
| Toolbar labels differ | macOS uses a box icon, Windows says Access packages…, both Select controls are icon-only. | 01 uses Packages and Select. 03 adds the selection-mode controls. Maintain identity, policy and capability checks. |
| Identity work already exists | The panel branch introduces ActiveStore, instance tests and browse projections. Earlier briefs describe the older one-value store. | Reuse and stress-test the new model before proposing further migration. Audit every action, notification and profile run for exact-instance targeting. |
| Extension can end live access | Package 04 describes removal followed by a new request. The 09 quick path conflicts. AppModel.swift and Windows App.xaml.cs route expiry Extend through quick activation. AssignmentControls.swift and PanelView.xaml.cs also expose quick extension. | 04 owns explicit replacement intent and dispatch checks. All entry points, including legacy notification actions, open review. No automatic replacement. The integrated 09 brief and prototype reflect this decision. |

## Recommended integration order

Package numbers identify scopes. The following order accounts for shared code. Each row can land as a pair of native changes with common fixtures. Keep a single owner for shared model files in each change.

| Order | Scope and dependencies | Deliverable and exit condition |
| --- | --- | --- |
| A | 01 final pass + design system | Apply the short follow-up. Preserve instance identity, stable panel and visible selection totals. Record the exact merged revision. Verify P01–P05. |
| B | 04 dispatch safeguards after A | Separate activate, extend, deactivate, withdraw and cancel schedule at the coordinator. Guard every entry point, including hotkeys, notification callbacks and legacy payloads. Reject ambiguous or changed targets. Verify A01–A04 before connecting new actions. |
| C | 02 → 06 → 08 account flow after A | Share one method resolver. Configure a default, handle overrides, and route first launch into the existing chooser. Reuse scoped errors from the feedback contract. Verify C01–C04. |
| D | 03 → 04 forms → 05 profiles after A and B | Finish package tabs and selection, share one review and policy form, then wire profile creation, editing and run history. Verify S01–S05. |
| E | 07 after B and D | Split personal requests and approver decisions, preserve context and validate live stage. Reuse tenant and registration identity from C. Verify R01–R03. |
| F | 09 after C, D and E | Integrate scoped notices, retry handling, notification preferences, lifecycle and routing across all destinations. Verify N01–N04. |
| G | Cross-platform acceptance | Run X01–X03 and applicable package tests. Record results separately per host. Resolve safety regressions before release. |

C can proceed alongside B and D after A. Define the shared notice fields and destinations during A so each slice emits structured outcomes. Defer OS scheduling and delivery work until F. Separate package browsing in 03 can proceed independently once the tenant header is stable.

## Cross-package decisions

Use this section for conflicts between briefs. Respect provider authorization, organizational policy and platform accessibility. Use the included standalone design system for shared components. Prefer written rules to mockups. Keep existing branding assets, including the original double-chevron app icon. Earlier raster illustrations are layout references. Prototype controls, sample IDs, timings, fixture validation and fake retries never ship.

### Navigation and identity

- Keep Active access, All tenants, Quick access and Tenants grouped by account. Active access opens Active by default. Package 07 divides the current sections into Active, My requests and To review. Count only active instances in the sidebar. Keep the approval indicator separate. Package requests stay under Packages → Requested.
- In browse, default to All kinds and Status All. Group Azure by subscription within account and tenant. Azure alone adds a subscription picker. Retain actual management-group and nested resource paths. Keep active rows in browse and in Active access. Never duplicate the same instance within one view. Status Eligible shows immediately unassigned eligible targets. A filtered-out active eligible role stays selected.
- Use RoleKey for the reusable entitlement and provider identifiers for distinct eligibility paths and live assignment instances. Include identity, tenant, kind and request ID in review keys. Distinguish source path and subscription even when labels coincide. Only link request and assignment records through provider evidence. Where ambiguous, show context and disable the affected action.
- A star toggles a favorite. Show it once in Quick access. Keep deliberately named single-role profiles editable. Preserve shared pin limits and the global shortcut. No role context menus or tooltip-dependent actions.

### Selection, execution and recovery

- Package 03 owns selection. Clear explicitly empties it. Done exits selection. Confirm discarding nonempty work. Show hidden selections, preserve unrelated checks under bulk filtering, and remove invalid identities on sign-out. One review lists all targets, including skipped items. Use the same review for 04 activation, with policy fields for actionable items only.
- Save includes eligible active, scheduled, pending and provisioning targets with repeatable eligibility. Exclude active-only, permanent and view-only rows without such eligibility. Store intended duration, never remaining time. A run captures specific assignments. Saving, editing, unpinning or deleting a profile does not change current access.
- An ordinary activation must issue zero deactivation calls. If state changes during preflight, refresh the review. Replacement requires exact live identity, an initially unchecked acknowledgement, Cancel focus and the deliberate “End and request again” action. A stale alert cannot become reactivation. Preserve the ordinary quick path for unambiguous inactive targets with valid inputs.
- A grant and verified resource availability are separate states. Refresh unknown outcomes before retry. Retry only confirmed failures. Never replay approved, pending or successful siblings. Keep a blank reviewer reason per new decision, preserve drafts on recoverable errors, and require nonblank denial reasons.

### Accounts and communication

- Package 02 owns method availability and registration-specific sign-in. Package 06 owns changing defaults, managed settings, account overrides and tenant discovery. Package 08 owns entry and landing only. Keep Add account independent of the availability of an admin consent URL. Shared registration requires explicit disclosure. Recheck policy before commit. Never infer live permissions from the sign-in label.
- An explicit default change lists only inheriting accounts. Keep pinned and tool sessions intact. Registration changes require deliberate submission. Profile-name autosave remains a separate behavior.
- One app-wide banner for shared outages. Put other issues beside the relevant input, assignment, account or provider. Preserve critical failures until acknowledged or reconciled. Keep updates and notification preferences in Settings → General. Notification privacy is proposed for fresh installs. Preserve upgrade preferences, while applying the extension review rule to every install.
- Deep links resolve current data after startup. Fall back to scoped inspection when identity, stage or validity is uncertain. Rebuild pending notification content after privacy changes. Never expose reasons or diagnostic data in OS alerts.

## Evidence for handover

Use the acceptance matrix supplied with package 10. Start each host at Untested. Record the commit, OS, fixture, actual outcome and a sanitized screenshot or log per check. A passing HTML interaction test does not establish native parity. Use fake providers, synthetic identities and platform test notifications. Do not perform live activation, deactivation or tenant changes for acceptance.

Run (cd macos && swift test) on macOS and dotnet test windows/Elevate.sln -c Release from the repository root on Windows. Run relevant CLI tests when shared assignment storage changes. Check provider fixture coverage, accessibility and notification launch manually on the relevant host. Report failures and untested paths by name.
