# Suggested favourites and the Rarely used group Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Keep a local per-role usage record and use it to suggest favourites in the sidebar and to fold roles unused for 90 days into a collapsed "Rarely used" row per tenant and kind.

**Architecture:** One pure value type, `RoleUsageLog`, in each core (Swift `ElevateCore`, C# `Elevate.Core`, which the CLI also references) holds the record and both clock predicates, taking "now" as a parameter. It is stored in `AppState` under a new `roleUsage` key. Each app model writes to it at three existing points (discovery, accepted activation, refresh seeing a role active) and layers the non-clock conditions (active, favourite, in a profile, pin limit) on top. Views only read the model.

**Tech Stack:** Swift 6 / SwiftUI / Swift Testing; C# / .NET 10 / WinUI 3 / xUnit; System.CommandLine CLI.

**Spec:** `docs/superpowers/specs/2026-12-12-elevate-role-usage-design.md`. Executors read it; section numbers below refer to it.

## Global Constraints

- Values from the spec, defined once as constants on `RoleUsageLog` in each core: unused after **90 days**; suggestion needs **3** direct activations all within **30 days**; at most **2** suggestions; the group needs at least **3** roles.
- No new network calls, scopes or permissions.
- `state.json`: the new key is `roleUsage`, an array of entries (not a dictionary), read with "missing means empty" so a file written by an older build loads. macOS and Windows must write the same shape; field names `roleKey`, `firstSeen`, `lastUsed`, `recentDirect`, `dismissed`.
- "Direct" activation = `activate` called without a profile run id (role row, inline card, activation window, quick activate). Anything with a profile run id (favourites, profiles, the shortcut) is not direct.
- Copy: sidebar caption `<tenant> · Suggested`; group row `Rarely used · <n>`; context menu `Add to favourites` / `Dismiss suggestion`. Accessibility labels name the role and tenant.
- Search (`isFiltering` / `IsFiltering`) disables the fold entirely: every role is drawn in its normal place.
- macOS core tests: `cd macos && swift test --filter <Suite>`. macOS app tests (use a fresh derived-data path; never commit it or `Elevate.xcodeproj`):

```bash
cd macos && xcodegen generate && xcodebuild -project Elevate.xcodeproj -scheme ElevateApp -configuration Debug -derivedDataPath build-role-usage CODE_SIGNING_ALLOWED=NO test -only-testing:ElevateAppTests/<Suite>
```

- .NET tests on this Mac: run from a directory outside the repo with `DOTNET_ROLL_FORWARD=Major dotnet test <absolute path to test csproj> -p:EnableWindowsTargeting=true --filter <Suite>`. The WinUI project (`windows/src/Elevate.App`) builds only on the Windows VM (project skill `windows-vm`).
- Before launching any dev build, copy `state.json` aside (an older build that later reads it may reset it).
- Commit after each task. Do not push.

## Review Focus

1. A refresh of one kind only, or one with errors, must not drop usage entries (the same guard as the new-role baseline). Test in Tasks 2 and 6.
2. A manual Azure role is rekeyed on activation (`a.roleKey != request.roleKey`): usage must land on the answered key. Test in Tasks 2 and 6.
3. "Select all" and keyboard movement must not reach roles inside a collapsed Rarely used row (`visibleRoleKeys` on macOS, its counterpart on Windows). Test in Tasks 4 and 7.
4. A clock set backwards (an entry whose `firstSeen` or `lastUsed` is in the future) must read as "not rarely used" and "not suggested", never crash or fold everything. Test in Tasks 1 and 5.
5. A `state.json` without `roleUsage`, and one written by the other platform, must load. Test in Tasks 1 and 5 (the Windows golden file).

---

### Task 1: macOS core — `RoleUsageLog` and its place in `AppState`

**Files:**
- Create: `macos/Sources/ElevateCore/Coordination/RoleUsageLog.swift`
- Modify: `macos/Sources/ElevateCore/Storage/AppState.swift` (property, `CodingKeys`, `init(from:)`, `encode(to:)`)
- Test: `macos/Tests/ElevateCoreTests/RoleUsageLogTests.swift`; add one case to `AppStateStoreTests.swift`

**Interfaces — Produces:**

```swift
public struct RoleUsage: Codable, Hashable, Sendable {
    public var roleKey: RoleKey
    public var firstSeen: Date
    public var lastUsed: Date?
    public var recentDirect: [Date]   // newest first, at most 3
    public var dismissed: Bool
}

public struct RoleUsageLog: Codable, Hashable, Sendable {   // encodes as a bare array of RoleUsage
    public static let unusedAfter: TimeInterval      // 90 days
    public static let suggestWindow: TimeInterval    // 30 days
    public static let suggestCount = 3
    public static let maxSuggestions = 2
    public static let minimumGroup = 3

    public init()
    public func entry(_ key: RoleKey) -> RoleUsage?
    /// Stamps firstSeen = now on keys not yet recorded; drops entries of `tenant` that are not in
    /// `discovered` unless dismissed. An empty `discovered` changes nothing.
    public mutating func observe(tenant: TenantKey, discovered: Set<RoleKey>, now: Date)
    /// Sets lastUsed = now (creating the entry with firstSeen = now if missing); when `direct`,
    /// also pushes now onto recentDirect, keeping the newest 3.
    public mutating func markUsed(_ key: RoleKey, direct: Bool, now: Date)
    public mutating func dismiss(_ key: RoleKey, now: Date)   // creates the entry if missing
    /// Clock only: firstSeen is ≥ 90 days before now, and lastUsed is nil or ≥ 90 days before now.
    /// No entry → false.
    public func isUnused(_ key: RoleKey, now: Date) -> Bool
    /// Keys with exactly 3 recentDirect dates, all within 30 days before now (none after now),
    /// not dismissed; ordered by newest recentDirect, newest first. Not capped.
    public func suggestionCandidates(now: Date) -> [RoleKey]
}
```

`AppState` gains `public var roleUsage = RoleUsageLog()`, coded under `roleUsage` with `decodeIfPresent`.

- [ ] **Step 1: Write failing tests** in `RoleUsageLogTests.swift` (Swift Testing, `let day: TimeInterval = 86_400`, a fixed `now`, keys built the way `NewRoleTrackerTests.swift` builds them):
  - `observeStampsFirstSeenOnce`: observe at `now`, observe again at `now + 5*day` → `firstSeen == now`.
  - `observeIgnoresEmptyDiscovery`: entries unchanged after `observe(discovered: [])`.
  - `observeDropsVanishedRoleOfThatTenantOnly`: a key of another tenant survives.
  - `observeKeepsDismissedEntry`: a dismissed key missing from discovery survives with `dismissed == true`.
  - `unusedNeedsBothClocks`: firstSeen 89 days ago → false; 90 days ago, never used → true; 90 days ago, used 10 days ago → false; used exactly 90 days ago → true.
  - `unusedIsFalseWithoutEntryAndWithFutureDates`: no entry → false; `firstSeen = now + day` → false.
  - `markUsedKeepsNewestThreeDirect`: four direct marks → 3 dates, newest first; a non-direct mark changes `lastUsed` only.
  - `suggestsAfterThreeDirectWithinThirtyDays`: marks at −29, −10, −1 days → candidate; marks at −31, −10, −1 → not; two marks → not; dismissed → not; a mark dated after `now` → not.
  - `candidatesNewestFirst`.
  - `encodesAsArrayAndRoundTrips`: `JSONEncoder` output starts with `[`; decode equals original.
  - In `AppStateStoreTests`: `loadsStateWithoutRoleUsage` — JSON lacking the key decodes with an empty log.
- [ ] **Step 2: Run** `swift test --filter RoleUsageLogTests` — expect compile failure.
- [ ] **Step 3: Implement** the types and the `AppState` field. `RoleUsageLog` stores `[RoleUsage]` and implements `Codable` through a single-value container so the file holds a plain array.
- [ ] **Step 4: Run** `swift test --filter RoleUsageLogTests` and `swift test --filter AppStateStoreTests` — expect PASS.
- [ ] **Step 5: Commit** `Add the role usage record to the macOS core`.

### Task 2: macOS model — recording and the two questions

**Files:**
- Create: `macos/Sources/ElevateApp/App/AppModel+Usage.swift`
- Modify: `macos/Sources/ElevateApp/App/AppModel+Refresh.swift` (`observeDiscoveredRoles` ~l.387; the `for a in current` loop ~l.289), `AppModel+Activation.swift` (the `.activated/.pendingApproval/.scheduled` case ~l.104), `AppModel+Profiles.swift` (`setFavorite` ~l.147), `AppModel+Panel.swift` (`visibleRoleKeys` ~l.125), `AppSettings.swift`
- Test: `macos/Tests/ElevateAppTests/AppModelUsageTests.swift` (fixtures as in `AppModelScopeTreeTests.swift`)

**Interfaces — Consumes:** Task 1. **Produces** (all `@MainActor` on `AppModel`):

```swift
var usageNow: () -> Date            // stored, defaults to Date.init; tests replace it
func isRarelyUsed(_ key: RoleKey) -> Bool
/// (main, rare) for one tenant and one category tab. rare is empty when filtering or when fewer
/// than RoleUsageLog.minimumGroup roles qualify; then main is every role.
func foldedRoles(for tenant: TenantKey, tab: PanelTab) -> (main: [EligibleRole], rare: [EligibleRole])
func isRarelyUsedExpanded(_ tab: PanelTab, in tenant: TenantKey) -> Bool
func toggleRarelyUsed(_ tab: PanelTab, in tenant: TenantKey)
var suggestedFavorites: [EligibleRole]
func dismissSuggestion(_ key: RoleKey)
```

Rules to implement:
- `isRarelyUsed`: `state.roleUsage.isUnused(key, now:)` and `active[key] == nil` and no profile in `state.profiles` has an entry with this key (that also covers favourites).
- `suggestedFavorites`: candidates whose role is still eligible (`role(for:)`), `!isFavorite(key)`, and `canPinAnotherProfile`; first `maxSuggestions`.
- Recording: in `observeDiscoveredRoles`, `state.roleUsage.observe(tenant:discovered:now:)` before the existing `persist()`. In `activate`, for accepted outcomes, `markUsed(a.roleKey, direct: profileRunId == nil, now:)`. In the refresh loop, `markUsed(a.roleKey, direct: false, now:)` for each assignment whose status is `.active`, persisting only if the log changed.
- `setFavorite(key, name, false)` also calls `state.roleUsage.dismiss` on both of its removal paths.
- `AppSettings.expandedRarelyUsed: [TenantKey: Set<PanelTab>]`, defaults key `expandedRarelyUsed`, encoded like `collapsedCategories`. Collapsed is the default, so the set holds what is expanded.
- `visibleRoleKeys` uses `foldedRoles`: main keys, then rare keys only when expanded. For Azure, flatten a tree built from `main` and, when expanded, one built from `rare`.

- [ ] **Step 1: Write failing tests** in `AppModelUsageTests.swift`:
  - `discoveryStampsFirstSeen` and `partialOrFailedRefreshDropsNothing` (drive `observeDiscoveredRoles` only as the refresh guard would; assert entries of an unread kind survive a kinds-limited refresh).
  - `directActivationCountsTowardsSuggestion` / `profileRunDoesNot` (three activations each; assert `suggestedFavorites`).
  - `usageFollowsRekeyedManualRole`: outcome key differs from request key → entry exists for the outcome key.
  - `seenActiveOnRefreshSetsLastUsed`.
  - `rarelyUsedExcludesActiveFavouriteAndProfileMembers`: three roles each 100 days old and unused, one made active, one starred, one put in a profile → all false; a fourth → true.
  - `foldNeedsThreeAndIsOffWhileSearching`: two rare → `rare.isEmpty`; three rare → three; set the search text → `rare.isEmpty`.
  - `noSuggestionsWhenSidebarIsFull` (pin `ProfilePins.limit` profiles).
  - `unstarringDismisses`: star a suggested role, unstar it → not in `suggestedFavorites`.
  - `dismissedSuggestionStaysAwayAfterRediscovery`: dismiss, observe without the role, observe with it, three direct activations → still not suggested.
  - `collapsedGroupIsNotInVisibleRoleKeys`; expanded → included.
- [ ] **Step 2: Run** the suite with the xcodebuild command — expect failure.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `AppModelUsageTests`, then the full `ElevateAppTests` — expect PASS.
- [ ] **Step 5: Commit** `Record role usage in the macOS app model`.

### Task 3: macOS sidebar — suggested favourites (spec 4.2)

**Files:** Modify `macos/Sources/ElevateApp/Views/PanelSidebar.swift` (section condition ~l.19, `favoritesSection` ~l.74).

**Interfaces — Consumes:** `suggestedFavorites`, `dismissSuggestion`, existing `setFavorite(_:name:_:)`, `expandActivation(_:in:)`, `select(.allTenants)`.

- [ ] **Step 1:** Draw the Favorites section when `!sidebarFavorites.isEmpty || !suggestedFavorites.isEmpty`. The header count stays `sidebarFavorites.count`.
- [ ] **Step 2:** After the favourites `ForEach`, one `SidebarRowButton` (height 40) per suggestion: outlined `star` glyph, role name, caption `"\(tenant) · Suggested"`, and trailing borderless `plus` and `xmark` buttons. `plus` → `setFavorite(key, name: role.displayName, true)`; `xmark` → `dismissSuggestion(key)`; the same two in `.contextMenu` with the copy from Global Constraints. Row click → `model.select(.allTenants)` then `model.expandActivation(key, in: .roleList)` (shows the role without starring it). Accessibility labels: `"Suggested favourite: \(name), \(tenant)"`, `"Add \(name) to favourites"`, `"Dismiss suggestion for \(name)"`.
- [ ] **Step 3:** Build with the xcodebuild command (no `-only-testing`) — expect `** TEST SUCCEEDED **`.
- [ ] **Step 4:** Render the sidebar with the screenshot harness (`~/.claude/elevate-tools/snap.sh`, a fixture with one favourite and one suggestion, and one with zero favourites) and look at both pictures.
- [ ] **Step 5: Commit** `Suggest frequently activated roles as favourites (macOS)`.

### Task 4: macOS panel — the Rarely used row (spec 4.3)

**Files:** Modify `macos/Sources/ElevateApp/Views/TenantSection.swift` (`TenantRoles.body` ~l.66–104, `category` ~l.108, `azureTreeRows` ~l.157).

**Interfaces — Consumes:** `foldedRoles`, `isRarelyUsedExpanded`, `toggleRarelyUsed`.

- [ ] **Step 1:** Turn `azureTreeRows` into `azureTreeRows(_ roles: [EligibleRole])`, building its tree from the roles passed in (the model's tree builder already takes roles; if `azureTree(for:)` does not, add an overload that does). Behaviour with the full list must be unchanged — run `AppModelScopeTreeTests`.
- [ ] **Step 2:** In both branches of `TenantRoles.body` (the All loop and the single-tab case) draw `main`, then, when `rare` is non-empty, a `rarelyUsedRow(tab, count: rare.count)` styled like `category(_:count:)` (chevron, `Rarely used · n`, `.accessibilityValue` Collapsed/Expanded, no checkbox), then the rare roles when expanded — `RoleRow`s, or `azureTreeRows(rare)` for Azure. The category header count in All stays the total.
- [ ] **Step 3:** Run `AppModelUsageTests` and `AppModelScopeTreeTests` — expect PASS (they pin Review Focus 3).
- [ ] **Step 4:** Render the panel with a fixture holding five unused Entra roles and four unused Azure roles under two subscriptions, collapsed and expanded, on All and on the Azure tab; look at the pictures, including select mode.
- [ ] **Step 5: Commit** `Fold roles unused for 90 days into a Rarely used row (macOS)`.

### Task 5: Windows/CLI core — `RoleUsageLog`

**Files:**
- Create: `windows/src/Elevate.Core/Coordination/RoleUsageLog.cs`
- Modify: `windows/src/Elevate.Core/Storage/AppState.cs`
- Test: `windows/tests/Elevate.Core.Tests/RoleUsageLogTests.cs`; extend `AppStateGoldenTests.cs` and its golden file with a `roleUsage` array written by the macOS encoder from Task 1

**Interfaces — Produces** (immutable, in the style of `NewRoleTracker.cs`):

```csharp
public sealed record RoleUsage(RoleKey RoleKey, DateTimeOffset FirstSeen, DateTimeOffset? LastUsed, IReadOnlyList<DateTimeOffset> RecentDirect, bool Dismissed);

public sealed record RoleUsageLog(IReadOnlyList<RoleUsage> Entries)
{
    public static readonly TimeSpan UnusedAfter;     // 90 days
    public static readonly TimeSpan SuggestWindow;   // 30 days
    public const int SuggestCount = 3, MaxSuggestions = 2, MinimumGroup = 3;
    public static RoleUsageLog Empty { get; }
    public RoleUsage? Entry(RoleKey key);
    public RoleUsageLog Observe(TenantKey tenant, IReadOnlySet<RoleKey> discovered, DateTimeOffset now);
    public RoleUsageLog MarkUsed(RoleKey key, bool direct, DateTimeOffset now);
    public RoleUsageLog Dismiss(RoleKey key, DateTimeOffset now);
    public bool IsUnused(RoleKey key, DateTimeOffset now);
    public IReadOnlyList<RoleKey> SuggestionCandidates(DateTimeOffset now);
}
```

`AppState.RoleUsage` (`RoleUsageLog`, default `Empty`), serialized as a bare array under `roleUsage`, absent key → `Empty`. Semantics are exactly Task 1's.

- [ ] **Step 1: Write failing tests** — the same cases and values as Task 1 Step 1, in xUnit, plus the golden-file round trip.
- [ ] **Step 2: Run** `--filter RoleUsageLogTests` — expect compile failure.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `RoleUsageLogTests`, `AppStateGoldenTests`, `AppStateStoreTests` — expect PASS.
- [ ] **Step 5: Commit** `Add the role usage record to the .NET core`.

### Task 6: Windows model

**Files:**
- Create: `windows/src/Elevate.App.Model/ViewModels/AppModel.Usage.cs`
- Modify: `AppModel.AccessPackages.cs` (the discovery observer ~l.297), `AppModel.Activation.cs` (`ActivateCoreAsync`, accepted outcomes), `AppModel.Refresh.cs` (where active assignments are merged), `AppModel.Profiles.cs` (`SetFavorite` ~l.197), `AppModel.Panel.cs` (beside `IsCategoryCollapsed` ~l.122, and the visible-keys counterpart used by select-all), the settings class that owns `IsCategoryCollapsed`
- Test: `windows/tests/Elevate.App.Tests/AppModelUsageTests.cs` (fixtures as in `AppModelProfileTests.cs`)

**Interfaces — Produces:**

```csharp
public Func<DateTimeOffset> UsageNow { get; set; }   // defaults to () => DateTimeOffset.UtcNow
public bool IsRarelyUsed(RoleKey key);
public (IReadOnlyList<EligibleRole> Main, IReadOnlyList<EligibleRole> Rare) FoldedRoles(TenantKey tenant, PanelTab tab);
public bool IsRarelyUsedExpanded(TenantKey tenant, PanelTab tab);
public void ToggleRarelyUsed(TenantKey tenant, PanelTab tab);
public IReadOnlyList<EligibleRole> SuggestedFavorites { get; }
public void DismissSuggestion(RoleKey key);
```

Rules and recording points are Task 2's, with `profileRunId is null` as "direct".

- [ ] **Step 1: Write failing tests** — the Task 2 Step 1 list, ported.
- [ ] **Step 2: Run** `--filter AppModelUsageTests` — expect failure.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the full `Elevate.App.Tests` — expect PASS.
- [ ] **Step 5: Commit** `Record role usage in the Windows app model`.

### Task 7: Windows views

**Files:** Modify `windows/src/Elevate.App/Views/PanelItems.cs` (new `RarelyUsedRow : PanelItem` beside `CategoryRow` ~l.793; `PanelItemTemplateSelector` ~l.822; `PanelListBuilder` ~l.1181), the XAML that holds the `CategoryRow` template, `PanelView.xaml.cs` (row click → `ToggleRarelyUsed`), `PanelSidebar.xaml.cs` (favourites section).

**Interfaces — Consumes:** Task 6.

- [ ] **Step 1:** `RarelyUsedRow(TenantKey tenant, PanelTab tab, int count)` with the text `Rarely used · n`, a chevron bound to expanded state, an automation name and expand/collapse state like `CategoryRow`, and no checkbox. `PanelListBuilder` emits main rows, then the row, then the rare rows when expanded, per kind, in All and in single tabs; Azure rare roles go through the same scope-tree builder as main ones.
- [ ] **Step 2:** Sidebar: draw the favourites section when there are favourites or suggestions; append suggestion rows with the outlined star, caption `<tenant> · Suggested`, add and dismiss buttons and the matching context-menu items; row click selects All tenants and opens the role's inline activation. Automation names as in Task 3.
- [ ] **Step 3:** On the Windows VM (skill `windows-vm`): build, run both test projects, seed `state.json` as `windows/CONTINUING.md` describes with entries old enough to show a suggestion and a fold, launch with `--flyout`, and screenshot collapsed and expanded.
- [ ] **Step 4: Commit** `Suggested favourites and the Rarely used row (Windows)`.

### Task 8: CLI (spec 4.4)

**Files:** Modify `cli/src/Elevate.Cli/Session/ElevateSession.Refresh.cs`, `ElevateSession.Activation.cs` (`ActivateAsync` l.16), `cli/src/Elevate.Cli/Rendering/Views.cs` (`Dto.Role` l.24 and the role table), `Commands/RoleCommands.cs` if ordering lives there. Test: `cli/tests/Elevate.Cli.Tests/SessionTests.cs`.

**Interfaces — Consumes:** Task 5. **Produces:** `Dto.Role` gains `bool RarelyUsed` and `DateTimeOffset? LastUsed` (JSON `rarelyUsed`, `lastUsed`).

- [ ] **Step 1: Write failing tests** in `SessionTests.cs`:
  - `ActivationSetsLastUsed`.
  - `FilteredOrFailedDiscoveryDropsNoUsage`; `FullDiscoveryStampsFirstSeen`.
  - `RarelyUsedRolesSortLastAndAreMarked`: a role 100 days old and unused is after every other role and has `RarelyUsed == true`; one in a profile or currently active does not.
- [ ] **Step 2: Run** `--filter SessionTests` — expect failure.
- [ ] **Step 3: Implement.** `Observe` runs only after a full, unfiltered, error-free discovery; `MarkUsed(key, direct: false, now)` for accepted outcomes and for roles seen active; save through the session's existing state save. Rarely used = `IsUnused` and not active and in none of the user's profiles (no minimum of three: nothing is folded in a table). In the table, mark such roles the way the listing already marks other role traits, with the word `rarely used`.
- [ ] **Step 4: Run** the full `Elevate.Cli.Tests` — expect PASS.
- [ ] **Step 5: Commit** `Mark rarely used roles in CLI listings`.

### Task 9: Docs, pictures, changelog

**Files:** `docs/activating-roles.md`, `macos/README.md`, `windows/README.md`, CLI docs where role listing output is described, `CHANGELOG.md`, pictures under `docs/images/` and `site/assets/`.

- [ ] **Step 1:** Document both behaviours, the thresholds (3 in 30 days; 90 days), that the record is per device and local, that the Rarely used row stays empty for 90 days after upgrading, and that search always finds every role.
- [ ] **Step 2:** Regenerate the affected guide and site pictures with the screenshot harness (fictional data only), using a seeded record that shows one suggestion and one collapsed row.
- [ ] **Step 3:** Add the `CHANGELOG.md` entry under the unreleased heading.
- [ ] **Step 4: Commit** `Document suggested favourites and the Rarely used row`.
