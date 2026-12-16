# Clear cache and Reset Elevate

This appendix governs cleanup. Use the four-row layout and pre-reset export in [README.md](README.md). Keep existing General settings.

Use native icons and the existing double-chevron mark. Show “Reset Elevate” with a single native trailing chevron and no ellipsis. Space the chevron 8 points from the label and make both one hit target. The final confirmation button uses the same words without a chevron. Use neutral styling for Clear cache, danger text for the review link and critical fill only for the final Reset Elevate button. Keep the General category selected during review. Do not replace other settings with the simplified content in the examples.

### Clear cache

1. Disable duplicate recovery actions. Show **Clearing…** and announce progress once. Preserve the current route and scroll offset.
2. Invalidate replaceable discovery data in memory and on disk. Keep sign-ins, live access tracking, pending operations, user choices and history intact. Do not delete tracked tenants, manual roles or package records. Do not invalidate policy enforcement or published restrictions. Discard stale refresh callbacks and suppress automatic cache writes while clearing.
3. Trigger one normal silent refresh for eligible signed-in accounts. Never open a sign-in prompt as a side effect. Stay usable offline. Retain existing per-account errors, distinguish local deletion from a failed refresh and avoid treating missing results as revoked access.
4. Show inline **Cache cleared** after successful cleanup. Only add “Roles and policies have been refreshed” after refresh succeeds. If offline, say “Cache cleared. Reconnect to reload roles and policies.” If local deletion failed, say “Couldn’t clear all cached data” with **Retry**. Keep failure feedback until resolved or acknowledged. Allow the cache to refill from fresh data.

### Reset review

**Reset Elevate?**  
This permanently removes your personal data from Elevate on this device. You’ll need to sign in again.

Show a compact “What will be removed” summary. Use real singulars and plurals. No account names, email addresses, GUIDs or role names are necessary.

| Item | Derivation |
|---|---|
| Accounts and tracked tenants | Count distinct identity IDs and tracked account–tenant pairs. A tenant tracked under two accounts counts twice. |
| Personal profiles and favorites | Partition persisted personal profiles by the existing sidebar favorite predicate. A pinned single-role personal profile counts once as a favorite. Exclude published profiles, suggestions and stale duplicates. |
| Saved sign-ins and app registration settings | Local credentials and personal client choices only. |
| Preferences, shortcuts, history and cached data | Include panel state, notifications, launch at login and local recovery copies in the reset. |

Omit empty count groups. If a store is unreadable, use category names without guessed counts and show “Some data is unreadable. Counts are unavailable. Reset also removes local recovery copies.” Keep Reset available with no accounts. Expose the same review from the existing startup recovery path when normal Settings cannot load. Never reset automatically because loading failed.

**Active access will continue**  
Resetting won’t end active roles or cancel pending requests. Local expiry alerts will stop.

Keep this warning visible even if the app cannot read the current access list. Convey that managed settings still apply when policy exists. CLI and other apps keep their own data. In the corrupt state retain this explanation below the warning when relevant and allow scrolling.

Footer — **This can’t be undone.** · **Cancel** · **Reset Elevate**

Focus Cancel first. Enter on initial focus cancels. Only explicit activation of the destructive button commits. Back, Escape, Cancel or leaving the review before commit abandons it without mutation. Return focus to the invoking action. If the affected inventory changes, refresh the summary and require a new deliberate confirmation. Avoid an additional checkbox or typed phrase.

### After confirmation

- Show **Resetting Elevate…** in the existing panel with an indeterminate progress indicator. Block new app actions, duplicate resets, navigation and old deep links. Closing the panel must never abandon cleanup. Allow safe process exit with resumable cleanup. Do not offer a misleading Cancel after deletion begins.
- On verified success, rebuild from defaults and current organizational policy. Return to existing onboarding with a single “Local data was reset” acknowledgement. No stale identities, previous route, old drafts or imported profiles should reappear. Restore default size on the next normal launch and keep the current frame stable during the flow.
- On partial failure, stay in **Reset incomplete** with a truthful account of what was cleared and what remains. Offer **Retry cleanup** and **Quit**. Resume unfinished steps on retry. On relaunch show recovery before normal bootstrap. Never silently proceed to onboarding while cleanup remains unverified.
- Tailor the remedy to the actual error. For a locked macOS keychain use “Unlock your login keychain, then retry.” For a locked Windows cache use “Close other running copies of Elevate, then retry.” For denied access or unverified ownership explain the limitation without exposing account data. Never recommend deleting a whole keychain, shared cache or data directory.

## Implementation map

Follow current symbols if files have moved. Add a small, testable coordinator per platform with explicit cleanup steps and results. Keep file and credential deletion out of views.

| Area | macOS under macos/Sources | Windows under windows/src |
|---|---|---|
| Navigation | ElevateApp/Views/SettingsView.swift, App/AppModel+Settings.swift and PanelRoute.swift | Elevate.App/Views/SettingsView.xaml and .xaml.cs, Elevate.App.Model/ViewModels/AppModel.Settings.cs |
| State and writes | ElevateCore/Storage/AppState.swift and AppStateStore.swift, ElevateApp/App/AppModel.swift | Elevate.Core/Storage/AppState.cs and AppStateStore.cs, Elevate.App.Model/ViewModels/AppModel.cs |
| Preferences | ElevateApp/App/AppSettings.swift, login item service and shortcut registration | Elevate.App.Model/Services/AppSettings.cs, startup and shortcut services |
| Authentication | ElevateApp/Auth/CompositeTokenProvider.swift, KeychainRefreshTokenStore.swift, MSAL providers and registration registry | Elevate.App.Model/Auth/TokenCache.cs, MsalTokenProvider.cs, CompositeTokenProvider.cs |
| Other stores | AppModel+ManagedProfiles.swift, AppModel+Profiles.swift, refresh and notification services | AppModel.ManagedProfiles.cs, profile and refresh services, Elevate.App/App.xaml.cs and notifier |

### Ownership matrix

| Data | Clear cache | Reset Elevate |
|---|---|---|
| roles-cache.json, eligible role lists, replaceable policy lookups and derived discovery results | Invalidate and reload | Remove and release |
| state.json, its .bak recovery copy and verified app-owned temporary siblings | Keep | Remove, including identities, tenants, manual roles, role memory, profiles, run history, access package records, tracking and usage |
| Managed configuration and published profile source | Preserve | Preserve and reapply |
| managed-profiles.json, last fetch timestamp | Preserve the last usable managed policy snapshot | Drop the app’s cached copy and timestamp. Reload through the existing managed path and preserve policy restrictions if offline. |
| App-owned credentials, in-memory tokens, provider instances, step-up sessions | Keep | Clear across all supported methods and registrations, then release providers |
| Desktop preferences, custom client IDs, shortcuts, onboarding hints, dismissed warnings, update state, seen IDs and panel geometry | Keep | Restore user defaults, unregister shortcut and disable user-enabled startup where supported |
| Alerts, pending expiry timers, tray badges, action callbacks and app-owned logs | Keep | Cancel, clear and unregister. Include Windows elevate.log and any verified rotations. |
| CLI, exported files, OS notification permissions, browser sessions, WAM accounts, other Microsoft apps, Azure CLI, PowerShell and kubelogin caches | Never touch | Never touch |

**macOS.** Use the actual AppStateStore directory and app-owned UserDefaults keys. Inspect both signed MSAL and loopback paths. Target only the Elevate-owned Keychain service and correct access group, including the appropriate ad-hoc store. Respect sandbox boundaries. Use supported local MSAL removal for proven app-owned entries. Existing best-effort discard helpers can suppress errors, so surface and verify each result. Avoid global sign-out. The default directory can migrate legacy PimTray data. Ensure it cannot repopulate a successful reset, including on the second launch. Use a migration guard or safely handle only known legacy app files. Do not recursively delete a legacy folder.

**Windows.** Use the resolved desktop storage directory, normally %LOCALAPPDATA%/Elevate. Include settings.json and its verified app-owned backup or temporary files. Stop MSAL cache writers and release file handles before removing the desktop app’s DPAPI-protected msal.cache. Verify removal across registrations. Keep the CLI’s separate directory and OS broker accounts untouched. Avoid recreating the old log during cleanup.

**Both platforms.** Inventory all writes before coding. Scope cleanup to the current user and desktop app. Guard paths against redirects, symlinks and reparse points. Never wildcard-delete arbitrary siblings. Never revoke tokens remotely, change Entra registrations or consent, deactivate a role, cancel an access request, or call a cloud mutation to reset local data.

### Execution order and crash safety

1. Capture a consistent inventory while registration and identity metadata are available. Prevent new work. If a sign-in, activation or other mutation cannot be safely interrupted, wait for it to finish and explain the delay. Never replay it.
2. Persist a small durable reset-in-progress marker before destructive work. If it cannot be written, stop without deleting anything. Check it before migration, bootstrap, restoration, cache reads and deep-link dispatch. Keep only step identifiers and completion status, never credentials or personal details.
3. Invalidate prior work using a session generation or equivalent. Cancel and drain polling, provider refreshes, queued saves, managed-profile fetches, notification work and shutdown writes. A file-write generation alone cannot prevent a late callback recreating a removed file. Coordinate concurrent app instances.
4. Clear credentials while sufficient metadata remains for verification and retry. Preserve required metadata until dependent steps succeed. Handle unreadable account inventories with supported app-scoped enumeration. If ownership or cleanup cannot be established, report it. Other independent steps may complete. The failure mockup is illustrative, so only claim removal of items verified gone.
5. Remove owned files and preferences, unregister local integrations, clear memory and verify every step. Treat already absent resources as success. Retry only unfinished steps, including after interruption. Do not log secrets or identifying paths.
6. Remove the recovery marker only after successful verification and protection against legacy reimport. Recreate clean services and enter onboarding. Defer managed network refresh to normal bootstrap. Never require connectivity to delete local data.

## Acceptance tests and delivery

| Fixture or action | Pass condition |
|---|---|
| Two accounts sharing a tenant, two personal profiles, three single-role pins and published profiles | Accurate account–tenant counts, favorites counted once, managed profiles excluded |
| Back, Cancel, Escape, Return on default focus, double-click, inventory changes | Zero mutations on cancellation, at most one confirmed run, no silent retargeting |
| Clear online, offline, disk failure and late refresh | Distinct outcomes, no sign-in prompts, all user and policy data intact, old rows cannot return from stale callbacks |
| Active assignment, pending request, in-flight activation | No cloud changes or repeated requests. Old local alerts and actions disappear after reset |
| Empty state, corrupt state and backup, multiple registration IDs, signed and ad-hoc macOS, Windows file lock | Honest counts, complete app-scoped cleanup or actionable failure. No false success |
| Kill after each cleanup step, retry twice, then launch twice with legacy files | Recovery precedes normal startup, retries are idempotent and no old data returns |
| Unrelated sentinel files, linked paths, CLI data, OS broker and organization policy | Untouched. Policy remains enforced on first launch, including offline |
| Default 630 × 650, narrow 516 × 420 and 900 wide | Stable panel. Below 600 use existing compact navigation. One scrolling content area, reachable footer, no horizontal clipping |
| Light, dark, large text, high contrast, reduced motion, keyboard and screen reader | Named controls, visible focus, status announced once, warning readable without color. Use native platform equivalents and wrap footer actions if needed |

Run relevant Swift core and macOS app tests and Windows dotnet test Elevate.sln on supported hosts. Add tests for both coordinators using fake credentials, injected directories and delayed writers. Update user-facing troubleshooting docs with scope and active-access warning. Return a concise change summary, screenshots for each platform, tests run and remaining platform-specific verification. Identify any unresolved ownership or deletion gaps explicitly. Do not claim parity for untested paths.
