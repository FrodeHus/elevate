# Elevate — inline activation of a single role

Date: 2026-12-01. Changes how one role is activated or extended from the panel. The activation
window (`ActivationView` on macOS, `ActivationWindow` on Windows) stays for the cases in section 5.

Mockups (light, static, approximate chrome): https://claude.ai/artifact/FYzW542YsjjfN4JnistcPa,
artboards "A · Row expands" and "A · While activating". They fix layout, content and wording; they
are not pixel specifications. Artboard "B · Main column takeover" is the rejected alternative.

Lines marked **(call)** were decided by the author of this document, not by the product owner, and
are the first things to challenge in review.

## 1. Intent

Activating one role from the panel opens a separate window today. Profile runs already happen
inside the panel. Single-role activation should too: the user stays in the list, sees the form
where they clicked, and does not lose the panel to a second window.

## 2. Goals, non-goals, anti-goals

Goals

- Clicking Activate (or Request, or Extend) on a row expands an activation card directly under
  that row, in the panel.
- The card offers everything the single-role window offers today: duration, optional scheduled
  start, reason, ticket fields when the policy needs them, the approval / MFA / Conditional Access
  notes, progress, and the full failure message.
- An activation in flight survives the panel closing (an MFA step-up opens the browser and the
  panel loses focus) and is still shown when the panel comes back.
- macOS and Windows behave the same. The CLI is unaffected.

Non-goals

- Bulk activation ("Activate N roles") stays in its window. Its per-tenant table does not fit
  under a row.
- No change to what is sent to PIM, to remembered reasons and durations, to quick activate
  (Option-click on macOS and its Windows equivalent), or to profile runs.
- No new settings.

Anti-goals

- A reason typed into the card must not be lost because the panel closed.
- The card must never open a second key window from the panel (the reason `InlineConfirm` exists).

## 3. Approaches

1. **Row expands (chosen).** The card opens under the clicked row; the list stays visible. Chosen
   by the product owner from the mockups: the user keeps their place and context.
2. **Main column takeover.** The form replaces the list, as a profile run does. Most reuse of the
   existing pattern, but hides the list for a one-role form and makes "activate, then the next
   one" a back-and-forth.
3. **Card pinned to the bottom of the panel**, like the bulk bar. Never covers rows, but the form
   is far from the row it belongs to. Dropped before the mockups.

## 4. Behaviour

### The card

- Sits directly under its row, visually joined to it (the row is tinted, the card shares its
  width, the row's trailing Activate button is replaced by a collapse chevron).
- Contents, top to bottom: Duration and "Start at" on one line; Reason (focused on open, 2 lines);
  ticket number and system when required; policy notes; Cancel and the primary button.
- The primary button reads as today: "Activate", or "Request" when the role needs approval.
  Return in Reason submits. Escape and Cancel collapse the card.
- Reason and duration start from the remembered values for that role, as today.
- "Start at" is hidden when the role is already active (an Extend), as today.
- **(call)** One card is expanded at a time. Expanding another row collapses the first; its draft
  is kept unless it was never edited.
- **(call)** A role can be on screen twice (an "Active now" row or the hero card, and its row in
  the eligible list). The card opens only under the row that was clicked, so what is expanded is
  a role key plus which row hosts it. The session itself is still one per role key.
- **(call)** On an Extend the chevron replaces only the Extend button. The countdown stays, and
  Deactivate is hidden while the card is open.
- **(call)** Expanding scrolls the list so the whole card is visible.
- **(call)** Entering select mode collapses the card. Select mode already hides the row buttons.

### Submitting

- Fields lock in place, the primary button disables, and the card shows the same progress label
  the single-role window shows today. Cancel is hidden; the row's chevron still collapses the
  card. **(call)** Where the "While activating" mockup differs (it swaps the fields for a summary
  line and draws a progress bar), this text wins: no bar for one role, no new running layout, so
  the card and the window stay one form.
- Success (activated): the card holds for the first propagation probe exactly as the window does
  today, then collapses. The row then shows its normal active state and countdown.
- Scheduled or pending approval: the card collapses at once; the row shows that status.
- Failure: the card stays open, fields unlock, the full selectable error is shown above Duration.
- **(call)** A card collapsed by the user while running keeps running; the row shows the existing
  in-flight spinner. If it then fails, nothing re-expands by itself and no other card is
  disturbed: the row shows a short red "failed" caption, and expanding it shows the kept draft
  with the full error. Any number of rows can be in that state.
- **(call)** When an activation finishes and its card is not on screen (panel closed, row hidden,
  or card collapsed), the app posts the notification it already posts for quick activations,
  success included. This is the same rule profile runs use.

### Panel closing and reopening

- Nothing about the card is view state. Closing the panel changes nothing; reopening shows the
  same card in the same condition: draft, running, or failed.
- **(call)** A draft is discarded when the user cancels it, when its role is activated another way
  (quick activate, a profile run, the window), or when the role leaves the list after a refresh.
- **(call)** If the card's row is not on screen when the panel reopens (other tab, filter, tenant
  view), nothing navigates to it.

### Entry points

| Today opens the window from | Becomes |
|---|---|
| Activate / Request on a role row | Card under that row |
| Extend on a role row | Card under that row |
| Extend on a Home "Active now" row and on the expiring-soon hero card | Card under that row / under the hero card **(call)** |
| Return in the filter field (highlighted role) | Card under the highlighted row, Reason focused |
| Quick activate that cannot proceed (no remembered reason, policy needs a ticket) | Card under that row |
| Global Extend shortcut / notification action, panel closed | Window, unchanged |
| "Activate N roles" in select mode | Window, unchanged; with N = 1 too **(call)** |

## 5. What keeps the window

The window stays for bulk activation and for entry points that fire while the panel is closed.
For a single role it shows the same form as the card, from the same session, so the two cannot
drift.

**(call)** A role's form is in one place at a time: opening the window for a role collapses its
card. Closing the window on a session that is not running discards the draft, as the window does
today; a failure in the window stays in the window and does not expand a card.

## 6. Structure

Follow the profile-run split (`ProfileRunSession` + `AppModel+ProfileRun` + `ProfileRunContent`
shared by `ProfilePanelView` and `RunProfileView`):

- **Session.** An observable `ActivationSession` per role key, held by the app model, never
  persisted. It holds what `ActivationView` keeps in `@State` today for one role: duration,
  justification, ticket fields, schedule toggle and start, running, checking, result, and the
  `canSubmit` rule. The model also holds which role key is expanded.
- **Submit.** `ActivationView.submit()` for the single-role case moves into the app model next to
  `activate(_:)`, operating on a session. The propagation hold moves with it.
- **Content.** One single-role form view, used by the card and by the window when it has exactly
  one key. The bulk table stays in the window as it is.
- **Hosting.** The card is attached to the row by the row's container, the way
  `inlineConfirmation` attaches a card below its content, so `RoleRow`, the Home active row and
  the hero card all get it without each rebuilding it. `AssignmentControls` stops calling
  `openWindow` for a single key and asks the model to expand instead.
- **Windows.** The same split: a session class beside `ProfileRunSession.cs`, submit in
  `AppModel.Activation.cs`, the card as part of the role row's item template, and
  `ActivationWindow` reusing the single-role form. The row height becomes variable; the list must
  cope with that without jumping.

## 7. Left to the builder

- Exact spacing, tint and animation (respect reduced motion, as `InlineConfirm` does).
- How the list is told to scroll the card into view on each platform.
- Whether the single-role form is extracted first as a no-behaviour-change step. Recommended.
- Names of the new types and members.

## 8. Tests and docs

- Model tests on both platforms (`AppModel…Tests`): `canSubmit`; one expanded card at a time;
  draft survives `panelClosed`; session dropped on success, on cancel, and when the role is
  activated another way; failure keeps the session and re-expands; an Extend hides scheduling.
- Existing activation and profile-run tests keep passing unchanged.
- Update the panel screenshots, the docs pages that show the activation window, the site, and
  `CHANGELOG.md`.
