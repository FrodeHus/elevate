# Activating roles with Elevate

This guide covers the everyday work: turning an eligible role on, keeping an eye on it, and
turning it off. It assumes you have added an account; see
[Getting started](getting-started.md) if not.

> The pictures in this guide are real renders of the app with sample data from a fictional
> organization.

## Reading a role row

![The Entra roles of the list for all tenants: an eligible role, one awaiting approval, and two active roles with countdowns](images/tutorials/panel-entra.png)

Every eligible role is one row under its tenant, in the role list: select **All tenants** or a
tenant in the sidebar. A crown after a role's name
marks a **privileged role**; see [Privileged roles](#privileged-roles). The dot at the left tells
you its state:

| Dot | Meaning |
|---|---|
| Hollow | Eligible, not active |
| Hollow green | Active, but the access is not usable yet; see [Ready, not just active](#ready-not-just-active) |
| Green | Active and in effect; the countdown on the right shows time left |
| Orange | Awaiting approval or being provisioned |
| Blue | Scheduled to start later |
| Red | The last request failed; hover the message for details |

Small captions under a role name explain what activating it involves: **MFA** means Microsoft
will ask you to verify again, **approval** means someone has to approve first, and **via
<group>** means you hold the eligibility through a group. Azure roles show the scope under the
name, such as a resource group or subscription; hover it for the full path. On the **All** list,
groups say **Group membership** or **Group ownership** so they can be told from roles.

### Privileged roles

A small crown in the warning colour after a role's name means the role is privileged. Elevate marks
a built-in Entra role when Microsoft classes it as privileged, and the Azure **Owner**,
**Contributor**, **User Access Administrator** and **Role Based Access Control Administrator**
roles. Groups and access packages are never marked. The crown shows wherever a role's name is a
row: the role list, Active access, a profile, the run window and select mode. Hover it to read
"Privileged role". It changes nothing about activating: it is there so a broad role is a choice
you notice. The classification comes from Microsoft, so a role it does not class as privileged
shows no crown.

## Activate one role

Click **Activate** on the row (it reads **Request** when the role needs approval). The row opens
in place, with the form directly under it; the rest of the list stays where it was:

![A role row opened in the panel, with duration, Start at, the reason field and an MFA note under it](images/tutorials/activate-single.png)

On Windows the row opens the same way in the flyout:

![A role row opened in the Windows flyout, with duration, start and the justification field under it](images/tutorials/windows-activate-single.png)

1. **Duration** defaults to what the policy allows, in 30-minute steps up to the policy maximum.
2. **Start** is **Now** or **Later**. Later asks for a requested start; the role then shows as
   scheduled with "in …" on its row and is listed under **Active access → My requests**, where
   **Cancel schedule…** withdraws it after you confirm. Once the start time has passed, Elevate
   no longer offers to cancel it: deactivate it instead.
   Under the pickers, **Requested end** shows the local date, time and time zone the request
   asks for. The service decides the actual dates.
3. **Justification** is remembered per role, so the next activation is pre-filled. It is marked
   optional when the policy does not ask for one. **Return** adds a line; only the button sends.
4. The button says what it will do: **Activate**, **Schedule activation** for a later start, or
   **Request approval** when an approver must accept first. While something is missing, the
   line beside it says what. If MFA or Conditional Access applies, your browser opens for a
   step-up sign-in and Elevate continues when you return; your draft stays where it was.

One row is open at a time. The arrow that replaces the button closes the row and keeps what you
typed; **Cancel** and **Esc** close it and discard that. The panel closing changes nothing: open it
again and the row is as you left it, whether you were still typing or the activation is under way.
If an activation ends while you are not looking at it, a notification tells you how it went, and a
row whose activation failed reads **failed** until you open it to see why.

**Extend** on an active role opens its review under that row (see
[Extend, deactivate, cancel](#extend-deactivate-cancel)). Activating several roles at once, and
clicking an expiry notification, still open a window.

The row turns green with a countdown. Roles that need approval show **awaiting approval** with a
**Cancel** button to withdraw the request; Elevate polls every minute and flips the row to active
once it is approved.

### Ready, not just active

PIM records an activation well before the access behind it works — two to five minutes for an Entra
directory role, up to fifteen for an Azure resource role. Until Elevate has checked that the role
is genuinely in effect, the row shows a **hollow** green dot and reads **propagating (~3 min)**
beside its countdown. The countdown runs from the moment PIM recorded the activation, so it is
already ticking.

The form holds for the first check before it closes, so in the common case — a role that is
already in effect — the last thing it says is **Ready** rather than a word that only means PIM
wrote the assignment down. If the check has not answered within a few seconds the form closes
anyway and the row carries the rest; it never holds you there for minutes.

When the check succeeds the dot fills and Elevate notifies you, so you can switch away and be told
when to come back. If it never succeeds the row reads **not in effect yet** — and Elevate says so
in a notification too, because by then you have almost certainly moved on. Hover the row for the
usual reason, which is almost always a tool still holding a token minted before the activation. The
role is active either way, and can be deactivated at any point.

Some roles cannot be checked from here — one scoped to an administrative unit, and group
*ownership* — and those rows simply go green as before.

### The quick way

Hold **Option** (**Ctrl** on Windows) and click **Activate** to skip the sheet. Elevate reuses the last reason and
duration for that role and posts a notification with the outcome. The sheet opens as usual when
the role requires approval or a ticket number, or when there is no remembered reason yet. The
quick way only ever activates: a role that is active, scheduled or awaiting approval is never
ended or asked for again by a shortcut.

## Activate several at once

Click **Select** in the header, tick roles in any tenant, on any of the All, Entra, Azure, Groups
and Apps views, then click **Activate N roles**. While you select, the header shows how many
roles are ticked, **Clear** (untick everything and keep selecting) and **Done** (leave select
mode; with roles ticked it asks before letting them go). The rows drop their own buttons and
stars and keep what tells roles apart: the privilege mark, policy labels, scope, and the time
left on an active role. Click anywhere on a row to tick it.

Switching tenant or view keeps what you ticked, and so does searching: a search only hides rows.
The lines above the buttons say what is **selected**, how much of it is **ready to activate**,
and what **Activate** will skip (already active, scheduled or pending). When ticked roles are
out of view they are counted too, once each: "1 selected in another tenant", "2 hidden by search
or filters".

![Select mode with three roles ticked across Entra and Azure, and the Activate 2 roles button](images/tutorials/panel-select.png)

A role that is already active can be ticked too, so it can go into a profile; **Activate** skips
it, leaves its remaining time alone and counts only the rest. A row that is active without an
eligibility behind it (a permanent assignment, say) cannot be ticked: there is nothing to
activate again.

**Review selection** lists every ticked role under its tenant and account, with its full scope,
what it requires and where it stands: Ready, Active with the time left, Scheduled, Pending
approval. Untick a row to drop it; the back arrow returns to the list as you left it. When the
selection reaches beyond the tenant you are looking at, or part of it is hidden, **Activate**
opens this page first. If a refresh no longer offers a ticked role, the page marks it "No
longer available" and both buttons wait until you untick it.

![The review page listing the ticked roles per tenant and account, with their state](images/tutorials/panel-review.png)

The **Activate** step that follows lists every role it will ask for under its tenant and
account, with where the role applies, before anything is sent.

The review groups the roles by account and tenant, with a duration per role and one
justification for all of them. A role that is already active, awaiting approval or scheduled
stays in the list as **Skipped** with the reason, and is not part of the run: its ticket or
justification rule asks nothing of you. The button counts what will really be sent, **Activate
2 roles** when both activate directly and **Submit 2 requests** when any of them waits for an
approver or a later start, and the line beside it breaks that down ("1 activation · 1 approval
request · 1 skipped"). If a role changes state while the review is open, the review says so and
asks you to **Confirm changes** before anything is sent.

Progress shows next to each row as Elevate works through them, one tenant at a time. The window
closes by itself only when every role was granted. Otherwise it stays as **Activation results**
until you click **Done**, which never withdraws a request the service accepted. **Retry N
failed** sends only the requests that failed; a role that was granted, is awaiting approval or
is scheduled is never sent again. An outcome the service never reported reads **Unknown**, with
**Refresh** to find out before you try again.

![The Activate step with three roles: two to activate with their durations, one skipped as already active, one justification and Submit 2 requests](images/tutorials/activate-bulk.png)

If you activate the same set regularly, save it as a profile instead. See
[Profiles and shortcuts](profiles-and-shortcuts.md).

## Extend, deactivate, cancel

- **Deactivate** ends exactly the assignment on that row, after you confirm on the row itself
  (**Cancel** has the focus). Other assignments of the same role, in another scope or through a
  group, stay as they are. Entra enforces a five-minute minimum, so the button waits, with a
  tooltip counting down, when a role was activated less than five minutes ago.
- **Extend** appears during the last fifteen minutes of an activation and always opens a review.
  Entra has no "add time": Elevate ends the current access and requests the role again, and the
  new duration starts then, not when the old access would have expired. The review shows the
  time left and the new duration, and **End and request again** stays disabled until you tick
  **I understand access may be interrupted**. Changing the duration, or the assignment changing
  under the review, unticks it. There is no one-click or scheduled extension. If the current
  access cannot be ended, nothing is requested and it is left alone. If it ends and the new
  request fails, the form says **Access ended · Replacement failed** and stays open as an
  ordinary activation. Roles that need approval do not offer Extend on their row.
- **Cancel request** withdraws a request that is awaiting approval. **Cancel scheduled**
  withdraws a scheduled activation that has not started. Neither touches anything that is
  active.

Activating never ends access. A role that is already active, awaiting approval, being
provisioned or scheduled is left out of every activation, whether it comes from a row, a
shortcut, a notification, a selection or a profile.

**Active access** in the sidebar collects every active role across all accounts, grouped by
tenant, with the same controls; requests that are pending or scheduled sit in their own
**Requests** section below. In a tenant's own view an active role keeps its place in the list. A
role inside its last fifteen minutes shows **Extend** on its row.

A role you hold through more than one assignment, directly and through a group say, has one row
per assignment, each with its own time left and its own **Deactivate**. Where the service gives
no way to tell two assignments apart, the row says to deactivate in the portal instead of
guessing.

## All, Entra, Azure, Groups and Apps

The control under the search field narrows the role list. **All**, the default, shows every kind
together under each tenant: Entra roles first, then Azure resources by subscription, then groups,
then app roles. Each section shows how many roles it has and how many are active.

![The All view: Entra roles, an Azure subscription with its roles, a group and an app role, per tenant](images/tutorials/panel-all.png)

**Entra**, **Azure**, **Groups** and **Apps** show one kind each. **Status** beside the control
narrows the list to **Eligible** or **Active**, and the search and Status stay as you move
between kinds.

On **Azure**, a second menu picks one subscription; it clears when you leave Azure or change
tenant. Each subscription is a heading with its own count that you can collapse. With up to three
subscriptions all are open; with more, only those where something is active. A search or a
subscription choice opens what it matches without changing what you had collapsed. Roles on a
management group stay under the management group.

![The Azure view with resource roles and their scopes](images/tutorials/panel-azure.png)

The **Azure** control lists eligibilities on management groups, subscriptions, resource groups and
individual resources. The first Azure activation in a tenant asks you to consent to Azure
Service Management; no administrator is needed.

Rather than listing them flat, the list groups them by scope: each header opens and closes with its
chevron and says how many roles sit under it. A scope that only passes through — no eligibility of
its own and one way down — is folded into the node below it and named there ("Alpha / prod"), so
the panel does not spend a row and a level of indent on nothing; a scope leading to a single role
gets no header at all, and the role row stands where the header would have. In select mode a scope
header carries its own checkbox: one press takes every eligibility under it, which is what
"Contributor across these twelve subscriptions" costs now. A half-filled checkbox means part of the
subtree is already ticked, and pressing it takes the rest.

Management groups sit beside the subscriptions rather than above them: ARM writes a management
group scope as its own flat path and never repeats it in a subscription's, so the eligibilities
alone cannot say which subscriptions belong to which management group.

![The Groups view with PIM for Groups memberships](images/tutorials/panel-groups.png)

The **Groups** control lists PIM for Groups memberships and ownerships. Activating one makes you a
member or owner of the group for the duration, which in turn may grant Entra or Azure roles.
Elevate re-reads your roles shortly after a group activation so those show up too.

![The Apps view with an app role and the application it belongs to](images/tutorials/panel-apps.png)

The **Apps** control lists PIM for app roles (preview): roles an enterprise application defines,
each shown with the application it belongs to. They appear only in tenants that have the preview.
An activated app role reaches the application in the next token it is issued, so sign out of the
application and back in after activating; Elevate cannot see that token and so cannot tell you when
the role has taken effect. Standing app role assignments are not listed.

## Searching

Open the panel and type: the filter field already has the focus. The panel keeps only the roles
that match, in every tenant, or in the selected one when you are on a tenant's view ("Filter roles
in Contoso"), hiding any account or tenant with no match. When the query also matches roles in
other tenants, the last row says **N more in other tenants**; click it to search all tenants with
the same query. Press Escape or clear the field to see everything again; the filter never survives
closing the panel.

Down and Up move through the role rows, and Return (Enter) activates the one you are on. With
nothing picked, Return activates the top match of what you typed.

To keep a single role one click away, right-click it and choose **Add to favorites**. It is listed
in the sidebar's **Quick access** section, shown with a star.

On the Azure view the search narrows the tree itself rather than sitting beside it, and it reaches
the whole ARM path — so a subscription id finds its roles even when no caption on the row shows it.
Matches stay in place, including under a header you had closed.

## Favorites Elevate suggests, and roles you rarely use

Elevate keeps a small record of your own use of each role, and uses it for two things. It never
hides a role from you.

![The role list for all tenants: a suggested favorite under Quick access in the sidebar, and a collapsed Rarely used row under Contoso's Entra roles](images/tutorials/panel-entra.png)

**Suggested favorites (macOS and Windows).** A role you activate directly three times within 30
days, and that is not a favorite yet, appears in the sidebar's **Quick access** section, after your pinned profiles,
as "Suggested · tenant". Directly means from its role row, the inline card, the activation
window or quick activate; running a favorite or a profile, or the global shortcut, does not count.
The row has an add button, which makes the role a favorite, and a dismiss button. Dismissing is
permanent for that role, and removing a favorite, by its star or from the sidebar, counts as
dismissing it. At most two
suggestions show at once, none while the sidebar's pinned places are full, and **Quick access**
appears even with nothing in it when there is a suggestion. Clicking the row selects **All
tenants**, switches to the **All** tab if the current one does not list the role, and opens that
role's activation.

**Rarely used (macOS and Windows).** In a tenant's role list, roles you have not used for 90 days
fold behind one row, **Rarely used · n**, at the bottom of their kind (Entra roles, Azure resources,
Groups, Applications). The row appears only when at least three roles of that kind in that tenant
qualify. Click it to expand or collapse it; Elevate remembers your choice. Never folded: active
roles, favorites, roles that are in any of your profiles, and roles Elevate first saw less than 90
days ago. Search always finds and shows every role. A role counts as used when you activate it
through Elevate or when Elevate sees it active on a refresh.

The command line marks such roles with `rarely used` in `elevate roles` and lists them last in
their tenant, with no minimum of three; it makes no suggestions. It applies the same rules for what
is never rarely used, and keeps its own record, separate from the app's, so the two can disagree.

The record is local to this device, kept in Elevate's state file; it adds no network calls or
permissions. Roles Elevate already knows when you upgrade count as first seen on the day you
upgrade, so the Rarely used row stays empty for the first 90 days.

## Notifications and the menu bar

Elevate sends macOS notifications:

- **"<Role> expires in 5 minutes"** with an **Extend** button, which opens the extension
  review; so does clicking the notification itself.
- **"<Role> expired"** with an **Activate again** button.
- The outcome of a quick activation or a profile run.
- **"Approval requested"** when someone needs your decision.
- **"New roles available in <tenant>"** when your eligibilities grow; the new rows carry a
  **new** badge until the second time you open the panel.

The menu bar icon shows the number of active roles, an exclamation badge when one expires within
a few minutes, a clock while one awaits approval, and a person-with-clock when an approval waits
for you. If notifications do not arrive, allow them for Elevate under System Settings →
Notifications (Windows: Settings → System → Notifications); **Settings → General** says when they
are off and links there. Expiry times still show in the panel either way.

### Hiding notification details

**Settings → General → Hide notification details** keeps names off your screen: alerts say only
**Access expires in 5 minutes**, **Access expired**, **Access package expired**, **Approval
requested** or **Elevate has an update**, with **Open Elevate for details** and no Extend or
Activate again button. Clicking one still opens the same place in Elevate. It is on for a new
installation; after an upgrade alerts stay detailed until you turn it on. Changing it rebuilds the
alerts already scheduled, and turning it on clears the ones already shown.

An "expires in 5 minutes" alert is checked before it opens anything: if that activation has
already ended, the panel says the alert is out of date instead of opening a form, and nothing is
activated again on its own.
