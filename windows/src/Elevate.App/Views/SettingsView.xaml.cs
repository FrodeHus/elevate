using System.Text;
using Elevate.App.Services;
using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Discovery;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Elevate.App.Views;

/// <summary>
/// Settings in the flyout's main view: one scrolling page per section, picked in the sidebar.
/// Accounts lists every account with its tenants and hosts tenant discovery; App registration
/// keeps a draft apart from the saved default and applies it only after review. Port of the macOS
/// <c>SettingsView</c>.
/// </summary>
public sealed partial class SettingsView : UserControl
{
    private sealed record ProfileOption(Guid? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private readonly AppModel _model;
    private bool _syncingToggle;
    private bool _syncingHotKey;
    private SettingsSection? _shown;
    private string? _shownDiscover;
    private bool _shownSharedApp;
    private string? _shownAddTenant;
    private bool _addingTenant;
    private string _accountsSignature = string.Empty;

    // Reset Elevate's review: the summary on screen is the one a press confirms.
    private bool _shownReview;
    private TransferPage _shownTransfer;
    private ResetInventory? _shownInventory;
    private CacheClearOutcome? _shownOutcome;
    private bool _shownClearing;

    // The accounts the review box listed; a change is applied only while they still hold.
    private IReadOnlyList<string> _reviewed = [];
    private bool _draftUsable;

    // Discover tenants, for one account.
    private string? _discoverFor;
    private IReadOnlyList<DiscoveredTenant>? _found;
    private string? _discoverError;
    private bool _discovering;
    private bool _tracking;
    private string _discoverSignature = string.Empty;
    private readonly HashSet<string> _chosen = [];
    private Dictionary<string, string> _failures = [];

    public SettingsView(AppModel model)
    {
        InitializeComponent();
        _model = model;
        LoopbackUri.Text = AppSettings.LoopbackRedirectUri;
        QuickStartShared.Content = SharedAppConsent.QuickStartLabel;
        SharedAppMessage.Text = SharedAppConsent.Message;
        SharedAppGuide.NavigateUri = DocsLinks.AppRegistration;
        UseSharedApp.Content = SharedAppConsent.ConfirmLabel;
        VersionName.Text = AboutVersion.Text = $"Elevate {BuildInfo.Version}";
        // The final destructive verb in the critical fill; Cancel stays neutral.
        foreach (var state in (string[])["", "PointerOver", "Pressed"])
        {
            ResetConfirm.Resources["AccentButtonBackground" + state] = Shell.ThemeController.Resource("ElevateCriticalBrush");
            ResetConfirm.Resources["AccentButtonForeground" + state] = Shell.ThemeController.Resource("ElevateOnPrimaryBrush");
        }

        Version.Text = VersionText();
        SyncStartup();
        SyncNotifications();
        SyncTheme();
        SyncHotKey();
        UpdateDraft();
        ApplyManaged();
        Sync();
        Loaded += (_, _) =>
        {
            _model.Changed -= OnModelChanged;
            _model.Changed += OnModelChanged;
            SyncNotifications();
            Sync();
        };
        Unloaded += (_, _) => _model.Changed -= OnModelChanged;
        // Rows built in code pick their brushes when drawn: a theme change redraws them.
        ActualThemeChanged += (_, _) => Sync();
    }

    private static Brush Res(string key) => (Brush)Shell.ThemeController.Resource(key);

    private static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private static TextBlock Line(string text, double size = 13, string brush = "ElevateTextBrush", bool semibold = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Res(brush),
        FontWeight = semibold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border Pill(string text) => new()
    {
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 1, 6, 1),
        BorderThickness = new Thickness(1),
        BorderBrush = Res("ElevateBorderBrush"),
        VerticalAlignment = VerticalAlignment.Center,
        Child = Line(text, 11, "ElevateMutedBrush"),
    };

    private static string VersionText()
    {
        var build = BuildInfo.Build.Length > 7 ? BuildInfo.Build[..7] : BuildInfo.Build;
        return $"Current version ({build}) · {BuildInfo.SigningDescription}";
    }

    private void OnModelChanged(object? sender, EventArgs e) => Sync();

    /// <summary>Shows the page the model names and brings what it shows up to date.</summary>
    private void Sync()
    {
        var section = _model.SettingsSection;
        SyncSetup(section);
        var discover = section == SettingsSection.Accounts ? _model.SettingsDiscover : null;
        var addTenant = section == SettingsSection.Accounts && _model.AccountPage is AccountPage.AddTenant a ? a.IdentityId : null;
        var sharedApp = section == SettingsSection.Registration && _model.ReviewingSharedApp;
        var transfer = _model.TransferPage;
        SyncTransfer(transfer);
        var review = section == SettingsSection.General && _model.ResetPhase == ResetPhase.Review && transfer == TransferPage.None;
        if (section != _shown || discover != _shownDiscover || addTenant != _shownAddTenant || sharedApp != _shownSharedApp || review != _shownReview)
        {
            var leftReview = _shownReview && !review && section == SettingsSection.General && transfer == TransferPage.None;
            _shown = section;
            _shownReview = review;
            _shownInventory = null;
            _shownDiscover = discover;
            _shownSharedApp = sharedApp;
            if (addTenant != _shownAddTenant)
            {
                _shownAddTenant = addTenant;
                ShowAddTenant(addTenant);
            }

            GeneralPage.Visibility = Vis(section == SettingsSection.General && !review);
            ResetReviewPage.Visibility = ResetFooter.Visibility = Vis(review);
            // Cancel first, so Enter on the initial focus cancels; back on the link that opened it afterwards.
            if (review)
            {
                DispatcherQueue.TryEnqueue(() => ResetCancel.Focus(FocusState.Programmatic));
            }
            else if (leftReview)
            {
                DispatcherQueue.TryEnqueue(() => ResetLink.Focus(FocusState.Programmatic));
            }

            AccountsPage.Visibility = Vis(section == SettingsSection.Accounts && discover is null && addTenant is null);
            AddTenantPage.Visibility = AddTenantFooter.Visibility = Vis(addTenant is not null);
            DiscoverPage.Visibility = DiscoverFooter.Visibility = Vis(discover is not null);
            RegistrationPage.Visibility = Vis(section == SettingsSection.Registration && !sharedApp);
            SharedAppPage.Visibility = SharedAppFooter.Visibility = Vis(sharedApp);
            ShortcutPage.Visibility = Vis(section == SettingsSection.Shortcut);
            OrganizationPage.Visibility = Vis(section == SettingsSection.Organization);
            AboutPage.Visibility = Vis(section == SettingsSection.About);
            Scroll.ChangeView(null, 0, null, disableAnimation: true);
            _discoverFor = discover;
            if (discover is not null)
            {
                StartDiscover(discover);
            }
        }

        UpdateOperations();
        // The profile list changes under the picker when profiles are added or deleted elsewhere.
        var ids = HotKeyProfile.Items.OfType<ProfileOption>().Select(o => o.Id).ToList();
        if (!ids.SequenceEqual(new Guid?[] { null }.Concat(_model.Profiles.Select(p => (Guid?)p.Id))))
        {
            SyncHotKey();
        }

        switch (section)
        {
            case SettingsSection.General when review:
                UpdateReview();
                break;
            case SettingsSection.General:
                UpdateGeneral();
                break;
            case SettingsSection.Accounts when discover is null:
                DrawAccounts();
                break;
            case SettingsSection.Accounts:
                DrawDiscover(force: false);
                break;
            case SettingsSection.Registration:
                UpdateRegistration();
                break;
        }
    }

    /// <summary>Export or Import configuration over General; on the way out, focus returns to the row that opened it.</summary>
    private void SyncTransfer(TransferPage page)
    {
        if (page == TransferPage.None)
        {
            if (_shownTransfer != TransferPage.None && _model.ResetPhase == ResetPhase.None && _model.SettingsSection == SettingsSection.General)
            {
                var row = _shownTransfer == TransferPage.Export ? ExportRow : ImportRow;
                DispatcherQueue.TryEnqueue(() => row.Focus(FocusState.Programmatic));
            }

            TransferHost.Content = null;
        }
        else
        {
            TransferHost.Content ??= new TransferView(_model);
            ((TransferView)TransferHost.Content).Sync();
        }

        _shownTransfer = page;
        TransferHost.Visibility = Vis(TransferHost.Content is not null);
    }

    private void OnOpenExport(object sender, RoutedEventArgs e) => _model.OpenExport();

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        // The model refuses while another recovery action runs; the dialog is not even shown then.
        if (_model.TransferBusy || _model.ClearingCache)
        {
            return;
        }

        if (await App.Current.PickOpenFileAsync() is { } path)
        {
            await _model.OpenImportFileAsync(path);
        }
    }

    private void OnExportSavedClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
        {
            _model.DismissExportSaved();
        }
    }

    /// <summary>Add account or an account's App registration, each over Settings → Accounts.</summary>
    private void SyncSetup(SettingsSection section)
    {
        var accounts = section == SettingsSection.Accounts;
        // An account's page opened meanwhile sits over Add account; backing out of it returns there.
        if (accounts && _model.AccountPage is null && _model.AddAccountDraft is { } add)
        {
            if ((SetupHost.Content as AddAccountContent)?.Draft != add)
            {
                SetupHost.Content = new AddAccountContent(_model, add);
            }
        }
        else if (accounts && _model.AccountPage is AccountPage.Registration && _model.RegistrationDraft is { } registration)
        {
            if ((SetupHost.Content as ChangeRegistrationContent)?.Draft != registration)
            {
                SetupHost.Content = new ChangeRegistrationContent(_model, registration);
            }
        }
        else
        {
            SetupHost.Content = null;
        }

        SetupHost.Visibility = Vis(SetupHost.Content is not null);
        // The pages underneath leave the tab order and the accessibility tree while covered.
        Scroll.Visibility = Vis(SetupHost.Content is null);
    }

    // MARK: General

    /// <summary>"Managed", "Shared Elevate app", "Custom registration" or "Not set".</summary>
    private string RegistrationName =>
        _model.Settings.IsClientIdManaged ? "Managed"
        : _model.UsesSharedApp ? "Shared Elevate app"
        : _model.Settings.ClientId.Length == 0 ? "Not set" : "Custom registration";

    private void UpdateGeneral()
    {
        var n = _model.Identities.Count;
        AccountsValue.Text = $"{n} account{(n == 1 ? "" : "s")}";
        RegistrationValue.Text = RegistrationName;
        ShortcutValue.Text = _model.Settings.HotKey?.Display ?? "Not set";
        ManagedNote.Visibility = Vis(!_model.Managed.IsEmpty);
        CheckUpdates.Visibility = Vis(!_model.Settings.UpdateCheckDisabled);
        UpdatesManaged.Visibility = Vis(_model.Settings.UpdateCheckDisabled);
        UpdateDataRecovery();
    }

    // MARK: Data & recovery

    private void UpdateDataRecovery()
    {
        var clearing = _model.ClearingCache;
        ClearCache.Content = clearing ? AppModel.ClearingLabel : "Clear cache";
        // One recovery action at a time.
        var busy = clearing || _model.TransferBusy;
        ClearCache.IsEnabled = !busy;
        ResetLink.IsEnabled = !busy;
        ImportRow.IsEnabled = !busy;
        ExportRow.IsEnabled = !busy && _model.CanExport;
        ExportDetail.Text = _model.CanExport ? "Save accounts, tenants, profiles and preferences." : "Unavailable because saved data can't be read.";
        if (ExportSavedBar.IsOpen != _model.ExportSaved)
        {
            ExportSavedBar.Message = _model.ExportSavedEncrypted ? AppModel.ExportSavedHint : string.Empty;
            ExportSavedBar.IsOpen = _model.ExportSaved;
        }

        if (clearing && !_shownClearing)
        {
            // Announced once, when it starts.
            Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(ClearCache)?.RaiseNotificationEvent(
                Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationKind.ActionCompleted,
                Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationProcessing.ImportantMostRecent, AppModel.ClearingLabel, "elevate-clear-cache");
        }

        _shownClearing = clearing;
        var outcome = _model.CacheOutcome;
        if (outcome == _shownOutcome)
        {
            return;
        }

        _shownOutcome = outcome;
        var failed = outcome == CacheClearOutcome.Failed;
        CacheFailed.IsOpen = failed;
        CacheMessage.Text = outcome is { } o && !failed ? AppModel.Message(o) : string.Empty;
        CacheMessage.Visibility = Vis(CacheMessage.Text.Length > 0);
    }

    private async void OnClearCache(object sender, RoutedEventArgs e) => await _model.ClearCacheAsync();

    private void OnCacheFailedClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
        {
            _model.DismissCacheOutcome();
        }
    }

    private void OnOpenResetReview(object sender, RoutedEventArgs e) => _model.OpenResetReview();

    private void OnResetCancel(object sender, RoutedEventArgs e) => _model.CancelResetReview();

    /// <summary>Redraws the summary when what it counts changes; a press then confirms the new one.</summary>
    private void UpdateReview()
    {
        ResetErrorText.Text = _model.ResetError ?? string.Empty;
        ResetErrorText.Visibility = Vis(_model.ResetError is not null);
        ResetExport.Visibility = Vis(_model.CanExport);
        ResetExportUnavailable.Visibility = Vis(!_model.CanExport);
        ResetExportSaved.Visibility = Vis(_model.ResetExportSavedShown);
        var inventory = _model.ResetInventory;
        if (inventory == _shownInventory)
        {
            return;
        }

        _shownInventory = inventory;
        ResetGroups.Children.Clear();
        foreach (var group in inventory.Groups)
        {
            ResetGroups.Children.Add(Line("• " + group, wrap: true));
        }

        ResetUnreadable.Text = inventory.Readable ? string.Empty : ResetInventory.UnreadableNote;
        ResetUnreadable.Visibility = Vis(!inventory.Readable);
        ResetWarnings.Children.Clear();
        foreach (var warning in inventory.Warnings)
        {
            ResetWarnings.Children.Add(Line(warning, 12, "ElevateMutedBrush", wrap: true));
        }
    }

    private async void OnResetConfirm(object sender, RoutedEventArgs e)
    {
        if (_shownInventory is not { } reviewed)
        {
            return;
        }

        ResetConfirm.IsEnabled = false;
        try
        {
            await _model.ConfirmResetAsync(reviewed);
        }
        finally
        {
            ResetConfirm.IsEnabled = true;
        }
    }

    private void OnOpenAccounts(object sender, RoutedEventArgs e) => _model.OpenSettings(SettingsSection.Accounts);

    private void OnOpenRegistration(object sender, RoutedEventArgs e) => _model.OpenSettings(SettingsSection.Registration);

    private void OnOpenShortcut(object sender, RoutedEventArgs e) => _model.OpenSettings(SettingsSection.Shortcut);

    /// <summary>Mirrors the privacy choice and Windows' own notification switch; read again whenever the page shows.</summary>
    private void SyncNotifications()
    {
        _syncingToggle = true;
        HideNotificationDetails.IsOn = _model.Settings.HideNotificationDetails;
        _syncingToggle = false;
        NotificationsOff.Visibility = App.Current.NotificationsEnabled ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnHideNotificationDetailsToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingToggle)
        {
            return;
        }

        await _model.SetHideNotificationDetailsAsync(HideNotificationDetails.IsOn);
    }

    private static readonly string[] ThemeSummaries =
    [
        "Match the Windows app mode, and follow it when it changes.",
        "Keep Elevate light when Windows switches to dark mode.",
        "Keep Elevate dark when Windows switches to light mode.",
        "Use soft shadows and recessed controls.",
    ];

    /// <summary>Mirrors the theme choice; programmatic updates do not count as the user picking.</summary>
    private void SyncTheme()
    {
        _syncingToggle = true;
        var theme = _model.Settings.Theme;
        ThemePicker.SelectedIndex = (int)theme;
        ThemeSummary.Text = ThemeSummaries[(int)theme];
        NeumorphismAppearance.SelectedIndex = (int)_model.Settings.NeumorphismAppearance;
        NeumorphismAppearance.Visibility = theme == AppTheme.Neumorphism ? Visibility.Visible : Visibility.Collapsed;
        _syncingToggle = false;
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingToggle || ThemePicker.SelectedIndex < 0)
        {
            return;
        }

        _model.Settings.Theme = (AppTheme)ThemePicker.SelectedIndex;
        SyncTheme();
        // The theme flip rebuilds nothing here; keep the keyboard on the picker.
        ThemePicker.Focus(FocusState.Programmatic);
    }

    private void OnNeumorphismAppearanceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingToggle || NeumorphismAppearance.SelectedIndex < 0)
        {
            return;
        }

        _model.Settings.NeumorphismAppearance = (ThemeAppearance)NeumorphismAppearance.SelectedIndex;
    }

    private void SyncStartup()
    {
        _syncingToggle = true;
        RunAtLogin.IsOn = StartupRegistration.IsEnabled;
        _syncingToggle = false;
    }

    private void OnRunAtLoginToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingToggle)
        {
            return;
        }

        StartupError.Visibility = Visibility.Collapsed;
        try
        {
            StartupRegistration.Set(RunAtLogin.IsOn);
        }
        catch (Exception ex)
        {
            StartupError.Text = ex.Message;
            StartupError.Visibility = Visibility.Visible;
            _model.LogError("Start with sign-in: " + ex.Message);
            // The switch goes back to what is actually registered.
            SyncStartup();
        }
    }

    private void UpdateOperations()
    {
        HotKeyError.Text = _model.HotKeyError ?? string.Empty;
        HotKeyError.Visibility = Vis(_model.HotKeyError is not null);
        UpdateMessage.Text = _model.UpdateCheckMessage ?? string.Empty;
        UpdateMessage.Visibility = Vis(_model.UpdateCheckMessage is not null);
        BootstrapError.Message = _model.StartupError ?? string.Empty;
        BootstrapError.IsOpen = _model.StartupError is not null;
    }

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        CheckUpdates.IsEnabled = false;
        Checking.IsActive = true;
        Checking.Visibility = Visibility.Visible;
        try
        {
            await _model.CheckForUpdatesAsync(force: true);
        }
        finally
        {
            Checking.IsActive = false;
            Checking.Visibility = Visibility.Collapsed;
            CheckUpdates.IsEnabled = true;
            UpdateOperations();
        }
    }

    // MARK: Accounts

    private void OnAccountSearchChanged(object sender, TextChangedEventArgs e) => DrawAccounts();

    private void OnAddAccount(object sender, RoutedEventArgs e) => App.Current.OpenAddAccount();

    private string? TenantError(TenantContext tenant) => _model.TenantErrors.GetValueOrDefault(tenant.Key) ?? tenant.LastDiscoveryError;

    /// <summary>Rebuilds the account cards when anything they show has changed.</summary>
    private void DrawAccounts()
    {
        var accounts = _model.SettingsAccounts(AccountSearch.Text);
        var sb = new StringBuilder();
        sb.Append(_model.IsOnline).Append(Shell.ThemeController.IsDark).Append(_model.Identities.Count);
        foreach (var (identity, tenants) in accounts)
        {
            var id = identity.Id;
            sb.Append('|').Append(id).Append(identity.Upn).Append(identity.SignInMethod.DetailedName).Append(_model.NeedsSignIn(id))
                .Append(_model.IsAccountLoading(id)).Append(_model.SignInInFlight.Contains(id)).Append(_model.IsMethodAllowed(identity.SignInMethod))
                .Append(_model.CanChangeRegistration(identity)).Append(_model.TenantsFor(id).Count).Append(identity.State);
            foreach (var tenant in tenants)
            {
                sb.Append(';').Append(tenant.TenantId).Append(tenant.DisplayName).Append(tenant.Source).Append(_model.IsPinnedTenant(tenant.Key)).Append(TenantError(tenant));
            }
        }

        var signature = sb.ToString();
        if (signature == _accountsSignature)
        {
            return;
        }

        _accountsSignature = signature;
        Offline.Visibility = Vis(!_model.IsOnline);
        AccountList.Children.Clear();
        if (accounts.Count == 0)
        {
            AccountList.Children.Add(Line(
                _model.Identities.Count == 0 ? "No accounts yet. Add an account to see its tenants and roles." : "No matches. Try another search.",
                12, "ElevateMutedBrush", wrap: true));
            return;
        }

        foreach (var (identity, tenants) in accounts)
        {
            AccountList.Children.Add(AccountCard(identity, tenants));
        }
    }

    private static string RegistrationCaption(Identity identity) =>
        identity.SignInMethod.IsOwnApp && !identity.SignInMethod.IsPinned ? "Default registration"
        : identity.SignInMethod.IsPinned ? "Account-specific registration"
        : identity.SignInMethod.DisplayName;

    private StackPanel AccountCard(Identity identity, IReadOnlyList<TenantContext> tenants)
    {
        var id = identity.Id;
        var card = new StackPanel { Style = (Style)Resources["Card"] };
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var upn = Line(identity.Upn, semibold: true);
        upn.IsTextSelectionEnabled = true;
        titles.Children.Add(upn);
        var n = _model.TenantsFor(id).Count;
        titles.Children.Add(Line($"{RegistrationCaption(identity)} · {n} tenant{(n == 1 ? "" : "s")}", 12, "ElevateMutedBrush"));
        header.Children.Add(titles);
        if (_model.IsAccountLoading(id))
        {
            var ring = new ProgressRing { Width = 16, Height = 16, IsActive = true, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(ring, $"Refreshing {identity.Upn}");
            Grid.SetColumn(ring, 1);
            header.Children.Add(ring);
        }

        // The menu is built when opened: its confirmations need this view's XamlRoot, which exists only once loaded.
        var manage = new DropDownButton { Content = "Manage", VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(manage, $"Manage {identity.Upn}");
        manage.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            if (_model.CanChangeRegistration(identity))
            {
                menu.Items.Add(PanelMenus.Item(
                    identity.SignInMethod.IsOwnApp ? "Change app registration…" : "Upgrade to Entra app registration…",
                    () => App.Current.OpenChangeRegistration(id)));
            }

            menu.Items.Add(PanelMenus.Item("Sign out…", () => _ = PanelMenus.ConfirmSignOutAsync(_model, id, XamlRoot)));
            menu.ShowAt(manage);
        };
        Grid.SetColumn(manage, 2);
        header.Children.Add(manage);
        card.Children.Add(header);

        var needsSignIn = _model.NeedsSignIn(id);
        if (needsSignIn)
        {
            // The way back in sits with the account it is for.
            var allowed = _model.IsMethodAllowed(identity.SignInMethod);
            var warning = new Grid { ColumnSpacing = 8 };
            warning.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            warning.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            warning.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            warning.Children.Add(new FontIcon { Glyph = "\uE7BA", FontSize = 13, Foreground = Res("ElevateAttentionBrush"), VerticalAlignment = VerticalAlignment.Center });
            var setup = identity.State == AccountState.SetupRequired;
            var text = Line(!allowed ? AppModel.DisallowedMethodCaption
                : setup ? "Imported. Choose a sign-in method to connect this account."
                : identity.State == AccountState.Disconnected ? "Imported. Sign in to confirm this account."
                : "Sign in again to use this account.", 12, wrap: true);
            Grid.SetColumn(text, 1);
            warning.Children.Add(text);
            if (setup)
            {
                var setUp = new Button { Content = "Set up" };
                AutomationProperties.SetName(setUp, $"Set up, {identity.Upn}");
                setUp.Click += (_, _) => _model.OpenRegistrationChange(id);
                Grid.SetColumn(setUp, 2);
                warning.Children.Add(setUp);
            }
            else if (allowed)
            {
                var signIn = new Button { Content = "Sign in", IsEnabled = !_model.SignInInFlight.Contains(id) };
                AutomationProperties.SetName(signIn, $"Sign in, {identity.Upn}");
                signIn.Click += (_, _) => PanelMenus.RetrySignIn(_model, id);
                Grid.SetColumn(signIn, 2);
                warning.Children.Add(signIn);
            }

            card.Children.Add(warning);
        }

        card.Children.Add(new Border { Height = 1, Background = Res("ElevateDividerBrush") });
        var names = _model.TenantsFor(id).GroupBy(t => t.DisplayName).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var tenant in tenants)
        {
            card.Children.Add(TenantRow(identity, tenant, names.Contains(tenant.DisplayName)));
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var discover = new Button { Content = "Discover tenants…", IsEnabled = !needsSignIn };
        discover.Click += (_, _) => _model.AccountPage = new AccountPage.Discover(id);
        var add = new Button { Content = "Add tenant…", IsEnabled = !needsSignIn };
        add.Click += (_, _) => _model.AccountPage = new AccountPage.AddTenant(id);
        actions.Children.Add(discover);
        actions.Children.Add(add);
        card.Children.Add(actions);
        return card;
    }

    private Grid TenantRow(Identity identity, TenantContext tenant, bool duplicateName)
    {
        var row = new Grid { ColumnSpacing = 10, MinHeight = 36 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var mark = TenantMonogram.Create(tenant.DisplayName, tenant.TenantId, 22, tenant.LogoUrl, tenant.DarkLogoUrl);
        mark.VerticalAlignment = TenantError(tenant) is null ? VerticalAlignment.Center : VerticalAlignment.Top;
        row.Children.Add(mark);

        var body = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        title.Children.Add(Line(tenant.DisplayName));
        if (tenant.Source == TenantSource.Home)
        {
            title.Children.Add(Pill("Home"));
        }

        if (_model.IsPinnedTenant(tenant.Key))
        {
            title.Children.Add(Pill("Pinned"));
        }

        body.Children.Add(title);
        if (duplicateName)
        {
            // Two tenants of one account with the same name are told apart by id.
            var tenantId = Line(tenant.TenantId, 11, "ElevateMutedBrush");
            tenantId.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            body.Children.Add(tenantId);
        }

        if (TenantError(tenant) is { } error)
        {
            body.Children.Add(Line($"Could not be read · showing what was last read. {error}", 12, "ElevateAttentionBrush", wrap: true));
        }

        Grid.SetColumn(body, 1);
        row.Children.Add(body);

        var more = new Button
        {
            Style = (Style)Shell.ThemeController.Resource("SubtleButtonStyle"),
            Content = new FontIcon { Glyph = "\uE712", FontSize = 14 },
            Padding = new Thickness(8, 6, 8, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(more, $"Actions for {tenant.DisplayName}, {identity.Upn}");
        more.Click += (_, _) => PanelMenus.TenantMenu(_model, tenant, XamlRoot).ShowAt(more);
        Grid.SetColumn(more, 2);
        row.Children.Add(more);
        return row;
    }

    // MARK: Discover tenants

    private void StartDiscover(string identityId)
    {
        _found = null;
        _chosen.Clear();
        _failures = [];
        DiscoverSearch.Text = string.Empty;
        DiscoverHeading.Text = $"Tenants for {_model.Identity(identityId)?.Upn ?? identityId}";
        _ = LoadDiscoverAsync(identityId);
    }

    private async Task LoadDiscoverAsync(string identityId)
    {
        _discovering = true;
        _discoverError = null;
        DrawDiscover(force: true);
        IReadOnlyList<DiscoveredTenant>? found = null;
        string? error = null;
        if (!_model.IsOnline)
        {
            error = AppModel.OfflineDiscoveryMessage;
        }
        else
        {
            try
            {
                found = await _model.DiscoverTenantsAsync(identityId);
            }
            catch (Exception ex)
            {
                error = AppModel.Describe(ex);
            }
        }

        // The page moved on to another account, or closed, while this was read.
        if (_discoverFor != identityId)
        {
            return;
        }

        _found = found;
        _discoverError = error;
        _discovering = false;
        DrawDiscover(force: true);
    }

    private void OnDiscoverRetry(object sender, RoutedEventArgs e)
    {
        if (_discoverFor is { } id && !_discovering)
        {
            _ = LoadDiscoverAsync(id);
        }
    }

    private void OnDiscoverCancel(object sender, RoutedEventArgs e) => _model.CloseAccountPage();

    private void OnDiscoverSearchChanged(object sender, TextChangedEventArgs e) => DrawDiscover(force: true);

    /// <summary>Available tenants to tick, then those already tracked; the search narrows both and keeps what is ticked.</summary>
    private void DrawDiscover(bool force)
    {
        if (_discoverFor is not { } id)
        {
            return;
        }

        var tracked = _model.TenantsFor(id).ToDictionary(t => t.TenantId);
        var signature = string.Join(',', tracked.Keys.Order()) + Shell.ThemeController.IsDark;
        if (!force && signature == _discoverSignature)
        {
            return;
        }

        _discoverSignature = signature;
        _chosen.ExceptWith(tracked.Keys);
        var found = _found ?? [];
        var ready = !_discovering && _discoverError is null;
        DiscoverLoading.Visibility = Vis(_discovering);
        DiscoverFailed.Visibility = Vis(!_discovering && _discoverError is not null);
        DiscoverErrorText.Text = _discoverError ?? string.Empty;
        DiscoverEmpty.Visibility = Vis(ready && found.Count == 0);
        DiscoverResults.Visibility = Vis(ready && found.Count > 0);
        DiscoverRows.Children.Clear();
        if (ready && found.Count > 0)
        {
            var q = DiscoverSearch.Text.Trim();
            bool Has(string? text) => text?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;
            var matches = found.Where(t => q.Length == 0 || Has(t.DisplayName) || Has(t.TenantId) || Has(t.DefaultDomain)).ToList();
            var duplicates = found.GroupBy(t => t.DisplayName).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            string Caption(DiscoveredTenant t) =>
                t.DefaultDomain is { } domain ? duplicates.Contains(t.DisplayName) ? $"{domain} · {t.TenantId}" : domain : t.TenantId;

            var available = matches.Where(t => !tracked.ContainsKey(t.TenantId)).ToList();
            DiscoverRows.Children.Add(Line("Available", 12, "ElevateMutedBrush", semibold: true));
            if (available.Count == 0)
            {
                DiscoverRows.Children.Add(Line(
                    found.All(t => tracked.ContainsKey(t.TenantId)) ? "All of this account's tenants are tracked." : "No matches. Try another search.",
                    12, "ElevateMutedBrush", wrap: true));
            }

            foreach (var tenant in available)
            {
                DiscoverRows.Children.Add(AvailableRow(tenant, Caption(tenant)));
            }

            var already = matches.Where(t => tracked.ContainsKey(t.TenantId)).ToList();
            if (already.Count > 0)
            {
                var heading = Line("Already tracked", 12, "ElevateMutedBrush", semibold: true);
                heading.Margin = new Thickness(0, 8, 0, 0);
                DiscoverRows.Children.Add(heading);
                foreach (var tenant in already)
                {
                    var context = tracked[tenant.TenantId];
                    var row = new Grid { ColumnSpacing = 8, MinHeight = 36 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(Names(tenant.DisplayName, Caption(tenant), failure: null));
                    var pill = Pill(context.Source == TenantSource.Home ? "Home" : _model.IsPinnedTenant(context.Key) ? "Pinned" : "Tracked");
                    Grid.SetColumn(pill, 1);
                    row.Children.Add(pill);
                    DiscoverRows.Children.Add(row);
                }
            }
        }

        UpdateTrackButton();
    }

    private static StackPanel Names(string name, string caption, string? failure)
    {
        var names = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Line(name));
        names.Children.Add(Line(caption, 12, "ElevateMutedBrush"));
        if (failure is not null)
        {
            names.Children.Add(Line(failure, 12, "ElevateDangerBrush", wrap: true));
        }

        return names;
    }

    private CheckBox AvailableRow(DiscoveredTenant tenant, string caption)
    {
        // A tenant the organization does not permit says why instead of quietly doing nothing when ticked.
        var allowed = _model.IsTenantAllowed(tenant.TenantId);
        var failure = _failures.GetValueOrDefault(tenant.TenantId);
        var box = new CheckBox
        {
            Content = Names(tenant.DisplayName, allowed ? caption : AppModel.DisallowedTenantCaption, failure),
            IsChecked = _chosen.Contains(tenant.TenantId),
            IsEnabled = allowed && !_tracking,
            MinHeight = 36,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(box, failure is null ? tenant.DisplayName : $"{tenant.DisplayName}, {failure}");
        box.Checked += (_, _) =>
        {
            _chosen.Add(tenant.TenantId);
            UpdateTrackButton();
        };
        box.Unchecked += (_, _) =>
        {
            _chosen.Remove(tenant.TenantId);
            UpdateTrackButton();
        };
        return box;
    }

    /// <summary>Counts everything ticked, including rows the search hides; after a partial failure it retries only what failed.</summary>
    private void UpdateTrackButton()
    {
        var n = _chosen.Count;
        var retry = _failures.Count > 0 && _chosen.SetEquals(_failures.Keys);
        TrackButton.Content = n == 0 ? "Track tenants" : retry ? $"Retry {n} failed" : $"Track {n} tenant{(n == 1 ? "" : "s")}";
        TrackButton.IsEnabled = n > 0 && !_tracking && !_discovering;
        Tracking.IsActive = _tracking;
        Tracking.Visibility = Vis(_tracking);
    }

    private async void OnTrack(object sender, RoutedEventArgs e)
    {
        if (_discoverFor is not { } id || _tracking || _chosen.Count == 0)
        {
            return;
        }

        _tracking = true;
        DrawDiscover(force: true);
        IReadOnlyDictionary<string, string> failures;
        try
        {
            failures = await _model.TrackDiscoveredAsync(id, _chosen.ToArray());
        }
        catch (Exception ex)
        {
            failures = _chosen.ToDictionary(t => t, _ => AppModel.Describe(ex));
        }

        _tracking = false;
        if (_discoverFor != id)
        {
            return;
        }

        // What failed stays ticked, each with its reason, so the button retries only those.
        _failures = new Dictionary<string, string>(failures);
        _chosen.Clear();
        _chosen.UnionWith(failures.Keys);
        if (failures.Count == 0)
        {
            _model.CloseAccountPage();
            return;
        }

        DrawDiscover(force: true);
    }

    // MARK: Add tenant

    /// <summary>A fresh page for each account it is opened for.</summary>
    private void ShowAddTenant(string? identityId)
    {
        if (identityId is null)
        {
            return;
        }

        AddTenantAccount.Text = _model.Identity(identityId)?.Upn ?? identityId;
        AddTenantInput.Text = string.Empty;
        AddTenantError.Visibility = Visibility.Collapsed;
        UpdateAddTenant();
        DispatcherQueue.TryEnqueue(() => AddTenantInput.Focus(FocusState.Programmatic));
    }

    private void UpdateAddTenant()
    {
        AddTenantButton.IsEnabled = !_addingTenant && AddTenantInput.Text.Trim().Length > 0;
        AddTenantCancel.IsEnabled = AddTenantInput.IsEnabled = !_addingTenant;
        AddingTenant.IsActive = _addingTenant;
        AddingTenant.Visibility = Vis(_addingTenant);
    }

    private void OnAddTenantChanged(object sender, TextChangedEventArgs e)
    {
        AddTenantError.Visibility = Visibility.Collapsed;
        UpdateAddTenant();
    }

    private void OnAddTenantKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            OnAddTenant(sender, e);
        }
    }

    private void OnAddTenantCancel(object sender, RoutedEventArgs e) => _model.CloseAccountPage();

    private async void OnAddTenant(object sender, RoutedEventArgs e)
    {
        var input = AddTenantInput.Text.Trim();
        if (_addingTenant || input.Length == 0 || _model.AccountPage is not AccountPage.AddTenant page)
        {
            return;
        }

        _addingTenant = true;
        AddTenantError.Visibility = Visibility.Collapsed;
        UpdateAddTenant();
        try
        {
            await _model.AddTenantAsync(page.IdentityId, input);
            // Only if this page is still the one on screen: never back out of something opened meanwhile.
            if (_model.AccountPage == page)
            {
                _model.CloseAccountPage();
            }
        }
        catch (Exception ex)
        {
            AddTenantError.Text = AppModel.Describe(ex);
            AddTenantError.Visibility = Visibility.Visible;
        }
        finally
        {
            _addingTenant = false;
            UpdateAddTenant();
        }
    }

    // MARK: App registration

    private void UpdateRegistration()
    {
        var settings = _model.Settings;
        var managed = settings.IsClientIdManaged;
        var shared = _model.UsesSharedApp && settings.ClientId.Length > 0;
        CurrentName.Text = RegistrationName;
        CurrentId.Text = settings.ClientId;
        CurrentId.Visibility = Vis(settings.ClientId.Length > 0);
        NoSla.Visibility = Vis(shared);
        GrantConsent.Visibility = Vis(shared && _model.SharedAppAdminConsentUrl() is not null);
        ClientIdManaged.Visibility = Vis(managed);
        ManagedExplanation.Text = $"{_model.Branding?.OrganizationName ?? "Your organization"} set this registration. It cannot be changed here, and accounts cannot use a registration of their own.";
        ChangeCard.Visibility = Vis(!managed);
        SyncChangeEnabled();
    }

    /// <summary>Change registration waits for requests in flight, which the change would throw away; says so rather than greying out silently.</summary>
    private void SyncChangeEnabled()
    {
        var busy = _model.IsRequestInFlight;
        ChangeRegistration.IsEnabled = _draftUsable && !busy;
        ChangeBusy.Visibility = Vis(_draftUsable && busy);
    }

    /// <summary>
    /// The draft against the saved default: a malformed or unchanged id cannot be applied, and a
    /// usable one shows who has to sign in again before the button does anything.
    /// </summary>
    private void UpdateDraft()
    {
        var draft = Draft.Text.Trim();
        var valid = AppSettings.IsValidClientId(draft);
        var unchanged = valid && SignInMethod.NormalizeClientId(draft) == SignInMethod.NormalizeClientId(_model.Settings.ClientId);
        DraftHint.Text = unchanged ? "That is already the default registration" : "Enter the application (client) ID as a GUID";
        DraftHint.Visibility = Vis(draft.Length > 0 && (!valid || unchanged));
        var usable = _draftUsable = valid && !unchanged;
        SyncChangeEnabled();
        CancelDraft.IsEnabled = draft.Length > 0;
        ReviewBox.Visibility = Vis(usable);
        var saved = _model.Settings.ClientId;
        BrokerUri.Text = AppSettings.BrokerRedirectUri(valid ? draft : AppSettings.IsValidClientId(saved) ? saved : "{client id}");
        RedirectCaption.Text = SignInMethod.NormalizeClientId(valid ? draft : saved) == SignInMethod.NormalizeClientId(AppSettings.SharedClientId)
            ? "The shared registration already lists these redirect URIs."
            : "Register both under the Mobile and desktop applications platform, and add the Graph PIM permissions listed in the app registration guide.";
        if (!usable)
        {
            return;
        }

        var affected = _model.DefaultRegistrationAccounts;
        _reviewed = affected.Select(i => i.Id).ToArray();
        ReviewTitle.Text = affected.Count == 0
            ? "No account needs to sign in again"
            : $"{affected.Count} account{(affected.Count == 1 ? "" : "s")} will need to sign in again";
        ReviewAccounts.Children.Clear();
        foreach (var identity in affected)
        {
            ReviewAccounts.Children.Add(Line(identity.Upn, 12));
        }
    }

    private void OnDraftChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox box && AppSettings.PastedClientId(box.Text) is var id && id != box.Text)
        {
            // Setting the text raises this again with the clean id.
            box.Text = id;
            box.SelectionStart = id.Length;
            return;
        }

        SaveError.IsOpen = false;
        // Clearing the draft after a save raises this too, and must not take the confirmation away.
        if (Draft.Text.Length > 0)
        {
            Saved.Visibility = Visibility.Collapsed;
        }

        UpdateDraft();
    }

    private void OnCancelDraft(object sender, RoutedEventArgs e) => Draft.Text = string.Empty;

    /// <summary>A page of its own rather than a dialog, like the rest of the panel's flows.</summary>
    private void OnQuickStartShared(object sender, RoutedEventArgs e) => _model.ReviewingSharedApp = true;

    private void OnSharedAppCancel(object sender, RoutedEventArgs e) => _model.ReviewingSharedApp = false;

    /// <summary>The shared registration only fills the draft: it goes through the same review as a typed id.</summary>
    private void OnUseSharedApp(object sender, RoutedEventArgs e)
    {
        Draft.Text = AppSettings.SharedClientId;
        _model.ReviewingSharedApp = false;
    }

    private void OnChangeRegistration(object sender, RoutedEventArgs e)
    {
        try
        {
            var affected = _reviewed.Count;
            if (!_model.ChangeDefaultRegistration(Draft.Text, _reviewed))
            {
                // The list the user saw no longer holds: show the new one and ask again.
                UpdateDraft();
                SaveError.Message = "The accounts this affects changed. Check the list and press Change registration again.";
                SaveError.IsOpen = true;
                return;
            }

            Draft.Text = string.Empty;
            UpdateRegistration();
            if (affected > 0)
            {
                // The accounts that now need to sign in are on the Accounts page.
                _model.OpenSettings(SettingsSection.Accounts);
                return;
            }

            Saved.Text = _model.Identities.Count == 0 ? "Saved. Add your accounts with Add account." : "Saved.";
            Saved.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is PimException or InvalidOperationException)
        {
            SaveError.Message = AppModel.Describe(ex);
            SaveError.IsOpen = true;
        }
    }

    private void OnGrantSharedConsent(object sender, RoutedEventArgs e)
    {
        if (_model.SharedAppAdminConsentUrl() is { } url)
        {
            _ = Windows.System.Launcher.LaunchUriAsync(url);
        }
    }

    private void OnCopyUris(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(BrokerUri.Text + Environment.NewLine + LoopbackUri.Text);
        Clipboard.SetContent(package);
        _ = FlashCopiedAsync(CopyUris, "Copy");
    }

    private static async Task FlashCopiedAsync(Button button, string label)
    {
        button.Content = "Copied";
        await Task.Delay(2000);
        button.Content = label;
    }

    // MARK: Shortcut

    private void SyncHotKey()
    {
        _syncingHotKey = true;
        try
        {
            Recorder.Binding = _model.Settings.HotKey;
            ClearHotKey.Visibility = Vis(_model.Settings.HotKey is not null);
            HotKeyProfile.Items.Clear();
            HotKeyProfile.Items.Add(new ProfileOption(null, "None"));
            foreach (var profile in _model.Profiles)
            {
                HotKeyProfile.Items.Add(new ProfileOption(profile.Id, profile.Name));
            }

            var wanted = _model.Settings.HotKeyProfileId;
            var match = HotKeyProfile.Items.OfType<ProfileOption>().FirstOrDefault(o => o.Id == wanted);
            HotKeyProfile.SelectedItem = match ?? HotKeyProfile.Items[0];
            // The shortcut still names a profile that is gone: say so instead of showing a silent None.
            HotKeyProfileGone.Visibility = Vis(wanted is not null && match is null);
        }
        finally
        {
            _syncingHotKey = false;
        }
    }

    private void OnHotKeyChanged(object? sender, EventArgs e)
    {
        if (_syncingHotKey)
        {
            return;
        }

        _model.Settings.HotKey = Recorder.Binding;
        ClearHotKey.Visibility = Vis(Recorder.Binding is not null);
        _model.ApplyHotKey();
    }

    private void OnClearHotKey(object sender, RoutedEventArgs e)
    {
        Recorder.Binding = null;
        OnHotKeyChanged(sender, EventArgs.Empty);
    }

    private void OnHotKeyProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingHotKey)
        {
            return;
        }

        _model.Settings.HotKeyProfileId = (HotKeyProfile.SelectedItem as ProfileOption)?.Id;
        HotKeyProfileGone.Visibility = Visibility.Collapsed;
        _model.ApplyHotKey();
    }

    // MARK: About & support

    private void OnCopyDiagnostics(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(_model.DiagnosticsText());
        Clipboard.SetContent(package);
        _ = FlashCopiedAsync(CopyDiagnostics, "Copy diagnostics");
    }

    // MARK: Organization

    /// <summary>
    /// The Organization page: the keys the organization pushed and where they came from.
    /// </summary>
    private void ApplyManaged()
    {
        if (_model.SupportDestination is { } support)
        {
            SupportLink.Content = _model.SupportLinkLabel;
            SupportLink.NavigateUri = support;
            SupportLink.Visibility = Visibility.Visible;
        }

        var managed = _model.Managed;
        if (managed.IsEmpty)
        {
            return;
        }

        if (managed.ClientId is { } id)
        {
            AddManagedRow("Client ID", id, monospace: true);
        }

        if (managed.DisableUpdateCheck)
        {
            AddManagedRow("Update check", "Disabled");
        }

        if (managed.MinimumJustificationLength > 0)
        {
            AddManagedRow("Minimum reason length", $"{managed.MinimumJustificationLength} characters");
        }

        if (managed.AllowedSignInMethods is { Count: > 0 } methods)
        {
            AddManagedRow("Allowed sign-in methods", MethodNames(methods));
        }

        if (managed.AllowedTenants is { Count: > 0 } allowed)
        {
            AddManagedRow("Allowed tenants", TenantList(allowed), monospace: true);
        }

        if (managed.PinnedTenants.Count > 0)
        {
            AddManagedRow("Pinned tenants", TenantList(managed.PinnedTenants), monospace: true);
        }

        if (managed.ManagedProfilesDocument is not null)
        {
            AddManagedRow("Managed profiles", $"{_model.InlineProfileSet.Profiles.Count} (inline)");
        }

        if (managed.ManagedProfilesUrl is { } url)
        {
            AddManagedRow("Managed profiles URL", $"{url.AbsoluteUri} · fetched {Fetched(_model.ManagedProfilesFetchedAt)}", monospace: true);
        }

        // The organization's co-branding, mirroring the macOS BrandingRows view. Absent entirely
        // when nothing is pushed, so an unbranded install shows the same rows it always did.
        if (_model.Branding is { } branding)
        {
            AddManagedRow("Organization", branding.OrganizationName);
            AddManagedRow("Title style", branding.TitleStyle.Name(), monospace: true);
            if (branding.SupportUrl is { } supportUrl)
            {
                AddManagedRow("Support URL", supportUrl.AbsoluteUri, monospace: true);
            }

            if (branding.SupportEmail is { } supportEmail)
            {
                AddManagedRow("Support email", supportEmail, monospace: true);
            }

            if (_model.SupportDestination is { } destination)
            {
                ManagedRows.Children.Add(new HyperlinkButton
                {
                    Content = _model.SupportLinkLabel,
                    NavigateUri = destination,
                    Padding = new Thickness(0),
                });
            }
        }

        foreach (var warning in managed.Warnings.Concat(_model.ManagedTenantWarnings).Concat(_model.ManagedProfileWarnings))
        {
            ManagedRows.Children.Add(new TextBlock
            {
                Text = warning,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Res("ElevateAttentionBrush"),
            });
        }

        if (managed.Origin is { } origin)
        {
            ManagedRows.Children.Add(new TextBlock
            {
                Text = $"Source: {origin}",
                FontSize = 11,
                Foreground = Res("ElevateMutedBrush"),
            });
        }
    }

    private void AddManagedRow(string label, string value, bool monospace = false)
    {
        var row = new Grid { ColumnSpacing = 14 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var name = new TextBlock { Text = label, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var text = new TextBlock
        {
            Text = value,
            FontSize = 12,
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Res("ElevateMutedBrush"),
        };
        if (monospace)
        {
            text.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas");
        }

        Grid.SetColumn(text, 1);
        row.Children.Add(name);
        row.Children.Add(text);
        ManagedRows.Children.Add(row);
    }

    /// <summary>The entries as configured, one per line; a domain also shows the id it resolved to.</summary>
    private string TenantList(IEnumerable<string> entries) => string.Join(
        Environment.NewLine,
        entries.Select(entry => _model.ManagedTenantIds.GetValueOrDefault(entry) is { } resolved
            && !string.Equals(resolved, entry, StringComparison.OrdinalIgnoreCase)
            ? $"{entry} → {resolved}"
            : entry));

    /// <summary>Display names in <see cref="SignInMethodKind"/> order, so the row reads the same every launch.</summary>
    private static string MethodNames(IReadOnlySet<SignInMethodKind> kinds) => string.Join(
        ", ",
        Enum.GetValues<SignInMethodKind>().Where(kinds.Contains).Select(kind => kind switch
        {
            SignInMethodKind.OwnApp => SignInMethod.OwnApp.DisplayName,
            SignInMethodKind.AzureCLI => SignInMethod.AzureCLI.DisplayName,
            SignInMethodKind.AzurePowerShell => SignInMethod.AzurePowerShell.DisplayName,
            _ => SignInMethod.Custom("-").DisplayName,
        }));

    /// <summary>"5 minutes ago", or "never" until the first fetch succeeds.</summary>
    private static string Fetched(DateTimeOffset? date)
    {
        if (date is not { } when)
        {
            return "never";
        }

        var ago = DateTimeOffset.UtcNow - when;
        return ago switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalHours: < 1 } => $"{(int)ago.TotalMinutes} minute(s) ago",
            { TotalDays: < 1 } => $"{(int)ago.TotalHours} hour(s) ago",
            _ => $"{(int)ago.TotalDays} day(s) ago",
        };
    }
}
