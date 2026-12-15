# Elevate 06 · Settings and accounts

Implement on macOS and Windows. Open Elevate-Settings.html locally and use design-system/README.md and tokens.json for the shared visual rules. The prototype embeds the original Elevate app icon. Use the existing platform artwork in production. Its sample identities, version and policies are illustrative.

## Try the design

- Open Accounts, search for Lyse, clear the search and choose Discover tenants under sam@example.com. Select North Lab and track it. Only Sam’s list changes.
- In App registration, cancel once and then try Change registration. Check the new sign-in message on Sam’s account. The unrelated warning for ops@example.com stays separate.
- Switch appearance on any page. Reset clears all preview state. System actions, external links and native dialogs show explanatory text in the footer. The example client ID is prefilled for demonstration only.

## Implementation order

1. Replace the scrolling Settings form with a temporary settings sidebar and one scrollable detail area. Preserve the panel frame, previous route, selected account and tenant IDs, filters, search, list offset and keyboard focus. Back to roles restores the previous view. In narrow layouts use a category list followed by a detail page with Back. Keep titles visible, allow wrapping and avoid horizontal scrolling. Hide Organization when no policy is present.
2. Build the account list from the existing model. Search account names, tenant names, domains and IDs. Keep parent identity visible with each match. Maintain independent loading, stale, failed and signed-out states per account. Place Sign in beside the affected account. Add account opens the existing sign-in chooser. Manage exposes account-specific registration and sign-out. Keep these commands keyboard accessible without hover, right-click or custom tooltips.
3. Scope discovery to one account. Show available and already tracked tenants separately, distinguish duplicate names with domain or ID and mark home and pinned tenants. Filter by policy. Search preserves selection and the action counts all checked items. Recheck eligibility and membership on submit. Show per-tenant errors and retry failures only. Distinguish no results, all tracked, offline and discovery failure. Manual Add tenant shows the account and accepts tenant ID or domain. Prevent duplicate tracking within that account.
4. Wire registration review using the rules below. Keep registration changes explicit. Never commit on blur or navigation. Clear abandoned drafts and return focus to the invoking control.
5. Move the remaining native controls into their respective sections. Preserve platform and distribution differences. Use existing settings persistence and services. No additional permission requests or data migration are required for this layout.

## Registration review

| Action | Review and outcome |
| --- | --- |
| Change default | Show the saved registration and draft separately. Start from the saved value, support returning to the shared app, validate GUIDs and disable unchanged or invalid submissions. List affected accounts by stable ID and show their sign-in names. Exclude account-specific overrides and tool sessions. Recompute at confirmation and ask for review again if the list changed. Keep tenants, roles and profiles. Mark affected accounts for sign-in. |
| Change one account | Show account and current method. Offer only permitted methods. Respect pending-request blocks. Complete sign-in and verify identity before replacing the binding. Failure or cancellation preserves the old binding. |
| Shared registration | Keep the existing consent dialog and no-SLA notice. Retain admin consent gating. |
| Custom registration | Expose setup requirements and copyable redirect values from existing platform helpers. Respect signed versus development macOS builds and Windows broker and loopback requirements. Never hardcode a sample ID. |
| Managed default | Show effective value, policy owner when available and lock explanation. Disable prohibited actions in both the UI and command handlers. |

## Tenant and account actions

Use the tenant menu for role configuration, portal, packages where available, permitted consent actions and removal. Keep home and pinned tenants protected. In configuration, retain Entra directory role selection, Azure full resource ID plus role, and group ID plus member or owner. Identify manually configured roles as unverified until confirmed by the provider.

Separate removing a tenant from signing out an account. Confirm with the precise account, tenant and affected local role or profile entries. Describe the actual local consequences of each command. Never imply that removing local information ends active privileges. Link to Active access for deactivation.

## Remaining sections

- **General** — Show launch at login with native approval handling and rollback on failure. Respect managed updates and distribution-specific update availability. Retain version, release notes and shortcuts to frequent settings.
- **Shortcut** — Retain a single global binding with Record, Clear and a profile picker including None. Show binding conflicts inline. Handle deleted targets and preserve the existing run flow when input is required.
- **Organization** — Show effective read-only policy, allowed sign-in methods, required tenants, unresolved IDs, minimum justification, update restrictions, managed profile count and source freshness where provided. Retain organization branding, support and permission warnings.
- **About & support** — Keep documentation, license and developer links. Explain possible identifiers and recent errors before copying diagnostics. Preserve redaction and avoid automatic transmission.

## Code entry points

| Area | macOS under macos/Sources/ElevateApp | Windows under windows/src |
| --- | --- | --- |
| Shell and settings | Views/SettingsView.swift, PanelSidebar.swift, ManagedSection.swift, HotKeyRecorder.swift | Elevate.App/Views/SettingsView.xaml and code-behind, PanelMenus.cs, HotKeyRecorder.cs |
| Account and tenant dialogs | Views/TenantSheets.swift, ChangeRegistrationView.swift, ConfigureRolesView.swift, SharedAppConsentDialog.swift | Elevate.App/Views/TenantWindows.xaml.cs, ChangeRegistrationWindow.xaml.cs, ConfigureRolesWindow.xaml.cs, SharedAppConsent.cs |
| State | App/AppModel+Accounts.swift, AppModel+Managed.swift, AppSettings.swift | Elevate.App.Model/ViewModels/AppModel.Accounts.cs and Services/AppSettings.cs |

## Acceptance tests for both clients

- Switch sections repeatedly, scroll after opening menus and return to roles. Verify stable height, no hang, preserved position and focus. Check keyboard-only operation, screen reader labels including tenant and account, high contrast, large text, dark and light modes.
- Track the same tenant under two accounts and two same-named tenants under one account. Filter while selecting, simulate a partial failure and retry. Assert exact target IDs, preserved successes and accurate counts.
- Test expired sign-in alongside a healthy account. Refresh while searching and during registration review. Reject stale results after account switches. Cancel, blur, invalid input, failed sign-in and unchanged drafts must leave stored registration untouched.
- Test a managed default, a tool session and an overridden account together. Verify only inheriting accounts are affected. Confirm protected tenants cannot be removed and local removal issues no deactivation request.
- Exercise unavailable updates, login approval denial, conflicting shortcuts, missing profiles and diagnostic copy. Check no credentials appear in copied output.
- Run swift test from macos and dotnet test windows/Elevate.sln -c Release from the root on the relevant hosts. Record manual checks separately.
