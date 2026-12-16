# Mac App Store listing

What to enter in App Store Connect for the macOS app. The build comes from the Mac App Store
workflow described in [releasing.md](../releasing.md#mac-app-store-upload-optional). Text marked
**Decide** is a declaration only the account holder can make.

The whole process, from certificates to release, is in [submitting.md](submitting.md).

## App information

| Field | Value |
| --- | --- |
| Name (30) | `Elevate` — if taken, `Elevate: PIM Activation` |
| Subtitle (30) | `PIM roles from your menu bar` |
| Bundle ID | `no.reothor.elevate` |
| Primary category | Utilities |
| Secondary category | Developer Tools |
| Price | Free |
| Age rating | 4+ (no restricted content) |
| Privacy Policy URL | https://frodehus.github.io/elevate/privacy.html |
| Marketing URL | https://frodehus.github.io/elevate/ |
| Support URL | https://github.com/FrodeHus/elevate/issues |
| Copyright | `2026 Frode Hus` |

## Promotional text (170)

```text
Activate the Microsoft Entra and Azure roles you are eligible for in a few clicks, across every account and tenant, without opening the portal.
```

## Keywords (100)

```text
PIM,Entra,Azure,privileged,role,activation,just-in-time,JIT,admin,tenant,access,approval,menu bar
```

## Description

```text
Elevate puts just-in-time access in your menu bar. It lists every role you are eligible for in Microsoft Entra Privileged Identity Management and lets you activate it, with the duration and reason your organization requires, without opening a portal.

WHAT YOU CAN DO
• Activate Entra directory roles, Azure resource roles and PIM for Groups memberships.
• Work across several accounts and tenants from one panel.
• See what is active, how long it has left, and what is waiting for approval.
• Extend or deactivate access when you are done.
• Activate several roles at once, and save the set as a profile for next time.
• Approve or deny requests that are waiting for you.
• Request and track access packages.
• Open the panel with a global keyboard shortcut and search by typing.

YOUR TENANT'S RULES
Elevate acts as you, with delegated permissions. It cannot grant anything you are not already eligible for, and every activation follows the policy your administrators set: multi-factor authentication, justification, approval and maximum duration.

PRIVATE BY DESIGN
There is no Elevate backend and no telemetry. The app talks to Microsoft sign-in, Microsoft Graph and Azure Resource Manager, and keeps tokens in the macOS Keychain.

FOR ORGANIZATIONS
Elevate reads managed configuration from your device management tool, so the app registration, sign-in options and shared profiles can be set centrally.

REQUIREMENTS
A Microsoft Entra work or school account with eligible assignments in Privileged Identity Management. An administrator grants consent once per tenant.

Elevate is an independent open-source project. It is not affiliated with or endorsed by Microsoft. Microsoft, Entra and Azure are trademarks of the Microsoft group of companies.
```

## Screenshots

Five 2880 × 1800 pictures in [screenshots/](screenshots/), in upload order. They are composed
from the fictional-data panel renders in `site/assets/` by
`python3 scripts/app-store-screenshots.py`; rerun it after those renders change.

## App privacy

**Decide.** The answers below follow the [privacy statement](https://frodehus.github.io/elevate/privacy.html).

- **Data collection:** *Data Not Collected*. The app sends nothing to the developer or to
  third-party partners. Account, role and request data go from the device to Microsoft
  services in the user's own tenant, at the user's request.
- **Tracking:** none.

## Export compliance

The app uses only encryption provided by macOS (HTTPS, Keychain, SHA-256 for sign-in), which
qualifies for the exemption. `macos/project.yml` declares this with
`ITSAppUsesNonExemptEncryption: false`, so App Store Connect does not ask per build.

## App Review information

Sign-in required: **yes**. The reviewer needs a demo account, because the app shows nothing
without a Microsoft Entra tenant that uses Privileged Identity Management.

Before submitting, prepare a test tenant with:

- a user without standing admin roles, with an MFA method the reviewer can use (a Temporary
  Access Pass avoids a phone) — enter its name and credential in the demo account fields;
- two or three eligible Entra role assignments for that user, at least one that needs no
  approval;
- admin consent granted for the app registration the reviewer will use.

### Demo account sign-in with a Temporary Access Pass

A Temporary Access Pass (TAP) counts as MFA and needs no phone, but its default maximum
lifetime is 8 hours and review can take days. Make it last:

1. In the Entra admin center, open **Entra ID → Authentication methods → Policies →
   Temporary Access Pass**, enable it for the demo user, and under **Configure** set
   **Maximum lifetime** to 30 days (the highest allowed) and **One-time use** to **No**.
2. On the demo user, **Authentication methods → Add authentication method → Temporary Access
   Pass**, with a 30-day duration and one-time use off. Note the value; it is shown once.
3. Enter the user name and the TAP in the demo account fields (the TAP goes in the password
   field), and add this line to the review notes: "The sign-in page asks for a Temporary
   Access Pass instead of a password; use the password given above."
4. Issue a new TAP and update the fields if a review round outlasts it or you resubmit later.

Tokens from a TAP sign-in expire with the TAP, so the reviewer is signed out when it ends.
Keep the demo roles to Entra roles and groups; whether Azure resource roles activate with this
account has not been tested.

### Review notes

```text
Elevate is a menu bar app with no Dock icon and no main window. After launch, click the Elevate icon in the menu bar to open its panel.

It activates roles a user is eligible for in Microsoft Entra Privileged Identity Management. It needs a Microsoft Entra work account; a demo account in a test tenant is provided above.

To test:
1. Launch Elevate and click its menu bar icon. The panel shows "Welcome to Elevate".
2. Click "Add account…", choose "Use the shared Elevate app", read the terms and click "Use shared app".
3. Click "Sign in with Microsoft" and sign in with the demo account in the browser. Enter the Temporary Access Pass given above where the sign-in page asks for it.
4. The sidebar lists the demo tenant. Click it to see the roles the account is eligible for.
5. Click "Activate" on a role, choose a duration, type a justification and activate it. The role appears under "Active access" with the time it has left.
6. Click "Deactivate" on the active role and confirm to end it.

Entitlements:
- com.apple.security.network.client: calls to Microsoft sign-in, Microsoft Graph and Azure Resource Manager.
- com.apple.security.network.server: the "Azure CLI", "Azure PowerShell" and "Other application" sign-in methods (Add account… → Other sign-in options) use the OAuth flow for native apps with loopback redirection (RFC 8252, section 7.3). After sign-in in the browser, Microsoft redirects to http://localhost:<port>, where Elevate runs a temporary listener to receive the authorization code. The listener is bound to the loopback interface only, on a port the system chooses, is not reachable from the network, accepts one request, and closes when sign-in ends. To see it, choose Add account… → Other sign-in options → Azure CLI and sign in with the demo account.
- keychain-access-groups: tokens are stored in the Keychain; the Microsoft shared group allows single sign-on with other Microsoft apps from the same team.

The app has no account creation, purchases or ads, and collects no data. It is not affiliated with Microsoft; Microsoft product names are used only to describe what it works with.
```

## Before the first submission

- Create the app record for `no.reothor.elevate` and set the secrets in
  [releasing.md](../releasing.md#mac-app-store-upload-optional).
- Walk through the review notes on the uploaded build with the demo account; the steps were
  written from the guides, not from a Store build.
- App Review flagged `com.apple.security.network.server` once. Answer with the
  network.server paragraph of the review notes in the Resolution Center as well.
- The Store build offers the Azure CLI and Azure PowerShell sign-in methods, like every other
  build. They sign in with Microsoft's public client IDs through the browser and call no
  external tool. If a reviewer asks, say so, and that the demo account does not need them.
