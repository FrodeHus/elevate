# Inline single-role activation (Windows) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Activating or extending one role from the flyout expands a card under the clicked row instead of opening `ActivationWindow`.

**Architecture:** Mirror the profile-run split. A model-held `ActivationSession` per role key (beside `ProfileRunSession.cs`) carries the single-role form state that `ActivationWindow` reads from its controls today; `AppModel.ActivationSession.cs` owns expand, collapse, cancel and submit; one `ActivationForm` user control is hosted by the row templates and by `ActivationWindow` when it has one key, the way `RunProfileContent` is hosted by the panel and `RunProfileWindow`.

**Tech Stack:** C#, WinUI 3, CommunityToolkit.Mvvm (`ObservableObject` with manual `SetProperty`, no `[ObservableProperty]`), xUnit + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-12-01-elevate-inline-activation-design.md`. The macOS plan, `2026-12-01-inline-activation-macos.md`, is the reference for behaviour and test names; do macOS first.

## Global Constraints

- All paths below are relative to `windows/`.
- Same rules as the macOS plan's Global Constraints: no view-held form state, no window opened from the flyout for one role, PIM requests / `State.Remember` / `QuickActivateAsync` / profile runs unchanged, one card expanded at a time, a role's form in one place at a time, today's button titles and notices, new row caption `failed`.
- Bulk (`OnBulkActivate`, PanelView.xaml.cs:858) and the toast's Extend (`PendingExtend`, App.xaml.cs:84) keep `App.OpenActivation`.
- Warnings are errors.
- Model and tests build on the Mac (run from a directory outside the repo; only SDK 11 is installed and `global.json` pins 10):

```bash
cd /tmp && DOTNET_ROLL_FORWARD=Major dotnet test /Users/frode.hus/src/github.com/frodehus/pimtray/windows/tests/Elevate.App.Tests -p:EnableWindowsTargeting=true --filter FullyQualifiedName~AppModelActivationSessionTests
```

- `Elevate.App` (WinUI) builds and runs only on the Parallels VM: use the project's `windows-vm` skill for Tasks 3–5. Full suite there: `dotnet test Elevate.sln`.

## Review Focus

Same five as the macOS plan, each pinned by the ported test of the same name: role gone on refresh; manual role rekeyed; double submit; start time slipped into the past; abandoned run. One more that is Windows-only:

6. The list virtualizes and recycles containers: a recycled container must never show another role's card, and expanding a row must not make the list jump. (Task 4, checked by eye on the VM.)

---

### Task 1: Session and card lifecycle in the model

**Files:**
- Create: `src/Elevate.App.Model/ViewModels/ActivationSession.cs`
- Create: `src/Elevate.App.Model/ViewModels/AppModel.ActivationSession.cs`
- Modify: `src/Elevate.App.Model/ViewModels/AppModel.Selection.cs` (the Escape handler and the select-mode setter)
- Test: `tests/Elevate.App.Tests/AppModelActivationSessionTests.cs`

**Interfaces:**
- Produces:

```csharp
public enum ActivationCardPlace { RoleList, ActiveNow, Hero }
public readonly record struct ActivationCardHost(RoleKey Key, ActivationCardPlace Place);

public sealed class ActivationSession : ObservableObject
{
    public ActivationSession(EligibleRole role, TimeSpan duration, string justification);
    public RoleKey RoleKey { get; }
    public EligibleRole Role { get; internal set; }
    public TimeSpan Duration { get; set; }
    public string Justification { get; set; }
    public string TicketNumber { get; set; }
    public string TicketSystem { get; set; }
    public bool ScheduleStart { get; set; }
    public DateTimeOffset StartAt { get; set; }        // now + 1 h
    public bool Running { get; internal set; }
    public bool Checking { get; internal set; }
    public ActivationResult? Result { get; internal set; }
    public bool Failed { get; }
    public bool NeedsTicket { get; }
    public bool JustificationRequired { get; }
    public bool CanSubmit(bool isExtend, DateTimeOffset now);
}

// partial AppModel
public IReadOnlyDictionary<RoleKey, ActivationSession> ActivationSessions { get; }
public ActivationCardHost? ExpandedActivation { get; private set; }
public ISet<RoleKey> ActivationWindowsOpen { get; }
public ActivationSession? ActivationSessionFor(RoleKey key);
public void ExpandActivation(RoleKey key, ActivationCardPlace place);
public void CollapseActivation();
public void CancelActivation(RoleKey key);
public bool IsExtend(RoleKey key);
```

  Every mutation raises the model's existing `Changed` notification, as `RunSession` changes do.

- [ ] **Step 1: Write the failing tests.** Port the eleven tests of macOS plan Task 1, Step 1, by name in PascalCase (`ASessionStartsFromTheRememberedReasonAndDuration` … `CanSubmitFollowsThePolicyAndTheClock`), with the same assertions in FluentAssertions. Build the model like `AppModelProfileRunTests.ModelAsync()` (`TestModel.BootstrappedAsync(state, http:, online: true)`).
- [ ] **Step 2: Run, expect a compile failure.**
- [ ] **Step 3: Implement.** Seed the session as `ActivationWindow.Load` does (remembered duration capped at the policy maximum, remembered justification); `CanSubmit` follows `ProfileRunSession.CanSubmit` with scheduling ignored when `isExtend`. `ExpandActivation` is a no-op in select mode, while the key is in `ActivationWindowsOpen`, or for an unknown role. Escape cancels the expanded card before anything else; turning select mode on collapses it.
- [ ] **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** — `git commit -m "Windows: activation session and card expansion live in the model"`

### Task 2: Submitting from a session

**Files:**
- Modify: `src/Elevate.App.Model/ViewModels/AppModel.ActivationSession.cs`
- Modify: `src/Elevate.App.Model/ViewModels/AppModel.Activation.cs` (`ActivateCoreAsync`, after `State.Remember` at line 191)
- Modify: where a tenant's refreshed roles are stored (`AppModel.Refresh.cs`)
- Test: `tests/Elevate.App.Tests/AppModelActivationSessionTests.cs`

**Interfaces:**
- Consumes: `ActivateAsync` (:75), `SettledInEffectAsync` (AppModel.Propagation.cs:161), `NotifyOutcomeAsync` (:388), `PanelIsOpen`.
- Produces:

```csharp
public TimeSpan ActivationInEffectHold { get; set; } = TimeSpan.FromSeconds(6);   // was ActivationWindow.InEffectHold
public Task SubmitActivationAsync(RoleKey key);
public bool ActivationIsOnScreen(RoleKey key);     // ActivationWindowsOpen.Contains(key) || (PanelIsOpen && ExpandedActivation?.Key == key)
public void PruneActivationSessions();
```

- [ ] **Step 1: Write the failing tests.** Port the ten tests of macOS plan Task 2, Step 1. `ModelAsync(activationThrows:)` shows how to make an activation fail; its default stub makes one succeed.
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement `SubmitActivationAsync`** from `ActivationWindow.OnSubmit` (lines 355–417) for one request, reading and writing the session; same order as macOS plan Task 2, Step 3: guard, `Running`, one `ActivationRequest`, `ActivateAsync`, the dwell and `SettledInEffectAsync(…, ActivationInEffectHold)` on Activated, `Running = false`, drop the session and the expansion on Activated / Scheduled / PendingApproval, keep both otherwise, notify when it was not on screen.
- [ ] **Step 4:** In `ActivateCoreAsync`'s success path, drop a non-running session for the request's key and collapse its card. Call `PruneActivationSessions()` after a tenant's roles are refreshed.
- [ ] **Step 5: Run these tests and the whole `Elevate.App.Tests` project, expect PASS.**
- [ ] **Step 6: Commit** — `git commit -m "Windows: submit an activation session; notify off screen; drop drafts activated elsewhere"`

### Task 3: One single-role form; the window uses it

**Files:**
- Create: `src/Elevate.App/Views/ActivationForm.xaml`, `ActivationForm.xaml.cs`
- Modify: `src/Elevate.App/Views/ActivationWindow.xaml` (SinglePane :27 and the shared fields :70–104), `ActivationWindow.xaml.cs`
- Modify: `src/Elevate.App.Model/ViewModels/AppModel.ActivationSession.cs`
- Test: `tests/Elevate.App.Tests/AppModelActivationSessionTests.cs`

**Interfaces:**
- Produces:

```csharp
public sealed partial class ActivationForm : UserControl
{
    public void Bind(AppModel model, RoleKey key, bool compact);
    public void Unbind();
    public event EventHandler? Done;      // raised after a successful submit and after Cancel
}
public void ActivationWindowOpened(RoleKey key);   // AppModel: adds to ActivationWindowsOpen, collapses this key's card
public void ActivationWindowClosed(RoleKey key);   // removes; drops the session unless Running
```

- [ ] **Step 1:** Port the three tests of macOS plan Task 3, Step 1; run, expect FAIL; implement the two model methods; expect PASS.
- [ ] **Step 2: Build `ActivationForm`** from the window's single-role controls: SingleError, SingleDuration, ApprovalNotice, MfaNotice, ConditionalAccessNotice, ScheduleToggle + StartDate + StartTime (collapsed when `model.IsExtend(key)`), Reason, TicketRow, the running indicator, Cancel and Submit. Two-way with the session's properties; refresh on the session's `PropertyChanged` and the model's `Changed`, unsubscribed in `Unbind`. Inputs disabled while `Running`; Cancel collapsed while `Running`. Enter in Reason submits. Follow `RunProfileContent.xaml.cs` for the Bind / Unbind / compact pattern.
- [ ] **Step 3: `ActivationWindow`:** when `!IsBulk`, host `ActivationForm` in SinglePane, `Bind(model, keys[0], compact: false)`, close on `Done`, call `ActivationWindowOpened` in the constructor and `ActivationWindowClosed` + `Unbind` on `Closed`. Remove the single-role branches of `Load` and `OnSubmit`; the bulk path is unchanged.
- [ ] **Step 4 (VM):** `dotnet test Elevate.sln` PASS. Launch with `--show activation` and `--show bulk`: both windows look and behave as before.
- [ ] **Step 5: Commit** — `git commit -m "Windows: the single-role activation form is shared and session-backed"`

### Task 4: The card under the row, and every entry point

**Files:**
- Modify: `src/Elevate.App/Views/PanelItems.cs` (`RoleRow` :73, `HeroRow` :534)
- Modify: `src/Elevate.App/Views/PanelView.xaml` (`RoleRowTemplate` :11–90, `HeroRowTemplate` :173–200)
- Modify: `src/Elevate.App/Views/PanelView.xaml.cs` (`Activate(RoleRow)` :762–770)

**Interfaces:**
- Produces on `RoleRow`: `ActivationCardPlace Place` (`ActiveNow` when `isSummary`, else `RoleList`; a `HeroRow`'s inner row gets `Hero`), `bool IsExpanded`, `Visibility CardVisibility`, `Visibility CollapseVisibility`, `Visibility FailedVisibility`. `ActivateVisibility`, `ExtendVisibility` and `DeactivateVisibility` are Collapsed while `IsExpanded`.

- [ ] **Step 1: `RoleRow` properties**, recomputed where the row's other visibilities are recomputed on the model's `Changed`. `IsExpanded` is `model.ExpandedActivation == new ActivationCardHost(RoleKey, Place)`. `FailedVisibility` is Visible when the role's session `Failed` and the row is not expanded.
- [ ] **Step 2: Templates.** Both templates get a second row below the existing grid holding an `ActivationForm` in a bordered card, `Visibility="{x:Bind CardVisibility, Mode=OneWay}"`; a chevron-up button (`AutomationProperties.Name="Collapse"`, `Visibility="{x:Bind CollapseVisibility, Mode=OneWay}"`) beside the trailing buttons; a red `failed` caption bound to `FailedVisibility`. The form is bound with `Bind(model, row.RoleKey, compact: true)` when its card becomes visible and `Unbind()` when it hides or its container is recycled (`ListView.ContainerContentChanging`, or the form's `DataContextChanged`), so a recycled container never shows another role's card.
- [ ] **Step 3: Entry points.** In `Activate(RoleRow row)` replace the `App.OpenActivation` fallback (line 770) with `Model.ExpandActivation(row.RoleKey, row.Place)`. That covers the Activate button (:750), Extend (:772), Enter in the search box (:593) and Enter on a focused item (:614), including the Ctrl-click fallback. The chevron's Click calls `Model.CollapseActivation()`. `OnBulkActivate` and the `PendingExtend` handler are untouched.
- [ ] **Step 4: Scroll and focus.** When `ExpandedActivation` changes to a row in `List`, `List.ScrollIntoView(row)` after layout, then focus Reason.
- [ ] **Step 5 (VM): See it.** `dotnet test Elevate.sln` PASS. Seed `%LOCALAPPDATA%\Elevate\state.json` as `windows/CONTINUING.md` describes, launch with `--flyout`, and check: the card opens under the clicked row only (an active role's summary row and its list row are separate); one card at a time; a draft survives closing and reopening the flyout; Escape cancels; scroll a long list with a card open and confirm no other row shows a card and nothing jumps; Extend hides the schedule row and Deactivate.
- [ ] **Step 6: Commit** — `git commit -m "Windows: activating one role expands a card under its row"`

### Task 5: Windows pictures

- [ ] **Step 1 (VM):** Re-take the Windows guide pictures under `docs/images/` that show single-role activation, with the fictional seed data, and replace them. The CHANGELOG entry and the guide text are written once, in the macOS plan's Task 5.
- [ ] **Step 2: Commit** — `git commit -m "Docs: Windows pictures for in-panel activation"`

## Known shortcut

Same as macOS: an expanded card whose row is filtered or tabbed away counts as on screen, so that case finishes without a notification.
