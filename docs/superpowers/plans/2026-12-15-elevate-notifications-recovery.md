# Elevate 09 · Notifications, errors and recovery

Open Elevate-Notifications-Recovery.html locally. Use the scenario selector below the panel, switch appearance, and Reset to replay a case. The prototype shows the content pane, uses the original Elevate artwork and embeds the design system colors. Native notification chrome is illustrative. Sign-in, network calls, clipboard, system settings and privilege changes are simulated. The clock, retry outcomes and sample ticket format are fixtures.

## Design direction

Give the user the affected object, the consequence and one safe next action. Use the smallest useful scope. Keep the role list stable. Use the existing views as destinations. No new notification inbox or persistent event history.

The current clients already suppress redundant sign-in reminders when the sidebar action is visible. Preserve that behavior, including the fallback when the account scrolls out of view. Both clients also have separate surfaces for notices, updates and cached tool credentials. Compose them by scope so they cannot crowd the list.

| Where | Use for | Behavior |
| --- | --- | --- |
| Field or open form | Missing input, policy rejection | Keep entered values. Explain the specific correction next to its field. Focus the first invalid field. |
| Role or request | Failed activation, unresolved submission, verification delay | Keep exact account, tenant, assignment path and resource scope reachable. Preserve failure until acknowledged or reconciled. |
| Account or provider section | Expired session, partial read, restricted consent | One message near the affected data. Give affected rows a last-known label. Keep healthy scopes operable. |
| Panel banner | Offline, blocking startup or shared service outage | One summary above content. Collapse derivative network errors into it. Keep distinct failures reachable in context. |
| Status line | Success, progress, last refresh | Announce once. Keep it out of keyboard traversal unless actionable. Never rely on a transient message for a required action. |
| System alert | Expiry, review needed, background outcome | Open the exact existing view. Show the outcome in-app even if native delivery is unavailable. |
| Settings | Update availability, notification permission, delivery limitations | Keep version-specific dismissal and manual update controls. Leave urgent managed requirements visible when applicable. |

When conditions overlap, surface a blocking startup failure first, then connectivity, then account or source problems, then task feedback. Preserve underlying state. Dismissing a hint does not mark its source healthy. Acknowledging a failure must leave its status and recovery action discoverable. Avoid modal alerts for background events. Do not move focus on passive updates.

## Eleven prototype checks

| Scenario | Expected outcome |
| --- | --- |
| Account needs sign-in | Reauthenticate ops@example.com at North Lab. Preserve sam@example.com at Reothor Lab. In the full shell show one sign-in affordance per account when it is visible. |
| Partial refresh | Retry Azure for Reothor Lab only. Keep Entra and other tenants usable. Always label the time of the last successful read for the failed source. |
| Offline | Show saved data and timestamp. Disable network mutations. Reconnect and refresh before restoring actions. With no cache, show unavailable data, never zero access. |
| Activation failed | Try Submit request, insert the example ticket, then submit. Preserve the original reason. Only use real provider or policy requirements in production. Do not infer a universal ticket pattern or replace dedicated ticket fields. |
| Outcome unknown | Check status first. The fixture finds a pending request. Reconcile by stable identifiers. If still ambiguous, maintain uncertainty and offer another read or support. Never automatically replay a write. |
| Mixed profile results | One active, one awaiting approval, one failed. Sign in to review the failed Sandbox request, cancel, then reopen and submit only that item. Keep successful and pending instances intact. |
| Access not yet confirmed | Distinguish granted assignment from independently confirmed effect. Check again runs only the existing verification path. If verification is unsupported, say so. |
| Cached credentials | Show guidance for a qualifying tool account. Dismiss only for that account. Production uses the shared TokenCacheHint text and copies only the displayed CLI command on request. Never execute commands. |
| Expiry alert | Toggle private and detailed previews. Open the exact Production assignment for sam@example.com. Sandbox and the second account remain distinct. |
| Outdated alert | The original Production assignment has ended. Show the changed state. Never redirect to a same-named role or silently reactivate. |
| Notifications disabled | Explain the effect and preserve in-app expiry visibility. Open native settings when supported. Recheck on return. Simulate denial again in native tests. |

## Notification decisions

**Proposed product change.** Add “Hide notification details” to Settings → General. Recommend private previews by default for fresh installations. Preserve existing choices and quick-action behavior for upgrades until a preference is explicitly changed. Honor stronger system and organization restrictions. Private mode uses generic text such as “Access expires in 5 minutes” with Open Elevate only. Detailed mode keeps existing quick actions where supported and includes enough context to distinguish scope. Never put ticket text, user justification, tokens, raw exceptions or diagnostic data in OS alerts. Apply privacy to immediate and scheduled notifications. Rebuild pending content when the preference changes, including same-time entries. Handle already delivered content where the platform allows it.

| Event | Destination and behavior |
| --- | --- |
| Role nearing expiry | Preserve five-minute lead time for active assignments with a known end. Opening the body leads to the exact assignment and existing extension review. Detailed Extend keeps the quick path only after revalidation. |
| Role expiry | Preserve the existing five-second delay after the end. Detailed Activate again opens the normal form. An old warning cannot become a reactivation command. |
| Package expired or revoked | Show package state in the correct tenant. No role action. Remove obsolete expiry schedules after revocation. Preserve provider events for missing end dates. |
| Approval requested | Route to package 07 To review, scoped to the request. Never approve or deny from a notification. |
| Quick activation or profile | One outcome summary per run. Separate active, scheduled, awaiting approval, failed and skipped. Link to the relevant rows. |
| Access verified or unconfirmed | Only announce a meaningful transition. Stop obsolete checks on expiry, sign-out or replacement. Do not equate unconfirmed with denied. |
| New roles or package changes | Coalesce related changes per account and tenant per refresh. Route to tenant roles or Packages. Suppress duplicate foreground success alerts while the same result is visible. |

## Implementation sequence

1. Add a typed presentation model alongside existing notice strings. Carry event kind, account and tenant IDs, provider, role or request key, assignment instance or run ID, time, freshness, severity, permitted recovery action and sanitized details. Use typed events for routing. Never parse rendered text. Deduplicate repeated observations of the same state. Keep separate assignments and separate approval stages distinct.
2. Implement the scoped presenter and existing panel fallback. Keep one scrolling region, stable row identity, wrapping selectable text, accessible actions and no tooltip dependency. Retain actionable sign-in failures even when the generic reminder is suppressed. Respect canceled interactive prompts until explicit retry. Move nonurgent update reminders to Settings and relocate qualifying token guidance beside the relevant assignment or account.
3. Wire recovery to existing operations. Recheck account, policy, current eligibility, stage and provider support before mutation. Disable duplicate submissions across views. Bind async results to configuration generation and the original target. Release locks on failure or cancellation. Retain supplied form values in memory only for that operation. On profile retry, recompute the failed subset and require explicit submission. Use existing retry and throttling behavior for reads.
4. Extend immediate notification payloads with a minimal typed destination. The current title/body API alone cannot route every event. Resolve payloads against live, unfiltered state after startup. Revalidate expected assignment instance and end time in addition to RoleKey. If information is missing, stale or ambiguous, open a safe scoped review without writing. Provide an in-app fallback when notification permissions or scheduling are unavailable.
5. Preserve native schedulers and existing action identifiers. Prefer stable assignment IDs. When absent, derive a deterministic local identity from stable account, tenant, provider, scope and assignment fields, with expiry revision checked at delivery. Avoid random fallback identities for repeated observations. Preserve the minimum lead check, macOS package rescheduling and Windows single-owner OS/timer fallback. Prevent duplicates across refresh, extension, sleep, restart and sign-out.
6. Add privacy settings and accessible feedback. Use semantic tokens, visible status text, keyboard focus indicators, VoiceOver and Narrator announcements. Announce a changed failure once. Respect reduced motion and high contrast. Keep detailed errors expandable with safe copy and a reference ID when available. Do not expose raw provider responses.

## Implementation map

| Area | macOS under macos/Sources | Windows under windows/src |
| --- | --- | --- |
| Presentation | ElevateApp/Views/PanelView.swift, ElevateApp/App/AppModel.swift | Elevate.App/Views/PanelView.xaml and .xaml.cs, Elevate.App.Model/ViewModels/AppModel.cs |
| Scheduling and action dispatch | ElevateApp/Notifications/ExpiryNotifier.swift, ElevateApp/App/PanelRoute.swift | Elevate.App/Notifications/ExpiryNotifier.cs, Elevate.App.Model/Notifications/ExpiryPlan.cs and IExpiryNotifier.cs |
| Event producers | ElevateApp/App/AppModel+Activation, +Approvals, +Refresh, +Propagation and +AccessPackages | Elevate.App.Model/ViewModels/AppModel.Activation, .Approvals, .Propagation and .AccessPackages |
| Tool guidance | ElevateCore/Support/TokenCacheHint.swift | Elevate.Core/Support/TokenCacheHint.cs |

Use packages 04–08 for activation, profiles, accounts, reviews and startup. Leave provider scopes and permission checks unchanged.

## Native release checks

- Cover the eleven scenarios with deterministic fixtures on both clients. Add simultaneous sign-in, update, tool hint and network failure. Verify no stacked global notices, stale success claims or lost errors.
- Test role name collisions, identical subscriptions across accounts, renamed tenants, missing IDs, changed expiry, revoked packages, unknown payloads and notification launch before initial sync. No wrong-account effects.
- Verify five-minute warnings, short assignments, expired delay, role and package rescheduling, denied permissions, private previews, background delivery and Windows scheduler fallback. Ensure changing privacy updates scheduled content even when the trigger time is unchanged.
- Exercise notification clicks, scrolling after keyboard focus, long account names, accessibility scaling, Escape, retry after a failed write, and connection loss during submission. Verify no duplicate writes, frozen scrolling, focus theft or window-height changes.
- Extend ExpiryNotifierTests, ExpiryPlan tests, token hint and application model tests. Run swift test from macos and dotnet test windows/Elevate.sln -c Release from the repository root on their supported hosts. Record OS delivery and assistive-technology checks separately.
