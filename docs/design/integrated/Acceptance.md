# Elevate 10 · Integrated acceptance

Packages 01–09 merged to main as PRs #251–#263. This pass audited main at d6dc71c against the
package 10 findings, cross-package rules and acceptance matrix, and fixed the remaining gaps on
branch `elevate-integrated`.

Status values: **Automated pass** means a fake-provider test covers the check, and it passes on
this branch. **Untested** means the check needs a person on the host: runtime layout, a screen
reader, a real notification launch. No live activation, deactivation or tenant change was made.

Hosts:
- macOS 26 (Darwin 25.6): `swift test` 516 passed; ElevateApp tests 411 passed, with
  `AppModelManagedTenantTests/accountWithDisallowedMethodStaysButCannotRetry` skipped because
  it waits on a login-keychain prompt for the unsigned test host.
- Windows: Elevate.App.Tests 428 passed, Elevate.Core.Tests 651 passed, Elevate.Cli.Tests 255
  passed. These were run on macOS through `EnableWindowsTargeting`. Elevate.App was compiled
  on the Windows 11 VM; its test suites were not run on Windows.

| ID | macOS | Windows | Evidence and notes |
| --- | --- | --- | --- |
| P01 | Automated pass | Partial: refusals tested | Exact-instance store and deactivate. No Windows test ends the direct instance and checks the group one survives. |
| P02 | Automated pass | Automated pass | 3 selected, 2 hidden, 2 ready; clearing the query restores the list. |
| P03 | Automated pass | Automated pass | A refused managed name keeps the draft; three roles saved once. |
| P04 | Automated pass | Partial | Windows tests that the subscription filter clears, but not that All and Azure show the same IDs. Header readability is untested. |
| P05 | Automated pass | Automated pass | Fixed here: Quick access shows a role once. |
| A01 | Automated pass | Automated pass | Ordinary activation never deactivates. A changed set asks for a new review. |
| A02 | Automated pass | Automated pass (model); window focus untested | Fixed here: alerts carry the assignment identity. On Windows, the window starts on Cancel and Return no longer sends. |
| A03 | Automated pass | Automated pass | Fixed here: "Access ended" survives a not-eligible refusal. |
| A04 | Partial | Automated pass | Fixed on Windows: the profile run's start handles daylight saving. The macOS picker resolves a repeated local time silently. Sleep and resume are untested. |
| C01 | Automated pass | Automated pass | Add account does not depend on a consent URL. |
| C02 | Automated pass | Automated pass | Only inheriting accounts are listed. Open note: a default change discards a pinned or CLI account's in-flight result. |
| C03 | Automated pass | Automated pass | Exact tenant IDs; only failures are retried. |
| C04 | Automated pass | Automated pass | Fixed here: All tenants no longer reads a partial failure as "no roles". |
| S01 | Automated pass | Automated pass | Fixed on macOS: a sent request closes only its own form. The approval count is not asserted. |
| S02 | Automated pass | Automated pass | Fixed here: view-only roles are kept out of the picker, the star and saving. |
| S03 | Automated pass | Automated pass | Fixed on Windows: a retry requests a role whose last attempt failed. |
| S04 | Automated pass | Automated pass | |
| S05 | Automated pass | Automated pass | Fixed here: ambiguous instances are blocked, not reported as inactive. |
| R01 | Automated pass | Automated pass | |
| R02 | Automated pass | Core-level only | The tenant-scoped request key is tested in Core on Windows, not at model level. |
| R03 | Automated pass | Partial | Windows covers only a schedule that has already started. |
| N01 | Automated pass (choice) | Automated pass (choice) | Fixed here: one global banner by priority. The banner as drawn is untested. |
| N02 | Automated pass | Automated pass | Fixed here: the exact instance, and a click before the first read. |
| N03 | Partial | Automated pass | No macOS test covers the privacy toggle rescheduling alerts. |
| N04 | Untested | Untested | Notification permission denial is not simulated on either host. |
| X01 | Partial | Untested | Window limits are tested on macOS. Resizing and large text need a person. |
| X02 | Untested | Untested | Fixed on macOS: role context menus removed. Scrolling behaviour needs a person. |
| X03 | Untested | Untested | Fixed here: the star label names its full target. On Windows, Narrator announces the decision outcome. VoiceOver, Narrator and high contrast need a person. |
