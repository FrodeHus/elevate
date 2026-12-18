# Changelog

All notable changes to Elevate are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- macOS, Windows: **Settings → General → Theme** keeps Elevate in **Light** or **Dark** whatever
  the system uses, or switches to **Neumorphism**: opaque surfaces, raised buttons and recessed
  fields, with its own Follow system, Light or Dark choice. **Follow system** stays the default.
  The theme applies at once, is kept on this device only, and Reset Elevate clears it.
- macOS, Windows: each tenant in the sidebar shows a small spinner while it is syncing, so you can
  see which tenants are still being read.

### Changed

- macOS, Windows: **Refresh** on a tenant's page now reads only that tenant, so it finishes much
  sooner. On **All tenants** and every other page it still refreshes every tenant.

### Fixed

- Windows: the Elevate mark beside the name in the panel is the same as on macOS, and the welcome
  screen shows the app icon.
- Windows: the activation form's status line, a long app registration name in **Add account**, the
  **File saved** note before a reset, and the items in the reset report wrap instead of being cut off.
- Windows: **Add account** and an account's **App registration** page cover Settings → Accounts.
  Before, the Accounts page showed through underneath them.

## [1.15.0] - 2026-12-16

### Added

- macOS, Windows: **Export configuration** and **Import configuration** in Settings → General →
  Data & recovery. Import is also on the welcome screen. An export saves accounts, tracked tenants,
  manual roles, personal profiles and favorites, and notification privacy. It never includes
  sign-ins, tokens, active access, justifications or history. Protect with a password (on by
  default) saves an encrypted `.elevate` file; without it the file is plain `.json`. Import shows
  what is new, the same or needs review before anything changes. It merges and never replaces
  everything: a profile conflict keeps yours unless you choose **Save as…** or **Replace existing
  profile**, and an app registration from the file is only a proposal. Imported accounts stay
  disconnected until the same account signs in. Nothing activates on its own, and an interrupted
  import is undone at the next launch. Files from macOS and Windows read on both. The reset review
  offers an export before you confirm. See
  [Troubleshooting](docs/troubleshooting.md#move-your-setup-to-another-computer).
- macOS, Windows: **Settings → General → Data & recovery**. **Clear cache** forgets the roles and
  policies Elevate discovered and reads them again without asking you to sign in. Accounts, tenants,
  manual roles, profiles and preferences stay. **Reset Elevate** opens a review counting the
  accounts, tracked tenants, profiles and favorites it will remove, and says that active roles and
  pending requests continue. Confirming removes saved sign-ins, app registration settings,
  preferences, the shortcut, launch at login, alerts, history and cached data from this computer, then
  returns to the welcome screen. If cleanup can't finish, Elevate shows what was removed and what
  remains, with **Retry cleanup**, and resumes there at the next launch. Nothing changes in Entra or
  Azure, and the command-line tool keeps its own data. When saved state can't be read, its notice
  links to the same review. See [Troubleshooting](docs/troubleshooting.md#roles-look-out-of-date-or-you-want-to-start-over).
- macOS, Windows: **Settings → General → Hide notification details**. Alerts then say only that
  access is expiring or expired, that an access package expired, that an approval was requested or
  that Elevate has an update, with **Open Elevate for details** and no Extend or Activate again
  button; clicking one still opens Elevate. On for new installations; an upgrade keeps detailed
  alerts until you change it. Changing it rebuilds every scheduled alert, and turning it on clears
  those already shown. When notifications are off for Elevate, the same section says so and links
  to the system's notification settings.
- macOS, Windows: a tenant with a square logo in its Entra company branding shows that logo where
  it showed its two-letter monogram. The logo is read from the tenant's public sign-in page when
  the tenant is added and on every Refresh you start, so no extra permission or role is needed. In
  dark mode the logo the tenant made for dark backgrounds is used, when it has one. A tenant
  without its own logo keeps its monogram.

### Changed

- macOS, Windows: **Discover tenants** from an account's menu or a tenant's "No roles" card opens
  Settings → Accounts → Discover tenants in the panel, where macOS used to open a separate window.
  Back or Cancel returns to where you were; from the Accounts page it returns to the account list.
- macOS, Windows: **Quick start with the shared Elevate app…** in Settings → App registration
  shows the shared app's full terms as a page in the panel instead of a dialog. **Use shared app**
  fills the field for the usual review; Cancel or Back leaves the draft as it was.
- macOS, Windows: **Add tenant…** opens Settings → Accounts → Add tenant in the panel instead of a
  window, with the account above the field and any error beside it. Back or Cancel returns to where
  you were.
- macOS, Windows: **Save as profile…** in select mode opens a page in the panel instead of a
  window. Back or Cancel returns to the list or review page with every role still checked; a
  refused name keeps the page and what you entered.
- macOS, Windows: **Add account…** and an account's **Change app registration…** (or **Upgrade to
  Entra app registration…**) open as pages in Settings → Accounts in the panel instead of their
  own windows. The Microsoft sign-in still opens outside the panel; what you typed is kept while it
  does, and the panel comes back on the same page with how the sign-in ended. A sign-in is never
  retried on its own, and the page cannot be left while one is in progress. Opened from the
  sidebar or the welcome screen, Cancel returns there; from Settings → Accounts, to the list.
- macOS, Windows: **Manage profiles…** and a profile's **Edit…** open the profile library and
  editor as pages in the panel instead of the Profiles window. The library lists your profiles
  and the organization's with a search and **New profile**; a profile opens its editor, and
  **Add roles** is a page over the editor instead of a popover or dialog. Done, Back or Escape
  steps back one page, to the list or to where **Edit…** was chosen; a name being typed is kept
  if the panel closes and reopens. **Run…** in the editor shows the run form in the panel.
- macOS, Windows: **Configure known PIM roles…** opens a **Known roles** page over the tenant in
  the panel instead of a window. Entra roles, Azure resources and Groups are a segmented choice,
  Azure scopes get a full-width line above the role name, and the count with Cancel and Save stays
  below. Escape clears the search, then leaves without saving; a panel that closes and reopens
  keeps what was typed. On Windows, an Entra role that is not in the built-in catalogue is no
  longer dropped when you save.
- macOS, Windows: **Deactivate roles from run…** opens as a page over the profile in the panel
  instead of a window, with the run's roles in one scrolling list and the count and buttons below.
  Back or Escape returns to the profile, but not while roles are being ended. From the Profiles
  window it still opens in a window on macOS; on Windows it opens the panel on that page.
- macOS, Windows: **Review** and **Details** on a request in **To review** open the request as a
  page in the panel instead of a window. **To review** stays selected in the sidebar, the header
  names the step (**Review request**, **Approve request**, **Deny request**), and Back or Escape
  steps out of the decision, then returns to the list at the same request. A panel that closes
  while you decide reopens on the page with your reason as you left it.
- macOS, Windows: **Activate** in select mode continues on the review page instead of opening a
  window, for one role as for several. Every checked role is listed; one already active or on its
  way stays in view as skipped, with its reason. Results stay until you press **Done**, and only
  confirmed failures can be retried. A notification's or shortcut's single-role form still opens
  in a window of its own.
  The page is laid out as a profile run: the same rows with the duration beside the name, a
  checkbox to leave a role out of this run, the same **Start at**, justification and ticket
  fields, and "N roles selected" in the footer.

- macOS, Windows: an "expires in 5 minutes" alert opened after that activation ended says the
  alert is out of date instead of opening a form, and one for a role not loaded yet says so instead
  of doing nothing. An assignment the service gave no ID keeps the same alerts across refreshes
  instead of gaining duplicates.

- macOS, Windows: the first-run panel is now **Welcome to Elevate** with one button, **Add
  account…**, the same dialog the sidebar opens. Without a registration, Add account lists the
  setup choices your organization permits, led by **Use the shared Elevate app**: its full terms,
  then **Use shared app** sets it and shows the sign-in page without opening the browser; Cancel
  changes nothing. **Open Settings** is offered when only a registration would help, and when no
  sign-in method is permitted the panel says **Sign-in is unavailable**, hides Add account and
  offers only your organization's help desk. A returning user no longer sees the welcome while
  saved accounts load, and a startup error comes before any prompt to sign in. The first account
  you add opens on its home tenant, unless you moved elsewhere while signing in.
- CLI: `elevate login` without a client ID lists the setup choices your organization permits,
  including `elevate config set client-id shared`.
- macOS, Windows: a tenant read for the first time says **Checking your roles**, and **No roles
  found in** the tenant, naming the account, only after every source answered, with **Discover
  tenants…** and **Check again**. A source that fails (Azure, Entra, Groups or App roles) is named
  above the roles that did load, with a **Retry** for that source alone. Offline, a tenant shows its
  saved roles with when they were last read; without saved roles it says they have not been checked
  yet instead of showing none. All tenants says the same for a tenant not read yet, never "No roles".
- macOS, Windows: a sign-in an administrator has not approved shows **Admin consent needed** at the
  top of Add account, with the registration's consent page and **Try again**, apart from other
  sign-in errors.
- CLI: `elevate login` says when an administrator must consent, with the consent page, and no
  longer reports "0 eligible roles" when a source could not be read.
- macOS, Windows: **Active access** has three lists, **Active**, **My requests** and **To
  review**, each with its own count for the chosen account and tenant, and a menu to narrow them to
  one with **Show all tenants** to go back. **To review** is also in the sidebar while requests
  wait for you, and a tenant's own view says how many wait there. Search covers requester, role,
  scope, tenant and account; requests are oldest first, with **Time unavailable** when the service
  gives no time.
- macOS, Windows: a request is decided from a review window that shows the requester, role or
  group, scope, the account you decide as, tenant, duration, submission time and the full reason,
  with the exact path or ID when two requests would read the same. **Approve…** and **Deny…** start
  with an empty reason (Deny needs one), Return never sends, and Elevate reads the request again
  before sending: a request someone else settled says **This request is no longer pending.**, a
  changed one is shown again, and one decision is never sent twice. Extend, renew and unknown
  requests open the Entra admin center or Azure Portal instead. The confirmation says **Approval
  submitted** or **Denial submitted**, not that access was granted.
- macOS, Windows: a notification for a new request opens **To review** on its account and tenant.
  Requests are tracked by account, tenant, kind and ID, so the same ID in two tenants is two
  requests; requests already announced by an earlier version are not announced again.
- macOS, Windows: when a list of requests cannot be read, the last read stays visible with its
  time and a note above it; you can open those requests, but deciding or withdrawing waits for a
  refresh. The other lists keep working.
- macOS, Windows: **Withdraw…** and **Cancel schedule…** ask first, naming the account, tenant,
  role and scope, and check the request again before sending. A schedule that has started is never
  canceled or ended by it.
- CLI: `elevate approvals` lists requests oldest first with their scope, exact reference, tenant ·
  account, request type and submission time; JSON adds `scopePath`, `targetId`, `canDecide`,
  `portalReason`, `scopeText` and `exactReference`. An ID that matches requests in several tenants
  or providers is refused with the candidates listed. A denial needs `--reason` (or asks for one),
  portal-only requests are refused with the portal to use, and the request is read again before
  sending. Short request IDs now include the kind, so IDs printed by earlier versions may differ.
- CLI: `elevate cancel` asks first (`--yes` skips it), withdraws only a request that is still
  waiting, and never cancels a schedule that has started.
- macOS, Windows, CLI: the last approval reason is no longer remembered or filled in.
- Docs: [Requests and approvals](docs/approvals.md) replaces "Approving requests", and the guide
  pictures show the new lists.
- macOS, Windows: **Settings** has pages of its own (**General**, **Accounts**, **App
  registration**, **Shortcut**, **Organization** when your organization manages Elevate, **About &
  support**) and **Back to roles**, which returns to the view you left with its search, filters and
  selection intact.
- macOS, Windows: **Settings → Accounts** lists and searches every account and its tenants. Each
  account shows its own reading, failed and sign-in-needed state with **Sign in** beside it,
  **Manage** for its app registration and sign-out, and **Discover tenants…** and **Add tenant…**
  for that account alone.
- macOS, Windows: **Discover tenants** separates available from already tracked tenants, keeps
  what you ticked while you search, re-reads the account's memberships when you click **Track N
  tenants**, and reports a tenant that could not be tracked on its own row so **Retry** tries only
  those. **Add tenant…** names the account and refuses a tenant it already tracks.
- macOS, Windows: the default app registration changes only when you click **Change
  registration**, after Elevate has listed the accounts that will need to sign in again. Pressing
  Return or leaving the field no longer applies it.
- macOS, Windows: removing a tenant and signing out name the account, the tenant and the
  configured roles and profile entries Elevate forgets, say that active access is not ended, and
  link to **Active access**.
- macOS, Windows: **Save as profile** shows the account, tenant and scope of every role, keeps
  what a role is doing now (**Active now**, **Pending approval**, **Scheduled**) apart from the
  **Next run** duration, and saves a duration changed in the form with the profile. **Pin to
  Quick access** is offered while saving; when every pin is in use the profile is saved without
  one and Elevate says so. Saving never changes current access.
- macOS, Windows: the Profiles window lists **My profiles** and **Organization** separately,
  **Run…** is its one emphasized button, and **Move up**, **Move down**, **Deactivate roles from
  run…** and **Delete profile…** are under **⋯**. **New profile** asks for a name and stores
  nothing until it is created. A rename to a name your organization publishes is refused next
  to the field and the old name stays. Giving a profile the global shortcut while another has
  it names that profile and asks first. Deleting says whether the profile leaves Quick access
  or the shortcut, and that current access is not changed. A published profile lists what could
  not be matched instead of showing nothing.
- macOS, Windows: **Add roles** searches tenants and subscriptions as well as roles, shows each
  role's scope, marks roles the profile has as **Already included**, and adds new roles after
  the existing ones instead of re-sorting the profile.
- macOS, Windows: **Deactivate roles from run…** (was **Deactivate roles…**) names the run by
  its date, local time and zone, groups its roles by tenant, and leaves a role that another
  profile also uses unchecked with a warning. The red **Deactivate N roles** button counts only
  the checked roles that can be ended now; a blocked role says why and when.
- macOS, Windows: activating never ends access. A role that is already active, awaiting
  approval, being provisioned or scheduled is left out of every activation, from a row, Option-
  or Ctrl-click, the search field, a notification, a selection or a profile. Previously,
  activating an active role outside a profile ended it first.
- macOS, Windows: **Extend** always opens a review, including from the expiry notification's
  button; one-click Extend and the **Change…** button are gone. The review names the tenant,
  account, scope and time left, explains that the current access ends first and that the new
  duration starts at the replacement, and keeps **End and request again** disabled until **I
  understand access may be interrupted** is ticked. The tick is for one exact assignment and
  one duration, and Cancel has the focus. If the assignment changed, expired or cannot be told
  apart, nothing is ended. If ending it fails, no replacement is requested; if the replacement
  fails the form says "Access ended · Replacement failed", and a replacement that waits for
  approval is reported as access ended with approval outstanding.
- macOS, Windows: the activation form reads Duration, then Start (**Now** / **Later**), a
  **Requested end** preview with local date, time and time zone, and a labelled
  **Justification** (marked optional when it is). Return adds a line in the justification;
  only the button sends. The button says what it does (**Activate**, **Schedule activation**,
  **Request approval**) and the line beside it says what is missing while it is disabled. The
  form under a row repeats the tenant and account. Windows refuses a start time that the clock
  change skips or repeats.
- macOS, Windows: activating several roles opens **Review activation**. Skipped roles stay
  listed with the reason and no longer count towards the ticket or justification rules; the
  button counts what will be sent ("Activate 2 roles", "Submit 2 requests") beside a summary
  ("1 activation · 1 approval request · 1 skipped"); a role that changes state under the review
  has to be confirmed before sending. The window only closes by itself when every role was
  granted. Otherwise it stays as **Activation results**, where **Retry N failed** sends only
  the failures, **Done** withdraws nothing, and an outcome the service never reported reads
  **Unknown** with **Refresh**.
- macOS, Windows: **Deactivate** asks first, on the assignment's own row, with Cancel focused.
  The cancel buttons are now **Cancel request** and **Cancel scheduled**, and withdrawing a
  request targets exactly the request on that row, never an active assignment of the same role.
- CLI: `elevate extend` asks before it ends the current access when run in a terminal; `--yes`
  skips the question and scripts are unaffected. Its failures now read "Could not end access:
  … No replacement was requested." and "Access ended · Replacement failed: …".

- macOS, Windows: select mode shows what each action will touch. The header shows the number of
  ticked roles with **Clear** and **Done** in place of the tenant's actions; **Done** and Escape
  ask before discarding a selection. Rows drop their buttons and stars while selecting and are
  ticked by clicking anywhere on them. The footer reads "3 selected · 2 ready to activate · 1
  already active", counts ticked roles that are in another tenant or hidden by the search or
  filters, and never offers "Activate 0 roles": with only active roles ticked, **Save as
  profile…** is the highlighted button. The new **Review selection** page lists every ticked role
  per tenant and account with its scope, requirements and state, lets you untick rows, and opens
  before **Activate** whenever the selection reaches beyond what the list shows.
- macOS, Windows: a row that is active without an eligibility behind it can no longer be ticked,
  and a ticked role that a refresh stops offering stays listed as "No longer available" and
  holds both actions until it is unticked. Removing a tenant or signing an account out drops its
  ticked roles.
- macOS, Windows: the access packages page has its own header (**Back**, **Access packages**,
  info, **Refresh**, the tenant menu) with the tenant and account named below it, a search field
  above the tabs, and a count on each tab; a count that is not known shows no number rather than
  0. The explanatory text moved behind the info button, the page's second refresh button is
  gone, and the panel footer shows when the packages were last synced. State labels are capitalised; Delivering is
  blue, waiting is amber. Escape clears the package search before leaving the page.
- macOS: in a tenant's header, **Packages** and **Select** are bordered buttons and the tenant
  menu comes last, after **Refresh**.
- Windows: a tenant's header shows the tenant's monogram beside its name, as macOS does.

- macOS, Windows: **Add account** is a sign-in flow instead of nested radio buttons. It opens on
  the registration configured in Settings, named for what it is, with one **Sign in with
  Microsoft** button; **Other sign-in options** lists only the methods your organization permits
  — Azure CLI, Azure PowerShell, a custom Elevate registration, another application — each on its
  own page of the same window, with **Back**. With no client ID in Settings the list opens first,
  a single permitted method opens directly, and when nothing is permitted the dialog says so.
  The Azure CLI and Azure PowerShell pages state before sign-in that Elevate currently supports
  Azure resource roles only with them.
- macOS, Windows, CLI: the Azure CLI and Azure PowerShell limitation now reads "With this sign-in
  method, Elevate currently supports Azure resource roles only. Entra roles and PIM for Groups
  are unavailable."
- macOS, Windows, CLI: what an account's sign-in can do in a tenant is judged from the scopes
  Microsoft's token service reports with the token, not by reading the access token. An Azure CLI
  or Azure PowerShell account is still Azure resource roles only by default, but where the token
  service reports that the tenant has granted that client Entra role or PIM for Groups
  permissions, Elevate reads those too; with no such report nothing changes and no Graph PIM
  request is made. A refused Entra activation no longer marks the tenant's Entra roles view-only
  on its own (the cause may be a role, a policy or Conditional Access): that happens only when
  the sign-in is known to lack the permission, and **Retry discovery** clears it.
- macOS, Windows: the panel takes its colours from the Elevate design system, the same on both
  platforms and in light and dark: the sidebar, list and heading surfaces, the selected row, and
  the colours for active, pending or expiring, failed, favorite and profile. On Windows the panel
  is now opaque instead of showing the desktop tint through it. Text keeps the system's own
  colours, and high contrast keeps the system's.
- macOS, Windows: the panel is redesigned. **Active access** lists what is in effect by account
  and tenant, with requests apart; the browse list takes a kind (All, Entra, Azure, Groups, Apps),
  a **Status** (All, Eligible, Active) and, on Azure, a subscription. Subscriptions are headings
  with their own counts, rows read "scope · type · source", the sidebar has one **Quick access**
  section for starred roles and pinned profiles, tenants carry a two-letter mark, and the footer
  says when the roles were last read. The role list no longer repeats the **Nothing active**
  card. A profile's **Activate** button stays in view with the
  number of roles selected.
- macOS, Windows: a role held through more than one assignment (directly and through a group,
  say) is one row per assignment, each with its own time left and its own **Deactivate**. Where
  the service gives no way to tell two apart, the row says so instead of guessing. **Extend** is
  not offered for such a role, since it would have to end one of the assignments first.
- macOS, Windows: in select mode, searching no longer clears what you ticked. The bar counts what
  is selected, what the search or filters hide, and what is ready to activate; the activation
  window and **Save as profile** list every role with where it applies.
- macOS, Windows: **Save as profile** stays open with your name and selection when the name is
  one your organization publishes, and says why, instead of closing without saving.
- macOS, Windows: the header's **Select** and **Packages** buttons carry their names, and move to
  a line of their own before a tenant or account name is cut.
- CLI: `elevate active` lists every assignment of such a role, and `elevate deactivate` and
  `elevate extend` refuse a role with more than one instead of ending whichever came first.

- macOS: the Mac App Store version offers the **Azure CLI app** and **Azure PowerShell app**
  sign-in methods again, like the Homebrew, pkg and DMG installs. They sign in through the
  browser with Microsoft's public client IDs and need no Azure tool installed.
  [Getting started](docs/getting-started.md#the-mac-app-store-version) lists what still differs.

### Fixed

- macOS, Windows: with no app registration set yet, **Add account** opens on a short choice, as
  designed: **Use your organization's app** (Settings), **Use the shared Elevate app**, or **Other
  sign-in options**. Azure CLI, Azure PowerShell and the custom registrations now sit behind that
  last row instead of all appearing at once.
- macOS, Windows: an application (client) ID pasted with surrounding text, such as a whole row
  copied from the Entra overview, is reduced to the ID itself. Before, the field rejected it as
  not a GUID.
- macOS, Windows: **Select** is hidden on the welcome screen. Before, it opened select mode with no
  roles to select.
- Windows: the activation form's MFA, approval and Conditional Access notes wrap onto a second
  line. Before, a long note was cut off at the edge of the form.
- Windows, CLI: a client ID in braces or without dashes is refused as malformed, as on macOS.
  Previously it was accepted as a different registration, even when it was the one already in use.
- CLI: `profiles rename` refuses a name your organization publishes, in any letter case, as
  saving a profile already did. Previously a profile could be renamed onto a published name.
- macOS, Windows: the **Refresh** button asks a tenant for PIM for Groups again after the group
  permissions were refused once. Before, consent granted afterwards went unnoticed until
  **Retry discovery**, and the tenant kept saying an admin had not consented.
- A Microsoft Graph refusal (HTTP 403) that names a reason other than a missing permission is shown
  as "Not permitted:" with Graph's own message, on macOS, Windows and the CLI, instead of "Admin
  consent required". The "Groups off" note on a tenant carries that reason too. Such a refusal
  during activation no longer puts the tenant in manual mode.
- macOS, Windows: an expiry alert checks the exact assignment it announced. If that assignment
  ended while another of the same role is live, the alert is out of date instead of opening a
  review for the other one. Clicked before Elevate has read the tenant, it waits for that read
  instead of saying the access already ended.
- Windows: the Extend review opened from a notification or the shortcut starts on **Cancel**, and
  Return no longer sends it, as in the panel.
- macOS, Windows: when an extension ended the old access and the new request is refused as not
  eligible, the message still starts with "Access ended".
- macOS, Windows: system notifications no longer include the service's failure text. They say
  "open Elevate for details"; the reason stays in the panel.
- Windows: retrying a profile run requests a role whose last attempt failed, instead of skipping
  it silently. A profile run's scheduled start uses the time zone offset of that date and refuses a
  local time that a clock change skips or repeats, saying why under the start and keeping the time
  you chose. Deactivating while offline sends nothing.
- macOS: a scheduled start in the activation form, bulk activation or a profile run refuses a local
  time that a clock change skips or repeats, with the reason beside it, as on Windows.
- macOS, Windows: the default app registration can't be changed while an activation, deactivation,
  approval decision or sign-in is in progress, for any account. **Change registration** says "Wait
  for the request in progress to finish." Before, the change dropped the result of a request
  belonging to an account with its own registration.
- macOS, Windows: a view-only role gets no favorite star, is not listed in **Add roles**, and a
  profile cannot be saved with a role that stopped being activatable while the page was open.
- macOS, Windows: a role starred as a favorite and also pinned as a named one-role profile shows
  once in Quick access.
- macOS, Windows: All tenants says "Some roles couldn't load." for a tenant whose read partly
  failed, instead of claiming it has no roles. macOS says "No roles configured." for a tenant in
  manual mode.
- macOS, Windows: only one app-wide banner shows at a time: startup failure, then offline, then a
  sign-in reminder, then an available update. The update stays listed in Settings.
- macOS, Windows: ending a profile run where none of several live assignments is the run's own is
  blocked as "Assignment replaced or ambiguous" instead of being reported as already inactive.
- macOS: favorite and suggested-favorite rows in the sidebar no longer have a right-click menu; their
  actions are on the row and the profile page. Sending a package request closes only that request's
  form.
- macOS, Windows: the favorite star's accessibility label names the scope, tenant and account, and
  says why it is unavailable when Quick access is full. Windows announces an approval decision's
  outcome to Narrator.

## [1.14.3] - 2026-12-14

### Added

- Docs: [docs/getting-started.md](docs/getting-started.md#the-mac-app-store-version) — how the Mac
  App Store version differs from the Homebrew, pkg and DMG installs: no Azure CLI or Azure
  PowerShell sign-in, no bundled `elevate` command, updates from the App Store, and data kept in
  the sandbox container.

## [1.14.2] - 2026-12-14

### Added

- macOS: a `Store` build configuration for the Mac App Store. It runs in the App Sandbox, leaves
  updates to the Store (no update check, no **Updates** row in Settings) and, on first launch,
  moves existing state from `~/Library/Application Support/Elevate` into the app's container.
  It does not offer the Azure CLI and Azure PowerShell sign-in methods, and Settings shows
  "Mac App Store" in the version line.
- Enterprise: a `MinimumJustificationLength` managed key (1 to 500) sets the fewest characters an
  activation reason may have, for every role, on macOS, Windows and the CLI. Forms show a counter
  until the reason is long enough; the CLI prompts again or fails with a usage error. The key is in
  the mobileconfig, Intune preference file, Jamf manifest, ADMX and `managed.json` templates.

### Changed

- macOS and Windows: **Extend**, on a row, on the expiring-soon card and on the expiry notification,
  re-activates in one click with the last duration and reason, which the card shows. A new
  **Change…** button opens the form for a different duration or reason. Extend still opens the form
  when there is nothing to re-use, such as a ticket requirement or a reason shorter than your
  organization's minimum. Option-click and Ctrl-click on Extend are no longer needed.

### Fixed

- macOS: the panel's tooltips appear while another app is the active one, which is the usual case
  for a menu bar app; before, hovering its icon buttons showed nothing.
- macOS and Windows: the **…** menu buttons on tenant, profile and account headers have a tooltip.

## [1.14.1] - 2026-12-12

### Added

- macOS and Windows: a role you activate directly three times within 30 days is suggested at the
  end of the sidebar's **Favorites** section, with buttons to add it or dismiss it for good (at
  most two at a time). Removing a favorite, by its star or from the sidebar, dismisses it too.
- macOS and Windows: in a tenant's role list, roles not used for 90 days fold behind one **Rarely
  used · n** row at the bottom of their kind when at least three qualify. Active roles, favorites,
  roles in your profiles and roles first seen under 90 days ago stay in the list, and search finds
  every role. The row stays empty for 90 days after upgrading.
- macOS and Windows: **Settings** ends with an **About** section naming who makes Elevate and its
  license, with links to the website, the GitHub repository, the issue tracker and the license.
- CLI: `elevate roles` marks roles not used for 90 days with `rarely used` and lists them last in
  their tenant; `--json` gains `rarelyUsed` and `lastUsed`.

### Changed

- macOS and Windows: a role row shows the activation animation where its spinner was while a
  request runs, with the activation card open or collapsed, beside what the request is doing:
  "activating", "extending" or "withdrawing". The card shows its status text once there is a result.

### Fixed

- macOS, Windows and CLI: granting admin consent for the shared Elevate app ends on the result
  page at <https://frodehus.github.io/elevate/consent.html> again; the old `elevate.reothor.no`
  address no longer answers.
- macOS, Windows and CLI: when Microsoft Graph refuses to list a tenant's PIM app roles, **Apps**
  (and `elevate roles`) says so instead of showing "No eligible app roles."

## [1.14.0] - 2026-12-12

### Added

- macOS and Windows: a star on every role row adds the role to a new **Favorites** section in the
  sidebar, or removes it. Favorites and pinned profiles share the sidebar's four places.
- macOS and Windows: the panel's height can be changed by dragging its bottom edge (macOS) or top
  edge (Windows), and is remembered like the width.
- macOS and Windows: in **All**, each tenant's roles are grouped under Entra roles, Azure resources,
  Groups and Applications. A heading collapses for that tenant and stays collapsed; a search opens
  it again.
- macOS and Windows: two subscriptions with the same name show the end of their IDs.
- macOS and Windows: each active role shows a bar for the time it has left.
- macOS and Windows: the Reothor Labs logo is shown at the bottom of **Settings**, and nowhere else.

### Changed

- macOS and Windows: a tenant's **Active access** list follows the selected tab, so **Apps** shows
  only active app roles. **All**, and Home, still show every kind.
- macOS and Windows: the sidebar is one scrolling list with **Active access** and **All tenants** on
  top, then Favorites, Profiles and Accounts. **Settings** moved from the bottom of the main view
  to the bottom of the sidebar.
- macOS and Windows: **Settings** opens inside the panel instead of in a window of its own. It is
  a sidebar destination like a tenant or a profile; the tray menu, ⌘, / Ctrl+, and the link in
  Manage profiles open the panel on it.
- macOS and Windows: the "Tenants" section is called **Accounts**, the filter field reads
  "Search roles", and the "Active now" section is called **Active access**. The main view's header
  names what it shows.
- macOS and Windows: a privileged role is marked with a shield instead of a crown.
- macOS and Windows: the panel opens 630 wide and 650 tall until you resize it, and keeps that size
  instead of growing and shrinking with its content.
- macOS and Windows: the sign-in reminder is shorter and hides while the account's **Sign in** row
  is on screen.
- macOS and Windows: **Activate** takes the accent colour only under the pointer (and on the
  highlighted row on macOS).
- Windows: the Eligible bar with the All, Entra, Azure and Groups control stays in place while the
  list scrolls.
- macOS and Windows: removing a favorite deletes the one-role profile the star created, instead of
  leaving it under Profiles. A profile you renamed or bound to the shortcut is only unpinned.

## [1.13.2] - 2026-12-11

### Fixed

- macOS: the role list could stop at about half the panel's height, showing one eligible role under a long Active list. It now fills the panel.

## [1.13.1] - 2026-12-01

### Fixed

- macOS and Windows: a role deactivated before its end no longer comes back a moment later with its
  "expires in 5 minutes" and "expired" notifications. A refresh that read the tenant just before the
  deactivation, or was answered by a service that had not caught up, could restore it; that also
  applies to an Extend whose re-activation fails.
- macOS: a reopened panel no longer shows a deactivated role as "Deactivated" again before the
  **Activate** button returns, and an old "could not deactivate" message does not stay on the row.

## [1.13.0] - 2026-12-01

### Changed

- macOS and Windows: activating or extending a single role now happens in the panel. The row opens
  in place with the duration, reason and policy notes under it, instead of a separate window. What
  you typed survives the panel closing, as does an activation waiting for a sign-in, and a
  notification reports an activation that ends while its row is not on screen. Activating several
  roles at once and the Extend action on an expiry notification still open a window.

## [1.12.3] - 2026-11-30

### Added

- macOS and Windows: the panel can be made wider, up to 900 points, by dragging a side edge (either
  one on macOS, the left one on Windows, where the right edge sits by the tray); the width is
  remembered. The edge can also be moved from the keyboard or an assistive tool.
- macOS and Windows: the Run profile window can be made wider.

### Fixed

- macOS and Windows: a profile opened while its tenant was still being read no longer shows its
  roles as "loading…" with **Activate** disabled until the profile is reopened. The rows update when
  the read ends, and a tenant nobody is reading shows as not eligible instead of loading forever.
- macOS and Windows: a refresh that reads nothing for five minutes is given up on and reported on
  the tenant, instead of leaving the spinner running and every later refresh doing nothing. A slow
  refresh that is still reading is left to finish.

## [1.12.2] - 2026-11-29

### Fixed

- macOS and Windows: reopening the panel on a profile whose run finished while it was closed no
  longer shows roles as activated after those activations have expired; the profile shows its
  current state.
- macOS and Windows: the same holds for roles that were deactivated early and for scheduled
  activations whose window has passed. A failure you have not seen stays on the profile.
- macOS and Windows: a request that was awaiting approval and has since been denied or withdrawn
  no longer brings the profile back as pending.
- macOS and Windows: running a profile in the first minute or so after one of its roles expired
  no longer skips that role as already active.

## [1.12.1] - 2026-11-28

### Changed

- macOS and Windows: the Refresh button shows a spinner while a refresh is running, in every view.
- macOS and Windows: roles that are already active can be ticked in selection mode, so they can be
  saved to a profile. **Activate** skips them.

## [1.12.0] - 2026-11-25

### Added

- macOS, Windows and CLI: **PIM for app roles (preview).** App roles you are eligible for on an
  enterprise application are listed, activated, deactivated and added to profiles like any other
  role, with the application's name beside them. The apps have an **Apps** view next to Groups; in
  the CLI use `--kind apps`. Organization-published profiles name one with `"kind": "appRole"`, an
  `app` and a `role`. Requests for an app role that await your approval show
  under **Approvals** with the rest. Only tenants with the preview show any. No new consent is
  needed. **Going back to an earlier release afterwards is not supported:** it cannot read a
  state file that mentions an app role, sets it aside as `state.json.bak` and starts with no
  accounts.
- macOS and Windows: **a progress bar for a profile run of three or more roles**, with one segment
  per role and a count such as **2 of 4 activated · 1 failed**. The window for activating several
  selected roles shows it too. In the CLI the results table carries the same count as its
  caption.

### Fixed

- macOS: in the panel, a role's status during a profile run sits at the end of its row, so the
  statuses line up whether or not a role has a scope caption.

## [1.11.0] - 2026-11-25

### Changed

- macOS and Windows: **a new panel, built around what is active.** A sidebar that is always
  visible lists your pinned profiles, then **All tenants** and every account with its tenants; a
  tenant row shows how many roles are active in it, or a warning when its roles could not be
  read, and an account that needs to sign in shows **Sign in** with its tenants dimmed. The main
  view opens on **Home**: **Approvals**, **Active now** across every account, and **Browse all
  roles**. The first active role in its last fifteen minutes is drawn as a card with **Extend** as
  its main button, and with nothing active a **Nothing active** card sits above the role list.
  Select a tenant to see only that tenant's approvals, active roles and eligible roles, with its
  **Access packages…** button in the header.
  The panel is wider than before, on both platforms, to make room for the sidebar.

- macOS and Windows: **an All view, and the Entra, Azure and Groups control moved.** **All · Entra
  · Azure · Groups** now sits in the **Eligible · N** bar, and **All**, which shows the three kinds
  together, is new and the default until you pick another. The control narrows the eligible roles
  only: Approvals and Active now always show every kind. With a tenant selected, a filter reads
  "Filter roles in <tenant>" and ends with **N more in other tenants** when the query matches
  elsewhere.

- macOS and Windows: **profiles live in the sidebar and open in the panel.** The chip row under the
  tabs is gone. Click a profile to see it in the main view with each role's own duration as a small
  menu, the remembered reason, **Start at** and **Activate N**; Option-click (Ctrl-click on
  Windows) still runs it silently. A draft, a run in progress and results you have not seen
  survive closing the panel. The run window remains for the global shortcut, a notification action
  and **Run…** in the Profiles window. **All N** stays a searchable list, opened from the Profiles
  header.

- macOS and Windows: **access packages open in the panel, not a window.** The tenant's **Access
  packages…** button shows the four tabs in the main view, with a back arrow, and requesting a
  package shows the form there too; submitting or cancelling returns to the package list. The
  separate window and request sheet are gone.

- macOS and Windows: **the sidebar's sections collapse, and Escape steps back.** **PROFILES** and
  **TENANTS** fold away (a collapsed header still shows the profile count, or the active count and
  a warning), and Elevate remembers it. One sidebar row is filled in the accent colour:
  the selected profile, tenant or **All tenants** (the **All N** control stands in for an unpinned
  profile, and nothing is filled while **PROFILES** is collapsed). Escape dismisses one thing per press: the
  access package form, the access packages, the filter, a profile, select mode, then browsing back
  to Home. It never changes the selected tenant, and with nothing left it closes the panel. On
  Windows, confirmations (sign out, remove a tenant, delete a profile) are dialogs; on macOS they
  are cards inside the panel.

### Added

- macOS, Windows and CLI: **a crown marks privileged roles.** A role is privileged when Microsoft
  flags its Entra definition as privileged, or when it is Azure Owner, Contributor, User Access
  Administrator or Role Based Access Control Administrator. The apps show a small crown after the
  role's name wherever it is drawn as a row (the role list, Active now, the Extend card, profiles,
  the run window and select mode), with the tooltip "Privileged role". The CLI writes `privileged`
  after the name in `elevate roles` and `elevate status`, and `isPrivileged` in `--json`. Groups
  and access packages are never marked, and nothing about activating a privileged role changes.

## [1.10.2] - 2026-11-23

### Fixed

- Windows: **the installer builds again**, after a newer build image stopped the 1.10.1 release
  before it was published. This release also carries the macOS fix listed under 1.10.1.

## [1.10.1] - 2026-11-22

### Fixed

- macOS: **the panel's role list no longer opens blank after the Mac wakes from sleep.**

## [1.10.0] - 2026-11-17

### Changed

- macOS and Windows: **roles show at launch.** The app remembers the roles from the last session
  and shows them as soon as it starts, while the refresh runs in the background. Activating a role
  you have lost since then fails with "You are no longer eligible for this role" and refreshes
  that tenant's list.

- macOS: **no search button in the panel, as on Windows since 1.9.0.** The filter field is always
  shown, so the magnifier is gone; ⌘F still jumps back to the field.

## [1.9.0] - 2026-11-16

### Changed

- Windows: **the flyout is built for the keyboard, from tester feedback.** The filter box is always
  shown and has the focus when the flyout opens, so you can type straight away (the search button
  is gone; Ctrl+F still jumps to the box). Enter activates the top match, Down moves into the list,
  the arrow keys move between rows and Enter activates the focused one. In the activation and
  run-profile windows the reason is focused, Enter activates (Shift+Enter adds a line), Tab goes
  from the reason to **Activate** before **Cancel**, and the scheduling switch reads **Start later**
  instead of "Start now".

- macOS: **the panel opens ready to type, from the same feedback.** The filter field is always
  shown and focused when the panel opens (the magnifier and ⌘F jump back to it). Down and Up move a
  highlight through the role rows and Return activates the highlighted role, or the top match when
  nothing is highlighted. In the activation and run-profile sheets the reason field has the focus.

### Added

- macOS: **favorite a single role.** Right-click a role and choose **Add to favorites**; as on
  Windows it becomes a pinned one-role profile in the chip row.

- Windows: **favorite a single role.** Right-click a role and choose **Add to favorites** to pin it
  to the chip row as a one-role profile; it runs, renames and unpins like any other pinned profile
  and counts towards the four pins.

## [1.8.1] - 2026-10-01

### Added

- Windows: **the MSI can install for all users of a PC.** Run it as before and it installs for the
  current user into `%LOCALAPPDATA%\Programs\Elevate` with no administrator rights. Run it with
  `ALLUSERS=1` (`msiexec /i Elevate-<version>-x64.msi ALLUSERS=1`) and it installs into
  `%ProgramFiles%\Elevate` instead, with the Start Menu entry for everyone and the CLI on the
  system PATH; that needs an administrator, and is what an Intune deployment in the device
  context wants. Upgrade a per-machine install the same way, with `ALLUSERS=1`; without it the
  installer stops and says so, where it would otherwise put a second, per-user copy next to it.
  Installing for all users does not remove a copy a user installed for themselves; uninstall that
  one first.
  See [docs/enterprise/windows-intune.md](docs/enterprise/windows-intune.md). (#205)

### Fixed

- Windows: **`winget upgrade Reothor.Elevate` no longer refuses the new version.** It answered "A
  newer package version is available in a configured source, but it does not apply to your system
  or requirements": the winget manifest declared the installer as user scope, while Windows
  registers a per-user MSI where winget reads it as machine scope, so winget ruled every installer
  out. The manifest no longer declares a scope. This takes effect with the manifest of the next
  release; to get from 1.7.0 to 1.8.0, run the 1.8.0 MSI from the release page. (#205)

- macOS: **expired activations no longer linger after the Mac wakes.** When a background refresh
  could not renew a sign-in silently — a browser sign-in account after a long sleep, for example —
  the tenant kept its last-known rows, and activations that had ended meanwhile stayed in **Active
  now** with a Deactivate that could only fail. Elevate now drops an activation a minute after its
  end time, whether or not the tenant could be read. A tenant waiting for a sign-in to refresh is
  also marked with an orange warning on its header instead of the grey info glyph that plain
  limitations use; press Refresh to sign in.

- Windows: **expired activations no longer linger after the PC wakes.** As on macOS, a background
  refresh that could not renew a sign-in silently kept the tenant's last-known rows, including
  activations that had ended meanwhile. Elevate now drops an activation a minute after its end
  time, whether or not the tenant could be read. A tenant waiting for a sign-in to refresh is also
  marked with an orange warning on its header instead of the grey info glyph that plain
  limitations use; press Refresh to sign in.

- CLI: **`elevate watch` no longer keeps listing activations that have ended.** When a re-read
  failed — a sign-in it could not renew silently, a dropped network — the table kept the last rows
  it had, including activations whose end time had since passed. `watch` now drops a row as soon as
  its end has passed, whether or not the last read got through.

## [1.8.0] - 2026-09-19

### Added

- macOS, Windows and CLI: **the Azure tab is a scope tree, and a subtree is one click.** Azure
  resource eligibility does not scale in a flat list — a platform engineer eligible for Contributor
  on sixty subscriptions had sixty sibling rows to read and sixty clicks before the single
  activation Elevate promised. The **Azure** tab now groups its rows by the hierarchy the ARM scope
  string already describes: management group, subscription, resource group, resource, each header
  opening and closing and saying how many roles sit under it. A scope that only passes through — no
  eligibility of its own, one way down — is folded into the node below and named there ("Alpha /
  prod"), and a scope leading to a single role gets no header at all, so a narrow panel spends no
  row or indent on nothing. In select mode a scope header carries its own checkbox that takes every
  eligibility under it at once. The search box narrows the tree rather than sitting beside it, now
  reaches the whole ARM path, and keeps matches in their place in the tree even under a header you
  had closed. For scripts, `elevate` gains `--under <scope>` (everything at or below a resource
  group or subscription name, a subscription id, or a whole path, compared step by step so
  `/subscriptions/abc` never swallows `/subscriptions/abcdef`) and a glob form of `--scope` where a
  `*` crosses slashes (`--scope "/subscriptions/*"`); `--scope` without a `*` is the substring
  search it always was. `elevate activate --all` then takes every role the filters and names match
  instead of insisting each name picks exactly one, which is the scripted form of the subtree
  checkbox. Management groups sit beside the subscriptions rather than above them, in the panel and
  for `--under`: ARM writes a management group scope as its own flat path and never repeats it in a
  subscription's, so the eligibilities alone cannot say which subscriptions belong to which
  management group. ([#186](https://github.com/FrodeHus/elevate/issues/186),
  [#194](https://github.com/FrodeHus/elevate/issues/194))
- macOS and Windows: the activation sheet no longer signs off with "Active", the word that means
  only that PIM wrote the assignment down. It holds for the first effective-access check and closes
  on **Ready** when the access is already there, on **Activated** when the check has not answered in
  a few seconds — it never holds you there for minutes, and the panel row carries the rest. A role
  that reaches its propagation deadline without coming into effect now also raises a notification
  naming the likely cause, rather than saying so only on a row nobody is looking at by then. Follows
  [#181](https://github.com/FrodeHus/elevate/issues/181), which showed the propagating state on the
  row but left the sheet — the path most activations actually go through — saying what it always had.
- macOS, Windows and CLI: **the green light now means something.** PIM reports an assignment active well
  before the access works, which is the most-repeated complaint about PIM. After an activation
  settles, Elevate probes the thing that would actually enforce the role — for an Entra directory
  role a token minted right then, looking for the role in its `wids` claim; for an Azure resource
  role Azure's own permission check at the activated scope, compared against what the role
  definition grants; for PIM for Groups a fresh token's `groups` claim, falling back to Graph's
  transitive membership check. `elevate activate --wait`, `elevate profiles run --wait` and
  `elevate run` now wait for that rather than for PIM's record, and report one of three outcomes
  per role: in effect, active but still not in effect (with the likely cause named — almost always
  a stale token in another tool), or active but not observable from here, which covers a
  directory-scoped Entra role, group ownership and sign-in methods whose tokens cannot be read.
  `elevate run --settle 2m` now bounds that check instead of being a blind pause; `--settle 0`
  turns the check off and keeps the old fixed 30-second pause for groups. In the panels a row that
  is active but not usable yet shows a hollow green dot and "propagating (~3 min)" beside its
  countdown, which keeps running because the clock started when PIM recorded the activation; the
  dot fills and a notification arrives the moment the access is really in effect, so switching away
  and coming back at the right time now works. A role that never confirms says "not in effect yet"
  and names the likely cause on hover. See
  [Activated, but nothing happened](docs/troubleshooting.md#activated-but-nothing-happened).
  ([#181](https://github.com/FrodeHus/elevate/issues/181))
- CLI: `elevate token --resource arm|graph|<resource uri>` prints an access token on stdout and
  nothing else, so a command that authenticates itself — a `curl` against ARM, in-house tooling —
  can make one authenticated call with what is active now. A command rather than an exported
  variable because it refreshes, is not inherited by every descendant process and works outside
  `run`: `elevate run --role Contributor -- sh -c 'curl -H "Authorization: Bearer $(elevate token
  --resource arm)" https://management.azure.com/...'`. `--format json` adds the resource, account,
  tenant and expiry, and `--format kubectl` prints an `ExecCredential`, so kubectl can call
  `elevate token` as an exec credential plugin and get a fresh token whenever the old one expires.
  For a command that cannot call back out — a compiled binary, a container entrypoint —
  `elevate run --export-token arm -- ./my-tool` puts the token in `ELEVATE_ARM_TOKEN` for that
  command only, never in your shell. Tokens are minted after the activation is active rather than
  taken from the cache, so what was just activated is in them, and are never logged. `token`
  activates nothing itself. `--resource graph` is refused without `--i-know`, and warns when given
  it: Elevate's Graph token carries only the four permissions its registration is consented for, so
  a Graph call outside them is refused however privileged the role that was just activated. ARM has
  no such ceiling.
- macOS, Windows and CLI: organization co-branding. Four managed-configuration keys —
  `OrganizationName` (1–32 characters, which gates the other three), `OrganizationTitleStyle`
  (`by`, `managedBy` or `none`), `OrganizationSupportUrl` (`https://` only) and
  `OrganizationSupportEmail` — add your organization's name beside Elevate's own and point users
  at your help desk. The name appears as a caption under the title in the panel, on the first-run
  screen and in Settings, and the support contact becomes a "Get help from <name> IT" link there
  and is appended to CLI sign-in and activation failures. Elevate's own name and icon are never
  replaced. Diagnostics names the organization. The Windows ADMX template and the macOS and Intune
  templates carry all four.
- Windows: an account can now use its own Entra app registration instead of the one in Settings,
  matching macOS. Choose **Use a different registration** under **Entra app registration** in Add
  account, or **Change app registration…** / **Upgrade to Entra app registration…** from an
  existing account's menu. Each pinned client ID gets its own MSAL (WAM) public client, so its
  tokens stay separate; its admin consent links use that client ID. Both options are hidden when
  the organization manages the client ID, and such an account can then only move to the managed
  registration.
- CLI: an account can now use its own Entra app registration instead of the configured one, the
  last platform to gain it. `elevate login --method own --client-id <application id>` adds one,
  `elevate accounts set-client-id <account> <application id|--from-settings>` moves an account
  between registrations later — and upgrades an Azure CLI, Azure PowerShell or other-app account to
  an Entra app registration — keeping its tenants, roles and profiles. The change is saved only
  after the same account signs in with the new registration. `elevate accounts` names the
  registration each account uses. Under a managed client ID only the managed registration may be
  chosen.
- macOS: an account can now use its own Entra app registration instead of the one in Settings.
  Choose **Use a different registration** in Add account, or **Change app registration…** from an
  existing account's menu to switch later; both keep the account's tenants, roles and profiles.
  When the organization manages the client ID, such an account can only move to the managed
  registration. See
  [Using a second registration for some accounts](docs/entra-app-registration.md#8-using-a-second-registration-for-some-accounts).
- macOS: an account added with the Azure CLI app, the Azure PowerShell app or **Other app
  (browser sign-in)** can be upgraded to an Entra app registration from its account menu
  (**Upgrade to Entra app registration…**), so Elevate can also read and activate Entra roles and
  PIM for Groups for it — keeping its tenants, roles and profiles. The change commits only after
  the same account signs in with the new registration.

### Changed

- Renamed the "Company app (client ID)" sign-in method to **Other app (browser sign-in)** on
  macOS and Windows. The stored value (`custom:<id>`) and the managed-configuration key
  (`custom`) are unchanged.

- Changing the client ID no longer removes accounts, on any platform. Accounts that use the
  configured registration keep their tenants, roles and profiles and sign in again — in the apps
  they show **Sign in**, and the CLI (`elevate config set client-id`) asks them to sign in on next
  use instead of signing them out; it still confirms first unless `--yes` is given. Accounts with
  their own registration, and Azure CLI and Azure PowerShell accounts, are unaffected.
- Windows: every release now opens the `microsoft/winget-pkgs` pull requests for `Reothor.Elevate`
  and `Reothor.Elevate.CLI` itself (and the audit tool's release its `Reothor.Elevate.Audit`
  one), so `winget install` and `winget upgrade` follow the GitHub releases after Microsoft's
  review.

### Fixed

- macOS, Windows and CLI: **a role behind a Conditional Access authentication context could not be
  activated at all.** The activation was refused, the browser step-up was completed, and the retry
  was refused again with the same message — "the sign-in did not satisfy it" — however many times
  it was repeated. Two faults, both on the path between the step-up and the retry:

  Elevate never declared the `cp1` client capability, so its tokens carried no `xms_cc` claim. PIM
  will not honour an authentication context (`acrs`) from a client that has not said it understands
  a claims challenge: it answered every activation with `RoleAssignmentRequestAcrsValidationFailed`
  and re-issued the same challenge, even for a token that plainly carried the context. Elevate has
  always handled claims challenges, so it now says so — through MSAL's client configuration on
  macOS, Windows and the CLI, and as an `xms_cc` claims request on every token the loopback
  providers mint themselves, refreshes included, since a refreshed token would otherwise lose it.

  And the token the step-up produced was thrown away: the retry asked MSAL silently for "the" token
  for those scopes, and MSAL bypasses its access-token cache whenever a claims request is specified
  and makes no promise to write the result back into it, so the retry could go out with the token
  from *before* the step-up. The step-up token is now held for its own lifetime and is the one the
  retry sends, which also spares the second and third role behind the same context their own
  browser round trip.

- macOS: the panel's confirmations (Remove tenant, Sign out, Delete profile) did nothing and
  dismissed the panel on click. A `confirmationDialog` opens its own window, which took key focus
  from the menu bar panel and closed it before the click reached a button. They now confirm inline,
  as a card in the panel itself.
- macOS: a pending "Delete profile?" confirmation in the "All profiles" popover is now cancelled
  when a search query filters its profile out of the list. The card is part of the profile's row,
  so it left the list with the row while the delete stayed pending, with nothing on screen to
  confirm or cancel it.

## [1.7.0] - 2026-09-15

### Changed

- Windows: the release workflow signs the MSIs, the app's executable and assemblies, `elevate.exe`
  and `elevate-audit.exe` with a Certum code-signing certificate (SimplySign) instead of Azure
  Artifact Signing, which is not offered to individuals outside the USA and Canada. The publisher shows as "Open Source
  Developer Frode Hus"; SmartScreen may still warn on a new release until reputation builds.

## [1.6.7] - 2026-09-14

### Changed

- elevate-audit: the HTML report opens with an executive summary — a one-sentence verdict and one
  tile per area (Entra roles, PIM for Groups, Azure RBAC, Guests, Workload identities, Hygiene,
  Coverage) that links to its section — instead of four severity counts. Sections are collapsible,
  group findings roll up into one card per group with a membership outline, a nesting diagram and
  the people reached, and a small inline script adds search, severity filters, expand/collapse and
  50-row caps. The page is complete with JavaScript off and still loads nothing from the network.
- elevate-audit: every "Start here" item now carries a pill naming its area, so "User Access
  Administrator on Production" reads as Azure RBAC rather than an Entra role, and the pill links to
  that section.

## [1.6.6] - 2026-09-14

### Fixed

- macOS: the "Active now" section was missing from the panel since 1.6.3. The bulk profile
  deactivation change kept a copy of the rows in the view and filled it from a task that never ran
  inside the panel's lazy list, so the section stayed hidden even with roles active. The rows now
  come straight from the model, which also holds a just-deactivated row for the moment its icon
  confirms.
- Windows: signing an account out, or changing the client id, now also clears its remembered
  deactivation errors and in-progress phases, so a stale "deactivation refused" message cannot
  reappear on a row after the same account is signed in again.

## [1.6.5] - 2026-09-13

### Added

- Windows: a startup failure now shows in the flyout as an error bar ("Elevate cannot start") with
  the message and an Open Settings… button, in place of the role list, as the macOS panel does.
  Settings repeats the message next to Copy diagnostics. Before, the flyout stayed empty and the
  reason was only in `elevate.log`.

### Changed

- Windows: expiry notifications are now scheduled with Windows instead of being timed inside the app,
  so the "expires in 5 minutes" and "expired" toasts still appear after Elevate is quit or crashes, as
  they do on macOS. **Extend** and **Activate again** launch Elevate when it is not running. The
  in-app timer remains as a fallback when the system schedule is unavailable.
- macOS, Windows and CLI: the "Cached tokens may be stale" hint after an Azure or group activation
  now appears only for accounts signed in with the Azure CLI or Azure PowerShell app, where Elevate
  shares the tool's token cache. For an account signed in through an app registration Elevate cannot
  tell whether the Azure CLI, Azure PowerShell or kubelogin were ever used as that account, so the
  hint no longer asserts that their cached tokens exist.
- Windows: the deactivation review uses the same pre-flight verdicts as macOS. A role whose
  assignment has not been confirmed active shows "Awaiting active assignment confirmation", one
  without a verifiable identity or original activation interval says so, a replaced or expired
  assignment reads "Assignment replaced" or "Already inactive or expired", and the minimum period
  line becomes "Can be deactivated in N s (minimum activation period)". The **Deactivate** button
  is disabled while every remaining role is blocked instead of only when offline.
- Windows: the tenant menu's "Open admin consent link…" is now offered for every account signed in
  with the Entra app registration method, not only after discovery fell back to manual roles or
  groups became unavailable, so an administrator can re-consent after a scope is added before
  anything fails, as on macOS since 1.6.1.
- Windows: an account whose saved sign-in is gone at launch (a cleared MSAL or Azure CLI cache, a
  revoked session) is kept with its tenants, configured roles and profile entries instead of being
  signed out. The account row shows a **Sign in** button and its menu a **Sign in again** item
  that re-run the account's own sign-in method; refreshes skip the account until then. A read
  failure of the token caches keeps every account as it was. Matches macOS.

### Fixed

- Windows: the Profiles window says "No roles resolved yet. They appear once the tenants they
  name have loaded." for a managed profile whose tenants have not loaded, as on macOS, instead of
  the "Add roles…" hint for a control that is not there.
- Windows: in the run review, rows that are already active, pending or not eligible reserve the
  checkbox width, so their names line up with the rows that have one.

## [1.6.4] - 2026-09-12

### Added

- macOS and Windows: the run and deactivate reviews for a profile show a checkbox next to each
  role, checked by default. Unchecking a role omits it from that one run or deactivation pass;
  nothing is remembered onto the profile, and an omitted role stays available to a later pass.
### Fixed

- macOS, Windows and CLI: deactivating a role no longer fails with "Revoked". Microsoft Graph and
  Azure Resource Manager report a completed self-deactivation with that status, and the
  confirmation check added for profile deactivation only accepted "Provisioned".

## [1.6.3] - 2026-09-12

### Added

- macOS and Windows: the tenant menu gains an **Open…** submenu that opens the Azure Portal, the
  Entra and Intune admin centers, and the Defender and Purview portals directly in that tenant.
  The browser session picks the account; Microsoft's sign-in page prompts with the tenant already
  fixed when it has none.

### Changed

- macOS and Windows: profile runs can now deactivate only the exact role assignments they
  activated. Per-role eligibility and results survive restarts, partial failures can be retried,
  and confirmed deactivation uses Elevate's chevrons pulsing downward before showing success.
- macOS and Windows: per-role progress in activation dialogs and profile runs now uses Elevate's
  chevrons pulsing upward. Confirmed activation morphs them into a green circle and check mark;
  pending approval, scheduled requests and failures keep their distinct statuses. The animation
  respects reduced-motion settings, and activation dialogs briefly hold the success result before closing.

## [1.6.2] - 2026-09-10

### Added

- CLI: `elevate config set client-id shared` selects the shared Elevate app registration without
  pasting its GUID and states the no-SLA caveat once; `elevate config` then shows
  `shared Elevate app` (and `--json` gains `clientIdKind`: `shared`, `own` or null). New
  `elevate consent [--tenant <id>] [--open]` prints the admin consent link for the configured
  registration — the `organizations` endpoint by default, the shared app's consent result page as
  the redirect when the shared id is in effect and `nativeclient` otherwise, matching the apps.
  `elevate diagnostics` gains the `Client id: shared Elevate app` / `own registration` /
  `not set` line.
### Fixed

- Windows: background refreshes (the timer, wake, launch, network restore and opening the
  flyout) and the access package poll no longer open a browser tab or account-picker dialog when
  a tenant's silent token refresh needs a sign-in — a tenant whose Conditional Access demands
  fresh MFA on every refresh could reopen the tab every minute while a role was active. Such a
  tenant keeps its known rows, is not shown as a red error, and its pill lists "Sign-in needed to
  refresh" with the instruction to press Refresh; only user actions (Refresh, Sign in again, add
  tenant, activation, approvals, Retry discovery, the access packages window) may prompt. Same
  trade-off as the macOS fix: a tenant that cannot refresh silently goes stale until the user
  refreshes it.
### Added

- Windows: the optional shared Elevate app registration, matching macOS 1.6.1. The setup panel
  gains "Quick start with the shared Elevate app…" between "Open Settings…" and "Continue with the
  Azure CLI app", behind a confirmation dialog stating the no-SLA caveat; it applies the shared id
  through the normal client-id path. The "No accounts" state gains "Add account…" and "Grant admin
  consent…" while the shared id is in effect, and Settings › Entra app registration gains the same
  quick-start button (hidden when `ClientId` is managed), a "Shared Elevate app — no SLA" caption
  and "Grant admin consent…", which opens the `organizations` admin consent link. Per-tenant
  consent links redirect to the consent result page for the shared app and keep `nativeclient` for
  own registrations. Diagnostics reports `Client id: shared Elevate app`, `own registration` or
  `not set` — never the id.

## [1.6.1] - 2026-09-10

### Added

- macOS: an optional shared Elevate app registration. The Elevate project publishes one
  multi-tenant, public-client registration (`c9011cc5-7422-4630-a432-73ff4df5834e`, no secret, no
  app-only permissions, the same delegated scopes as the guide's permission table) that any tenant
  can consent to, so trying Elevate no longer requires creating a registration first. The setup
  panel gains "Quick start with the shared Elevate app…" between "Open Settings…" and "Continue
  with the Azure CLI app", behind a confirmation dialog stating the caveat; the "No accounts" state
  and Settings › Entra app registration gain "Grant admin consent…", which opens the
  `organizations` admin consent link. Settings shows "Shared Elevate app — no SLA" while the shared
  id is in effect, and Diagnostics reports `Client id: shared Elevate app`, `own registration` or
  `not set` — never the id.
- Docs: [docs/shared-app-registration.md](docs/shared-app-registration.md) — what the shared app
  is, its security model, what the maintainer can and cannot do, a "Known risks of a shared
  multi-tenant registration" section, the no-SLA statement, when to register your own instead, the
  admin consent link and what an administrator sees (including Microsoft's unverified-publisher
  warning), and the tenant-side controls. The app registration guide gains a "Do you need your
  own?" section, and the getting-started guide, troubleshooting, the READMEs, the managed
  `ClientId` key reference and the product page point at it.
- Site: `consent.html`, the admin consent result page the shared registration redirects to, and a
  privacy-page paragraph stating that using the shared registration sends nothing to the
  maintainer.
- macOS: `Elevate-<version>.pkg` now carries the `elevate` CLI inside the app
  (`Elevate.app/Contents/Helpers/elevate`, Apple Silicon) and links `/usr/local/bin/elevate` to
  it, so a Jamf or Intune rollout — or `sudo installer -pkg` — installs the app and the CLI at the
  same version. The helper is signed with the hardened runtime and notarized with the app.
- Windows: the MSI installs `elevate.exe` in a `cli` folder under the app and adds it to the
  user's PATH; uninstalling removes both.
- CLI: `elevate update` tells you how to upgrade for the way this copy was installed (with the
  app, the formula, winget or an archive).

### Changed

- macOS and Windows: the sign-in method previously shown as "Own app registration" is now called
  "Entra app registration", since the registration in effect may be your own, your company's, or
  the shared Elevate app. The documentation follows the new name.
- macOS: the tenant menu's "Open admin consent link…" is now offered for every account signed in
  with the Entra app registration method, not only after discovery fell back to manual roles or
  groups became unavailable, so an administrator can re-consent after a scope is added before
  anything fails.
- macOS and Windows: the "Custom app" sign-in method is now "Company app (client ID)", with a
  caption naming the two cases it is for: a registration that lists only `http://localhost`, or a
  second registration alongside the one in Settings.
- Homebrew: the `elevate` cask installs the pkg instead of the DMG, so `brew install --cask
  frodehus/elevate/elevate` now yields the app and the CLI (and asks for your password, as pkg
  casks do). The DMG is unchanged: the app alone.

### Deprecated

- Homebrew: the `elevate-cli` formula. The cask and the pkg install the CLI on Apple Silicon Macs;
  the formula stays one more release for Linux and Intel Macs, which keep the
  `elevate-cli-<version>-<rid>` archives afterwards.

### Fixed

- macOS: background refreshes no longer open the browser or an auth sheet. The refresh timer,
  wake, launch, the network coming back, panel opens and the access package poll now acquire
  tokens silently only; a tenant whose sign-in cannot be renewed silently keeps its last rows and
  shows a "Sign-in needed to refresh" limitation until you press Refresh or open its access
  packages, which still prompt as before. Previously an Azure CLI, Azure PowerShell or custom
  client-id account in a tenant that demands fresh MFA could pop a browser tab every minute while a
  role was active.

## [1.6.0] - 2026-09-09

### Added

- macOS, Windows and CLI: organization-managed configuration. Seven keys — `ClientId`,
  `DisableUpdateCheck`, `AllowedSignInMethods`, `AllowedTenants`, `PinnedTenants`,
  `ManagedProfiles` and `ManagedProfilesUrl` — arrive from macOS managed preferences
  (`no.reothor.elevate`), `HKLM`/`HKCU\SOFTWARE\Policies\Reothor\Elevate` on Windows, or
  `/etc/elevate/managed.json` for the CLI on macOS and Linux. A managed value wins over the user's
  and over the default; the setting renders disabled with a "Managed by your organization" caption
  and writes to it are refused. Locking is per key: a key you do not push leaves the choice to the
  user, and an invalid value is ignored on its own with a warning.
- macOS, Windows and CLI: with `ClientId` pushed, a fresh install skips setup entirely;
  `DisableUpdateCheck` stops the daily GitHub check and replaces the update button with a caption.
  Settings gains a "Managed by your organization" section listing the keys in effect and any
  warnings, and Diagnostics a "Managed configuration:" section with the source, the key names and
  the warnings — never the values.
- macOS, Windows and CLI: `AllowedSignInMethods` hides the other methods from Add account and
  refuses them in `elevate login --method`; an account added earlier with a method that is no
  longer permitted keeps working, with a caption. `AllowedTenants` limits tenant discovery and
  manual adds (an account's home tenant is always allowed, and tenants that are no longer permitted
  are dropped at launch); `PinnedTenants` are tracked automatically for every account that can
  reach them and cannot be removed.
- macOS, Windows and CLI: an organization can publish activation profiles, inline with
  `ManagedProfiles` or from an https URL with `ManagedProfilesUrl` (fetched once a day, the last
  copy kept when a fetch fails, the two merged by id with the fetched one winning). Published
  profiles are listed, runnable and bindable to the shortcut, but cannot be renamed, edited, pinned
  or deleted; a role the account is not eligible for plans as "not eligible · skipped". New
  `elevate profiles export <name>` prints one of your own profiles in the published format.
- CLI: `elevate config` gains a `Source` column (`managed`, `user`, `default`) and
  `elevate config managed [--file <path>]` prints the origin, the keys in effect and the warnings,
  with `--file` as a dry run for a `managed.json` before you deploy it.
- Releases carry `Elevate-<version>.pkg` for silent macOS deployment through Jamf or Intune
  (signed and notarized when the installer signing secrets are set, unsigned otherwise) and
  `Elevate-enterprise-kit-<version>.zip` with the ADMX/ADML, a mobileconfig, an Intune preference
  plist, a Jamf custom schema, a `managed.json` template, the key reference and a worked example.
- Docs: `docs/enterprise/` — the model and the kit, the key reference, and rollout guides for Jamf
  Pro, Intune on macOS, Intune on Windows, Group Policy, the CLI (with an Ansible task and a Jamf
  script), publishing profiles, and troubleshooting.
- CLI: `elevate run [--profile NAME] [--role ROLE…] [--deactivate-after] -- <command>` activates
  what is named, waits until it is active (approvals and scheduled starts included, with a line
  saying what it waits for), pauses for a group claim to propagate, then runs the command with the
  terminal's own stdin and stdout and exits with its code. Activations last 10 minutes by default,
  just enough for one command; `--duration` overrides without touching the remembered durations.
- CLI: `elevate init bash|zsh|fish|pwsh` prints a shell hook that wraps az, kubectl, terraform and
  helm and suggests `elevate run` when one of them fails with an authorization error.
- macOS, Windows and CLI: after an Azure resource role or a group membership activates, a one-line
  hint says the Azure CLI, Azure PowerShell and kubelogin caches predate it, with the commands that
  refresh them (`az login`, `kubelogin remove-tokens`). The apps
  offer "Copy command"; the hint is dismissable per account, and the CLI hides it with
  `elevate config set token-hint off --account <name>`.

### Fixed

- macOS: the stale-token hint banner grew no taller than one line, so its caption was drawn over
  the "Active now" section and the rows below it. It now wraps to the height it needs and pushes
  the list down, with the message and the advice on separate lines.
- macOS, Windows and CLI: the stale-token hint named `az account get-access-token --force-refresh`,
  a flag the Azure CLI does not have. It now says to run `az login` again, which is what actually
  gets a token carrying the new assignment.

### Changed

- Core (macOS and Windows): the tenant status glyph now shows an informational icon for mere
  capability limitations (Entra roles view-only, Azure resource roles off, PIM for Groups off);
  the red/critical warning triangle is reserved for an actual discovery or refresh failure.

## [1.5.0] - 2026-09-08

### Added

- Core (macOS and Windows): a profile can be pinned, at most four at a time, ahead of the pinned
  profile row in the panel. The flag is written to `state.json` only when set, so files stay
  readable by older versions and macOS-written files round-trip unchanged on Windows.
- macOS: the profiles row shows only pinned profiles, in one row that never wraps, so many
  profiles no longer push the roles down. Chips show the name only; the count is in the
  tooltip and the All list. "All N" opens a searchable list where Return runs the
  first match, the star pins or unpins, and each row and chip has a menu with run, run with the last
  reason, pin, manage and delete.
- macOS: the Profiles window edits a profile in place. Select it on the left; rename, pin, bind the
  global shortcut, change the duration each role proposes, remove roles, and "Add roles…" picks more
  from every account and tenant with search and a kind filter. "Edit…" on a chip opens the window
  on that profile. The old flow, where Edit reloaded the panel's selection and "Update profile"
  saved it, is gone.
- Windows: the same profiles redesign as macOS. The flyout row shows pinned profiles as chips in
  one row and "All N" opens a searchable list with Enter to run, the star to pin, and a right-click
  menu; the Profiles window edits a profile in place, with "Add roles…" picking from every account
  and tenant. Ctrl-click keeps running a chip with the last reason and durations.

## [1.4.0] - 2026-09-08

### Added

- Windows Core: the access package layer (scope, models, provider, diff, new-role tracker and the
  per-tenant state records) is ported to `Elevate.Core`, so `state.json` keeps one schema across
  the macOS app, the Windows app and the CLI.
- CLI: `elevate packages list|requests|assigned|request|cancel` for access packages. Tables by
  default, `--json` for scripts; requests need a justification and, when several policies apply,
  `--policy`; packages whose policy asks questions are handed to My Access with a link.
- Access packages: each tenant whose sign-in carries the `EntitlementMgmt-SubjectAccess.ReadWrite`
  permission shows a box glyph and an "Access packages…" menu item that open a window with
  Available, Requested, Assigned and Declined tabs. Request with a justification and, when several
  apply, a policy; packages that ask questions hand off to the My Access portal. Cancel pending
  requests. Notifications when a request is approved, denied or fails, and when an assignment is
  revoked or expires. Polled on panel open (at most every 15 minutes) and every 8 hours.
- New eligible roles are marked in the panel with a "new" badge and announced once per tenant;
  the marker clears the second time the panel opens.
- The first-run setup panel and the app registration section in Settings link to the
  getting-started and app registration guides on GitHub, on macOS and Windows.
- Windows: the access packages window, the tenant box glyph and menu item, the request dialog with
  the policy picker and My Access hand-off, the polling and toasts, and the "new" role marker,
  matching the macOS app. The own-app sign-in asks for the entitlement permission alongside
  User.Read.

### Fixed

- Windows: the flyout's right edge no longer clips the row buttons and the header tools; the
  window sized its outer frame, not its content, so the client area came out one frame narrower.
- Access packages: an assignment the service already reports as expired is announced as expired,
  not revoked, when this machine's clock has not reached the end date yet; and an assignment with
  a known end date no longer gets a second "expired" toast from the next poll on top of the timed
  one.
- New-role marker: panel opens counted while a marker was showing no longer carry over after the
  marked roles disappear, so the next new role is highlighted for its full two opens.
- Windows: a saved `state.json` holding an access package state this build has no name for (one
  written by a newer build) loads with that state as unknown instead of being set aside as
  unreadable along with every account, tenant and profile in it.

### Changed

- The app registration gains one user-consentable Graph permission; see
  `docs/entra-app-registration.md`.

## [1.3.0] - 2026-09-07

### Added

- CLI: `elevate`, a command-line counterpart for Linux, macOS and Windows built on the same
  Core as the Windows app. Sign in with any of the four methods through the browser or a device
  code; list roles, activate, extend, deactivate and cancel; save, run and import profiles;
  approve and deny requests; manage tenants and manual roles; `--json` output and exit codes for
  scripts; shell completion. Installed with Homebrew (`frodehus/elevate/elevate-cli`), winget
  (`Reothor.Elevate.CLI`, manifest prepared) or as a single binary from the release.

### Changed

- Windows: the installer dialogs show the Elevate icon on a navy side panel and in the banner
  instead of the stock WiX artwork.

## [1.2.9] - 2026-09-07

### Fixed

- Windows: 1.2.8 crashed at startup while registering the Ctrl+, shortcut; the shortcut is read
  from the key event instead.

## [1.2.8] - 2026-09-07

### Changed

- Windows: durations read as units ("2 h 41 min", "46 min", "< 1 min") instead of HH:MM, in the
  Active now rows, approvals, the decision window, Save profile and the activation toast.
- Windows: account rows lead with the person's name; the address, tenant and "home" marker are
  the caption. The sign-in method moved to a tooltip on the avatar and a heading in the account
  menu. "N active" on account and tenant rows is secondary text.
- Windows: Sign out, Remove tenant and Delete profile ask first and say what Elevate forgets;
  active assignments in Entra are never changed by them.
- Windows: Settings applies the client ID on Enter or when the field loses focus, still behind the
  "Sign out and change" confirmation; the Save button is gone.
- Windows: the flyout answers Ctrl+F (filter), F5 (refresh) and Ctrl+, (Settings), named in the
  tooltips; the Entra / Azure / Groups segments no longer carry active counts (the Active now
  header and the tenant rows keep theirs); the Profiles row has a plain section label and a
  Manage… button; the "manual roles" pill is neutral; "No roles configured." offers Configure…
  inline; the setup buttons share one width, with the accent on Open Settings… only.

### Fixed

- Windows: Narrator reads the state of each role's status dot ("Active", "Awaiting approval", …)
  and names the role on select-mode checkboxes. Pending states are orange rather than the caution
  yellow that vanished on a light background; the "Privileged" tag in Configure roles uses primary
  text; the flyout list skips its row animations while animations are off in Accessibility settings.

## [1.2.7] - 2026-09-07

### Changed

- macOS: durations read as units ("2 h 41 min", "46 min", "< 1 min") instead of HH:MM, in the
  Active now rows, approvals, the decision sheet, Save profile, Run profile and the activation
  notification.
- macOS: account rows lead with the person's name; the address, tenant and "home" marker are the
  caption. The sign-in method moved to a tooltip on the account glyph and a heading in the account
  menu. "Sign-in needed" is a warning glyph beside the Sign in button instead of a pill.
- macOS: every task window names its task in the title bar (Add account, Activate 3 roles, Deny
  request, …) and no longer repeats a heading inside.
- macOS: Settings applies the client ID on Return or when the field loses focus, still behind the
  "Sign out and change" confirmation; the Save button is gone.
- macOS: Sign out, Remove tenant and Delete profile ask first and say what Elevate forgets; active
  assignments in Entra are never changed by them.
- macOS: the panel answers ⌘F (filter), ⌘R (refresh), ⌘, (Settings) and ⌘Q (Quit).
- macOS: the bulk activation sheet lays each tenant out as a grid, so role names take the width
  the picker and labels leave instead of truncating.
- macOS: the Entra / Azure / Groups segments no longer carry active counts; the Active now header
  and the tenant rows keep theirs.
- macOS: the Profiles row has a plain section label and a Manage… button; Manage profiles drops
  the drag-handle glyph; the "manual roles" pill is neutral with a tooltip; "No roles configured."
  offers Configure… inline; the decision sheet aligns its labels; Configure roles insets its tabs;
  the setup buttons share one width.

### Fixed

- macOS: VoiceOver reads the state of each role's status dot ("Active", "Awaiting approval", …)
  and names the role on select-mode checkboxes. Pending states are orange rather than a yellow
  that vanished on a light background; small green and orange text became secondary text or a
  pill; the tenant · account captions are one size larger; collapse animations respect Reduce
  Motion; role names no longer wrap in select mode.

## [1.2.6] - 2026-09-07

### Changed

- macOS: an account whose saved sign-in is gone at launch is no longer removed together with its
  tenants and configured roles. It stays in the list marked "Sign-in needed" with a Sign in
  button (also under the account menu) that signs in again with the same method; refreshes skip
  it until then. Sign out remains the way to remove the account.

## [1.2.5] - 2026-09-06

### Changed

- macOS: tenant and account headers show one status glyph (orange for limitations, red for a
  failed discovery or refresh) instead of a run of pills; hover for a summary, click for a popover
  listing each limitation with its reason. The "manual roles" pill stays.
- macOS: tenant headers no longer repeat the account address and sign-in method.
- macOS: the activation sheet and the profile run sheet box each tenant's rows under the tenant
  name, with the account as a caption.
- macOS: the custom client id sign-in method reads "Custom app".

### Fixed

- macOS: pinned account and section headers are opaque, so rows scrolling underneath no longer
  show through them in a Liquid Glass window.

### Changed

- Windows: the primary action in a role row is the one prominent button ("Activate", or "Request"
  when the policy needs an approver); Deactivate stays a quiet button. The activation window's
  confirm button says "Request" when every role in it waits for approval.
- Windows: eligible rows show what the PIM policy will ask for ("approval", "MFA", "Conditional
  Access") under the role name, with a tooltip that names the authentication context; the
  activation window lists the same notices, and the bulk table and the profile run window show the
  combined caption in their status column.
- Windows: the bulk activation table and the profile run window box the rows of each tenant, headed
  by the tenant name with the account address as a caption, instead of a small "account · tenant"
  caption line.
- Windows: tenant and account headers show one warning glyph instead of a run of pills ("Azure
  off", "Groups off", "error", "Azure roles only"): orange when the tenant has limitations, red when
  discovery or refresh failed. Hover lists them; clicking opens a flyout with each reason in full.
  The "manual roles" pill stays, since it is a mode rather than a problem. The account-level badge
  only appears while no tenant is known yet.
- Windows: the custom client id sign-in method reads "Custom app", without a "(loopback)" note.

### Fixed

- Windows: the bulk activation table and the profile run window keep their duration and status
  columns aligned when a row has nothing to report, and longer status texts trim instead of
  overflowing the column.
- Windows: Azure resource roles in the activation window, the bulk table and the profile run window
  show the scope under the role name, with the full ARM path as a tooltip.

## [1.2.4] - 2026-09-06

### Fixed

- macOS: the bulk activation table and the profile run sheet keep their duration and status
  columns aligned when a row has nothing to report, and longer durations are no longer truncated.
- macOS: Azure resource roles in the activation sheet, the bulk table and the profile run sheet show
  the scope under the role name, with the full ARM path as a tooltip.

## [1.2.3] - 2026-09-06

### Changed

- macOS: the primary action in a role row is the one prominent button ("Activate", or "Request"
  when the policy needs an approver); Deactivate stays a quiet button. The activation sheet's
  confirm button says "Request" when every role in it waits for approval.
- macOS: eligible rows show what the PIM policy will ask for ("approval", "MFA", "Conditional
  Access") under the role name, with a tooltip that names the authentication context; the
  activation sheet lists the same notices.

## [1.2.2] - 2026-09-06

### Changed

- macOS: the DMG and the app are signed with a Developer ID and notarized. The disk image opens
  without a Gatekeeper prompt, and the `xattr -d com.apple.quarantine` step is no longer needed.
  Own-app accounts added on an earlier unsigned build sign in once more, since signed builds use
  the Microsoft authentication broker instead of the loopback flow.

## [1.2.1] - 2026-09-06

### Fixed

- Windows: the MSI's license dialog showed an empty box; it now shows the MIT license.
- The release workflow proposes the Homebrew cask bump as a pull request instead of pushing to
  `main`, which the branch rules refuse.

## [1.2.0] - 2026-09-06

The first release with one version number for both apps: from here on a `v<version>` tag
builds the macOS DMG and the Windows MSIs from the same commit and publishes them as one
release. Elevate for Windows 1.0.0 (tag `windows-v1.0.0`) stays as history.

### Added

- Elevate for Windows: a Windows 11 system-tray flyout with the macOS app's phase-1 and phase-2
  functionality, built with WinUI 3 on .NET 10. Multi-account sign-in with your own app
  registration through the Windows account picker (WAM), a custom client ID, or the Azure CLI and
  Azure PowerShell apps; tenant discovery; Entra directory, Azure resource and PIM-for-Groups
  roles with policies, remembered reasons, bulk activation, scheduled starts, deactivation with
  the five-minute lock, cancelling pending requests, live countdowns and expiry toasts with
  Extend; manual roles for tenants that refuse discovery; offline awareness; start with sign-in.
  Distributed as unsigned per-user x64 and arm64 MSIs (a winget manifest for `Reothor.Elevate`
  is generated but not yet submitted). The Windows and macOS apps
  share the `state.json` schema.
- Elevate for Windows, phase 3: activation profiles (save from the bulk bar, a chip row under the
  pivots, Manage and Run windows), Ctrl-click quick activation and a global shortcut that runs a
  profile, a pinned Approvals group with Approve/Deny, approval toasts and a tray badge, Copy
  diagnostics and a daily update check with an in-flyout banner. The flyout's bulk bar and footer
  stay visible when the list is tall.

### Changed

- One release for both platforms, titled "Elevate x.y.z", with the changelog section, the
  install steps and the SHA-256 of every asset in its notes.
- Entra directory role reads follow `@odata.nextLink` on both platforms.

## [1.0.2] - 2026-09-06

### Added

- A menu bar icon drawn from the app icon's double chevron, rendered as a template image so it
  follows the menu bar's light, dark and tinted appearance. An exclamation badge appears next to
  the count when an activation is about to expire.
- Community files: CONTRIBUTING, SECURITY, CODE_OF_CONDUCT, issue and pull request templates,
  Dependabot for GitHub Actions, and this changelog.

### Changed

- README: badges, requirements, upgrade instructions, security and contributing sections; the
  design document list moved to `docs/README.md`.

## [1.0.1] - 2026-09-06

### Added

- The Elevate app icon.

### Fixed

- Own app registration sign-in on unsigned (ad-hoc signed) builds: those builds carry no
  entitlements, so MSAL's shared keychain group is unavailable. They now sign in with the same
  client ID through the loopback browser flow instead, and Settings shows "via loopback" next to
  the version. Signing out a duplicate account no longer deletes the shared refresh token.
- Install instructions for Homebrew 6: the tap has to be trusted (`brew trust frodehus/elevate`)
  and the cask referred to by its fully qualified name (`frodehus/elevate/elevate`), because this
  repository is not a `homebrew-` named tap. `--no-quarantine` is gone; unsigned builds use
  `xattr -d com.apple.quarantine` instead.
- The cask's macOS dependency now uses the symbolic form (`depends_on macos: :tahoe`).

## [1.0.0] - 2026-09-06

First release. A macOS 26 menu bar app for just-in-time Microsoft Entra and Azure PIM role
activation.

### Added

- Entra directory role activation: eligible roles per tenant, policy-driven durations, remembered
  reasons, ticket fields, extend, deactivate and live countdowns.
- Azure resource role activation across management groups, subscriptions, resource groups and
  resources, including manually configured roles for tenants that refuse discovery.
- PIM for Groups: eligible memberships and ownerships, activated and deactivated like roles, with
  the Entra and Azure tabs re-read afterwards.
- Multiple accounts and multiple tenants at once, with tenant discovery and manual tenant add.
- Sign-in methods: your own Entra app registration, a custom app registration through the loopback
  flow, and the Microsoft Azure CLI / Azure PowerShell apps (Azure resource roles only).
- Activation profiles: save a selection across tabs, tenants and accounts, and run it from a chip
  with a planning sheet.
- Global keyboard shortcut that runs a chosen profile, and Option-click to activate without the
  dialog; scheduled ("start at") activations.
- Approvals: pending requests from other users, approve and deny with a justification, with
  notifications and a menu bar badge.
- Launch at login, expiry and approval notifications, and a menu bar glyph that reflects state.
- Diagnostics report (Settings → Copy diagnostics) that carries no tokens and no client ids.
- Daily update check against the GitHub releases API, with a notice in the panel.
- Distribution: ad-hoc signed DMG published by the tag-driven release workflow, and a Homebrew
  cask served from this repository as a tap.

[Unreleased]: https://github.com/FrodeHus/elevate/compare/v1.15.0...HEAD
[1.15.0]: https://github.com/FrodeHus/elevate/compare/v1.14.3...v1.15.0
[1.14.3]: https://github.com/FrodeHus/elevate/compare/v1.14.2...v1.14.3
[1.14.2]: https://github.com/FrodeHus/elevate/compare/v1.14.1...v1.14.2
[1.14.1]: https://github.com/FrodeHus/elevate/compare/v1.14.0...v1.14.1
[1.14.0]: https://github.com/FrodeHus/elevate/compare/v1.13.2...v1.14.0
[1.13.2]: https://github.com/FrodeHus/elevate/compare/v1.13.1...v1.13.2
[1.13.1]: https://github.com/FrodeHus/elevate/compare/v1.13.0...v1.13.1
[1.13.0]: https://github.com/FrodeHus/elevate/compare/v1.12.3...v1.13.0
[1.12.3]: https://github.com/FrodeHus/elevate/compare/v1.12.2...v1.12.3
[1.12.2]: https://github.com/FrodeHus/elevate/compare/v1.12.1...v1.12.2
[1.12.1]: https://github.com/FrodeHus/elevate/compare/v1.12.0...v1.12.1
[1.12.0]: https://github.com/FrodeHus/elevate/compare/v1.11.0...v1.12.0
[1.11.0]: https://github.com/FrodeHus/elevate/compare/v1.10.2...v1.11.0
[1.10.2]: https://github.com/FrodeHus/elevate/compare/v1.10.1...v1.10.2
[1.10.1]: https://github.com/FrodeHus/elevate/compare/v1.10.0...v1.10.1
[1.10.0]: https://github.com/FrodeHus/elevate/compare/v1.9.0...v1.10.0
[1.9.0]: https://github.com/FrodeHus/elevate/compare/v1.8.1...v1.9.0
[1.8.1]: https://github.com/FrodeHus/elevate/compare/v1.8.0...v1.8.1
[1.8.0]: https://github.com/FrodeHus/elevate/compare/v1.7.0...v1.8.0
[1.7.0]: https://github.com/FrodeHus/elevate/compare/v1.6.7...v1.7.0
[1.6.7]: https://github.com/FrodeHus/elevate/compare/v1.6.6...v1.6.7
[1.6.6]: https://github.com/FrodeHus/elevate/compare/v1.6.5...v1.6.6
[1.6.5]: https://github.com/FrodeHus/elevate/compare/v1.6.4...v1.6.5
[1.6.4]: https://github.com/FrodeHus/elevate/compare/v1.6.3...v1.6.4
[1.6.3]: https://github.com/FrodeHus/elevate/compare/v1.6.2...v1.6.3
[1.6.2]: https://github.com/FrodeHus/elevate/compare/v1.6.1...v1.6.2
[1.6.1]: https://github.com/FrodeHus/elevate/compare/v1.6.0...v1.6.1
[1.6.0]: https://github.com/FrodeHus/elevate/compare/v1.5.0...v1.6.0
[1.5.0]: https://github.com/FrodeHus/elevate/compare/v1.4.0...v1.5.0
[1.4.0]: https://github.com/FrodeHus/elevate/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/FrodeHus/elevate/compare/v1.2.9...v1.3.0
[1.2.9]: https://github.com/FrodeHus/elevate/compare/v1.2.8...v1.2.9
[1.2.8]: https://github.com/FrodeHus/elevate/compare/v1.2.7...v1.2.8
[1.2.7]: https://github.com/FrodeHus/elevate/compare/v1.2.6...v1.2.7
[1.2.6]: https://github.com/FrodeHus/elevate/compare/v1.2.5...v1.2.6
[1.2.5]: https://github.com/FrodeHus/elevate/compare/v1.2.4...v1.2.5
[1.2.4]: https://github.com/FrodeHus/elevate/compare/v1.2.3...v1.2.4
[1.2.3]: https://github.com/FrodeHus/elevate/compare/v1.2.2...v1.2.3
[1.2.2]: https://github.com/FrodeHus/elevate/compare/v1.2.1...v1.2.2
[1.2.1]: https://github.com/FrodeHus/elevate/compare/v1.2.0...v1.2.1
[1.2.0]: https://github.com/FrodeHus/elevate/compare/v1.0.2...v1.2.0
[1.0.2]: https://github.com/FrodeHus/elevate/compare/v1.0.1...v1.0.2
[1.0.1]: https://github.com/FrodeHus/elevate/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/FrodeHus/elevate/releases/tag/v1.0.0
