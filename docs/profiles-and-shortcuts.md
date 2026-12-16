# Profiles and shortcuts

A profile is a saved set of roles that you activate together with one click: the roles for
your morning routine, for an incident, for a release day. This guide shows how to create, pin,
run, edit and trigger them.

> The pictures of the profile menu and of a published profile are design mockups with sample
> data from a fictional organization; the panel, the All list, the save sheet and the Profiles
> pages are real renders. The
> Windows app matches feature for feature, with **Ctrl-click** where macOS uses Option-click.

## Save a profile

1. Click **Select** in the panel header.
2. Tick the roles you want, in any tenant and on any of the All, Entra, Azure and Groups views.
   The footer counts what you have selected, including roles in other tenants or hidden by a
   search; **Review selection** lists them all.
3. Click **Save as profile…**. Nothing is activated.

![Select mode with three roles ticked and the Save as profile button](images/tutorials/panel-select.png)

Name the profile. The sheet groups the roles by tenant and account and shows each one's scope.
What a role is doing now (**Active now**, **Pending approval**, **Scheduled**) is shown apart
from **Next run**, the duration the profile will propose: the one Elevate remembers for the
role, or the policy default, never the time an active role has left. Change a duration here and
it is saved with the profile. Tick **Pin to Quick access** to put the profile in the sidebar;
when all pins are in use the sheet says so and you can save without pinning.

![The Save as profile sheet: three roles in two tenants, two of them active now, each with a Next run duration, and a Pin to Quick access tick box](images/tutorials/save-profile.png)

Click **Save profile**. Saving never changes current access. Every ticked role is saved, including ones that are active right now. If your
organization publishes a profile with the name you chose, the sheet says so and stays open with
your name and selection, so you can change the name and save again. The reason you type on a run is remembered per role, so later runs are pre-filled
with it. You can also start from an empty profile on the Profiles page and add roles there:
**New profile** asks for a name first and stores nothing until you choose **Create profile**.

## Pin the profiles you use most

The sidebar's **Quick access** section has one button for each **pinned** profile, marked with a
bolt, and **All N** for the rest. A favorite (a profile of one role) sits in the same section,
marked with a star, and is listed once.

![The sidebar with a favorite, two pinned profiles and a suggestion under Quick access, All 7 in its header, and the tenants below; the selected profile is tinted](images/tutorials/profiles-row.png)

- Pin up to four profiles. The sidebar never grows past four, so the tenants below keep their
  room however many profiles you save; with more than four you would be reading a list anyway,
  and that is what **All N** is for. Names that do not fit are cut; hover for the full name, the
  role count and the global shortcut if one is bound.
- Pin from the All list, from a profile's menu, from the star in a profile's header, or from a
  profile's editor. When four are already pinned, the star in a profile's header is disabled and the All list says why; unpin one first.
- With profiles but nothing pinned, the section shows only **All N**. With no profiles and no
  favorites, the section is hidden.
- Click **QUICK ACCESS** to collapse the section.

## Run a profile

Click a profile in the sidebar. The main view shows it, ready to run, without opening a window:

![A profile in the panel: Incident response with its roles, one already active and skipped, a duration menu on each, the Reason field and Activate 2](images/tutorials/panel-profile.png)

- The header names the profile and says how many roles and tenants it spans. It also shows the
  global shortcut if the profile has one, a star that pins or unpins it, and a menu with the same
  actions as the profile's context menu below.
- The roles are grouped by tenant and account. Each has a checkbox, ticked by default. Untick a
  role to leave it out of this run only; the profile itself is unchanged and the role is ticked
  again next time.
- Each role keeps its own duration, shown as a small menu at the right of its name (**2 h** with
  a chevron). Choose another for this run.
- Entries that are **already active** or **pending** are skipped, and the view says so. An entry
  you are no longer eligible for shows **not eligible · skipped**.
- Roles that need approval are requested and shown as pending afterwards.
- **Start at** schedules the whole run for later.
- The **Reason** field has the focus and is pre-filled with the reason you last gave. Enter a
  reason and click **Activate N**, or press Return. Nothing is requested until you do. Progress
  shows per row, and the results stay in the view until you select something else. A run of three
  or more roles also shows a bar with one segment per role and a count such as
  **2 of 4 activated · 1 failed**: green is activated, blue is scheduled (the accent
  colour on Windows), orange is awaiting approval, red is failed, and a faded segment is still in
  flight.
- Press Escape to go back to the tenant or **All tenants** you came from.

Closing the panel does not cancel a run or lose what you typed. Elevate keeps the profile view
for you: when you reopen the panel it shows the profile again if you left a draft, if a run is
still going, or if a run finished and you have not seen its results yet. The usual notification
reports the outcome when a run ends while the panel is closed. Results that no longer hold are not
kept: once an activation from that run has expired or been deactivated, the profile shows its
current state instead, and only a failure you have not seen is still shown.

**Option-click** a profile in the sidebar to run it without looking, using the remembered reason
and durations. If anything needs input, such as a missing reason or an MFA step, the profile
view opens instead.

The profile also opens in its own **run window**, with the same content, when the global
shortcut or a notification action needs input; there the panel is not open.

![The run window for Incident response, with one entry already active and skipped](images/tutorials/run-profile.png)

Right-click a profile in the sidebar for the rest:

![A profile's menu: Deactivate roles, Run, Run with last reason, Edit, Unpin from panel, Manage profiles, Delete](images/tutorials/profile-menu.png)

**Deactivate roles from run…** appears while some of the profile's roles are active. **Run with last
reason** is the same as Option-clicking, and is greyed out until the profile has a remembered
reason. A profile that your organization publishes shows **Show…** instead of **Edit…** and has no
pin or **Delete…**.

## Find any profile

**All N** opens the full list, pinned profiles first.

![The All list with a search field, a Pinned section and the remaining profiles](images/tutorials/profiles-all.png)

- Type to filter. **Return** runs the first match; **Option-Return** runs it silently.
  Running a profile from here shows it in the panel's main view, like a click in the sidebar.
- The star on each row pins or unpins it without leaving the list.
- Hover a row for **Run** and the **⋯** menu, the same menu as in the sidebar. A row whose roles
  are already active says so.
- **Manage profiles…** at the bottom opens the Profiles page in the panel.

## Edit a profile

Choose **Manage profiles…** from the All list or a profile's menu to open the **Profiles** page
in the panel. It lists **My profiles** and, below them, the ones your **Organization** publishes,
with a search field and **New profile** below.

![The Profiles page: a search field, My profiles with each profile's role count and pin, 8 profiles and New profile below](images/tutorials/profiles-library.png)

Choose a profile, or **Edit…** from a profile's menu, to open its editor. Every change is saved
as you make it, and nothing here changes current access. **Done**, Back or Escape returns to the
list, or to where you were when you came from a profile's menu.

![Editing Incident response: its name, Pin to Quick access and Use global shortcut, its roles grouped by tenant with a Next run duration and a remove button each, and Done below](images/tutorials/manage-profiles.png)

- Rename in the name field. A name your organization already publishes is refused, with the
  reason under the field, and the old name stays until you pick another.
- **Pin to Quick access** puts the profile in the sidebar. **Use global shortcut** makes it the
  profile the shortcut runs; if another profile has the shortcut, Elevate names it and asks
  before moving it.
- The roles are grouped by account and tenant, each with its scope. **Next run** is the duration
  the next run will propose, which you can change here, and the **−** button removes the role
  from the profile only.
- **Add roles** opens a page over the editor with every account and tenant, with search across roles, tenants
  and subscriptions and an All / Entra / Azure / Groups / Apps filter. Roles already in the
  profile say **Already included**; a role that is active now can still be added. Ticked roles
  stay ticked while you search, new roles go after the ones already there, and the button counts
  what will be added. Cancel, Back or Escape adds nothing.

  ![The Add roles page for Incident response: roles with their scopes and a tick box each; three say Already included and others show Scheduled, Pending approval or Active now](images/tutorials/add-roles.png)

- **Run…** shows the profile's run form in the panel. The **⋯** menu holds **Move up** and **Move down**,
  **Deactivate roles from run…** and **Delete profile…**. Deleting asks first, says whether the
  profile leaves Quick access or the global shortcut, and never touches current access.
- **New profile** below the list starts a named, empty profile. Drag your own profiles to
  reorder them, or use Move up and Move down; pinned profiles appear in the sidebar in that order.
- A published profile is read-only: it shows who publishes it and its roles, and anything the
  organization named that could not be matched here is listed rather than replaced by a role
  with a similar name. You can still run it and give it the global shortcut.

  ![A published profile's page: Published by your organization, a read-only role list, and no pin, delete or reorder controls](images/tutorials/manage-profiles-published.png)

## End the roles a run activated

Running a profile records which assignments that run created. **Deactivate roles from run…**, in
a profile's menu or under **⋯** in its editor, ends those and nothing else. It opens as
a page over the profile in the panel; Back or Escape returns to the profile, except while roles
are being ended. It is not the same as deleting the profile, which never changes access.

![Deactivate roles: a run picked by name, date and time, one role shared with another profile left unchecked as Keep active, one checked, and a Deactivate 1 role button](images/tutorials/deactivate-run.png)

- Pick the run by the name it had, its date, and its local time and zone. The list is that
  run's record, not the profile as it is today, so editing the profile later changes nothing here.
- Roles that were already active when the run started were never the run's own and are not offered.
- A role another profile also uses starts unchecked and names that profile: ending it can
  interrupt other work. Check it if you do want it ended.
- A role that cannot be ended yet says why and when, for example inside the five-minute minimum
  activation period, and is not counted.
- **Deactivate N roles** counts only the checked roles that can be ended. It is unavailable
  offline. Each role shows its own result; a retry covers only what is still checked and did
  not finish.

## On Windows

The flyout follows the same design with Fluent controls: the sidebar, the profile view and the
Profiles pages are the same, **Ctrl-click** a profile in the sidebar to run it silently, and
**Enter** in the All list runs the first match. Confirmations, such as deleting a profile, are
dialogs rather than cards inside the panel.

![The Windows sidebar's Quick access list: the Break glass favorite, a suggested Key Vault Administrator, the Morning ops and Incident response profiles, All 7, and the tenants below](images/tutorials/windows-profiles-row.png)

![A profile in the Windows flyout: Incident response with its three Contoso roles, a duration menu on each, Start later, the Reason field and Activate 3 roles](images/tutorials/windows-panel-profile.png)

## A global keyboard shortcut

One profile can be bound to a system-wide shortcut, so you can run it without opening the
panel. In **Settings** under **Global shortcut**:

1. Click **Record shortcut** and press a combination that includes ⌘, ⌃ or ⌥ (Ctrl, Alt or Win on
   Windows).
2. Choose the profile under **Runs profile**, or flip **Use global shortcut** in the
   profile's editor.

The shortcut behaves like Option-clicking the profile: it runs silently when it can and opens the
run window when it needs input. If the system refuses the combination, Elevate says so under the
field; pick another.

## Tips

- Keep profiles small and specific. A profile that includes a role needing approval will always
  leave that role pending; put such roles in their own profile so the rest activate instantly.
- Pin the two or three profiles you run daily and leave the rest to the All list; Return in that
  list is one keystroke away from the sidebar button.
- Profiles remember roles by tenant and account. If you sign an account out and back in, its
  profiles keep working; if you remove a tenant, its entries are dropped from every profile.
- Selections can span tenants, and the footer reminds you that switching tenant or view adds more
  roles to the same selection.
