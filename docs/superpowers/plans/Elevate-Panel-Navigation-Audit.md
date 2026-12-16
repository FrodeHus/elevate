# Elevate · Which dialogs belong in the panel?

## Implementation assignment

Implement the recommendations below in both the macOS and Windows desktop clients. Use this document as the implementation brief and acceptance checklist.

1. Review the latest main branch and the working branch before editing. Identify completed or overlapping changes, especially in requests and approvals. Preserve existing work and implement only the remaining gaps.
2. Follow [Elevate UI Design System v1.0](../../design/Elevate-UI-Design-System-v1.0/README.md). Reuse existing panel components, navigation and state handling. Keep unrelated redesigns out of scope.
3. Preserve authentication, authorization, activation behavior and provider contracts. Keep the external surfaces and fallback routes described below.
4. Maintain stable panel dimensions, navigation history, drafts, selection, scroll position and keyboard focus.
5. Follow the implementation sequence below. Add regression tests for each phase. Remove obsolete dialog implementations only after verifying every entry point has migrated or retains an intentional fallback.
6. Report what changed, any deviations and their rationale, and which dialogs remain and why. List test results and untested scenarios separately for macOS and Windows.

## Audit background

Source review · 15 December 2026 · macOS and Windows desktop clients

Reference snapshot origin/main at ef4ad7b, including Settings and accounts. The local main checkout was at 29d7ced. Requests and approvals was being edited during this review. Recheck its current UI before assigning work. This is a source audit and implementation recommendation. No native runtime behavior was tested.

## Decision

An action launched in the panel should normally finish there. Use a dedicated panel page for a task with its own draft. Use a compact inline confirmation for a single consequential choice. Preserve native authentication surfaces and a fallback for operating-system entry points that cannot reliably present the panel.

The macOS PanelRoute enum and RouteWindow switch describe 11 window routes. Windows has ten equivalent app-owned window flows, including the independently created DeactivationWindow. Windows discovery already uses Settings. These are route counts, not counts of simultaneous windows or modal prompts.

## Route inventory and proposed destinations

| Flow | Source behavior | Recommended destination |
| --- | --- | --- |
| Discover tenants | macOS Settings embeds it, sidebar opens a window. Windows routes both into Accounts. | **First fix.** Route the macOS identity menu through Settings → Accounts → Discover tenants for that identity. Back restores the caller. Retire the redundant window route after checking all callers. |
| Add tenant | Separate entry form on both hosts. | Accounts → account → Add tenant. Show the account above the ID/domain field. Keep errors beside input. |
| Save as profile | Selection footer opens a separate form on both. | Review selection → Save as profile. Reuse the selection, show scope and next-run duration, preserve active eligible entries. Back retains checks and save errors preserve edits. |
| Activate selection | Both can jump from review into a window, including when only one target is actionable. Regular single-role activation is already inline. | Continue on the review page with duration, reason, policy fields and results. Preserve skipped rows. Use the inline editor for ordinary single-role clicks. |
| Approve or deny | Separate decision windows at this snapshot. | Coordinate with package 07. Open a request detail page in To review, show the reason and scope, then an explicit decision. A request disappearing never selects its neighbor. |
| Run profile | Sidebar runs already support the panel. Manager and global shortcut paths can open a window. | Reuse the existing profile run content. Return to the same profile after review. Preserve explicitly requested valid quick runs. Keep a fallback for global shortcut presentation. |
| Deactivate roles from run | Separate run review window on each host. | Profile → Run history → Review deactivation. Use full panel width. Bind run and assignment IDs, keep overlap warnings and require an explicit final action. Do not use a small yes/no prompt for several targets. |
| Manage or edit profiles | Separate two-column manager, minimum 680 wide on macOS, initial 760 on Windows. | Reuse the Settings-style sidebar swap for the profile library and detail. At narrow widths navigate list → editor. Keep this window until the adaptive editor is ready. |
| Configure known roles | Separate tabbed editor, 560 wide on macOS and 600 on Windows. | Tenant → Known roles. Use full width, stacked Azure resource IDs and role inputs, and the existing Entra, Azure and Groups categories. Retain unverified labels, search and drafts. |
| Add account | Dedicated chooser leading to interactive sign-in. | Show the chooser and configuration in the panel. Keep native Microsoft sign-in, broker, browser and system authentication surfaces external. Move only after testing return and cancellation. |
| Change account registration | Account-specific window. Default-registration settings already live in the panel on the reference snapshot. | Accounts → selected account → Registration. Keep the account-specific operation separate from the default. Reauthenticate through existing mechanisms and preserve the original binding on failure. |

## Smaller surfaces

- **Add roles to a profile** currently uses a macOS popover and Windows AddRolesDialog. Move the searchable multi-select picker into an editor subpage. Back discards only picker changes. Add N roles returns to the editor with prior draft and scroll position.
- **Shared-app disclosure** is a SwiftUI confirmationDialog from Setup and Settings and a Windows ContentDialog. Give it a full in-panel review step with the existing terms, consent requirement and explicit Use shared app action. InlineConfirm.swift documents a macOS panel focus-loss hazard. Verify this path on hardware. The source comment alone does not prove a current failure.
- **Sign out, remove tenant, discard selection and delete profile** already use inline confirmations in parts of macOS. Windows uses host-bound ContentDialogs. Keep explicit confirmation, scope, consequences and Cancel as the default. Windows can retain accessible host-bound confirmations. When moving the macOS manager, replace its native delete and shortcut-reassignment dialogs with inline confirmations. Preserve the shortcut target name.
- **Keep lightweight menus and popovers** for All profiles quick access, subscription filters, tenant issues, help, date and duration choices. A secondary action that starts a workflow should dismiss its popover before routing. No tooltip-only actions or role context menus.
- **Keep external** the browser, Microsoft authentication UI, MFA, OS permission prompts and system settings. The macOS AuthAnchorWindow is authentication infrastructure. Do not remove it as an unused dialog.

## Implementation sequence

1. Fix macOS discovery parity and shared-app disclosure. Verify the sidebar and Settings paths use the same state. Reuse existing navigation and inline confirmation patterns.
2. Introduce a small return-state model for nested pages. Store originating route, stable target IDs, filters, checked roles, scroll anchor and focused control. Keep drafts and pending operations above transient view lifetimes. Then migrate Add tenant, Save as profile and activation review. Coordinate approval routing with the current requests work.
3. Adapt profile management, Add roles, run review and deactivation as one connected flow. Follow with Known roles. Use a single scrolling body and a pinned action footer. Temporarily replace the sidebar or use full width where needed. Never resize the host to fit a form.
4. Move account setup and registration last. Windows FlyoutWindow hides on deactivation. macOS MenuBarExtra can disappear on focus loss. Preserve drafts in memory during browser or broker handoff. Restore the right page on return, never resume a write automatically. Keep detached fallback for notification or shortcut launches until both cold and warm opens work reliably. Never replace an unrelated unsaved draft.
5. Remove unused window wrappers and obsolete route cases only after all entry points use the new destination. Update Windows visual-check launch routes and macOS route restoration behavior. Keep provider, sign-in and authorization semantics unchanged.

## Code map

| Area | macOS under macos/Sources/ElevateApp | Windows under windows/src/Elevate.App |
| --- | --- | --- |
| Routing and lifetime | App/PanelRoute.swift, App/ElevateApp.swift, Views/RouteWindow.swift, Views/PanelView.swift | App.xaml.cs, Shell/FlyoutWindow.xaml.cs, Shell/DialogWindows.cs |
| Accounts and discovery | Views/IdentitySection.swift, SettingsView.swift, TenantSheets.swift, SharedAppConsentDialog.swift, InlineConfirm.swift | Views/SettingsView.xaml.cs, PanelMenus.cs, TenantWindows.xaml.cs, SharedAppConsent.cs |
| Review | Views/ReviewSelectionView.swift, ActivationView.swift, ApprovalsSection.swift, DecisionView.swift | Views/PanelView.xaml.cs, ActivationWindow.xaml.cs, DecisionWindow.xaml.cs |
| Profiles | Views/ProfilesRow.swift, ManageProfilesView.swift, AddRolesPicker.swift, ProfileRunContent.swift, DeactivateProfileView.swift | Views/ProfileActions.cs, ManageProfilesWindow.xaml.cs, AddRolesDialog.cs, RunProfileContent.xaml.cs, DeactivationWindow.cs |

## Acceptance checks

- Enter each workflow from every available caller. Verify one panel, stable size, one Back step at a time, and Escape canceling the nearest transient layer. No duplicate window on repeated clicks.
- Use minimum supported size, 630 × 650 and wide layouts. Test long account names, 100 subscriptions, large text, keyboard-only navigation, VoiceOver and Narrator. Scroll after hover, favorite toggles, search and dismissals. Verify no freeze or focus jump.
- Filter three selected roles across two tenants to one visible result. Keep all three for profile save. Skip the already active role during activation. Cancel, retry a rejected save, and return to the original selection.
- Lose focus during sign-in, cancel MFA, finish authentication, reopen the panel and test cold notification launches. Never resubmit on focus return. Revalidate identity, exact assignment and policy after refresh. A stale target must never silently switch to a sibling.
- Test sensitive operations using fixtures. Preserve confirmations for removal, replacement, withdrawal and approval. Show partial results and retry only confirmed failures.
