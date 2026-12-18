# Getting started with Elevate

Elevate lets you activate the Microsoft Entra roles, Azure resource roles and PIM for Groups
memberships you are eligible for, across every account and tenant you use. It runs in the macOS
menu bar, in the Windows system tray, and as the `elevate` command in a terminal on Linux, macOS
and Windows. This guide takes you from a fresh install to a panel full of roles.

> The pictures in this guide are real renders of the macOS app with sample data from a fictional
> organization. Elevate for Windows has the same controls in the same places, drawn in the
> Windows style; where it differs, the guide says so. On Windows, Ctrl takes the place of Option
> and confirmations open as dialogs instead of cards inside the panel.

Other guides: [Activating roles](activating-roles.md), [Profiles and shortcuts](profiles-and-shortcuts.md),
[Requests and approvals](approvals.md), [Requesting access packages](access-packages.md),
[Troubleshooting](troubleshooting.md), [The shared Elevate app](shared-app-registration.md).

## 1. Install

Pick your platform:

- **macOS 26 (Tahoe).** Install with Homebrew or download the DMG; both are described in
  [macos/README.md](../macos/README.md#install). The Homebrew cask installs the installer package,
  which also puts the `elevate` command on your PATH on Apple Silicon. Releases are signed and
  notarized, so the app opens without Gatekeeper prompts. After the first launch, its icon (a
  double chevron) sits in the menu bar. Click it to open the panel.
- **Windows 11.** `winget install Reothor.Elevate`, or download the per-user MSI from the
  [latest release](https://github.com/FrodeHus/elevate/releases/latest) and run it; the steps,
  including the .NET runtime it needs, are in [windows/README.md](../windows/README.md#install).
  Either installs the app and the `elevate` command for the current user, no admin rights needed.
  The MSI is code-signed (publisher "Open Source Developer Frode Hus"). SmartScreen may still
  ask once while a new release builds reputation: check that the publisher name is shown, then
  choose **More info** and **Run anyway**. Elevate then lives in the notification area:
  left-click the icon for the flyout, right-click for Open, Settings and Quit.
- **The CLI on Linux, macOS or Windows.** Homebrew, a single binary from the release, or the
  copy bundled with the macOS package and the Windows MSI; see
  [cli/README.md](../cli/README.md#install). The rest of this guide describes the apps; the CLI
  equivalent of each step is in [cli/README.md](../cli/README.md#sign-in).

### The Mac App Store version

Elevate from the Mac App Store is the same app, built to the App Store's rules. It differs from
the Homebrew, pkg and DMG installs in these ways:

- **No bundled CLI.** It does not install the `elevate` command. Install the CLI on its own;
  see [cli/README.md](../cli/README.md#install).
- **Updates.** The App Store delivers them. Settings has no **Check for updates** and the app
  makes no update check of its own.
- **Where your data lives.** It runs in the App Sandbox and keeps its data in its own
  container. On first launch it moves the data of an existing install into the container, so
  accounts, profiles and settings carry over; an install from Homebrew, the pkg or the DMG on
  the same Mac then starts empty. Use one or the other on a Mac, not both.
- **Fleet deployment.** Managed configuration has not been verified in this version. To deploy
  Elevate with Intune or Jamf, use the pkg; see [enterprise/README.md](enterprise/README.md).

Settings shows "Mac App Store" in the version line. Everything else in this guide applies
unchanged.

## 2. Choose how to sign in

Elevate signs in with an Entra app registration. On first launch the panel says **Welcome to
Elevate** and offers one button, **Add account…**, with links to this guide and to the app
registration guide on GitHub. Add account opens straight on sign-in when a registration is
already set (by you or your organization); otherwise it lists the setup choices your organization
permits: **Use the shared Elevate app**, Azure CLI, Azure PowerShell and the others, with **Open
Settings** for your own registration. If your organization permits no sign-in method, the panel
says **Sign-in is unavailable** and offers only its help desk, when one is configured. Settings is
reachable from the sidebar in every case. Once your first account is in, the panel opens on its
home tenant.

While that tenant is read for the first time the panel says **Checking your roles**.

![Checking your roles, with the account connected and the tenant found](images/tutorials/onboarding-checking.png)

It says **No roles found** only when every source answered and none has a role for your account,
with **Discover tenants…** and **Check again**.

![No roles found in Contoso, with Discover tenants and Check again](images/tutorials/onboarding-no-roles.png)

When one source fails (Azure, say), the roles that did load stay usable and a note names the
failed source with its own **Retry**.

![Azure roles couldn't load, with Retry Azure above the Entra roles that did load](images/tutorials/onboarding-partial.png)

Offline, the panel shows the roles it saved last time with when they were read, and changes wait
for the connection; with nothing saved it says the roles have not been checked yet rather than
that there are none.

![Offline, showing saved roles with Activate disabled](images/tutorials/onboarding-offline.png)

If an administrator has not approved the registration yet, Add account says **Admin consent
needed** with a link to the consent page and **Try again**; opening the page does not grant
consent by itself.

![Admin consent needed above the sign-in page](images/tutorials/onboarding-consent.png)

![Welcome panel with the Add account button](images/tutorials/panel-setup.png)

You have three routes:

- **Your organization's Elevate registration (recommended for real use).** Someone in your
  organization creates one app registration once, following
  [entra-app-registration.md](entra-app-registration.md), and gives you its application
  (client) ID. The guide covers both the portal and the Azure CLI route, with a
  [script](entra-app/create-app-registration.sh) and a
  [permissions manifest](entra-app/required-resource-access.json) for `az ad app create`.
  Click **Add account…**, then **Open Settings**, paste the ID into **Application (client) ID** and click **Change
  registration**. This
  route supports everything: Entra roles, Azure roles, groups and access packages. If your organization rolls Elevate out with Intune, Jamf or Group Policy, the ID may
  already be filled in and marked "Managed by your organization"; skip to step 3.
- **The shared Elevate app (quickest).** The Elevate project publishes a multi-tenant
  registration you can use without creating one. Click **Add account…**, choose **Use the shared
  Elevate app**, read its terms and click **Use shared app**; Elevate then shows the sign-in page
  without opening the browser yet. (Or paste `c9011cc5-7422-4630-a432-73ff4df5834e` into
  Settings.) Then have an administrator use **Grant admin consent…** (or the consent link in
  [shared-app-registration.md](shared-app-registration.md)) once per tenant. It covers
  everything, but it is **optional and has no SLA**: it may change or be withdrawn, and anyone who
  needs control over the registration should register their own. Read
  [shared-app-registration.md](shared-app-registration.md) before you consent.
- **The Azure CLI app.** Needs no registration and no consent, but covers Azure resource roles
  only. Click **Add account…** and choose **Azure CLI** if that is all you need, or if you cannot get a
  registration yet. You can always add a registration later.

Whichever registration you use, an administrator grants its delegated permissions once per
tenant, either with `az ad app permission admin-consent --id <client id>` or through the consent
link Elevate offers from a tenant's menu until consent has happened. The CLI command does not
apply to the shared Elevate app, which is registered in another tenant; use the link. Details
are in [entra-app-registration.md](entra-app-registration.md).

## 3. Add an account

Click **Add account…** at the bottom of the sidebar. **Add account** opens in the panel, under
Settings → Accounts, on the registration configured in Settings:

![The Add account page in the panel, leading with the registration from Settings and a Sign in with Microsoft button](images/tutorials/add-account.png)

The sign-in itself opens in the browser or the system's sign-in window, outside the panel. The
panel may close while it does; when you reopen it, it is back on Add account with what you typed,
and a sign-in that failed or was cancelled says so there. Cancel, Back or Escape leaves the page,
except while a sign-in is in progress.

With no registration in Settings yet, Add account first asks how to connect: **Use your
organization's app** opens Settings → App registration, **Use the shared Elevate app** sets the
shared app after its notice, and **Other sign-in options** lists the methods below.

![Add account with no registration set: Use your organization's app, Use the shared Elevate app and Other sign-in options](images/tutorials/add-account-setup.png)

- **Sign in with Microsoft** uses the client ID from Settings — your own, your company's, or the
  shared Elevate app; the card names which. It supports Entra directory roles, Azure resource
  roles and group memberships. Each tenant needs an administrator to consent once; the tenant
  menu offers **Open admin consent link…** for every account signed in this way, so consent can
  be granted or renewed before anything fails. On macOS a signed build signs in through
  Microsoft's sign-in window and an unsigned one through your browser. On Windows the Windows
  account picker opens, with the browser as fallback.
- **Other sign-in options** lists the other methods your organization permits, each on its own
  page of the same window. **Back** returns without losing what you typed.
  - **Azure CLI** and **Azure PowerShell** are Microsoft's own apps. No consent; with these,
    Elevate currently supports Azure resource roles only, and says so before you sign in. Use the
    PowerShell one when your tenant blocks the Azure CLI.
  - **Custom Elevate registration** pins this one account to a client ID of its own instead of
    the one in Settings; **View setup requirements** names the redirect URI the registration
    needs for this build (`http://localhost` on an unsigned macOS one). See
    [Using a second registration for some accounts](entra-app-registration.md#8-using-a-second-registration-for-some-accounts).
    It is not offered when your organization manages the client ID.
  - **Other application** is for any existing public-client registration that lists
    `http://localhost`, such as a company-wide PIM app. Type its ID; what it can do depends on
    its permissions, which Elevate reads after sign-in.
- With no client ID in Settings the page opens on the list instead, and when only one method
  is permitted it opens straight on that method.
- An account added with the Azure CLI app, the Azure PowerShell app or an other app registration
  can be upgraded to an Entra app registration later, from its account menu (**Upgrade to Entra
  app registration…**), without losing its tenants or roles.

Microsoft sign-in opens and returns you to Elevate. The account appears in
the sidebar with its home tenant and, after a moment, the roles you are eligible for. The same
account cannot be added twice with different methods; sign it out first.

## 4. Reach other tenants

An account often has access to more than its home tenant, as a guest or through a
partner setup. Open **Settings → Accounts** and use the buttons under the account (the same two are
in the account menu, the **⋯** beside the account's address in the sidebar):

- **Discover tenants…** lists every tenant Microsoft says that account can reach, apart from the
  ones it already tracks. Tick the ones you want and click **Track N tenants**; searching keeps
  what you ticked. A tenant that cannot be tracked says why on its own row and stays ticked, so
  **Retry** tries only those. Nothing changes for your other accounts.
- **Add tenant…** takes a tenant ID or domain name directly, for the account named on the page.

![The Add tenant page asking for a tenant ID or verified domain for the account](images/tutorials/add-tenant.png)

Each tracked tenant gets its own row in the sidebar under the account, and its own header in
the role list, with a **home** tag on the account's own tenant.

## 5. Find your way around the panel

The panel has two parts: a **sidebar** that is always there, and a **main view** that shows one
thing at a time.

![The panel on Active access: the sidebar with To review, Quick access and tenants, then the Active, My requests and To review lists with active roles grouped by tenant and their time left](images/tutorials/panel-home.png)

**The sidebar** (left) holds what you move between:

- **Active access** shows everything in effect right now, with the number of active assignments
  beside it. Above the list, **Active**, **My requests** (your requests that wait for approval, a
  later start or provisioning) and **To review** (other people's requests that wait for you) each
  have their own count, and a menu narrows them to one account and tenant.
- **To review** appears when requests wait for your decision, with their number. See
  [Requests and approvals](approvals.md).
- **All tenants** is the list of every role you can activate.
- **Quick access** holds your starred roles (favorites) and your pinned profiles, saved
  selections you run with one click, with **All N** for the rest. See
  [Profiles and shortcuts](profiles-and-shortcuts.md).
- **Tenants** lists your accounts, each with its tenants. A tenant has a two-letter mark in its
  own colour and shows how many roles are active in it in green, or a red warning triangle when
  its roles could not be read; hover for the reason and for pills such as **manual roles** or
  **Azure roles only**. An account that needs to sign in again shows a **Sign in** button and its
  tenants are dimmed until it has.
- Click an account's address to collapse or expand its tenants, and use the **⋯** beside it for
  the account menu: sign in again, discover tenants, add a tenant, sign out and more.
- Click **QUICK ACCESS** or **TENANTS** to collapse the whole section. Elevate remembers which
  you left collapsed.
- **Add account…** and **Settings** stay at the bottom of the sidebar.

One row in the sidebar is tinted with the accent colour: the place the main view is showing. When
the profile on screen is not pinned, the **All N** control is tinted instead.

**The main view** (right) opens on **Active access**, or on a tenant when that was the last thing
you looked at:

- **Active**, **My requests** and **To review** switch between access in effect, your own requests
  and other people's requests waiting for you. See [Requests and approvals](approvals.md).
- Under **Active**, roles are grouped by tenant and account, each with its time left and
  **Deactivate**. A role in its last fifteen minutes also offers **Extend**, which opens a review
  before the current access is ended and requested again. A role you hold through more than one assignment has a row for
  each.
- **My requests** lists what is awaiting approval, scheduled to start or being provisioned, apart
  from what is active and not counted with it.
- The search field here covers the list you are on. With nothing active you get a short note and
  **Browse all roles**.
- The line at the bottom of the panel says when the roles were last read, or what needs you: a
  sign-in, or a tenant that could not be read.
- A crown after a role's name marks a **privileged role**: a built-in Entra role that Microsoft
  classes as privileged, or the Azure Owner, Contributor, User Access Administrator and Role
  Based Access Control Administrator roles. Hover it for the label. Elevate marks them so you
  can ask for them on purpose; they activate like any other role.

Select **All tenants** for the role list, or one tenant in the sidebar to see only that tenant:

![The role list: the search field, the All, Entra, Azure, Groups and Apps control with Status beside it, and roles grouped by tenant](images/tutorials/panel-entra.png)

- The header has two buttons: **Select** (for activating several at once) and **refresh**.
  The filter field below it already has the keyboard focus when the panel opens (⌘F, or Ctrl+F on
  Windows, jumps back to it).
- **All, Entra, Azure, Groups, Apps** sit under the search field. They narrow the list to
  directory roles, Azure resource roles, PIM for Groups memberships or app roles; **All** shows
  them together. Elevate remembers the choice for each tenant, and separately for **All
  tenants**.
- **Status** beside it narrows to **Eligible** or **Active**; **All** is the default. On
  **Azure** a second menu picks one subscription. **Reset filters** appears when nothing matches.
- Under each role is a line that reads "scope · type · source": where it applies, what kind of
  scope that is, and whether you hold it directly or through a group.
- In the list for all tenants, every account and tenant has its own header with a menu for
  actions such as sign in again, discover tenants, configure known roles, request access
  packages, and remove. The tenant menu's **Open…** submenu opens the Azure Portal, the Entra and
  Intune admin centers, and the Defender and Purview portals in that tenant; the browser decides
  which account, so a sign-in prompt may appear with the tenant already chosen.
- On a tenant's own view the header shows its name, its account and a **Packages**
  button when the tenant offers them, and the tenant menu is the **⋯** beside it; see
  [Requesting access packages](access-packages.md).

![One tenant selected: its header with the Access packages button, how many requests wait for review there, then its active and eligible roles](images/tutorials/panel-tenant.png)

Click a tenant header in the list to collapse or expand it. The pills next to a tenant name tell
you about limits, for example **manual roles** or **Azure roles only**; hover for the reason. A
small box icon next to a tenant means it offers access packages.

**Settings** is at the bottom of the sidebar and opens in the main view. **Quit** is at the bottom
of the main view.

Press **Escape** to step back one thing at a time: it closes the access package form, clears the package search, then the
access packages, clears the filter, leaves a profile, leaves the selection review, leaves select mode (asking first when roles are ticked) and, with **All tenants** selected, leaves the
role list for Active access. It never changes the tenant you selected. With nothing left to close, Escape
closes the panel.

## 6. Settings worth knowing

Select **Settings** at the bottom of the sidebar (on Windows, also from the tray icon's right-click
menu). Settings takes over the panel with a list of its own pages; **Back to roles** returns to the
view you came from, with its search, filters and selection as you left them.

![Settings showing the Accounts page: two accounts with their tenants, one asking to sign in again](images/tutorials/settings.png)

- **General** starts with **Theme**: **Follow system** (the default) matches the macOS or Windows
  appearance and follows it when it changes; **Light** and **Dark** keep Elevate in one; and
  **Neumorphism** uses opaque surfaces with raised buttons and recessed fields, with an
  **Appearance** choice of its own (Follow system, Light or Dark) that Elevate remembers while you
  try other themes. The change applies at once, to the panel and every Elevate window, and only on
  this Mac or PC: exports, imports and **Clear cache** leave it alone, and **Reset Elevate** puts
  it back to Follow system. With **Increase contrast** on macOS, Neumorphism draws outlines
  instead of shadows; under a Windows contrast theme, Elevate uses the contrast colours.

  ![Settings, General: Theme set to Neumorphism, with its Appearance choice of Follow system, Light or Dark](images/tutorials/settings-theme.png)

  ![The same setting on Windows, in the Theme card at the top of General](images/tutorials/windows-settings-theme.png)

  ![The panel in Neumorphism: Contoso's Entra roles with raised buttons, a recessed search field and filter, on an opaque surface](images/tutorials/panel-neumorphism.png)

  General also has **Launch at login** (on Windows: **Start Elevate when I sign in**), which keeps
  Elevate in the menu bar or tray after a restart; macOS may ask you to approve it under System
  Settings, and Elevate says so under the toggle. **Check for updates** looks for a newer release;
  Elevate also checks once a day on its own and shows a banner in the panel when one is available.
- **Accounts** lists every account with its tenants, and searches both. Each account shows its own
  state: a progress mark while it is read, the error of a tenant that could not be read, and
  **Sign in** on the account that needs it. **Manage** changes the account's app registration or
  signs it out; the **⋯** on a tenant configures its roles, opens a portal or removes it. Removing
  a tenant or signing out only removes what Elevate stores: it does not end active access, so
  deactivate that under **Active access** first.
- **App registration** is where the default client ID lives. Type a new one and Elevate lists the
  accounts that will need to sign in again before you click **Change registration**; nothing
  changes until then, and leaving the page drops the draft. Those accounts keep their tenants,
  roles and profiles and show **Sign in**. Accounts with their own registration, and Azure CLI and
  Azure PowerShell accounts, are unaffected. **Quick start with the shared Elevate app…** fills in
  the shared ID, and **Shared Elevate app** with **No SLA** and a **Grant admin consent…** button
  shows while it is in effect; see [shared-app-registration.md](shared-app-registration.md).
  **Setup requirements** lists the redirect URIs your registration must carry.
- **Shortcut** runs a profile from anywhere; see
  [Profiles and shortcuts](profiles-and-shortcuts.md).
- **Organization** appears when your organization manages Elevate, and lists what it set.
- **About & support** names who makes Elevate and its license, links to the website, the GitHub
  repository, the issue tracker and the license, and has **Copy diagnostics**: a plain-text report
  for bug reports with your accounts, tenants, profiles and recent errors, never tokens or client
  IDs. It goes to the clipboard only.

Settings that your organization manages are locked with a "Managed by your organization"
caption; see [enterprise/README.md](enterprise/README.md).

## What the menu bar or tray icon tells you

The icon shows a number when roles are active. On macOS an exclamation badge means one of them
expires within a few minutes, a clock means one is awaiting approval, and a person-with-clock
means someone is waiting for your approval. On Windows the same states are a warning dot, a
hollow dot, and an orange dot. Both apps notify you five minutes before a role expires, with an
option to extend it, and again when it has expired.

## Next steps

- [Activating roles](activating-roles.md): activate, schedule, extend and deactivate.
- [Profiles and shortcuts](profiles-and-shortcuts.md): save a role set and run it with one click.
- [Troubleshooting](troubleshooting.md): consent, manual roles, sign-in banners and refused
  activations.
