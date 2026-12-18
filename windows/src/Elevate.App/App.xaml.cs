using Elevate.App.Auth;
using Elevate.App.Notifications;
using Elevate.App.Services;
using Elevate.App.Shell;
using Elevate.App.Tray;
using Elevate.App.ViewModels;
using Elevate.App.Views;
using Elevate.Core.Auth;
using Elevate.Core.Models;
using Elevate.Core.Networking;
using Elevate.Core.Storage;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;

namespace Elevate.App;

public partial class App : Application
{
    private TrayIcon? _tray;
    private FlyoutWindow? _flyout;
    private ExpiryNotifier? _notifier;
    private HotKeyCenter? _hotKeys;
    private PanelStatus _drawnStatus = new(-1, false, false);
    private int _drawnApprovals;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            // A failure in a view must not take the tray icon down with it.
            Model?.LogError("Unhandled: " + e.Message);
            Log("Unhandled exception: " + e.Message + Environment.NewLine + e.Exception);
            e.Handled = true;
        };
    }

    /// <summary>Appends one line to <c>%LOCALAPPDATA%\Elevate\elevate.log</c>; the only place failures of the shell itself go.</summary>
    public static void Log(string message)
    {
        try
        {
            // Not while Reset Elevate removes the log, and not before the reset is verified.
            if (ResetMarker.Exists(AppStateStore.DefaultDirectory))
            {
                return;
            }

            var path = Path.Combine(AppStateStore.DefaultDirectory, "elevate.log");
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }

    public static new App Current => (App)Application.Current;

    public AppModel? Model { get; private set; }

    /// <summary>Whether Windows lets Elevate show notifications; Settings explains the silence when it does not.</summary>
    public bool NotificationsEnabled => _notifier?.IsEnabled ?? true;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Toast activation must be wired before anything else: a click on a toast while the app is
        // not running launches it, and the platform expects the registration to happen first.
        _notifier = new ExpiryNotifier(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
        _notifier.OnExtend = (key, expectedEnd, instance) =>
        {
            // During a reset an old alert's action does nothing: the panel shows the reset.
            if (Model is { IsResetting: true })
            {
                _flyout?.Show(_tray?.IconRect);
            }
            else if (Model is not null && !Model.OpenRoleAlert(key, expectedEnd, instance))
            {
                // Out of date, not loaded, or waiting for the tenant's first read: the panel carries the notice.
                _flyout?.Show(_tray?.IconRect);
            }
        };
        _notifier.OnReview = key =>
        {
            if (Model is null)
            {
                return;
            }

            if (!Model.IsResetting)
            {
                Model.OpenReview(key);
            }

            _flyout?.Show(_tray?.IconRect);
        };
        try
        {
            _notifier.Register();
        }
        catch (Exception e)
        {
            Log("Notification registration failed: " + e.Message);
        }

        // The tray window exists before the model: the global shortcut registers on it.
        _tray = new TrayIcon("Elevate");
        _hotKeys = new HotKeyCenter(_tray);
        Attach(Live(_notifier, _hotKeys));

        _tray.LeftClick += anchor => _flyout?.Toggle(anchor);
        _tray.MenuCommand += OnTrayMenu;
        _tray.OpenRequested += () => _flyout?.Show(_tray?.IconRect);
        _tray.Invalidated += () =>
        {
            _drawnStatus = new PanelStatus(-1, false, false);
            _drawnApprovals = 0;
            UpdateTray();
        };
        UpdateTray();

        _flyout = new FlyoutWindow(Model!);
        ThemeController.Register(_flyout);
        _ = StartAsync(initial: true);
    }

    private void Attach(AppModel model)
    {
        Model = model;
        ThemeController.Bind(model.Settings, Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
        model.Changed += (_, _) =>
        {
            // A model a reset replaced may still finish work; it no longer drives the shell.
            if (model != Model)
            {
                return;
            }

            UpdateTray();
            if (model.IsResetting)
            {
                // The reset blocks every app action: no window of the old session stays open.
                foreach (var window in _windows.Values.ToList())
                {
                    window.Close();
                }

                return;
            }

            if (model.PendingExtend is { } key)
            {
                model.PendingExtend = null;
                OpenActivation((RoleKey[])[key]);
            }

            if (model.PendingProfileRun is { } profileId)
            {
                model.PendingProfileRun = null;
                OpenRunProfile(profileId);
            }
        };
        // Posted: the reset finishes inside a view's click handler, which must unwind first.
        model.ResetCompleted += (_, _) => Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(Rebuild);
    }

    /// <summary>
    /// After a verified reset: a fresh model, token cache and providers from defaults and the
    /// current policy, in a new flyout on the existing onboarding with one notice.
    /// </summary>
    private void Rebuild()
    {
        var old = Model!;
        var oldFlyout = _flyout;
        Attach(Live(_notifier!, _hotKeys!));
        Model!.Notice = AppModel.LocalDataResetNotice;
        _flyout = new FlyoutWindow(Model);
        ThemeController.Register(_flyout);
        _drawnStatus = new PanelStatus(-1, false, false);
        _drawnApprovals = 0;
        UpdateTray();
        // The new flyout first, so the app never has no window.
        _flyout.Show(_tray?.IconRect);
        oldFlyout?.Close();
        old.Dispose();
        _ = StartAsync(initial: false);
    }

    private async Task StartAsync(bool initial)
    {
        var model = Model!;
        try
        {
            await model.BootstrapAsync();
            // A reset resumed at launch: its panel shows instead, and an old toast or switch does nothing.
            if (model.IsResetting)
            {
                _flyout?.Show(_tray?.IconRect);
                return;
            }

            if (model != Model || model.ResetSucceeded || !initial)
            {
                return;
            }

            if (_notifier is { IsEnabled: false })
            {
                Model.Notice = "Notifications are off for Elevate; enable them in Settings > System > Notifications to get expiry alerts.";
                Model.LogError("Notifications are not enabled for Elevate");
            }

            // Launched by a toast (the app was not running): the toast's role goes straight to activation.
            var activation = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activation.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.AppNotification
                && activation.Data is Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs toast)
            {
                _notifier?.HandleLaunch(toast);
            }
            // Developer switches, for screenshots and smoke tests: `--flyout` opens the flyout at once,
            // `--show <settings|add-account|registration|configure|activation|bulk|add-tenant|discover|save-profile|manage-profiles|run-profile|decision>` opens one window, or the flyout on that page
            // (`access-packages` opens the flyout on the first tenant's packages),
            // `--no-refresh` never re-reads tenants, so a seeded state.json and roles-cache.json show as they are,
            // `--test-toast <seconds>` schedules one Extend toast that far out (quit the app to prove the OS delivers it).
            var args = Environment.GetCommandLineArgs();
            var testToast = Array.IndexOf(args, "--test-toast");
            if (testToast >= 0 && testToast + 1 < args.Length && int.TryParse(args[testToast + 1], out var seconds))
            {
                _notifier?.ScheduleTestToast(TimeSpan.FromSeconds(seconds));
            }

            if (args.Contains("--flyout", StringComparer.OrdinalIgnoreCase))
            {
                _flyout?.Show(_tray?.IconRect);
            }

            var show = Array.IndexOf(args, "--show");
            if (show >= 0 && show + 1 < args.Length)
            {
                ShowForDevelopment(args[show + 1]);
            }
        }
        catch (Exception e)
        {
            Log("Startup failed: " + e);
            model.StartupError = e.Message;
        }
    }

    /// <summary>
    /// The window a sign-in dialog should be parented to: the window that asked for it when one is
    /// open, else the flyout, else the tray's hidden window (a top-level window is all WAM needs).
    /// </summary>
    public IntPtr InteractionAnchor { get; set; }

    private IntPtr AnchorHandle()
    {
        if (InteractionAnchor != IntPtr.Zero)
        {
            return InteractionAnchor;
        }

        if (_flyout is { IsOpen: true })
        {
            return _flyout.Handle;
        }

        return _tray?.Handle ?? IntPtr.Zero;
    }

    /// <summary>
    /// Production wiring. The client id lives in AppSettings; when it is missing or unusable the
    /// flyout shows the setup state instead of a startup error.
    /// </summary>
    private AppModel Live(IExpiryNotifier notifier, IHotKeyCenter hotKeys)
    {
        var settings = new AppSettings();
        var http = new HttpClientAdapter();
        var cache = new TokenCache(settings.Directory);
        // One gate across every provider, so no two interactive sign-ins can run at the same time.
        var gate = new InteractiveGate();
        Func<IntPtr> anchor = AnchorHandle;
        var firstParty = new FirstPartyProviderRegistry(cache, gate, anchor);
        var pinned = new PinnedProviderRegistry(cache, gate, anchor);
        IOwnAppTokenProvider MakeOwnApp(string clientId) => new MsalTokenProvider(clientId, cache, gate, anchor);

        IOwnAppTokenProvider? ownApp = null;
        string? initError = null;
        if (settings.IsConfigured)
        {
            try
            {
                ownApp = MakeOwnApp(settings.ClientId);
            }
            catch (Exception e) when (e is PimException or InvalidOperationException)
            {
                initError = e is PimException pim ? pim.UserMessage : e.Message;
            }
        }

        var tokens = new CompositeTokenProvider(ownApp, firstParty, pinned);
        var model = new AppModel(tokens, http, new AppStateStore(), notifier, new NetworkMonitor(), settings,
            firstParty, ownApp, MakeOwnApp, hotKeys, pinned, new RunKeyStartupRegistration(), cache.Release);
        model.RefreshDisabled = Environment.GetCommandLineArgs().Contains("--no-refresh", StringComparer.OrdinalIgnoreCase);
        if (initError is not null)
        {
            model.Notice = $"Could not initialise sign-in with the saved client ID: {initError}. Check it in Settings.";
            model.LogError($"Sign-in setup: {initError}");
        }

        return model;
    }

    private void ShowForDevelopment(string name)
    {
        var model = Model!;
        var identity = model.Identities.FirstOrDefault();
        var tenant = model.State.Tenants.FirstOrDefault();
        switch (name.ToLowerInvariant())
        {
            case "settings":
                OpenSettings();
                break;
            // settings-accounts, settings-registration, ...: one page of Settings, for screenshots.
            case var page when page.StartsWith("settings-", StringComparison.Ordinal)
                && Enum.TryParse<SettingsSection>(page["settings-".Length..], ignoreCase: true, out var section):
                OpenSettings(section);
                break;
            case "add-account":
                OpenAddAccount();
                break;
            case "configure" when tenant is not null:
                OpenConfigureRoles(tenant.Key);
                break;
            case "access-packages" when tenant is not null:
                model.OpenAccessPackages(tenant.Key);
                _flyout?.Show(_tray?.IconRect);
                break;
            case "activation" when tenant is not null:
                OpenActivation((RoleKey[])[.. model.RolesFor(tenant.Key).Take(1).Select(r => r.Key)]);
                break;
            case "bulk" when tenant is not null:
                OpenActivation((RoleKey[])[.. model.Roles.Values.SelectMany(r => r).Take(3).Select(r => r.Key)]);
                break;
            case "registration" when identity is not null:
                OpenChangeRegistration(identity.Id);
                break;
            case "add-tenant" when identity is not null:
                OpenAddTenant(identity.Id);
                break;
            case "discover" when identity is not null:
                OpenDiscoverTenants(identity.Id);
                break;
            case "save-profile" when tenant is not null:
                OpenSaveProfile((RoleKey[])[.. model.Roles.Values.SelectMany(r => r).Take(3).Select(r => r.Key)]);
                break;
            case "manage-profiles":
                OpenManageProfiles();
                break;
            case "run-profile" when model.Profiles.Count > 0:
                model.RequestRun(model.Profiles[0].Id);
                OpenRunProfile(model.Profiles[0].Id);
                break;
            case "decision" when model.ApprovalsOrdered.Count > 0:
                OpenDecision(model.ApprovalsOrdered[0].Key);
                break;
            case "review":
                // After Show: opening the panel starts it on Active.
                _flyout?.Show(_tray?.IconRect);
                model.OpenReview();
                break;
            default:
                Log("Nothing to show for --show " + name);
                break;
        }
    }

    private void UpdateTray()
    {
        if (Model is null || _tray is null)
        {
            return;
        }

        var status = PanelStatus.Compute(Model.Active.Values, Model.Clock);
        var approvals = Model.PendingApprovalCount;
        if (status == _drawnStatus && approvals == _drawnApprovals)
        {
            return;
        }

        _drawnStatus = status;
        _drawnApprovals = approvals;
        _tray.SetIcon(TrayIconRenderer.Render(status, approvals));
    }

    private void OnTrayMenu(TrayMenuItem item)
    {
        switch (item)
        {
            case TrayMenuItem.Open:
                _flyout?.Show(_tray?.IconRect);
                break;
            case TrayMenuItem.Settings:
                OpenSettings();
                break;
            case TrayMenuItem.Quit:
                Quit();
                break;
            default:
                break;
        }
    }

    // MARK: Windows

    /// <summary>The open secondary windows, one per kind (and per activation key set), so a repeat request fronts the existing one.</summary>
    private readonly Dictionary<string, Window> _windows = new(StringComparer.Ordinal);

    private void Open(string key, Func<Window> create)
    {
        _flyout?.Hide();
        if (_windows.TryGetValue(key, out var existing))
        {
            DialogWindows.Front(existing);
            return;
        }

        var window = create();
        ThemeController.Register(window);
        _windows[key] = window;
        window.Closed += (_, _) => _windows.Remove(key);
        window.Activate();
        DialogWindows.Front(window);
    }

    /// <summary>Settings is a destination in the flyout, not a window: select it and make sure the flyout is showing.</summary>
    public void OpenSettings(SettingsSection section = SettingsSection.General)
    {
        Model!.OpenSettings(section);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    /// <summary>The flyout at Settings → Accounts → Add account.</summary>
    /// <summary>
    /// The native Save As dialog over the flyout, which stays open behind it so the step underneath
    /// is still there on return. Null when cancelled.
    /// </summary>
    public async Task<string?> PickSaveFileAsync(string suggestedName, bool encrypted)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName),
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
        };
        picker.FileTypeChoices.Add(encrypted ? "Encrypted Elevate configuration" : "Elevate configuration", [encrypted ? ".elevate" : ".json"]);
        return (await PickAsync(picker, p => p.PickSaveFileAsync().AsTask()))?.Path;
    }

    /// <summary>The native Open dialog for one .elevate or .json file. Null when cancelled.</summary>
    public async Task<string?> PickOpenFileAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".elevate");
        picker.FileTypeFilter.Add(".json");
        return (await PickAsync(picker, p => p.PickSingleFileAsync().AsTask()))?.Path;
    }

    private async Task<Windows.Storage.StorageFile?> PickAsync<T>(T picker, Func<T, Task<Windows.Storage.StorageFile?>> pick)
        where T : class
    {
        // One dialog at a time: a second click while one is up must not open another.
        if (_flyout is null || _flyout.HoldOpen)
        {
            return null;
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_flyout));
        _flyout.HoldOpen = true;
        try
        {
            return await pick(picker);
        }
        finally
        {
            _flyout.HoldOpen = false;
        }
    }

    public void OpenAddAccount(SignInMethod? preselected = null)
    {
        Model!.OpenAddAccount(preselected);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    public void OpenActivation(IReadOnlyList<RoleKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            return;
        }

        // Several roles: a step on the flyout's review page, over a selection of exactly those.
        if (keys.Count > 1)
        {
            OpenSelectionStep(SelectionStep.Activate, keys);
            return;
        }

        // A single role that is not listed (its tenant has not been read yet) has no form to show.
        if (Model?.Role(keys[0]) is null)
        {
            return;
        }

        // One activation window at a time: a new request replaces the old one.
        var wanted = "activate:" + string.Join("|", keys);
        foreach (var (key, window) in _windows.Where(p => p.Key.StartsWith("activate:", StringComparison.Ordinal) && p.Key != wanted).ToList())
        {
            window.Close();
        }

        Open(wanted, () => new ActivationWindow(Model!, keys));
    }

    /// <summary>The flyout on the tenant, at its Known roles page.</summary>
    public void OpenConfigureRoles(TenantKey tenantKey)
    {
        Model!.OpenKnownRoles(tenantKey);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    /// <summary>Moves one account between the Settings registration and one of its own.</summary>
    /// <summary>The flyout at Settings → Accounts → the account's App registration.</summary>
    public void OpenChangeRegistration(string identityId)
    {
        Model!.OpenRegistrationChange(identityId);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    /// <summary>Add tenant and discovery are pages of Settings' Accounts, scoped to the one account.</summary>
    public void OpenAddTenant(string identityId) => OpenAccountPage(new AccountPage.AddTenant(identityId));

    public void OpenDiscoverTenants(string identityId) => OpenAccountPage(new AccountPage.Discover(identityId));

    private void OpenAccountPage(AccountPage page)
    {
        Model!.OpenAccountPage(page);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    public void OpenSaveProfile(IReadOnlyList<RoleKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            return;
        }

        OpenSelectionStep(SelectionStep.SaveProfile, keys);
    }

    /// <summary>A step on the review page, from outside the flyout: the keys become the selection it acts on.</summary>
    private void OpenSelectionStep(SelectionStep step, IReadOnlyList<RoleKey> keys)
    {
        var model = Model!;
        model.SelectMode = true;
        model.Selection.Clear();
        model.Selection.UnionWith(keys);
        model.OpenSelectionStep(step);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    /// <summary>The flyout at the profile library, or at <paramref name="profileId"/>'s editor when given.</summary>
    public void OpenManageProfiles(Guid? profileId = null)
    {
        Model!.OpenProfiles(profileId);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    public void OpenRunProfile(Guid profileId) => Open("run-profile:" + profileId, () => new RunProfileWindow(Model!, profileId));

    /// <summary>The flyout on the profile, at its Deactivate roles page.</summary>
    public void OpenProfileDeactivation(Guid profileId)
    {
        Model!.OpenProfileDeactivation(profileId);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    /// <summary>The flyout on To review, at this request's review page.</summary>
    public void OpenDecision(ApprovalKey request)
    {
        Model!.OpenReview(request);
        Model.OpenRequestReview(request);
        if (_flyout is { IsOpen: false })
        {
            _flyout.Show(_tray?.IconRect);
        }
    }

    public void Quit()
    {
        _flyout?.Hide();
        foreach (var window in _windows.Values.ToList())
        {
            window.Close();
        }

        _tray?.Dispose();
        _tray = null;
        _notifier?.Dispose();
        _notifier = null;
        Model?.Dispose();
        Exit();
    }
}
