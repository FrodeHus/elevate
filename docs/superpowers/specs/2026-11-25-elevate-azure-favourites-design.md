# Elevate — favourites and recents for Azure scopes

Date: 2026-11-25. Adds to the Azure scope tree described in `docs/activating-roles.md`
("All, Entra, Azure, Groups and Apps"). Nothing else in the panel changes.

Lines marked **(call)** were decided by the author of this document, not by the product owner, and
are the first things to challenge in review.

## 1. Intent

Someone with eligibilities on hundreds of subscriptions uses a handful of them day to day. Today
the Azure list shows every eligible scope with equal weight, so the handful is found by scrolling
or by remembering a name to search for.

The list already contains only scopes where the user holds an eligibility (discovery asks ARM
`asTarget()`), so "show only what I can activate" is done. What is missing is order: the scopes
the user cares about first, the rest out of the way but never hidden.

## 2. Goals, non-goals, anti-goals

Goals:

- The scopes a user stars are the first thing in a tenant's Azure list.
- The list is useful before anything is starred: recently activated scopes come next.
- A tenant with hundreds of scopes opens short; a tenant with a few looks exactly as it does today.
- macOS, Windows and the CLI ship it in the same release.

Non-goals:

- A sticky "favourites only" filter in the apps.
- Favourites for Entra roles, groups or app roles. Profiles and pins already cover "my usual set".
- Administrator-managed favourites (managed configuration).
- Frequency scoring. Recent is a plain most-recent-first list.
- Sharing favourites between the app and the CLI. They keep separate state today and still do.
- Looking up which subscriptions sit under which management group.

Anti-goal: an eligibility the user cannot find. Nothing here may remove a role from the list or
from search, and a new eligibility must stay noticeable.

## 3. Approaches

1. **Rank, rest collapsed (picked by the product owner).** Favourites, then Recent, then
   everything else behind one collapsed header. Nothing is hidden; search is unchanged.
2. **Sticky filter toggle** ("favourites only"), as the Azure portal's subscription filter does.
   Shortest list, but people forget the filter is on, and in a PIM tool a hidden eligibility reads
   as lost access. Rejected for the anti-goal.
3. **Recent / Starred / All tabs**, as the GCP project picker does. Proven, but the panel already
   spends its tab row on Entra / Azure / Groups / Apps, and a second row costs height in a narrow
   panel for what three headers do.

## 4. Design

### 4.1 What a favourite is

A favourite is a tenant plus an ARM scope: a management group, subscription, resource group or
resource. "Tenant" is the account-and-tenant pair (`TenantKey`), as for collapse state and the
new-role tracker **(call)**: two accounts in one tenant keep separate stars. It is stored with the user's other durable data (where profiles and manual roles live)
on each platform, and compared case-insensitively like every other ARM scope in the code.

A favourite whose scope currently has no eligibility shows nothing and is kept, so it returns if
the eligibility does. **(call)**

### 4.2 The list

Within one tenant, the Azure tree becomes up to three sections:

```
Azure
  ★ Favourites
      prod-payments              Contributor   [Activate]
      ▾ shared-platform · 3
          Owner 👑               [Activate]
          ...
  Recent
      dev-sandbox-17             Contributor   [Activate]
  ▸ All other scopes · 312
```

- **Favourites**: each starred scope, sorted as the tree sorts today, drawn as the tree would
  draw it (header with its subtree, or a single role row when it leads to one role).
- **Recent**: the last five distinct scopes the user activated a role on in this tenant, most
  recent first, drawn the same way. A scope that is a favourite, or sits under one, is left out.
- **All other scopes · N**: the rest of the tree, where N is the number of roles in it.

A scope appears once. Starring or activating moves it out of the rest of the tree rather than
copying it **(call)**: select mode and keyboard movement then never meet the same role twice. A
moved scope that was nested takes its folded-path title ("Alpha / prod") so it is still
recognisable on its own; an ancestor left empty by the move is not drawn. A starred scope under
another starred scope stays under it.

When "All other scopes" appears and how it opens:

"Large" means more than 15 top-level rows in the tenant's whole Azure tree, before anything is
moved.

| Tenant | Favourites | Recent | "All other scopes" header | Opens |
|---|---|---|---|---|
| not large, nothing starred | — | — | none | as today |
| not large, something starred | shown | — | shown | expanded |
| large | shown if any | shown if any | shown | collapsed |

Recent is drawn only in a large tenant **(call)**: it is still recorded everywhere, but a
three-scope tenant must not grow headers after one activation. The threshold of 15 is a
**(call)**. The user's own open/close of the header is remembered the
same way other scope headers are.

The same sections appear in the Azure part of the **All** view.

### 4.3 Starring

- A star button on every scope header and on a single role row that stands in for its scope:
  outlined on hover, filled and always visible once starred. One click toggles.
- The same action in the row's context menu ("Add to favourites" / "Remove from favourites").
- An accessibility label and tooltip that name the scope.
- Section headers (Favourites, Recent, All other scopes) carry no star and, in select mode, no
  checkbox. **(call)** Scope headers inside them keep their checkbox.

### 4.4 Recent

A scope enters Recent when PIM accepts an Azure activation request on it from a role row or from
a multi-role selection. A request left waiting for approval or scheduled for later counts
**(call)**: the user went there on purpose either way. Profile runs and shortcuts do not count **(call)**: one forty-role profile
would otherwise replace the whole list with things the user did not navigate to. Recent is stored
per tenant alongside favourites, capped at five. There is no "clear" control. **(call)**

### 4.5 Search and new roles

- Search behaves as now: it reaches every role, ignores every collapsed header including "All
  other scopes", and keeps matches in place under their section.
- When the collapsed "All other scopes" holds roles carrying the **new** badge, its header says
  so ("All other scopes · 312 · 2 new"). **(call)** The rows keep their own badge.

### 4.6 CLI

- Role listings order Azure roles favourites first, then recents, then the rest, and mark
  favourites. Machine-readable output gains a boolean for it.
- Commands to add, remove and list favourite scopes. The term is what `--under` accepts, and it
  must resolve to exactly one scope with a current eligibility in one tenant; several matches is
  an error that lists them and points at `--tenant` and `--account`, as role terms do today.
  **(call)**
- A `--favourites` filter next to `--under`. A per-command flag is not the sticky filter the apps
  avoid.
- `activate` records recents under the same rule as 4.4; `run` does not, like profile runs.
  **(call)**

### 4.7 Left to the builder

Names of types, settings keys and CLI verbs; the star glyph and hover treatment per platform; where
the sectioning lives (it belongs beside `ScopeTree` in both cores, with unit tests there).

## 5. Also changes

- `docs/activating-roles.md`, and the Azure screenshots regenerated with the screenshot harness
  using a tenant large enough to show the collapsed header.
- `CHANGELOG.md`.
