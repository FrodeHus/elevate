# Elevate — suggested favourites and a "Rarely used" group

Date: 2026-12-12. Adds to the panel described in `docs/activating-roles.md` and to the sidebar's
Favorites section. Applies to every role kind (Entra, Azure, Groups, Apps).

Lines marked **(call)** were decided by the author of this document, not by the product owner, and
are the first things to challenge in review.

## 1. Intent

A user's eligibilities split into a few roles they activate all the time and many they never
touch. Today both get equal weight: the frequent ones must be starred by hand to become
favourites, and the untouched ones pad every list.

This feature keeps a small local record of what the user activates and uses it twice: a role
activated often is offered as a favourite, and a role not used for a long time moves into one
collapsed "Rarely used" group at the bottom of its tenant's list.

## 2. Goals, non-goals, anti-goals

Goals:

- A role the user keeps activating by hand is offered as a favourite, one click to accept.
- Roles unused for 90 days leave the main list and sit behind one collapsed row.
- No new network calls and no new permissions.
- macOS and Windows ship both halves; the CLI ships the rarely-used half (it has no role
  favourites to suggest into).

Non-goals:

- A view for administrators. `elevate audit` already reports unused eligibilities tenant-wide.
- Reporting usage to anyone, or a "request removal" action. Later, if ever: it needs a recipient.
- Reading activation history from Graph or ARM. Possible later as a one-time seed; the record
  below is shaped so that would only fill it in.
- User-configurable thresholds.
- Sharing the record between devices, or between the app and the CLI. They keep separate state
  today and still do.

Anti-goals:

- An eligibility the user cannot find. Nothing here removes a role from search, and the Rarely
  used row always shows its count.
- A suggestion that nags. A dismissed suggestion never returns for that role.

## 3. Approaches

1. **Local record only (picked by the product owner).** Count activations made through Elevate.
   No calls, no permissions. Per device; blind to the portal; the Rarely used group stays empty
   for 90 days after upgrade.
2. **Server history.** Read the user's own activation requests from Graph and ARM on refresh.
   Right on day one and on every device, but three providers on three platforms, calls on every
   refresh, and unverified retention and scopes. Too much for data whose errors cost one click.
3. **Local record seeded once from server history.** Day-one results, but all of 2's unknowns
   plus 1's code. Can be added on top of 1 later.

Where "most used" shows was also decided by the product owner: not a Frequent section, but a
suggestion inside Favorites.

## 4. Design

### 4.1 The usage record

One entry per role (`RoleKey`), stored with the user's other durable data on each platform
(where profiles and the new-role tracker live):

| Field | Meaning |
|---|---|
| first seen | When this device first discovered the role as eligible. Set once. |
| last used | The latest time the role was activated by any path, or seen active. |
| recent direct | The times of the last three direct activations (see below), newest first. |
| dismissed | The user declined the favourite suggestion for this role. |

- **First seen** is stamped the first time discovery returns the role after this feature ships.
  Every existing role therefore gets the upgrade date, which is what keeps the Rarely used group
  empty for the first 90 days without a separate "tracking since" date. **(call)**
- **Last used** is set when PIM accepts an activation request for the role from any path: role
  row, multi-role selection, favourite, profile run, shortcut, CLI command. A request left
  waiting for approval or scheduled for later counts. It is also set whenever a refresh finds the
  role active, which catches activations made in the portal while Elevate is running. **(call)**
- **Recent direct** records only activations from a role row or a multi-role selection. Profile
  runs, shortcuts and favourites do not count **(call)**: a role reached that way already has a
  one-click home, so suggesting it adds nothing.
- An entry whose role is no longer eligible is dropped after discovery, under the same guard the
  new-role tracker uses (an empty or failed discovery drops nothing). A role that returns starts
  over. A dismissed entry is the exception and is kept, so a time-bound eligibility that expires
  and is renewed does not bring its suggestion back. **(call)**

### 4.2 Suggested favourites (macOS, Windows)

A role is **suggested** when all hold:

- its three recent direct activations all fall within the last 30 days **(call)**;
- it is not a favourite and is not the only role of a pinned profile;
- it is not dismissed;
- the sidebar has room for another pin (`ProfilePins.limit`). A full sidebar shows no
  suggestions rather than one that fails when clicked. **(call)**

At most two suggestions show at a time, most recently activated first. **(call)**

```
Favorites                         3
  ★ Global Reader
      Contoso
  ★ Contributor · prod-payments
      Contoso
  ☆ User Administrator      [+] [×]
      Contoso · Suggested
```

- Suggested rows come after the real favourites, with an outlined star and "Suggested" in the
  caption line.
- **[+]** makes it a favourite through the existing `setFavorite` path (a pinned one-role
  profile), so it then behaves like any other favourite.
- **[×]** sets dismissed. The same two actions are in the row's context menu.
- Removing a favourite, from the sidebar or from a role row's star, also sets dismissed
  **(call)**: the user just said no, and its recent activations would otherwise re-suggest it at
  once.
- With no favourites yet, the Favorites section is drawn whenever there is a suggestion, with a
  count of 0. **(call)** The user who never stars anything is who this is for.
- Clicking the row itself shows the role as clicking a favourite does, without starring it.
- The section's count stays the number of real favourites. A collapsed Favorites section hides
  suggestions too.
- Each control has an accessibility label naming the role and tenant.

### 4.3 The Rarely used group (macOS, Windows)

A role is **rarely used** when all hold:

- first seen is at least 90 days ago;
- last used is empty or at least 90 days ago;
- it is not active now, not a favourite, and not in any of the user's own profiles **(call)**:
  putting a role in a profile or starring it is a statement of intent that outranks the clock.

Within one tenant, in each of the Entra / Azure / Groups / Apps lists and in All:

```
Contoso
  Global Reader                    [Activate]
  User Administrator               [Activate]
  ...
  ▸ Rarely used · 14
```

- Rarely used roles leave their normal place and are drawn under one row at the bottom of the
  tenant's list for that kind, collapsed by default. Expanded, they are drawn exactly as they
  would be in the main list.
- The group appears only when it would hold at least three roles; fewer stay where they are.
  **(call)** A two-role fold saves nothing and costs a header.
- A role appears once: in the main list or in the group, never both.
- In the Azure tree a moved role takes the folded-path title the tree already uses for a lone
  role, and an ancestor left empty by the move is not drawn. The group comes after everything
  else in the tree, including the "All other scopes" header of the Azure favourites design if
  that has shipped. **(call)**
- There is one group per kind within a tenant, in All as well: each kind's part of the tenant
  ends with its own row, and the three-role minimum is counted per kind. **(call)**
- The user's open/close of the row is remembered per tenant and kind, as category collapse
  already is.
- Activating a role from the group sets last used, so it is back in the main list on the next
  redraw.
- The row carries no checkbox in select mode; roles inside keep theirs once expanded.
- Search reaches every role, ignores the collapsed row, and shows matches in place.
- The **new** badge cannot occur inside the group (a new role is under 90 days old by
  definition), so the row needs no "new" count.

### 4.4 CLI

- Activation commands update last used in the CLI's own record under the rule in 4.1. First seen
  is stamped whenever a command lists or resolves roles. Entries are dropped only after a full,
  unfiltered, error-free discovery. **(call)**
- Role listings put rarely used roles last and mark them. Machine-readable output gains a boolean
  for it and the last-used time.
- No suggestions: the CLI has no role favourites. **(call)**

### 4.5 Left to the builder

Names of types, settings keys and JSON fields; glyphs and hover treatment per platform; where the
two predicates live (pure functions over the record beside the new-role tracker in both cores,
with unit tests there, taking "now" as a parameter).

## 5. Also changes

- `docs/activating-roles.md`, and screenshots regenerated with the screenshot harness using a
  record old enough to show a suggestion and the collapsed row.
- `CHANGELOG.md`.
