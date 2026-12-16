# Continuing the Windows app

Two plans are implemented: the first phase (`docs/superpowers/plans/2026-09-05-elevate-windows.md`,
Tasks 1–13) and the parity phase (`docs/superpowers/plans/2026-09-06-elevate-windows-phase3.md`,
epic #18): `Elevate.Core` (portable), `Elevate.App.Model` (the testable app half), `Elevate.App`
(WinUI 3 tray app), the MSI, the winget manifest generator and the Windows workflow. This file is
the handover for whoever continues: what exists, what changed from the plans' wording, the gotchas
that cost time, and what is left.

## What exists

| Area | Where |
|---|---|
| Core port, including the phase-3 planner, quick activate, summary and approval providers | `src/Elevate.Core`, `tests/Elevate.Core.Tests` (313 tests) |
| Access packages: scope, models, provider, diff, new-role tracker, per-tenant state records (shared by the CLI and the app) | `src/Elevate.Core/Providers/AccessPackageProvider.cs`, `Coordination/AccessPackageDiff.cs`, `Coordination/NewRoleTracker.cs`, `Storage/AppState.cs` |
| Access packages in the app: polling (panel open, 15-minute throttle, 8-hour tick), event toasts, timed package-expiry toasts, the new-role marker, the in-flyout view with four tabs, the in-flyout request form, the tenant glyph and menu item | `src/Elevate.App.Model/ViewModels/AppModel.AccessPackages.cs`, `src/Elevate.App/Views/AccessPackagesContent.xaml`, `RequestPackageContent.xaml`, `Notifications/ExpiryNotifier.cs` |
| App model: accounts, refresh, activation, panel, profiles, approvals, operations, access packages | `src/Elevate.App.Model/ViewModels/AppModel.*.cs`, `tests/Elevate.App.Tests` (63 tests) |
| Settings, network monitor, notifier seam, hot-key seam, update checker, build info | `src/Elevate.App.Model/Services` |
| Tray icon, hot key, flyout, window chrome | `src/Elevate.App/Tray`, `Shell` |
| Flyout content: the sidebar, Home (Approvals, Active now), the role list, the profile view, bulk bar, update banner | `src/Elevate.App/Views/PanelView.xaml`, `PanelItems.cs`, `Widgets.cs` |
| Windows: activation, settings, tenants, save / run profile | `src/Elevate.App/Views/*Window.xaml` |
| Expiry and approval toasts, run at login | `src/Elevate.App/Notifications`, `Services/StartupRegistration.cs` |
| Installer, winget, CI | `installer/`, `winget/`, `.github/workflows/windows.yml`, `README.md` |

`dotnet test Elevate.sln` runs both suites on Windows with warnings as errors; the Core suite
alone runs anywhere.

## Set up the Windows machine

1. Windows 11 23H2 or newer (the app targets build 22000 and up).
2. .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`). `global.json` pins `10.0.100` with `rollForward: latestFeature`.
3. The Windows 11 SDK 10.0.22621 (ships with the Visual Studio *Windows application development* workload, or standalone). `dotnet build Elevate.sln` builds the WinUI project without Visual Studio; the XAML compiler and CsWin32 come from NuGet.
4. WiX v5: `dotnet tool install --global wix --version 5.0.2`. **Not v6 or v7**: those require accepting the Open Source Maintenance Fee EULA, which is a decision for the maintainers, and `installer/build.ps1` pins 5.0.2 for the UI extension too.
5. `winget` (ships with App Installer) for `winget validate`.

Verify before touching anything:

```powershell
cd windows
dotnet test Elevate.sln
```

## Run and inspect the app

```powershell
dotnet build src/Elevate.App/Elevate.App.csproj
src\Elevate.App\bin\x64\Debug\net10.0-windows10.0.22621.0\win-x64\Elevate.exe --flyout
src\Elevate.App\bin\x64\Debug\net10.0-windows10.0.22621.0\win-x64\Elevate.exe --show settings
```

- `--flyout` opens the flyout at once; `--show <settings|add-account|registration|configure|access-packages|activation|bulk|add-tenant|discover|save-profile|manage-profiles|run-profile|decision>` opens the flyout on that page; only `activation` and `run-profile` open a window, the fallback that notifications and the global shortcut use. `--no-refresh` skips every tenant read, so a seeded state (below) shows without the read failures an account with no saved sign-in produces. All exist for screenshots and smoke tests and are harmless in production.
- A second launch does not start twice: it broadcasts `Reothor.Elevate.Open` and the running instance opens its flyout. **The installed app counts**: quit it (tray menu) before running a dev build, or the dev build just opens the installed one's flyout.
- The tray icon starts in the taskbar's overflow (the `^` chevron) like every new app; drag it out or open it from there.
- Shell failures (unhandled exceptions, toast failures) go to `%LOCALAPPDATA%\Elevate\elevate.log`; user-visible errors also accumulate in `AppModel.ErrorLog`, which Settings → Copy diagnostics renders.
- To exercise the flyout without signing in, back up `%LOCALAPPDATA%\Elevate\state.json` and `settings.json`, then seed `state.json` with an own-app identity, tenants in `manualRoles` mode, `manualRoles` entries and profiles (the golden fixture `tests/Elevate.Core.Tests/Fixtures/state-macos.json` shows the shape) and clear `clientId` in `settings.json`. Own-app identities are reconciled against the MSAL cache only when a client id is set, and first-party ones always are; an identity the cache does not know is kept but flagged `SignInNeeded` (refreshes skip it, the row offers **Sign in**), so seeded accounts still show up. Durations in `state.json` are Swift's `[high, low]` 128-bit attosecond pair, not seconds. Seed `roles-cache.json` too (a list of `{tenant, roles}` with `source: "discovered"` rows and their policies) to show MFA and approval labels, and launch with `--no-refresh`.
- Approvals cannot be seeded: they are session-only and read from Graph/ARM on every refresh.

## Rulings that changed the plan text

The Core rulings from the previous handovers still hold (Swift-compatible `state.json` coding,
`AssignmentStatus` and `SignInMethod` as records, the ten `PimException` kinds, a fully ported
`GroupProvider`, a synchronous lock-guarded `AppStateStore`, concurrent `onProgress`). The app
work added these:

- **`Elevate.App.Model` is a separate class library** (net10.0-windows, no WinUI) holding `AppModel`, `AppSettings`, the network monitor, the notifier and hot-key seams, `StartupRegistration`, `UpdateChecker`, `BuildInfo` and every token provider. A WinUI executable cannot be referenced by a plain xUnit project, and this split is what makes `Elevate.App.Tests` possible.
- **`AppModel` is one partial class in nine files** mirroring the Swift extensions (`Accounts`, `Activation`, `Refresh`, `Panel`, `Profiles`, `Approvals`, `Operations`, `AccessPackages`). It is single-threaded on the UI thread: it captures the constructing thread's `SynchronizationContext` and marshals coordinator progress, network changes and the hot key through `Post`. Views redraw on the coarse `Changed` event; the flyout reconciles its row objects by key so the list keeps its scroll position.
- **Windows has no loopback provider.** MSAL.NET handles `http://localhost` itself, so `SignInMethod.Custom` and the two first-party methods all go through `FirstPartyTokenProvider` and the own app through `MsalTokenProvider` (WAM with the browser fallback). One `InteractiveGate` serialises interactive sign-ins across providers.
- **Sign-in dialogs are parented to `App.InteractionAnchor`**: the window that asked, else the flyout, else the tray's hidden window.
- **Expiry toasts are scheduled with the OS.** `ExpiryNotifier` builds the payload with `AppNotificationBuilder` and hands it to `ToastNotificationManager.CreateToastNotifier(aumid).AddToSchedule(new ScheduledToastNotification(...))` (in-box `Windows.UI.Notifications`, no extra package), so the toast fires when Elevate is not running and a button click launches it through the COM activator `AppNotificationManager.Register()` set up; the launch arrives on the existing `AppInstance.GetActivatedEventArgs()` AppNotification path. The SDK derives the unpackaged AUMID from a hash of the executable path and does not expose it, so `NotificationAppId` reads it back from `HKCU\Software\Classes\AppUserModelId\*` by matching the `CustomActivator` CLSID's `LocalServer32` command to `Environment.ProcessPath` (each build output path registers its own AUMID). Every refresh reconciles the OS schedule by `Tag` within the `elevate-expiry` group (`ExpiryPlan.Reconcile`: remove stale or moved, add missing), so an extended role drops its old toasts. Whatever the schedule refuses, or everything when it is unavailable, goes to the old in-process timer; a toast lives in exactly one of the two. `Dispose` calls `Unregister`, not `UnregisterAll`: the latter would delete the activator and orphan the scheduled toasts. Approval, quick-activate and access-package event toasts still go through `NotifyAsync` at once; package expiries (`SetPackageExpiriesAsync`) are scheduled the same way, keyless and without a button. Windows drops a scheduled toast whose delivery time passed while the machine was off for more than five minutes. `--test-toast <seconds>` schedules one Extend toast for verification.
- **`AppWindow.Size` includes the invisible resize frame.** The flyout keeps a border (`SetBorderAndTitleBar(true, false)`), so sizing the outer rectangle to 380 logical pixels left the client area one frame narrower and clipped the row buttons on the right. `FlyoutWindow.PixelSize` adds the measured `Size - ClientSize` difference; do the same for any window whose content is laid out at a fixed width.
- **Access packages are polled, never refreshed with the roles.** `PanelOpened` polls tenants with `AccessPackagesAvailable == true` at most every 15 minutes, an 8-hour `PeriodicTimer` polls in the background, and the access packages view forces a poll when it opens and on refresh. The availability flag is set by `ProbeAccessPackagesAsync` during the Entra read of a refresh, from the token's `scp` claim; `MsalTokenProvider.SignInScopes` asks for the entitlement scope with `User.Read` so a fresh sign-in carries it.
- **Option-click is Ctrl-click.** `PanelView` reads the Control key state at click time (`InputKeyboardSource.GetKeyStateForCurrentThread`) for Activate, Extend and the sidebar's profile buttons.
- **The global shortcut is `RegisterHotKey` on the tray's hidden window**, which receives `WM_HOTKEY`; `HotKeyCenter` implements the model's `IHotKeyCenter` seam. A binding is a virtual key plus `MOD_*` flags, recorded by `HotKeyRecorder` (a button that captures the next key press; Ctrl, Alt or Win required) and stored in `settings.json`.
- **The update check reads the releases list**, not `releases/latest`, and keeps the first published `v*` release that carries an MSI: both platforms share one tag, but a macOS-only hotfix without an MSI must not offer itself to Windows users.
- **`BuildInfo`** takes the version from the assembly's informational version (`installer/build.ps1` sets it from the tag) and the signing state from the executable's Authenticode signature: `Signed: <certificate subject>`, which release builds have shown since 1.2.2 ("Open Source Developer Frode Hus", the Certum certificate), and "Unsigned" for a local build.
- **Windows App SDK 1.8** (1.8.260804001), self-contained in the MSI; .NET itself is framework-dependent (`Microsoft.DotNet.Runtime.10`).
- **The winget manifest is generated, not committed, and submitted by the publish job** (`scripts/submit-winget.sh`, needs the `WINGET_TOKEN` secret): one microsoft/winget-pkgs pull request per package and release. winget-pkgs nests dotted identifiers, so the CLI's manifests live at `manifests/r/Reothor/Elevate/CLI/<version>`.

## Gotchas

- **Direct `dotnet build` of the WinUI project defaults `Platform` to AnyCPU**, which WinUI refuses; the csproj coerces it to x64 and derives `RuntimeIdentifier` from it.
- **CsWin32**: list constants by the enum that declares them (`NOTIFY_ICON_DATA_FLAGS`, `HOT_KEY_MODIFIERS`); `POINT` maps to `System.Drawing.Point`; `HWND_BROADCAST` is `HWND.HWND_BROADCAST`; friendly overloads appear only when the matching `SafeHandle` type is generated, so `TrayIcon` uses the raw `HMENU` overloads with `fixed` strings. Generated types are internal: anything exposing `HWND`/`RECT`/`HICON` must be internal too.
- **x:Bind cannot live in `App.xaml`**; DataTemplates with `x:Bind` belong in the window's or control's own resources with `x:DataType`. Functions in `x:Bind` must be on the `DataType`, so the row view models expose brushes and weights as properties.
- **`ItemsRepeater` sets no `DataContext` on x:Bind templates.** A click handler on a chip cannot read `DataContext`; resolve the item with `ItemsRepeater.GetElementIndex(element)` (the profiles row does this). A `ListView` sets it.
- **Grouped `ListView`**: the group object must itself be the `ObservableCollection` of its rows for the `CollectionViewSource` to track item changes.
- **`SelectorBarItem` with custom content** needs explicit `Padding` or the text clips.
- **The flyout's body row is the `*` row and `FlyoutWindow`'s root has `MaxHeight="640"`**; with every row `Auto` the bulk bar and footer were clipped off the bottom once the list grew. Keep the window's `MaxHeight` and the `*` row together.
- **Auto-height dialogs clamp to the work area** (`DialogWindows.Configure`); a tall window (Settings) puts its content in a `ScrollViewer` so the buttons stay reachable.
- **Flyout activation**: `Activated` may report `Deactivated` right after `Show` when the shell refuses focus to a new window, so `FlyoutWindow` ignores deactivation for 500 ms after showing, and a tray click within 300 ms of a hide counts as "close" rather than "reopen".
- **`AppModel` continuations after `await` resume on the UI thread only when a `SynchronizationContext` is set**: `Program.Main` installs a `DispatcherQueueSynchronizationContext` before creating `App`. Tests run under xUnit's own context.
- **`StubHttpClient` routes by substring**: the Entra and group approval endpoints both contain `filterByCurrentUser(on='approver')`; route on `directory/roleAssignmentScheduleRequests/…` or `privilegedAccess/group/…` to tell them apart.
- **PowerShell**: `$Args` is the automatic `$args`; a script parameter with that name silently receives nothing.
- **WiX 5 `Files Include="…\**"` harvests the publish folder**; there is no `File` id for the exe, so the shortcut and the launch-after-install action use `[INSTALLFOLDER]Elevate.exe`.
- **Warnings as errors** is inherited from `Directory.Build.props`; the app project scopes `NoWarn` to the analyzer and CsWinRT warnings the generated code raises. `X509Certificate.CreateFromSignedFile` is obsolete but the only loader that reads an Authenticode signature off a PE file; `BuildInfo` suppresses `SYSLIB0057` around that one call.

## What is left

- **Issue #17, code signing and winget submission**: done. Signing with the Certum SimplySign certificate needs the `CERTUM_USERNAME`, `CERTUM_OTP_URI` and `CERTUM_KEY_ID` secrets (`docs/releasing.md`, "Windows signing secrets"; `scripts/Connect-SimplySign.ps1` opens the cloud session on the runner); winget submission needs `WINGET_TOKEN`. The first submissions were opened on 2026-09-15 and Microsoft published them: `Reothor.Elevate` and `Reothor.Elevate.CLI` at 1.7.0, `Reothor.Elevate.Audit` at 1.0.1. Releases are shared with macOS since 1.2.0: one `v*` tag, one release, `.github/workflows/release.yml`.
- The older Windows canvas in `docs/design` (`elevate-windows.html`) predates the Now panel; `docs/design/now-panel/` has the current Home mockup for Windows and the shared sidebar.
