# 05 · Elevate profile management

Implement the native macOS and Windows profile experience using Elevate UI Design System v1.0. Start with this brief and the included system reference. Reconcile the working branch with reviewed baseline f8ef36e. Preserve unrelated work. This is a design proposal. Keep provider authorization, activation and assignment ownership rules intact.

**A profile is a reusable selection. A run records specific assignments.** Saving, editing, unpinning or deleting a profile must never change current privileges. Only an explicit operation on a verified assignment can end its access.

## Screens and review findings

| Reference | Implementation direction |
| --- | --- |
| [01 Save as profile](../../../generated_images/exec-784291c7-0588-4cf4-a06e-49f158bc52a6.png) | Replace the name-only summary with account, tenant, typed scope and source. Separate current status from proposed next-run duration. Add optional pinning. |
| [02 Profiles](../../../generated_images/exec-bae88b30-2004-4d3c-bab2-0d69e6b6e8f5.png) | Preserve the existing split editor. Separate personal and published profiles. Put Run and Add roles near their targets. Keep Delete in More. |
| [03 Add roles](../../../generated_images/exec-2c04760b-81c4-427b-be44-29440f29230c.png) | Show existing entries as included. A currently active eligible role on another subscription remains selectable. |
| [04 Deactivate roles](../../../generated_images/exec-bdd70fe3-2c38-45bc-ac1e-1fd7ba35a102.png) | Select a specific historical run. Show its ownership boundary and overlap warnings. Only count checked, verified targets. |

Reviewed the repository tutorial screenshots manage-profiles.png, windows-manage-profiles.png and save-profile.png and both native implementations. The mockups are independent examples. The picker is an optional edit, not history for the pictured run. Follow the rules below for behavior. Use real privilege flags, time zones and status values. Make Done neutral when Run is emphasized. Honor native window controls and text scaling.

## A. Creation and save

- [ ] Enter from selection, cross-tenant review or New profile. Use a draft until initial creation succeeds. New profile may start empty. Require a nonblank name, show an Add roles empty state and disable Run for an empty profile. Cancel abandons the draft without leaving an unwanted profile.
- [ ] Use the full eligible selection, including active, pending and scheduled entries. Never source saved entries from the filtered activation subset. Group by account and tenant. Keep duplicate names distinct by actual identity, tenant, typed scope and role definition. Preserve source paths when identifiable. Flag ambiguous targets for resolution instead of choosing by name.
- [ ] Resolve the proposed duration from the entry override, then remembered duration, then policy default. Cap it at the current policy maximum. Never derive it from time remaining. Preserve default behavior for untouched values. Explicit changes in the create form must reach storage. The current macOS saveProfile(name:keys:) derives durations from memory, so a UI-only change would lose overrides. Revalidate policy before running.
- [ ] Saving has no activation side effects. Preserve the draft, focus, calling selection and duration edits on a rejected save. The current macOS SaveProfileView unconditionally exits after calling a fallible save method. Check its returned profile before leaving. Verify Windows behavior too. Reject case-insensitive published-name collisions on create and rename, show the reason next to the name and keep the editor open. Never overwrite an existing personal profile by matching a name.
- [ ] Pin to Quick access is optional. Respect the shared personal pin cap from the model, currently four. If full, explain the limit and offer Save without pinning. If pinning fails after creation, keep the saved profile and report its actual status. Prevent duplicate submissions.

## B. Library, editing and shortcuts

- [ ] Keep Manage profiles discoverable from Quick access and the existing profile menu. Search by name, retain a stable selection by ID, separate My profiles from Organization and provide clear empty/no-match states. Preserve personal ordering. Disable reorder during search and prevent moves into published entries. Offer a keyboard alternative to drag.
- [ ] Personal edits retain autosave. Name commits on Return or focus loss. Show Changes saved only when confirmed. On error preserve the draft and offer retry. Done closes the editor after pending edits finish. Run opens the existing activation review with committed values. Do not run an old name or stale target set after a rejected edit.
- [ ] Keep each role's scope visible under its name, including parent subscription for nested resources. Removing a row changes profile membership only. Name the role and scope in accessible control labels. Confirm deletion of a personal profile by name, identify any shortcut impact and explicitly state current access remains unchanged. Default focus to Cancel.
- [ ] One personal pinned single-role entry appears once as a favorite in Quick access. Keep it editable in the manager. Preserve deliberately named and shortcut-bound profiles on unpin. Preserve existing favorite cleanup semantics. Do not charge managed pins to the personal quota. Recheck the sidebar when a profile changes from one to multiple entries or back.
- [ ] Preserve the single global shortcut target. Show its actual key combination or a Settings link when unconfigured. When reassigning, name the previous target and ask before replacing it. Deleting the target must not redirect the shortcut to a different profile.
- [ ] Published profiles show organization attribution and a read-only role list. Remove editing, pin, delete and reorder controls. Preserve permitted local shortcut assignment and run-time duration adjustments. Never persist an edited personal copy automatically. Explain unresolved entries, removed tenants and managed-policy refreshes. No silent fallback to a similarly named role.
- [ ] Add roles searches across accounts, tenants, subscriptions, role names and paths. Retain checked candidates through filtering. Count only new targets. Preserve existing entry order and durations. Cancel leaves the profile unchanged. Confirm changes only once.

## C. Run history and deactivation

- [ ] Distinguish Run, Delete profile and Deactivate roles from run in wording and placement. The run picker identifies the captured name, date, local time and zone. Use the run ID internally. Never derive deactivation candidates from today's profile entries.
- [ ] The existing run snapshot stores owned assignments. The mockup's “Already active before run” row requires explicit evidence of a skipped target. When that evidence is absent, omit the row and retain the explanatory line. Never infer it from current access or add it to the actionable snapshot.
- [ ] Preserve provider identity, original activation interval and current state checks. Treat completed, expired, replaced, unresolved and minimum-period-blocked assignments separately. Use existing domain rules. Explain blocked items and when they become available. If a refresh changes ownership or readiness, recompute and review again.
- [ ] Warn by name when another profile uses a target. Proposed default is to leave shared targets unchecked. Explain that ending this assignment can interrupt other work. An overlap in definitions alone cannot prove another run owns the same assignment. Keep unchecked items available for a later pass.
- [ ] Disable destructive submission offline, while running or with zero verified choices. Use the actual count, neutral Cancel and explicit destructive verb. Show per-entry results. Retry only unresolved attempts that remain selected and verified. Preserve failures across refresh. Never repeat a completed operation.

## Code map

Paths below are relative to macos/Sources/ElevateApp and windows/src. Inspect current callers before changing them.

| Area | macOS | Windows |
| --- | --- | --- |
| Create and pick | Views/SaveProfileView.swift, AddRolesPicker.swift | Elevate.App/Views/SaveProfileWindow.xaml and code-behind, AddRolesDialog.cs |
| Manage and navigate | Views/ManageProfilesView.swift, PanelSidebar.swift, ProfilesRow.swift | Elevate.App/Views/ManageProfilesWindow.xaml and code-behind, AllProfilesFlyout.cs, PanelSidebar.xaml.cs |
| Model | App/AppModel+Profiles.swift, AppModel+ManagedProfiles.swift | Elevate.App.Model/ViewModels/AppModel.Profiles.cs, AppModel.ManagedProfiles.cs |
| Run and end | Views/ProfileRunContent.swift, DeactivateProfileView.swift, App/AppModel+ProfileRun.swift, AppModel+ProfileDeactivation.swift | Elevate.App/Views/RunProfileContent.xaml.cs, DeactivationWindow.cs, Elevate.App.Model/ViewModels/AppModel.ProfileRun.cs and AppModel.ProfileRuns.cs |

## Acceptance fixture and delivery

Use fake providers, a fixed clock and distinct IDs. Test both hosts with matching data.

1. sam@example.com has Production Owner active with 42 minutes remaining and Production Contributor eligible in Reothor Lab. ops@example.com has eligible Security Administrator in Lyse AS. Select all three. Save Incident response with one-hour proposed durations. Reopen and verify all three targets, zero provider writes and unchanged Owner expiry. Change one proposed duration and verify it survives reopen within policy.
2. Attempt to save as SOC baseline when that name is published. Test case variations. Verify the editor and selection survive. Correct the name and save exactly once. Test full pin capacity, switching a shortcut, an unavailable tenant, a renamed favorite and a managed profile with zero resolved entries.
3. In an independent edit add active Development Owner. Production Owner remains included. Search, clear and confirm only one addition. Verify both Owners retain distinct scopes. Deleting the profile or removing either entry sends no access operation.
4. For the original three-entry run, Owner was already active. Contributor and Security Administrator were created by this run. SOC baseline also references Security Administrator. Leave it unchecked. Verify only the captured Contributor instance is targeted. Repeat after editing the profile, replacing an assignment, changing the selected run, going offline, and a partial failure.
5. Verify no clipping with long account names, large inventories, small windows, text scaling, light and dark themes. Exercise keyboard navigation, focus restoration, assistive technology, rapid scrolling and profile search during refresh.

Extend AppModelProfileTests, AppModelProfileRunTests, ProfileDeactivationTests and the managed-profile and selection suites. Run (cd macos && swift test) on macOS and dotnet test windows/Elevate.sln -c Release on Windows. Report actual outcomes and skipped checks per platform. Supply sanitized screenshots of the four examples, published read-only state and rejected save. Do not perform live privilege changes or deploy.
