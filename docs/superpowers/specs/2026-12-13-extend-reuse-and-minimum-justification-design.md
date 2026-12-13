# One-click Extend and a managed minimum justification length

Approved 2026-12-13. Two small changes, shipped together on macOS, Windows and the CLI.

## 1. Extend: re-use or change

**Why:** extending near expiry should be one click; today the button opens the full form and the
one-click path is hidden behind Option-click (macOS) / Ctrl-click (Windows).

- **Extend** (row, expiring-soon card, and the expiry notification's Extend button) re-activates
  with the remembered duration and reason, through the existing `QuickActivate` decision.
- **Change…** beside it opens the existing form, prefilled.
- The expiring-soon card shows what will be re-used (duration and reason).
- When `QuickActivate` says the form is needed (no remembered reason, reason shorter than the
  managed minimum, ticket required), Extend opens the form instead, as the modifier-click did.
- Clicking the notification body still opens the form.
- CLI: `elevate extend` already re-uses the remembered values; `--duration` / `--reason` override.

**Approaches considered:** a "re-use or new?" prompt on every Extend (adds a click to the fast
path); a user setting for the default (an option nobody asked for); promote the existing quick
path to the default button and add Change… (chosen: smallest change, fastest path).

## 2. `MinimumJustificationLength` managed key

**Why:** a company pushing Elevate wants reasons that say something, e.g. at least 80 characters.

- Integer, 1–500. Out of range or not a number: ignored with a warning, like other keys.
- Counted on the trimmed text. Applies wherever a role activation reason is entered: single
  activation, extend, bulk activation, profile runs, quick activate, and the CLI's `activate`,
  `extend` and `profile run`.
- Applies even when the role's own policy does not require a justification (my call, confirmed
  by default in the approval).
- A floor only; unset means no change in behaviour.
- Forms show "21 / 80" while short and keep the submit button disabled. The CLI fails with a
  usage error naming the minimum (or re-prompts when interactive).
- Not applied to approval decisions or access-package requests (non-goal).

Templates and docs gain the key: mobileconfig, Intune plist, Jamf manifest, ADMX/ADML, `.reg`,
`managed.json`, `docs/enterprise/keys.md`, `scripts/validate-enterprise-kit.py`.
