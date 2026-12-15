# Elevate for macOS

Elevate is a macOS 26 menu bar app for activating Microsoft Entra PIM roles across several accounts and tenants.

**The panel.** A sidebar on the left is always visible and scrolls as one list: "Active access"
(with the active count) and "All tenants" under Overview, then Favorites (the roles you starred),
Profiles (pinned profiles and "All N"), and Accounts, every account with its tenants, each tenant
row showing its active count (or a warning when its roles could not be read). "Add account…" and
"Settings" stay at the bottom; Settings opens in the main view. Favorites, Profiles and Accounts collapse; Profiles and Accounts
remember it. The main view on the right shows one of Active access, the role list, one tenant, one
profile, or a tenant's access packages, and its header names which. Active access lists Approvals
and an "Active access" section sorted by soonest expiry across every account, each row with its own
countdown, a bar for the time remaining (orange in the last 10 minutes) and Deactivate, and a
"Browse all roles" row; the first active role inside its last 15 minutes is drawn as a card with
Extend as its main button. With nothing active the panel opens on the role list with a "Nothing
active" card above it. The role list has the Entra (directory roles), Azure (resource roles),
Groups (PIM for Groups) and Apps kinds, plus "All", in the "Eligible · N" bar. "All" groups each
tenant's rows under Entra roles, Azure resources, Groups and Applications; click a heading to
collapse it for that tenant, which is remembered, and a search opens every group again. Two
subscriptions with the same name show the end of their IDs. The search field is always shown and
focused when the panel opens. It searches by name, caption, tenant and account, hiding any account
or tenant that has no match; on a tenant's own view it searches that tenant and ends with "N more
in other tenants". The star on a role row adds it to Favorites or removes it. A role you activate directly three times
in 30 days shows at the end of Favorites as "Suggested · tenant" with add and dismiss buttons (at
most two). In a tenant's list, roles unused for 90 days fold behind "Rarely used · n" once at least
three of a kind qualify; search still finds them. Extend appears next
to the countdown once a role is within 15 minutes of expiring and re-activates it with the
remembered reason; when a role expires anyway, a notification offers "Activate again". A shield
after a role's name marks a privileged role (the Entra roles Microsoft flags as privileged, and
Azure Owner, Contributor, User Access Administrator and Role Based Access Control Administrator).
Drag the panel's left or right edge to change its width and its bottom edge to change its height;
both are remembered, and the height never exceeds 85% of the screen. Escape dismisses one thing at
a time (request form, access packages, the search, a profile, select mode, browsing) without
changing the selected tenant, and closes the panel when nothing is left. The menu bar icon shows a
warning shield when something expires within 5 minutes and a clock when a request awaits approval.

**Groups.** The Groups view lists your PIM for Groups memberships and ownerships; activation, the
countdown and Deactivate work exactly as they do for roles. Because a group can carry Entra or Azure
roles, those roles are re-read a few seconds after a group activation so the Entra and Azure lists
catch up. Groups need the three `*.AzureADGroup` delegated permissions below, so they are available
for your own app registration and for a custom app registration that carries them — never for the
Microsoft first-party Azure CLI or Azure PowerShell apps. A first-party account is never read for
groups at all; its Groups view explains that the sign-in method supports Azure resource roles only. A
tenant where the group read is refused for permissions shows a "Groups off" pill with the reason.

**Profiles.** Select mode turns the rows into checkboxes so you can pick roles and groups across
every kind and account at once; "Save as profile…" names that set. The sidebar's Profiles section
holds a button per pinned profile and "All N", a searchable list of every profile where
the star pins or unpins. A pinned profile with a single role is a favorite and is listed under
Favorites instead; favorites and pinned profiles share four places. Removing a star also deletes
the one-role profile the star created, unless you renamed it or bound the shortcut to it. Clicking a profile shows it in the panel's main view, which plans the run
first: entries already active or awaiting approval are listed as skipped, the rest keep the
duration you last chose for them (a small menu per role) and the reason you last gave, and
approval-required entries are requested and come back as pending. Closing the panel keeps a draft,
a run in progress and results you have not seen. The Profiles window edits a profile in place:
rename, pin, bind the global shortcut, change the duration each role proposes, remove roles, and
"Add roles…" picks more from every account and tenant. Profiles are stored with the rest of the app
state in `state.json`.

**Shortcuts.** Option-click on Activate or a profile in the sidebar activates immediately
with the last reason and duration, skipping the dialog; the dialog (or the profile view) still opens
when a reason is missing, a ticket is required, approval is required (single roles), or a profile's
roles have not loaded. A notification reports the outcome. "Start at" in the activation dialog and
the profile view schedules the activation for a future time; scheduled entries appear in Active access
with "starts in …" and a Cancel button, and the menu bar shows the clock badge. Settings → Global
shortcut: record a key combination (at least one of ⌘ ⌃ ⌥) and pick a profile; pressing it runs the
profile like Option-clicking it, or opens the run window when input is needed. macOS offers no
supported way to open a menu bar panel from a shortcut, so the shortcut runs a profile instead.

**Requests and approvals.** Active access has three lists: **Active**, **My requests** (your
requests waiting for approval, a later start or provisioning) and **To review** (other people's
requests waiting for you), each counted for the chosen account and tenant. A row in To review opens
a review window with the requester, target, scope, deciding account, tenant, duration, submission
time and full reason; Approve… and Deny… start with an empty reason (required for Deny), the request
is read again before anything is sent, and a decision is sent once. Extend, renew and unknown
requests open the portal instead. A notification for each new request opens To review on its
account and tenant; the menu bar shows a person-with-clock glyph while any are pending. Withdrawing
a request or canceling a schedule asks first and never ends a schedule that has started. See
[docs/approvals.md](../docs/approvals.md).

## Sign-in methods

> **Limitation:** Microsoft's Azure CLI and Azure PowerShell apps are not pre-authorised for any of the Graph PIM permissions Elevate needs — `RoleAssignmentSchedule.ReadWrite.Directory` for Entra roles and the `*.AzureADGroup` scopes for PIM for Groups are admin-consent only and are granted to *your* registration, never to Microsoft's. An account added that way **supports Azure resource roles only**: no Entra directory roles and no PIM for Groups memberships are discovered or activated, the account sees Azure resource approvals only, and Elevate does not call the Graph PIM APIs for it at all, so no permission errors appear on refresh. The add-account dialog says so and the account and its tenants carry an "Azure roles only" pill. No other well-known public client with a loopback redirect carries those scopes; there is no client-side workaround, and your own app registration always works once consented. The one exception is a tenant whose administrator has granted such permissions to Microsoft's app itself: Elevate goes by the scopes the token service reports with each token, so where it reports an Entra role or PIM for Groups read permission for the account, those roles are read, and they can be activated only where the write permission is reported too. Microsoft does not document this for its own apps, and it has not been verified against a tenant.

Elevate can add an account in two ways, chosen per account in "Add account…" at the bottom of the sidebar:

- **Your own Entra app registration** ("Entra app registration"). Uses the client ID from Settings.
  It gives Elevate exactly the permissions you grant it, but each tenant needs an admin to
  consent (see Prerequisites below). A signed build signs in with MSAL through the
  `msauth.<bundle id>://auth` redirect; an **unsigned (ad-hoc) build** signs in through the
  browser with the loopback flow instead — MSAL keeps its token cache in a shared keychain group
  such a build has no entitlement for. Everything else about the method is identical; the
  unsigned build only needs `http://localhost` registered as a redirect URI under the "Mobile and
  desktop applications" platform (the setup script and the guide already add it). Settings shows
  "via loopback" next to the version when that is the active transport.
- **A custom app registration through the loopback flow** ("Other app (browser sign-in)"). Any
  public-client registration you have a client ID for, such as a company-wide PIM app that has
  no macOS platform configured. It needs `http://localhost` registered as a redirect URI
  under the "Mobile and desktop applications" platform (that platform marks it public-client, so
  no secret is used and the "Allow public client flows" toggle is not required); Elevate reads the granted scopes from the token after sign-in
  and marks the account "Azure roles only" if the Entra write scope is missing. The last ID is remembered.
- **A Microsoft first-party app** ("Azure CLI app" or "Azure PowerShell app"). No registration
  and no consent: these client IDs are already trusted in every tenant that allows the Azure CLI
  or Azure PowerShell. Sign-in opens your default browser and comes back to
  `http://localhost:<random port>`, a loopback redirect Microsoft accepts for public clients
  without any redirect URI being registered. Nothing listens on that port outside the sign-in
  itself, and the refresh token is stored in your Keychain (this device only).

Caveats:

- Conditional Access can block these apps. A tenant that blocks the Azure CLI app will refuse
  sign-in with it — try the Azure PowerShell app, and if the tenant blocks public clients
  altogether, use your own app registration.
- The same account cannot be added twice under different methods; sign it out first.
- An account added with the Azure CLI app, the Azure PowerShell app or another app can be
  upgraded to an Entra app registration from its account menu ("Upgrade to Entra app
  registration…"), keeping its tenants, roles and profiles; the change commits only after the
  same account signs in with the new registration.
- Changing the client ID in Settings only affects own-app accounts: they are signed out and
  removed. Azure CLI and Azure PowerShell accounts and their tenants are left alone.
- An own-app account added by a signed build is signed out when the same state is opened by an
  unsigned build (and the other way round): the two keep their tokens in different places. Add
  the account again.

## Install

**Requirements:** macOS 26 (Tahoe), and an Entra app registration — either your own or a company one
— to sign in with; the Microsoft Azure CLI or Azure PowerShell app needs no registration but covers
Azure resource roles only (no Entra roles, no PIM for Groups). Building from source is [below](#build-and-run).

The Mac App Store version differs in a few ways (no bundled CLI, updates from the App Store); see [what differs](../docs/getting-started.md#the-mac-app-store-version).

Homebrew (the cask lives in this repository, which doubles as a tap):

```bash
brew tap FrodeHus/elevate https://github.com/FrodeHus/elevate
brew trust frodehus/elevate        # Homebrew 6 requires trusting third-party taps
brew install --cask frodehus/elevate/elevate
```

Plain `brew install --cask elevate` does not resolve: this tap is not a `homebrew-`
named repository, so the fully qualified `frodehus/elevate/elevate` name is required.

The cask installs `Elevate-<version>.pkg`, so Homebrew asks for your password. The package puts
Elevate in `/Applications` and, on Apple Silicon, links `/usr/local/bin/elevate` to the
command-line tool bundled inside the app (`Elevate.app/Contents/Helpers/elevate`);
`brew uninstall --cask frodehus/elevate/elevate` removes both. If you previously installed the
`elevate-cli` formula, run `brew uninstall frodehus/elevate/elevate-cli` — its
`/opt/homebrew/bin/elevate` comes before `/usr/local/bin` on the PATH and would keep running the
old binary.

Or download the DMG from the [latest release](https://github.com/FrodeHus/elevate/releases/latest) —
the asset is named `Elevate-<version>.dmg`, with `Elevate-<version>.dmg.sha256` next to it — open it
and drag **Elevate** to Applications. The DMG is the app alone — a drag-install cannot add anything
to your PATH; the CLI for that route is [cli/README.md](../cli/README.md#install).

**Upgrade:**

```bash
brew upgrade --cask frodehus/elevate/elevate
```

Elevate also checks the GitHub releases API for a newer version once a day and shows a notice in
the panel when one is available.

### Signing

Releases from 1.2.2 on are signed with a Developer ID and notarized, so the DMG and the app open
without Gatekeeper prompts. Releases before 1.2.2 were ad-hoc signed; if you still run one, remove
the quarantine flag once with `xattr -d com.apple.quarantine /Applications/Elevate.app` or approve
it under System Settings → Privacy & Security. Accounts added through the own-app method on an
unsigned build sign in once more after upgrading, because signed builds use MSAL instead of the
loopback flow. How the release is signed: [docs/releasing.md](../docs/releasing.md).

## Managed configuration

An organization can push Elevate's settings to a fleet instead of telling everyone a client id.
The app reads managed preferences for the domain `no.reothor.elevate` — only values a Jamf or
Intune configuration profile *forces* — and locks each one it finds: the setting renders disabled
with a "Managed by your organization" caption, and Settings and Diagnostics list the keys in
effect. The client id, the update check, the permitted sign-in methods, the allowed and pinned
tenants and a published set of profiles can all be managed. Administrators start at
[docs/enterprise/README.md](../docs/enterprise/README.md); the keys are in
[docs/enterprise/keys.md](../docs/enterprise/keys.md) and the templates in
[enterprise/](../enterprise/).

## Prerequisites

Only the own-app method needs an app registration; the first-party methods need none of this, but
they cover Azure resource roles only, so a registration is required for Entra roles and groups.

1. Xcode 26.6 or newer, `brew install xcodegen`.
2. An Entra app registration (multi-tenant, public client) with redirect URI
   `msauth.no.reothor.elevate://auth` under the iOS/macOS platform — see
   [Setting up the Entra app registration](../docs/entra-app-registration.md) for the full
   walkthrough (Azure CLI script or portal steps) and the permission list, including the three
   `*.AzureADGroup` scopes the Groups list needs.
3. Launch Elevate, open Settings (⌘,) from the panel, and paste the application (client) ID.

## Build and run

```bash
cd macos
xcodegen generate
xcodebuild -project Elevate.xcodeproj -scheme ElevateApp -configuration Debug -derivedDataPath build -allowProvisioningUpdates build
open build/Build/Products/Debug/Elevate.app
```

Core tests: `swift test`.

App tests:

```bash
xcodebuild -project Elevate.xcodeproj -scheme ElevateApp -configuration Debug -derivedDataPath build -allowProvisioningUpdates test
```

> **Note:** running `xcodebuild test` with signing disabled (as CI does, to avoid needing a
> signing identity) into the same `-derivedDataPath build` used above replaces the signed Debug
> app with an unsigned one — its own-app sign-in then shows "Unavailable on unsigned builds".
> If you need an unsigned test run locally, point it at a separate derived data path instead,
> e.g. `-derivedDataPath build-unsigned`, so the signed `build/` output for `open
> build/Build/Products/Debug/Elevate.app` is left alone.

## Tenants that refuse consent

If a tenant admin has not consented, discovery fails and the tenant switches to
"manual roles". Use the tenant menu → Configure known PIM roles… to pick the roles
you hold. Activation still requires `RoleAssignmentSchedule.ReadWrite.Directory`;
the tenant menu offers an admin-consent link you can forward.

## Azure resource roles

Eligibilities on management groups, subscriptions, resource groups and resources
appear as rows with the scope under the role name. The first Azure call in a
tenant asks you to consent to `user_impersonation` for Azure Service Management;
no admin consent is needed. A tenant where you have no Azure access simply shows
no Azure rows and no error: the first refused Azure read switches Azure off for
that tenant, marked with a quiet "Azure off" caption in the tenant header whose
tooltip gives the reason. Nothing else is retried there until you pick Retry
discovery from the tenant menu, which clears it. Manual Azure roles are entered
as scope + role name and resolved to the role definition when you activate; the
row is re-keyed to the resolved role definition id at that point.

## Manual smoke test

- Add account → browser sign-in → home tenant appears with eligible roles.
- Activate a role → reason pre-fills on the next activation → green dot and countdown.
- Deactivate → dot clears.
- Select mode → pick roles in two tenants → Activate all → grouped progress.
- Discover tenants… lists other tenants; Add tenant… accepts a domain.
- A role expiring within 5 minutes produces a notification with Extend.

The Entra roles catalogue is regenerated as described in
[CONTRIBUTING.md](../CONTRIBUTING.md#the-entra-roles-catalogue).

UI design canvas: [docs/design/elevate-macos-canvas.html](../docs/design/elevate-macos-canvas.html) (Claude Design artboards for the panel, select mode, activation, profiles).

### Deactivating a profile run

Choose **Deactivate roles from run…** from a profile's menu, or from **⋯** in the Profiles
window, and select the run by the name it had, its date and its local time and zone.
The review lists only assignments that run created, including roles since removed from the
profile. Roles already active when the run started are excluded. The saved run survives an
app restart; each assignment is verified with the provider before deactivation, so an expired
or replaced activation is skipped. A role still within its minimum activation period says when
it can be ended, is left out of the count, and stays available to retry while other roles
proceed. Completed roles are not retried. When an approval or provisioning response does not
identify the original activation interval, the review directs you to deactivate the role
individually. If another profile uses the same access, the review names it and leaves that role
unchecked, because ending it can interrupt other work; check it to include it. An unchecked
role stays in the run and is offered again the next time you open the review. The button
counts only the checked roles that can be ended, and is unavailable offline.

Downward chevrons indicate deactivation in progress, both in role rows and in the profile
review. A green check appears only after the provider confirms deactivation. Reduced-motion
settings use static status indicators.
