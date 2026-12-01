# Inline single-role activation (macOS) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Activating or extending one role from the panel expands a card under the clicked row instead of opening the activation window.

**Architecture:** Mirror the profile-run split. A model-held `ActivationSession` per role key carries the form state that `ActivationView` keeps in `@State` today; `AppModel+ActivationSession.swift` owns expand, collapse, cancel and submit; one `ActivationForm` view is shown by both the card and the single-role window. The bulk table stays in `ActivationView`.

**Tech Stack:** Swift 6, SwiftUI, Observation, Swift Testing. App target built with `xcodegen` + `xcodebuild`.

**Spec:** `docs/superpowers/specs/2026-12-01-elevate-inline-activation-design.md`. Windows has its own plan: `2026-12-01-inline-activation-windows.md`.

## Global Constraints

- All paths below are relative to `macos/`.
- Nothing about the card is view state: every field lives on the session, so closing the panel loses nothing.
- The card never opens a window, sheet or `confirmationDialog` from the panel.
- No change to what is sent to PIM, to `state.remember`, to `quickActivate`, or to profile runs.
- Bulk activation and the global Extend shortcut (`pendingExtend`) keep the window.
- One card expanded at a time; a role's form is in one place at a time (card or window).
- Button titles and notes are today's: `PolicyNotes.actionTitle(for:)`, "Requires approval before it becomes active", "Requires MFA; you may be asked to sign in again", "Conditional Access applies (context N); a step-up sign-in may follow". New copy: row caption `failed`.
- Respect `accessibilityReduceMotion` for the expand transition, as `InlineConfirm.swift` does.
- Build and test (the committed `build/` folder is stale; use a fresh one):

```bash
cd macos && xcodegen generate
xcodebuild -project Elevate.xcodeproj -scheme ElevateApp -configuration Debug -derivedDataPath build-inline-activation CODE_SIGNING_ALLOWED=NO test -only-testing:ElevateAppTests/AppModelActivationSessionTests
```

  Drop `-only-testing` for the full suite. Never commit `Elevate.xcodeproj` or `build-inline-activation/`.

## Review Focus

1. The role disappears on a refresh while its card is open or running: the card goes, nothing crashes, a running activation still reports by notification. (Task 2)
2. A manual Azure role is rekeyed by activation (outcome key differs from request key): the session is found by the request key and the card collapses. (Task 2)
3. Return in Reason and the primary button both fire: exactly one request is made. (Task 2)
4. A scheduled start slips into the past while the panel is closed: the card is not submittable until the time is moved. (Task 1)
5. `activate` returns no outcomes because the configuration changed mid-run: the session is not left running; the card stays open and usable. (Task 2)

---

### Task 1: Session and card lifecycle in the model

**Files:**
- Create: `Sources/ElevateApp/App/ActivationSession.swift`
- Create: `Sources/ElevateApp/App/AppModel+ActivationSession.swift`
- Modify: `Sources/ElevateApp/App/AppModel.swift` (stored properties beside `runSessions`, line 93; `selectMode` didSet, line 66)
- Modify: `Sources/ElevateApp/App/AppModel+Selection.swift` (`handleEscape`, line 92)
- Test: `Tests/ElevateAppTests/AppModelActivationSessionTests.swift`

**Interfaces:**
- Produces:

```swift
enum ActivationCardPlace: Hashable { case roleList, activeNow, hero }
struct ActivationCardHost: Hashable { let key: RoleKey; let place: ActivationCardPlace }

@MainActor @Observable final class ActivationSession {
    let roleKey: RoleKey
    var role: EligibleRole
    var duration: Duration
    var justification: String
    var ticketNumber = ""
    var ticketSystem = ""
    var scheduleStart = false
    var startAt = Date.now.addingTimeInterval(3600)
    var running = false
    var checking = false          // holding for the first propagation probe
    var result: ActivationOutcome.Result?
    init(role: EligibleRole, duration: Duration, justification: String)
    var needsTicket: Bool { get }
    var justificationRequired: Bool { get }
    var failed: Bool { get }      // result is .failed
    func canSubmit(isExtend: Bool, now: Date = .now) -> Bool
}

// AppModel stored properties
var activationSessions: [RoleKey: ActivationSession] = [:]
var expandedActivation: ActivationCardHost?
var activationWindowsOpen: Set<RoleKey> = []

// AppModel+ActivationSession.swift
func activationSession(for key: RoleKey) -> ActivationSession?   // existing, else new from role + memory; nil when the role is unknown
func expandActivation(_ key: RoleKey, in place: ActivationCardPlace)
func collapseActivation()                                        // keeps the session
func cancelActivation(_ key: RoleKey)                            // collapses; drops the session unless running
func isExtend(_ key: RoleKey) -> Bool                            // assignment(for:)?.status == .active
```

- [ ] **Step 1: Write the failing tests** in `AppModelActivationSessionTests.swift`. Build the model as `AppModelProfileRunTests.loadedModel()` does (`makeModel`, `Sample.identity()`, `Sample.tenant()`, `model.roles[Sample.tenantKey] = [Sample.role(Sample.entraKey, name: "Global Reader")]`); add a second role under another key from `Sample` for the two-row tests. End each test with `cleanup(model)`.

```swift
@Test func aSessionStartsFromTheRememberedReasonAndDuration()   // state.remember(...) first; session.justification and .duration match; duration is capped at policy.maximumDuration
@Test func theSameSessionIsReturnedUntilItIsCancelled()         // activationSession(for:) === twice; after cancelActivation a new instance
@Test func anUnknownRoleHasNoSessionAndDoesNotExpand()          // activationSession(for: unknownKey) == nil; expandActivation leaves expandedActivation nil
@Test func expandingAnotherRowCollapsesTheFirstAndKeepsItsDraft()
    // expand A, set A.justification = "typed"; expand B
    // #expect(model.expandedActivation == ActivationCardHost(key: B, place: .roleList))
    // #expect(model.activationSessions[A]?.justification == "typed")
@Test func theCardOpensOnlyUnderTheClickedRow()                 // expand(key, in: .activeNow) → host.place == .activeNow, one session for the key
@Test func closingThePanelKeepsTheDraftAndTheExpansion()        // model.panelClosed(); both unchanged
@Test func cancelDropsADraftButNotARunningSession()             // session.running = true; cancelActivation → collapsed, session still there
@Test func escapeCancelsTheCardBeforeAnythingElse()             // searchQuery = "x"; expand; handleEscape() == true; expandedActivation == nil; searchQuery still "x"
@Test func enteringSelectModeCollapsesTheCard()                 // session kept
@Test func openingTheWindowForARoleCollapsesItsCard()           // activationWindowsOpen.insert via activationWindowOpened(key) (Task 3 adds it; here assert expandActivation is a no-op while the key is in activationWindowsOpen)
@Test func canSubmitFollowsThePolicyAndTheClock()
    // requiresJustification + empty reason → false; requiresTicket + empty number → false
    // scheduleStart = true, startAt = now - 1 → false; same with isExtend: true → true (scheduling is ignored on an Extend)
    // running → false
```

- [ ] **Step 2: Run the tests, expect a compile failure** (`ActivationSession` undefined). Command in Global Constraints.

- [ ] **Step 3: Implement `ActivationSession`.** `canSubmit` is `ActivationView.canSubmit` (lines 40–46) for one item, with `isScheduling = scheduleStart && !isExtend`.

- [ ] **Step 4: Implement the model members.** `activationSession(for:)` seeds exactly as `ActivationView.load()` does (lines 210–216) and calls `clearProgress([key])` on creation only. `expandActivation` returns early in select mode, while the key is in `activationWindowsOpen`, or when there is no session. `selectMode`'s `didSet` calls `collapseActivation()` when turning on. `handleEscape` gets a first branch: `if let host = expandedActivation { cancelActivation(host.key); return true }`. An unedited draft is kept like an edited one: it is indistinguishable from a fresh session.

- [ ] **Step 5: Run the tests, expect PASS.**

- [ ] **Step 6: Commit**

```bash
git add macos/Sources/ElevateApp/App/ActivationSession.swift macos/Sources/ElevateApp/App/AppModel+ActivationSession.swift macos/Sources/ElevateApp/App/AppModel.swift macos/Sources/ElevateApp/App/AppModel+Selection.swift macos/Tests/ElevateAppTests/AppModelActivationSessionTests.swift
git commit -m "Activation session: form state and card expansion live in the model"
```

### Task 2: Submitting from a session

**Files:**
- Modify: `Sources/ElevateApp/App/AppModel+ActivationSession.swift`
- Modify: `Sources/ElevateApp/App/AppModel+Activation.swift` (`activate`, outcome loop at line 96)
- Modify: `Sources/ElevateApp/App/AppModel.swift` (one stored property)
- Modify: the place a tenant's refreshed roles are stored, where `replanUnloadedRows(_:)` is called
- Test: `Tests/ElevateAppTests/AppModelActivationSessionTests.swift`

**Interfaces:**
- Consumes: Task 1's session and model members; `activate(_:)`, `settledInEffect(_:within:)`, `notifyOutcome(title:outcomes:attempted:)`.
- Produces:

```swift
var activationInEffectHold: TimeInterval = 6     // AppModel; was ActivationView.inEffectHold. Tests set 0.
func submitActivation(_ key: RoleKey, reduceMotion: Bool = false) async
func activationIsOnScreen(_ key: RoleKey) -> Bool   // window open for key, or panelIsOpen && expandedActivation?.key == key
func pruneActivationSessions()                      // drops sessions (and the expansion) whose role is gone and that are not running
```

- [ ] **Step 1: Write the failing tests.** For a successful activation stub the HTTP client the way the passing-run tests in `AppModelProfileRunTests.swift` do; a model built with defaults fails every request, which serves the failure tests. Use a recording `ExpiryNotifying` (see how `AppModelProfileRunTests` passes `notifier:`).

```swift
@Test func aSuccessfulActivationDropsTheSessionAndCollapsesTheCard()   // activationInEffectHold = 0; after submit: activationSessions[key] == nil, expandedActivation == nil, model.assignment(for: key) != nil
@Test func aFailureKeepsTheCardOpenWithTheDraftAndTheError()           // session.failed, !session.running, justification unchanged, expandedActivation?.key == key
@Test func aCollapsedActivationThatFailsDoesNotReExpandOrDisturbAnotherCard()
    // expand A, start submit, expand B before it finishes (or collapse A first) → after: expandedActivation.key == B, sessions[A]?.failed == true
@Test func finishingOffScreenNotifies_successIncluded()                // panelIsOpen = false → recorder got one notification titled role.displayName
@Test func finishingOnScreenDoesNotNotify()                            // panelIsOpen = true, card expanded → none
@Test func submitIsIgnoredWhenNotSubmittableAndWhenAlreadyRunning()    // two concurrent submitActivation calls → the stub saw one activation request
@Test func aRoleActivatedAnotherWayDropsItsDraft()                     // draft for key, then await model.quickActivate(key) (or activate([request])) succeeds → session gone, card collapsed
@Test func aRoleThatLeftTheListLosesItsCardButARunningOneSurvives()    // roles[tenant] = []; pruneActivationSessions() → idle session gone; one with running = true stays
@Test func anAbandonedRunLeavesTheCardUsable()                         // activate returns [] (bump configGeneration during the run, as existing tests do) → !running, result == nil, card still expanded
@Test func aManualRoleRekeyedByActivationCollapsesItsCard()            // outcome's assignment key != request key → session for the request key gone, expandedActivation nil
```

- [ ] **Step 2: Run, expect FAIL** (`submitActivation` undefined).

- [ ] **Step 3: Implement `submitActivation`.** It is `ActivationView.submit()` (lines 223–258) for one request, reading and writing the session: guard `canSubmit`; `running = true`; build the one `ActivationRequest` (same ticket rule, same two-minute headroom on `startAt`, scheduling off on an Extend); `await activate`; `result` = the outcome for the request key, else `progress[key]`. On `.activated`: the morph sleep (`reduceMotion ? 0.4 : ActivationIconPlayback.morphDuration + 0.15`), `checking = true`, `settledInEffect([assignmentKey], within: activationInEffectHold)`, `checking = false`, 0.5 s more when in effect. Then `running = false`. Capture `onScreen = activationIsOnScreen(key)` before removing anything; on `.activated`, `.scheduled` or `.pendingApproval` remove the session and clear `expandedActivation` if it names this key; on failure or no outcome leave both. Last: `if !onScreen { await notifyOutcome(title: role.displayName, outcomes: outcomes, attempted: 1) }`.

- [ ] **Step 4: Drop drafts activated another way.** In `activate`'s outcome loop, in the success case, after `state.remember`: if `activationSessions[request.roleKey]?.running != true`, remove that session and clear `expandedActivation` when it names `request.roleKey`. `submitActivation`'s own session is `running` there, so it is untouched.

- [ ] **Step 5: Call `pruneActivationSessions()`** right after the refreshed roles of a tenant are stored (next to the existing `replanUnloadedRows(_:)` call).

- [ ] **Step 6: Run the tests, expect PASS. Run the full `ElevateAppTests` suite, expect PASS.**

- [ ] **Step 7: Commit**

```bash
git add macos/Sources/ElevateApp/App macos/Tests/ElevateAppTests/AppModelActivationSessionTests.swift
git commit -m "Activation session: submit, off-screen notification, drafts dropped when the role is activated elsewhere"
```

### Task 3: One single-role form; the window uses it

**Files:**
- Create: `Sources/ElevateApp/Views/ActivationForm.swift`
- Modify: `Sources/ElevateApp/Views/ActivationView.swift`
- Modify: `Sources/ElevateApp/App/AppModel+ActivationSession.swift`
- Test: `Tests/ElevateAppTests/AppModelActivationSessionTests.swift`

**Interfaces:**
- Consumes: Tasks 1–2.
- Produces:

```swift
/// The single-role form over the model's session. `onDone` runs after a successful submit (the window dismisses); the card passes nil.
struct ActivationForm: View { init(key: RoleKey, compact: Bool, onDone: (() -> Void)?) }

func activationWindowOpened(_ key: RoleKey)   // inserts into activationWindowsOpen; collapses the card if it is this key's
func activationWindowClosed(_ key: RoleKey)   // removes; drops the session unless running
```

- [ ] **Step 1: Write the failing tests**

```swift
@Test func openingTheWindowCollapsesTheCardAndKeepsTheSession()
@Test func closingTheWindowDropsADraftButNotARunningSession()
@Test func aFailureInTheWindowDoesNotExpandACard()   // window open, submit fails → expandedActivation == nil, session.failed
```

- [ ] **Step 2: Run, expect FAIL.**

- [ ] **Step 3: Implement the two model methods.**

- [ ] **Step 4: Build `ActivationForm`** from `ActivationView`'s single-role pieces, bound to `model.activationSession(for: key)`: the failure label and notes of `singleDuration` (lines 117–140), `DurationPicker`, `startAtRow` (hidden when `model.isExtend(key)`), Reason (`@FocusState`, focused on appear, `.onSubmit` submits), ticket fields, `ActivationProgressLabel(result:running:propagation:checking:)`, then Cancel and the primary button (`PolicyNotes.actionTitle(for: role.policy)`, disabled by `!session.canSubmit(isExtend:) || !model.isOnline`). Every input is `.disabled(session.running)`. Cancel is hidden while running; it calls `model.cancelActivation(key)` then `onDone?()`. Submit calls `await model.submitActivation(key, reduceMotion:)`, then `onDone?()` if the session is gone. `compact` only tightens padding and uses `DurationPicker(compact: true)`. Render nothing when there is no session.

- [ ] **Step 5: Use it in `ActivationView`.** When `keys.count == 1`: body is `ActivationForm(key: keys[0], compact: false, onDone: { dismiss() })` with the same `.padding(16).frame(width: 380)` and title, `.onAppear { model.activationWindowOpened(key) }`, `.onDisappear { model.activationWindowClosed(key) }`. Delete `singleDuration` and the non-bulk branches; the bulk path is unchanged.

- [ ] **Step 6: Run the full suite, expect PASS. Build the app** (`xcodebuild … build` with the same derived-data path), expect `** BUILD SUCCEEDED **`.

- [ ] **Step 7: Commit**

```bash
git add macos/Sources/ElevateApp macos/Tests/ElevateAppTests/AppModelActivationSessionTests.swift
git commit -m "Activation window: the single-role form is shared and session-backed"
```

### Task 4: The card under the row, and every entry point

**Files:**
- Create: `Sources/ElevateApp/Views/ActivationCard.swift`
- Modify: `Sources/ElevateApp/Views/AssignmentControls.swift` (lines 41–116)
- Modify: `Sources/ElevateApp/Views/RoleRow.swift`, `Sources/ElevateApp/Views/ActiveSection.swift` (`ActiveRow` line 61, `ActiveHeroCard` line 93)
- Modify: `Sources/ElevateApp/Views/PanelView.swift` (filter field `.onSubmit`, line ~134)
- Modify: `Sources/ElevateApp/Views/RoleListView.swift`, `Sources/ElevateApp/Views/HomeView.swift` (scroll the card into view)

**Interfaces:**
- Consumes: `ActivationForm`, `expandActivation`, `collapseActivation`, `expandedActivation`, `activationSessions`.
- Produces: `extension View { func activationCard(for key: RoleKey, place: ActivationCardPlace) -> some View }`; `AssignmentControls` gains `var place: ActivationCardPlace = .roleList`.

- [ ] **Step 1: `activationCard(for:place:)`.** Same shape as `inlineConfirmation` in `InlineConfirm.swift`: `VStack(spacing: 0) { content; if model.expandedActivation == ActivationCardHost(key: key, place: place) { ActivationForm(key: key, compact: true, onDone: nil) … } }`. The card is inset to the row's `PanelMetrics.roleInset`, has a rounded border and a white/control background, carries `.id(ActivationCardHost(key: key, place: place))`, and uses the same transition and reduced-motion rule as `InlineConfirmationModifier`. The row is tinted while expanded.

- [ ] **Step 2: Attach it.** `RoleRow.body` → `.activationCard(for: role.key, place: .roleList)`; `ActiveRow` → `.activeNow`; `ActiveHeroCard` → `.hero`. Pass the same `place` to each one's `AssignmentControls`.

- [ ] **Step 3: `AssignmentControls`.** Replace every `open(.activate([key]))` with `model.expandActivation(key, in: place)` (the three Option-click fallbacks and the three plain clicks), and delete `open(_:)` and `openWindow` if nothing else uses them. While `model.expandedActivation == ActivationCardHost(key: key, place: place)`: show a chevron-up button (`accessibilityLabel("Collapse")`, calls `model.collapseActivation()`) in place of Activate/Request or Extend, and hide Deactivate. In the `case nil` branch, when `model.activationSessions[key]?.failed == true` and the card is not expanded here, show `Text("failed").font(.caption).foregroundStyle(.red)` before the Activate button.

- [ ] **Step 4: Return in the filter field** (`PanelView.swift`): both `open(.activate([key]))` calls in `.onSubmit` become `model.expandActivation(key, in: .roleList)`. The select-mode "Activate N" button (line ~252) and `ElevateApp.swift`'s `pendingExtend` keep `PanelRoute.activate`.

- [ ] **Step 5: Scroll.** In `RoleListView` (it has a `ScrollViewReader`) and `HomeView`: `.onChange(of: model.expandedActivation) { _, host in if let host { withAnimation { proxy.scrollTo(host, anchor: .bottom) } } }`. Add a `ScrollViewReader` to `HomeView` if it has none.

- [ ] **Step 6: Full suite PASS; build SUCCEEDED.**

- [ ] **Step 7: See it.** Render the role list with a card expanded, and with a running and a failed session, from a temporary Swift Testing test in `Tests/ElevateAppTests/` that hosts `PanelView` in an `NSHostingView` over a fixture model with fictional data and writes PNGs (run it with `-only-testing`, then delete it and regenerate the project). Compare with the mockup artboards "A · Row expands" and the spec's running-state text. Check by eye: one card at a time; Home's active row and hero card each expand under themselves; the Activate button is replaced by the chevron; an Extend hides "Start at" and Deactivate.

- [ ] **Step 8: Commit**

```bash
git add macos/Sources/ElevateApp/Views
git commit -m "Activating one role expands a card under its row"
```

### Task 5: Docs, pictures, changelog

**Files:**
- Modify: `CHANGELOG.md` (repo root), the guide pages under `docs/` that show or describe the activation window for one role, `docs/images/**` and `site/assets/**` panel pictures that change.

- [ ] **Step 1:** `grep -rn "activation window\|Activate role\|opens a window" docs site README.md` and update each passage that describes single-role activation; bulk and shortcut passages stay.
- [ ] **Step 2:** Re-render the affected pictures with `ZZDocShots.swift` (fictional data only: alex.rivera@contoso.com, Contoso, Fabrikam) and replace them in `docs/images/` and `site/assets/`.
- [ ] **Step 3:** Add a CHANGELOG entry under the unreleased heading: "Activating or extending a single role now happens in the panel, in a card under the role. Bulk activation and the Extend shortcut still open a window."
- [ ] **Step 4: Commit**

```bash
git add CHANGELOG.md docs site
git commit -m "Docs: single-role activation happens in the panel"
```

## Known shortcut

`activationIsOnScreen` treats an expanded card as on screen even when its row is filtered or tabbed away, so that case finishes without a notification. The spec asks for one. Upgrade by having the card report its visibility to the model if this turns out to matter.
