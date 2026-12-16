# Elevate 12 · Data & recovery

## Agent prompt

Implement **Export configuration**, **Import configuration**, **Clear cache** and **Reset Elevate** in the native macOS and Windows desktop apps. This package supersedes handoff 11 and includes its [cleanup requirements](RESET.md). If cleanup already exists, extend it and keep working behavior. Preserve unrelated changes. Review this document, [file contract](CONTRACT.md), [test matrix](TESTS.md) and [design system](design-system/README.md) first. Build and test the complete flow. Use synthetic identities, disposable stores and mocked authentication. Never reset a developer’s data or activate live access to test this work.

Open [Elevate-Recovery.html](Elevate-Recovery.html) offline. The top controls belong to the demonstration. Choose either theme and try Import configuration → Review import → Review changes. Compare the scopes, resolve the conflict, review the client ID and import. Try Export from the reset review and confirm you return safely. File pickers, password entry, sign-in and storage are simulated. The static [views](views/) are design references. The written contract governs edge cases. The smaller test fixtures exercise the format independently of the mockup counts.

## Settings → General

Keep existing content including Quick links. Append one section, **Data & recovery**. Preserve the panel, sidebar, General selection, scroll offset and keyboard focus. Use full-width rows for navigation, one trailing chevron, no ellipsis. Only Clear cache acts immediately. Keep file choosers native. Everything else belongs in the panel.

| Row | Detail | Destination |
|---|---|---|
| Export configuration | Save accounts, tenants, profiles and preferences. | Review contents and protection |
| Import configuration | Review a saved file before merging changes. | Open chooser, then unlock or review |
| Cached data | Reload roles and policies. Keep your accounts and preferences. | Clear cache button |
| Reset Elevate | Remove all personal data from this app. | Destructive review with Cancel focused |

Use [tokens](design-system/tokens.json), the existing logo, 12-unit content insets and a stable 630 × 650 default. Respect a remembered size. At 516 × 420 collapse the sidebar and stack fields and counts. Test 900 wide too. Prefer one scroll region and a reachable action footer. Let rows grow with text. Use native SwiftUI and WinUI controls with visible focus, accessible names and explicit text for warnings. Return from a file chooser without losing the previous step. Escape backs out one layer. Announce failures and completion once. Respect reduced motion. Keep red fill for confirmed destructive actions.

## Export

1. Capture a consistent read-only snapshot. Show actual totals grouped by accounts and tracked tenant links, personal profiles and favorites. Include manual role references, personally configured app IDs and notification privacy. List exclusions in plain language. No item selection is required in v1. Build from the allowlist in the contract. Avoid exporting a misleading partial file when local state is unreadable.
2. **Protect with a password** starts on each time. Use two secure fields with paste support. Require matching nonempty passphrases, recommend at least 14 characters and explain that Elevate cannot recover them. Disable Save until valid. Turning protection off clears both fields and displays a prominent warning about customer names, identifiers and roles. The action becomes **Save unencrypted**. Never silently downgrade after an encryption failure.
3. Use Save As with Elevate-Configuration-YYYY-MM-DD.elevate or .json. Suggest the local date. Avoid identity names in paths. Use native overwrite confirmation. Write atomically with restrictive permissions outside app storage. Never stage the clear payload on disk for encrypted export. Reject a destination inside reset-owned paths. Clear password buffers and drafts on exit. On errors offer Retry or another location. Cancel leaves the app unchanged.
4. Show success only after the write finishes. Exporting from **Reset Elevate** returns to that review with **Cancel** focused and “File saved. Reset still requires confirmation.” Never chain into reset automatically. Keep customer-selected exports outside cleanup. Recalculate counts before reset. If corrupt, explain why export is unavailable.
5. Put **Import configuration** under Add account on existing onboarding, including after reset. Preserve setup policies, accessibility and the existing welcome artwork.

## Import

1. Accept one local file. Validate and decrypt in a bounded background task. Cancel is side-effect free. No network, URL launches, sign-ins or permission prompts while inspecting the file. Treat metadata as untrusted text. Show the safe basename, export date and platform. Offer another file for unsupported versions. For failed authentication of encrypted data, show one generic error, allow retry and clear the password.
2. Show **New / Same / Review** totals. Count each personal pin once, applying the existing single-entry favorite predicate. Offer expandable details for every category including manual roles and preferences. Show account, tenant, role and scope together. For duplicate names, display IDs inline or in an accessible expansion. Preserve full Azure resource IDs including resource group and resource suffix. Never rely on hover.
3. Default to a merge. Keep matching sessions untouched, skip exact duplicates and preserve device-specific values. Require review of conflicts and nonstandard registrations before enabling Import. Show chosen outcomes, skipped or policy-blocked changes, and resulting counts. If no changes remain, offer Done. Keep current data on Cancel. Do not offer Replace all.
4. For a profile conflict show **On this device** and **From file** with every affected entry. Default **Keep existing profile**. Offer **Save as…** with a unique editable name or **Replace existing profile** only for a personal target. Explicitly identify replacements on the final review. Managed names are reserved. Never change a managed profile. Resolve pin overflow before commit.
5. Display the entire client ID, method and affected account for each imported registration. Default to **Choose a method later**. Require an explicit decision to retain a proposed ID. Keep a custom browser client distinct from a pinned Entra registration. Never replace the device-wide default, consent, authenticate, or switch an existing session as an import side effect. Explain policy restrictions next to the affected item.
6. Revalidate the reviewed snapshot, local revision and organization policy on commit. If changed, rebuild the preview for confirmation. Write the accepted plan once with rollback or crash-safe recovery across stores. Prevent refresh and queued saves from overwriting it. Disable parallel import, reset and cache operations. Failed import leaves the original configuration intact.
7. Show **Configuration imported** with actual added, kept, replaced, renamed, blocked and unresolved counts. Offer **Sign in** or **Set up** on each disconnected account. Done returns to General or the appropriate onboarding destination. Persist disconnected entries across restarts and make them reachable in Accounts. Never auto-activate, submit requests or recreate notifications from the file.

## Code touchpoints and order

| Work | macOS | Windows |
|---|---|---|
| DTO, validation, merge plan | ElevateCore/Storage, Models/Identity.swift, RoleScope.swift, ActivationProfile.swift | Elevate.Core/Storage and equivalent Models |
| Read/write orchestration | ElevateApp/App/AppModel+Settings.swift, AppModel+Accounts.swift, AppModel+Profiles.swift, AppSettings.swift | Elevate.App.Model/ViewModels/AppModel.Settings.cs and account/profile partials, Services/AppSettings.cs |
| Routes and native controls | PanelRoute.swift, Views/SettingsView.swift and WelcomeView.swift | Elevate.App/Views/SettingsView.xaml and code-behind, existing onboarding and panel routes |
| Credentials and cleanup | [Reset appendix](RESET.md) | [Reset appendix](RESET.md) |

First implement the shared contract and fixtures on both platforms. Then build a pure diff and resolution model, atomic persistence, disconnected-account validation and native views. Integrate the reset and welcome entry points last. Keep CLI support out of scope. Return the changed paths, platform test results, fixture compatibility, screenshots and remaining risks. Document the file’s sensitivity, password loss, merge behavior and sign-in requirement in user help.
