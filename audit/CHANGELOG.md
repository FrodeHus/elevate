# Changelog

All notable changes to `elevate-audit` are documented here. The tool is versioned and released
separately from the Elevate app and CLI: its tags are `audit-v<x.y.z>` and its releases are
titled "Elevate Audit x.y.z". Its own numbering starts at 1.0.0; before that it shipped inside the
app releases up to Elevate 1.6.7, and its notes lived in the root [CHANGELOG.md](../CHANGELOG.md).

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Fixed

- The HTML report's footer links to <https://frodehus.github.io/elevate/audit.html>; the old
  `elevate.reothor.no` address no longer answers.

## [1.1.0] - 2026-09-19

### Added

- Three rules for eligibilities nobody uses, driven by PIM activation history: `ELIGIBLE-ORPHANED`
  (High — the eligibility is held by a disabled account, a blocked guest, or a principal that no
  longer resolves), `ELIGIBLE-NEVER-ACTIVATED` and `ELIGIBLE-DORMANT` (Medium for privileged roles,
  Low otherwise). All three cover Entra directory roles, PIM for Groups and Azure resource roles,
  and each finding carries the last activation date and the age of the eligibility. The HTML report
  gains an "Unused eligibility" area.
- `--dormant-after <days>` (default 90) sets the dormancy threshold; the activation history is read
  over twice that, so a dormant eligibility can be seen at all.
- An optional seventh Graph scope, `AuditLog.Read.All`, for the PIM entries of the directory audit
  log. If consent for it is refused the sign-in is retried without it, `activation-history` is
  listed as a skipped source, and only `ELIGIBLE-ORPHANED` runs. Azure activations come from ARM's
  own request history and need no extra scope. The report states the window it examined, because
  directory audit logs are retained for 30 days by default and the tenant may hold less than was
  asked for.

### Fixed

- winget manifest: the release-notes link points at the `audit-v` tag, not the app's `v` tag.

## [1.0.1] - 2026-09-15

### Changed

- Windows: `elevate-audit.exe` is code-signed with the project's Certum certificate (publisher
  "Open Source Developer Frode Hus"), like the app and the CLI.

## [1.0.0] - 2026-09-14

### Changed

- Released on its own: `elevate-audit` now has its own version number, tag (`audit-v<x.y.z>`),
  GitHub Release ("Elevate Audit x.y.z") and changelog, so a change to the audit tool no longer
  rebuilds and re-signs the apps and the CLI, and an app release no longer republishes the audit
  tool. The download URLs move to the `audit-v` release; the Homebrew formula and the winget
  manifest follow.
- `elevate-audit update` looks for `audit-v` releases only, so the app releases that used to carry
  an audit archive are never offered as an upgrade.

## Shipped with Elevate [1.6.7] - 2026-09-14

The last audit build inside an app release, before the tool's own numbering began at 1.0.0.

### Changed

- The HTML report opens with an executive summary — a one-sentence verdict and one tile per area
  (Entra roles, PIM for Groups, Azure RBAC, Guests, Workload identities, Hygiene, Coverage) that
  links to its section — instead of four severity counts. Sections are collapsible, group
  findings roll up into one card per group with a membership outline, a nesting diagram and the
  people reached, and a small inline script adds search, severity filters, expand/collapse and
  50-row caps. The page is complete with JavaScript off and still loads nothing from the network.
- Every "Start here" item now carries a pill naming its area, so "User Access Administrator on
  Production" reads as Azure RBAC rather than an Entra role, and the pill links to that section.

[Unreleased]: https://github.com/FrodeHus/elevate/compare/audit-v1.1.0...HEAD
[1.1.0]: https://github.com/FrodeHus/elevate/compare/audit-v1.0.1...audit-v1.1.0
[1.0.1]: https://github.com/FrodeHus/elevate/compare/audit-v1.0.0...audit-v1.0.1
[1.0.0]: https://github.com/FrodeHus/elevate/compare/v1.6.7...audit-v1.0.0
[1.6.7]: https://github.com/FrodeHus/elevate/releases/tag/v1.6.7
