# Elevate 08 · Onboarding and first run

Open Elevate-Onboarding.html locally. The scenario selector, Reset and appearance toggle are prototype controls. Everything uses synthetic data. Settings, setup guides, custom registrations, tenant discovery, support and activation display a handoff message. They open the corresponding native destinations in production. The demo simulates success after retry and uses a short timer for loading. Production must wait for actual model events.

## Design decision

Use the empty panel as the welcome screen. One primary action, Add account, opens the existing sign-in flow. Skip a tutorial, progress wizard and completion screen. Finish on the selected tenant’s real roles with ordinary search, scope, active state and favorite controls. Keep the existing menu bar or system tray behavior. No automatic browser launch, sign-in, activation, tenant enrollment beyond existing home and policy rules, or new first-run preference.

Today both clients separate setup from the configured empty state. The macOS inline Add account action depends on shared-app selection. Windows groups it with the availability of an admin consent URL. Decouple Add account eligibility from the consent action. Keep Settings accessible when no account exists. Keep the original double-chevron icon, organization attribution, native accessibility and the stable panel dimensions from design-system/README.md.

## Delivery order

1. **Model the empty panel.** Derive a single presentation from initialization state, fatal startup error, selected destination, identities, effective registration, available methods and policy. Avoid a welcome flash while existing accounts load. Preserve Settings routing and show a blocking startup error ahead of a misleading sign-in prompt. Do not infer first launch from zero roles. Returning users with an expired session get account-specific recovery.
2. **Reuse Add account.** Have the panel and sidebar invoke the same route. Reuse the package 02 Add account eligibility logic and package 06 registration settings. With a usable default, go straight to its sign-in confirmation. With no default, offer eligible setup choices in the chooser. With one route, skip the chooser. Hide disallowed routes and keep configured managed branding and support. If only configuration can help, use Open Settings. With no permitted route, explain the policy and show configured help or Close. Never direct users around policy.
3. **Handle the shared registration.** Offer only where policy and build permit. Reuse the full native shared-app disclosure before applying a new default. Cancel leaves configuration unchanged. Apply through the existing client ID change path. Success opens sign-in confirmation, without launching a browser. If sign-in is canceled after that explicit change, retain the chosen registration. Preserve the admin consent action when its existing URL helper permits it. Show tenant-specific instructions only when reliably known. Opening the consent page does not prove consent. Keep general authentication failures distinct from verified consent errors.
4. **Connect the first account.** Use existing sign-in, broker, browser, validation and storage paths. One attempt at a time. Restore context on cancellation. Preserve actionable token-storage warnings even if sign-in succeeds. Reuse the existing home tenant refresh and pinned tenant tracking. Do not schedule duplicate work from the view. Report intermediate steps only for observable milestones. Use “Checking your roles” for an opaque operation. Keep late callbacks scoped to the current account, tenant and configuration generation.
5. **Land on the first useful view.** For the first successful connection, open the home tenant when available and permitted. If home is unavailable, use the first permitted tracked tenant with clear identity, or show account-scoped discovery if none exist. Respect user navigation during loading. Subsequent sign-ins must preserve the existing selection. Use existing provider results and keep role, subscription, nested scope and account identity visible. If the display name lookup fails, show the tenant ID. Keep the existing ability to add more accounts.

## State contract and prototype checks

| Scenario | Expected behavior |
| --- | --- |
| New installation | Add account → choose setup. Cancel shared disclosure and verify no change. Accept it and continue to sign-in. Check same-named Reader roles under Production and Sandbox. |
| Managed registration | Confirm the organization and support destination. Use its configured client. The sample permits a single route. In production show other options only when allowed. |
| Shared app configured | Add account remains available even without a consent link. Try both tool routes. Describe current Elevate support separately from permissions granted to a client. Keep custom and pinned registration paths distinct. |
| Consent needed | Preserve the affected identity if known. Retry sign-in after admin action. Never treat consent failure as an empty role list. |
| No permitted methods | Omit Add account and all prohibited alternatives. Display the support action only when configured. |
| No roles found | Show only after all applicable sources return successfully with no results. Name the tenant and account. Offer Discover tenants and Check again when allowed. Distinguish a filtered list with Clear filters. |
| Partial refresh | Keep successful sources usable. Identify the failed source and retry only that source. Distinguish unavailable methods from failed reads. |
| Sign-in failed | Keep the selected method and safe inputs, show a selectable error, allow retry or cancel. A cancellation produces no error banner. |
| Offline | Returning account with saved data. Label last sync and stale statuses. Disable network mutations. With no cache, offer retry without asserting zero roles. Revalidate on reconnect. |

## Source map

| Area | macOS under macos/Sources/ElevateApp | Windows under windows/src |
| --- | --- | --- |
| Panel and routing | Views/PanelView.swift, Views/SetupView.swift | Elevate.App/Views/PanelView.xaml and .xaml.cs |
| Sign-in and consent | Views/AddAccountView.swift, Views/SharedAppConsentDialog.swift | Elevate.App/Views/AddAccountWindow.xaml and .xaml.cs, Elevate.App/Views/SharedAppConsent.cs |
| Registration and state | App/AppSettings.swift, App/AppModel+Accounts.swift, App/AppModel+Refresh.swift | Elevate.App.Model/Services/AppSettings.cs, Elevate.App.Model/ViewModels/AppModel.Accounts.cs and refresh logic |

Related repository plans in docs/superpowers/plans are 2026-12-15-elevate-add-account.md, 2026-12-15-elevate-settings-accounts.md and 2026-12-15-elevate-panel.md. Follow their existing feature contracts. Do not introduce another credential store, broaden permission scopes or change serialized sign-in methods.

## Native acceptance gates

- Cover all nine scenarios with fixtures. Include returning identities, launch failures, duplicate accounts, missing tenant labels, no support URL, a custom configured client with no consent URL, and a policy change during sign-in.
- Verify cancel, rapid double-click, browser or broker focus return, failed persistence, offline startup, stale responses and sign-out during refresh. Assert one sign-in, one existing refresh sequence and no duplicate tenant enrollment.
- Confirm consent, configured registrations and allowed methods on signed and development builds. Verify managed support links, keyboard navigation, VoiceOver, Narrator, high contrast, reduced motion and large fonts.
- Keep the frame stable and scrolling responsive through welcome, sign-in return, first roles and switching tenants. No tooltip-dependent controls or role context menus. Check that active and eligible roles stay distinguishable, even across subscriptions with identical names.
- Run swift test from macos and dotnet test windows/Elevate.sln -c Release from the repository root on supported hosts. Record native results and any remaining limitations separately.
