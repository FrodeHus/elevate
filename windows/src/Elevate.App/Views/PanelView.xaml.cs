using System.Collections.ObjectModel;
using Elevate.App.Services;
using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;

namespace Elevate.App.Views;

/// <summary>
/// The flyout's content: header, search, notices, the grouped list (pinned "Active now",
/// account rows, tenant headers, role rows), the bulk bar and the footer. Redrawn from the model on
/// every change by reconciling the row objects, so the list keeps its scroll position.
/// </summary>
public sealed partial class PanelView : UserControl
{
    private readonly ObservableCollection<PanelGroup> _groups = [];
    private readonly DispatcherQueueTimer _clock;
    private AppModel? _model;
    private FlyoutWindow? _window;
    // The profile the run control is bound to; null while no profile is in the main view.
    private Guid? _boundProfile;
    // The tenant whose access packages are bound, and the package whose form is; null while neither is in the main view.
    private TenantKey? _boundPackages;
    private AccessPackage? _boundRequest;

    public PanelView()
    {
        InitializeComponent();
        GroupedSource.Source = _groups;
        QuickStartShared.Content = SharedAppConsent.QuickStartLabel;
        Accelerate(SearchBox, Windows.System.VirtualKey.F, Windows.System.VirtualKeyModifiers.Control, "Filter roles and groups (Ctrl+F)", FocusSearch);
        Accelerate(RefreshButton, Windows.System.VirtualKey.F5, Windows.System.VirtualKeyModifiers.None, "Refresh (F5)", () => OnRefresh(RefreshButton, new RoutedEventArgs()));
        // The comma has no VirtualKey member, and a KeyboardAccelerator refuses a raw key code (the
        // 1.2.8 startup crash), so Ctrl+, is read off the key event instead.
        PreviewKeyDown += OnPreviewKeyDown;
        BuildFilterMenus();
        // A closed InfoBar still lays out its Margin (8 px each, five of them: the empty band under the
        // filter), so a closed bar is collapsed outright.
        foreach (var bar in new[] { StartupErrorBar, OfflineBar, NoticeBar, UpdateBar, TokenHintBar })
        {
            bar.Visibility = bar.IsOpen ? Visibility.Visible : Visibility.Collapsed;
            bar.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (s, _) =>
                ((InfoBar)s).Visibility = ((InfoBar)s).IsOpen ? Visibility.Visible : Visibility.Collapsed);
        }
        _clock = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += (_, _) => Tick();
        ApplyMotionSetting();
        var queue = DispatcherQueue;
        _uiSettings.AnimationsEnabledChanged += (_, _) => queue.TryEnqueue(ApplyMotionSetting);
    }

    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private readonly TransitionCollection _listTransitions = [];

    /// <summary>
    /// Reduce Motion: with animations off in Settings > Accessibility, rows appear and disappear
    /// without the slide when a group collapses or a refresh reorders the list.
    /// </summary>
    private void ApplyMotionSetting()
    {
        if (_uiSettings.AnimationsEnabled)
        {
            if (_listTransitions.Count == 0)
            {
                _listTransitions.Add(new AddDeleteThemeTransition());
                _listTransitions.Add(new ReorderThemeTransition());
            }

            List.ItemContainerTransitions = _listTransitions;
        }
        else
        {
            List.ItemContainerTransitions = [];
        }
    }

    public void Bind(AppModel model, FlyoutWindow window)
    {
        _model = model;
        _window = window;
        model.Changed += (_, _) => Refresh();
        Sidebar.SignInVisibilityChanged += (_, _) => DrawNotice(model);
        window.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated)
            {
                _clock.Stop();
            }
            else
            {
                _clock.Start();
            }
        };
        Refresh();
    }

    /// <summary>A window-wide shortcut for a flyout control, named in the control's tooltip (plain buttons show no accelerator text of their own).</summary>
    private static void Accelerate(Control element, Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers modifiers, string tooltip, Action action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, e) =>
        {
            if (!element.IsEnabled)
            {
                return;
            }

            action();
            e.Handled = true;
        };
        element.KeyboardAccelerators.Add(accelerator);
        ToolTipService.SetToolTip(element, tooltip);
    }

    /// <summary>VK_OEM_COMMA: the comma key, which <see cref="Windows.System.VirtualKey"/> does not name.</summary>
    private const int CommaKey = 0xBC;

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if ((int)e.Key == CommaKey && IsControlDown())
        {
            App.Current.OpenSettings();
            e.Handled = true;
        }
    }

    // MARK: Drawing

    /// <summary>Redraws everything from the model. Cheap enough to run on every change.</summary>
    public void Refresh()
    {
        if (_model is null)
        {
            return;
        }

        try
        {
            Draw(_model);
        }
        catch (Exception e)
        {
            // A drawing failure must not fault the model operation that raised Changed.
            App.Log("Panel refresh failed: " + e);
        }

        // The filter is always there while there is a list to filter.
        SearchRow.Visibility = List.Visibility;
        var eligible = List.Visibility == Visibility.Visible ? _groups.FirstOrDefault(g => g.Kind == GroupKind.Eligible) : null;
        EligibleBar.Visibility = eligible is null ? Visibility.Collapsed : Visibility.Visible;
        EligibleCount.Text = eligible?.Title ?? string.Empty;
        if (eligible is not null && Pivots.Selected != _model.PanelTab) Pivots.Selected = _model.PanelTab;
        var status = "Status: " + _model.StatusFilter;
        StatusButton.Content = status;
        AutomationProperties.SetName(StatusButton, status);
        // Only Azure roles sit in subscriptions; the choice is dropped by the model on leaving the tab.
        var chosen = _model.SubscriptionFilter;
        var subscription = chosen is { } c
            ? _model.Subscriptions(c.Tenant).FirstOrDefault(i => i.Choice == c)?.Title ?? "One subscription"
            : "All subscriptions";
        SubscriptionButton.Content = subscription;
        AutomationProperties.SetName(SubscriptionButton, "Subscription: " + subscription);
        SubscriptionButton.Visibility = _model.PanelTab == PanelTab.Azure && _model.SubscriptionChoices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(FooterHint, List.Visibility == Visibility.Visible
            ? "Ctrl+F  Search    Enter  Activate    Ctrl+click  Quick activate"
            : "Ctrl+,  Settings");
        DrawSync(_model);
    }

    /// <summary>The footer says what the last refresh did; its own clock keeps "N min ago" current.</summary>
    private void DrawSync(AppModel model)
    {
        var (state, text) = model.SyncStatus(DateTimeOffset.UtcNow);
        if (FooterHint.Text != text) FooterHint.Text = text;
        SyncDot.Fill = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[state switch
        {
            SyncState.Synced => "SystemFillColorSuccessBrush",
            SyncState.Attention => "SystemFillColorCautionBrush",
            SyncState.Offline => "TextFillColorTertiaryBrush",
            _ => "TextFillColorSecondaryBrush",
        }];
    }

    /// <summary>Status and Subscription menus, filled when opened so they always show the model's current choices.</summary>
    private void BuildFilterMenus()
    {
        var status = new MenuFlyout();
        status.Opening += (_, _) =>
        {
            status.Items.Clear();
            foreach (var value in Enum.GetValues<StatusFilter>())
            {
                var item = new RadioMenuFlyoutItem { Text = value.ToString(), GroupName = "status", IsChecked = _model?.StatusFilter == value };
                item.Click += (_, _) =>
                {
                    if (_model is not null) _model.StatusFilter = value;
                };
                status.Items.Add(item);
            }
        };
        StatusButton.Flyout = status;

        // shortcut: a plain menu, no search field as on macOS; add one when tenants with dozens of subscriptions complain.
        var subscriptions = new MenuFlyout();
        subscriptions.Opening += (_, _) =>
        {
            subscriptions.Items.Clear();
            if (_model is not { } model)
            {
                return;
            }

            var all = new RadioMenuFlyoutItem { Text = "All subscriptions", GroupName = "subscription", IsChecked = model.SubscriptionFilter is null };
            all.Click += (_, _) => model.SubscriptionFilter = null;
            subscriptions.Items.Add(all);
            var choices = model.SubscriptionChoices;
            foreach (var (tenant, list) in choices)
            {
                subscriptions.Items.Add(new MenuFlyoutSeparator());
                if (choices.Count > 1)
                {
                    // The same name under another account or tenant is another subscription.
                    subscriptions.Items.Add(new MenuFlyoutItem { Text = $"{tenant.DisplayName} · {model.Identity(tenant.IdentityId)?.Upn ?? tenant.IdentityId}", IsEnabled = false });
                }

                var labels = AppModel.SubscriptionLabels(list);
                foreach (var info in list)
                {
                    var choice = info.Choice;
                    var item = new RadioMenuFlyoutItem { Text = labels[choice], GroupName = "subscription", IsChecked = model.SubscriptionFilter == choice };
                    item.Click += (_, _) => model.SubscriptionFilter = choice;
                    subscriptions.Items.Add(item);
                }
            }
        };
        SubscriptionButton.Flyout = subscriptions;
    }

    private void Draw(AppModel model)
    {
        // Absent unless the organization pushed OrganizationName with a style other than "none",
        // so an unbranded install draws the header exactly as it did before.
        DrawHeader(model);
        OfflineBar.IsOpen = !model.IsOnline;
        RefreshButton.IsEnabled = model.IsOnline;
        // The ring takes the icon's place while any tenant is being read, whichever view is showing.
        var refreshing = model.Busy.Count > 0;
        RefreshIcon.Visibility = refreshing ? Visibility.Collapsed : Visibility.Visible;
        RefreshRing.Visibility = refreshing ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(RefreshButton, refreshing ? "Refreshing" : "Refresh");
        SelectToggle.IsChecked = model.SelectMode;
        // Escape can change the query while focus is elsewhere. Never while typing: TextChanged arrives after the
        // text changed, so a redraw in between would write the old query back and lose the keystroke.
        if (SearchBox.FocusState == FocusState.Unfocused && SearchBox.Text != model.SearchQuery)
        {
            SearchBox.Text = model.SearchQuery;
        }

        if (model.UpdateAvailable is { } update)
        {
            UpdateBar.Message = $"Elevate {update.Version} is available";
            UpdateBar.IsOpen = true;
        }
        else
        {
            UpdateBar.IsOpen = false;
        }

        if (model.StartupError is { } fatal)
        {
            StartupErrorBar.Message = fatal;
            StartupErrorBar.IsOpen = true;
        }
        else
        {
            StartupErrorBar.IsOpen = false;
        }

        if (model.TokenHint is { } hint)
        {
            TokenHintBar.Message = $"{TokenCacheHint.Message(hint.Account)} {TokenCacheHint.Advice} Close to hide this for the account.";
            TokenHintBar.IsOpen = true;
        }
        else
        {
            TokenHintBar.IsOpen = false;
        }

        // Same precedence as the macOS panel: first run wins, then a startup failure stands in for the
        // body (the error bar above is what the user sees), then the empty state, then the list.
        // Settings is reachable in every one of those states, so it stands in for all of them.
        var inSettings = model.PanelContent is PanelContent.Settings;
        var setup = !inSettings && !model.IsConfigured && model.Identities.Count == 0;
        var failed = !setup && model.StartupError is not null;
        var noAccounts = !inSettings && !setup && !failed && model.Identities.Count == 0;
        var bodyHidden = setup || failed || noAccounts || inSettings;
        SettingsHost.Visibility = inSettings ? Visibility.Visible : Visibility.Collapsed;
        if (!inSettings)
        {
            SettingsHost.Content = null;
        }
        else if (SettingsHost.Content is null)
        {
            SettingsHost.Content = new SettingsView(model);
        }

        SetupView.Visibility = setup ? Visibility.Visible : Visibility.Collapsed;
        SetupOrganizationLine.Text = model.FirstRunLine ?? string.Empty;
        SetupOrganizationLine.Visibility = model.HasFirstRunLine ? Visibility.Visible : Visibility.Collapsed;
        SetupSupportLink.Content = model.SupportLinkLabel ?? string.Empty;
        SetupSupportLink.NavigateUri = model.SupportDestination;
        SetupSupportLink.Visibility = model.HasSupportLink ? Visibility.Visible : Visibility.Collapsed;
        NoAccountsView.Visibility = noAccounts ? Visibility.Visible : Visibility.Collapsed;
        // The quick-start route is offered only where the id can actually be changed.
        QuickStartShared.Visibility = model.Settings.IsClientIdManaged ? Visibility.Collapsed : Visibility.Visible;
        NoAccountsActions.Visibility = noAccounts && model.SharedAppAdminConsentUrl() is not null ? Visibility.Visible : Visibility.Collapsed;
        var content = model.PanelContent;
        var profileId = !bodyHidden && content is PanelContent.Profile p ? p.Id : (Guid?)null;
        var inPackages = !bodyHidden && content is PanelContent.AccessPackages or PanelContent.RequestPackage;
        List.Visibility = bodyHidden || profileId is not null || inPackages ? Visibility.Collapsed : Visibility.Visible;
        if (!bodyHidden && profileId is null && !inPackages)
        {
            PanelListBuilder.Reconcile(_groups, PanelListBuilder.Build(model, DateTimeOffset.UtcNow));
        }

        DrawProfile(model, profileId);
        DrawPackages(model, inPackages ? content : null);

        Sidebar.Draw(model);
        DrawNotice(model);
        LayoutHeader();

        BulkBar.Visibility = model.SelectMode && profileId is null && !inPackages && !inSettings ? Visibility.Visible : Visibility.Collapsed;
        if (model.SelectMode)
        {
            var count = model.SelectionCount;
            var noun = model.SelectionNoun;
            var tenants = model.Selection.Select(k => k.TenantKey).Distinct().Count();
            // What is checked, how much of it the search or filters hide, and what Activate acts on.
            BulkCaption.Text = count == 0
                ? "Pick the roles to activate together"
                : $"{model.SelectionSummary.Text} · {tenants} tenant{(tenants == 1 ? "" : "s")}";
            ToolTipService.SetToolTip(BulkCaption, count == 0 ? null
                : "Hidden roles stay selected. Roles that are already active are saved to a profile but not activated again.");
            // Already active (or scheduled, or pending) roles stay selectable for a profile; activation skips them.
            var toActivate = model.SelectionToActivate.Count;
            BulkActivate.Content = count == 0 ? "Activate" : $"Activate {toActivate} {noun}{(toActivate == 1 ? "" : "s")}";
            BulkActivate.IsEnabled = toActivate > 0 && model.IsOnline;
            ToolTipService.SetToolTip(BulkActivate, toActivate < count ? "Roles that are already active are skipped" : null);
            BulkProfile.IsEnabled = count > 0;
            var (entra, azure, groups, apps) = model.SelectionBreakdown;
            var parts = new List<string>();
            if (entra > 0)
            {
                parts.Add($"{entra} Entra");
            }

            if (azure > 0)
            {
                parts.Add($"{azure} Azure");
            }

            if (groups > 0)
            {
                parts.Add($"{groups} group{(groups == 1 ? "" : "s")}");
            }

            if (apps > 0)
            {
                parts.Add($"{apps} app role{(apps == 1 ? "" : "s")}");
            }

            BulkHint.Text = parts.Count > 1 ? string.Join(", ", parts) + " — switch tabs to add more" : string.Empty;
            BulkHint.Visibility = parts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>Binds the run control to the profile in the main view, and lets it go when the view is left.</summary>
    private void DrawProfile(AppModel model, Guid? profileId)
    {
        ProfileView.Visibility = profileId is null ? Visibility.Collapsed : Visibility.Visible;
        if (profileId == _boundProfile)
        {
            return;
        }

        _boundProfile = profileId;
        if (profileId is { } id)
        {
            ProfileRun.Bind(model, id, compact: true);
            ProfileRun.ScrollToTop();
            // Reason takes focus once the view is laid out, so a draft reopens ready to type into.
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ProfileRun.FocusReason);
        }
        else
        {
            ProfileRun.Unbind();
        }
    }

    /// <summary>
    /// Binds the access packages list to the tenant in the main view, and the request form to the
    /// package being requested; each lets go when its view is left. The list stays bound under the
    /// form, so its search, tab and loaded packages are still there when the form closes.
    /// </summary>
    private void DrawPackages(AppModel model, PanelContent? content)
    {
        var key = content switch
        {
            PanelContent.AccessPackages a => a.Key,
            PanelContent.RequestPackage r => r.Key,
            _ => (TenantKey?)null,
        };
        var request = (content as PanelContent.RequestPackage)?.Package;
        PackagesView.Visibility = content is PanelContent.AccessPackages ? Visibility.Visible : Visibility.Collapsed;
        RequestView.Visibility = request is null ? Visibility.Collapsed : Visibility.Visible;
        if (key != _boundPackages)
        {
            _boundPackages = key;
            if (key is { } tenant)
            {
                PackagesView.Bind(model, tenant);
            }
            else
            {
                PackagesView.Unbind();
            }
        }

        if (request != _boundRequest)
        {
            _boundRequest = request;
            if (request is not null && key is { } owner)
            {
                RequestForm.Bind(model, owner, request);
                RequestView.ChangeView(0, 0, null, disableAnimation: true);
            }
            else
            {
                RequestForm.Unbind();
            }
        }
    }

    /// <summary>
    /// Home and the role list carry the Elevate mark with the organization's caption and the offline
    /// pill; a tenant view carries the tenant, its home tag, its account and the tenant's own actions.
    /// </summary>
    private void DrawHeader(AppModel model)
    {
        var profile = model.PanelContent is PanelContent.Profile pc ? model.Profile(pc.Id) : null;
        var key = model.PanelContent switch
        {
            PanelContent.Tenant t => t.Key,
            PanelContent.AccessPackages a => a.Key,
            PanelContent.RequestPackage r => r.Key,
            _ => (TenantKey?)null,
        };
        var inPackages = model.PanelContent is PanelContent.AccessPackages or PanelContent.RequestPackage;
        var tenant = key is { } shown ? model.Tenant(shown) : null;
        var identity = tenant is null ? null : model.Identity(tenant.IdentityId);
        var inSettings = model.PanelContent is PanelContent.Settings;
        HeaderTitle.Text = profile?.Name ?? tenant?.DisplayName ?? (inSettings ? "Settings" : model.Identities.Count == 0 ? "Elevate"
            : model.PanelContent is PanelContent.Home ? "Active access" : "All tenants");
        ProfileIcon.Visibility = profile is null ? Visibility.Collapsed : Visibility.Visible;
        SelectToggle.Visibility = profile is null && !inPackages && !inSettings ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = inPackages ? Visibility.Visible : Visibility.Collapsed;
        PinButton.Visibility = Visibility.Collapsed;
        if (profile is not null)
        {
            DrawProfileHeader(model, profile);
            return;
        }

        AutomationProperties.SetName(TenantMenuButton, "Tenant menu");
        HomeTag.Visibility = tenant?.Source == TenantSource.Home ? Visibility.Visible : Visibility.Collapsed;
        // Active access says how much is held; an organization's caption stays first when there is one.
        var active = model.TotalActiveCount;
        var across = model.ActiveAccessGroups.Count;
        var held = model.PanelContent is PanelContent.Home && model.Identities.Count > 0 && active > 0
            ? $"{active} active {(active == 1 ? "assignment" : "assignments")} across {across} {(across == 1 ? "tenant" : "tenants")}"
            : null;
        var caption = tenant is not null ? identity?.Upn
            : model.HeaderCaption is { } organization && held is not null ? $"{organization} · {held}" : model.HeaderCaption ?? held;
        OrganizationCaption.Text = caption ?? string.Empty;
        OrganizationCaption.Visibility = string.IsNullOrEmpty(caption) ? Visibility.Collapsed : Visibility.Visible;
        OfflinePill.Visibility = tenant is null && !model.IsOnline ? Visibility.Visible : Visibility.Collapsed;
        AccessPackagesButton.Visibility = tenant?.AccessPackagesAvailable == true && !inPackages ? Visibility.Visible : Visibility.Collapsed;
        TenantMenuButton.Visibility = tenant is null ? Visibility.Collapsed : Visibility.Visible;
        SearchBox.PlaceholderText = tenant is null ? "Search roles" : $"Search roles in {tenant.DisplayName}";
    }

    /// <summary>The profile's title block: name, "N roles · M tenants" with the shortcut when bound, pin and the profile menu.</summary>
    private void DrawProfileHeader(AppModel model, ActivationProfile profile)
    {
        var tenants = profile.Entries.Select(e => e.RoleKey.TenantKey).Distinct().Count();
        var favorite = AppModel.IsSidebarFavorite(profile);
        ProfileIcon.Visibility = favorite ? Visibility.Collapsed : Visibility.Visible;
        var caption = favorite ? "Favorite" : $"{ProfileSummary.Caption(profile.Entries)} · {tenants} tenant{(tenants == 1 ? "" : "s")}";
        if (model.Settings.HotKeyProfileId == profile.Id && model.Settings.HotKey is { } hotKey)
        {
            caption += " · " + hotKey.Display;
        }

        HomeTag.Visibility = OfflinePill.Visibility = AccessPackagesButton.Visibility = Visibility.Collapsed;
        OrganizationCaption.Text = caption;
        OrganizationCaption.Visibility = Visibility.Visible;
        TenantMenuButton.Visibility = Visibility.Visible;
        AutomationProperties.SetName(TenantMenuButton, "Profile actions");
        // A published profile is the organization's: no pin of its own.
        PinButton.Visibility = profile.Source == ProfileSource.Managed ? Visibility.Collapsed : Visibility.Visible;
        var resources = Application.Current.Resources;
        PinGlyph.Glyph = profile.Pinned ? "" : "";
        PinGlyph.Foreground = (Microsoft.UI.Xaml.Media.Brush)resources[profile.Pinned ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush"];
        var tip = favorite ? "Remove from favorites" : profile.Pinned ? "Unpin from flyout" : "Pin to flyout";
        PinButton.IsEnabled = profile.Pinned || model.CanPinAnotherProfile;
        ToolTipService.SetToolTip(PinButton, PinButton.IsEnabled ? tip : ProfileActions.PinRefusedHint);
        AutomationProperties.SetName(PinButton, tip);
    }

    private void OnPinProfile(object sender, RoutedEventArgs e)
    {
        if (_model?.PanelContent is PanelContent.Profile p && _model.Profile(p.Id) is { } profile
            && !_model.SetPinned(p.Id, !profile.Pinned))
        {
            ToolTipService.SetToolTip(PinButton, ProfileActions.PinRefusedHint);
        }
    }

    private void OnHeaderAccessPackages(object sender, RoutedEventArgs e)
    {
        if (_model?.ScopeTenant is { } key)
        {
            _model.OpenAccessPackages(key);
        }
    }

    private void OnBack(object sender, RoutedEventArgs e) => _model?.HandleEscape();

    private void OnHeaderTenantMenu(object sender, RoutedEventArgs e)
    {
        if (_model?.PanelContent is PanelContent.Profile p)
        {
            ProfileActions.Menu(_model, p.Id, XamlRoot, inPanel: true).ShowAt((FrameworkElement)sender);
            return;
        }

        if (_model?.ScopeTenant is { } key && _model.Tenant(key) is { } tenant)
        {
            PanelMenus.TenantMenu(_model, tenant, XamlRoot).ShowAt((FrameworkElement)sender);
        }
    }

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (_model is null || (sender as FrameworkElement)?.DataContext is not ActionRow row)
        {
            return;
        }

        switch (row.Action)
        {
            case PanelAction.BrowseAll:
                _model.Browsing = true;
                break;
            case PanelAction.SearchAllTenants:
                _model.SearchAllTenants();
                break;
            case PanelAction.SelectRoles:
                _model.SelectMode = true;
                break;
            case PanelAction.ResetFilters:
                _model.ResetFilters();
                ResetSearch();
                break;
            default:
                break;
        }
    }

    /// <summary>Once a second while the flyout is open: countdowns, the deactivation lock, Extend.</summary>
    private void Tick()
    {
        if (_model is null)
        {
            return;
        }

        DrawSync(_model);
        var now = DateTimeOffset.UtcNow;
        foreach (var group in _groups)
        {
            foreach (var item in group)
            {
                if (item is not RoleRow row || row.Status is RowStatus.None or RowStatus.Failed)
                {
                    continue;
                }

                // The row's own assignment: a sibling of the same role keeps its own clock.
                var assignment = row.Instance is { } id ? _model.Active.Instance(id) : _model.Assignment(row.RoleKey);
                PanelListBuilder.Fill(_model, row, assignment, row.ViewOnlyReason, now, allowActivate: !row.IsSummary);
            }
        }
    }

    // MARK: Header actions

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (_model is not null)
        {
            _ = _model.RefreshAllAsync(userInitiated: true);
        }
    }

    /// <summary>The flyout opens showing everything: the filter box is cleared (the model's query is cleared by PanelOpened).</summary>
    public void ResetSearch() => SearchBox.Text = string.Empty;

    /// <summary>The flyout opens ready to type in: called once the window is active, or the focus does not take.</summary>
    public void FocusSearch() => SearchBox.Focus(FocusState.Programmatic);

    /// <summary>Focus for the flyout opening: the field of the view on screen, since the filter row is hidden on a profile or packages.</summary>
    public void FocusDefault()
    {
        if (ProfileView.Visibility == Visibility.Visible)
        {
            ProfileRun.FocusReason();
        }
        else if (PackagesView.Visibility == Visibility.Visible)
        {
            PackagesView.FocusSearch();
        }
        else if (RequestView.Visibility == Visibility.Visible)
        {
            RequestForm.FocusJustification();
        }
        else
        {
            FocusSearch();
        }
    }

    private void OnHeaderSizeChanged(object sender, SizeChangedEventArgs e) => LayoutHeader();

    /// <summary>The controls take a line of their own before the tenant's or the account's name is cut.</summary>
    private void LayoutHeader()
    {
        var unbounded = new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
        FrameworkElement[] tools = [OfflinePill, AccessPackagesButton, PinButton, TenantMenuButton, HeaderTools];
        var toolsWidth = 0.0;
        foreach (var tool in tools)
        {
            if (tool.Visibility == Visibility.Visible)
            {
                tool.Measure(unbounded);
                toolsWidth += tool.DesiredSize.Width + HeaderGrid.ColumnSpacing;
            }
        }

        HeaderIdentity.Measure(unbounded);
        var needed = HeaderIdentity.DesiredSize.Width;
        if (OrganizationCaption.Visibility == Visibility.Visible)
        {
            OrganizationCaption.Measure(unbounded);
            needed = Math.Max(needed, OrganizationCaption.DesiredSize.Width);
        }

        var available = HeaderGrid.ActualWidth - HeaderGrid.Padding.Left - HeaderGrid.Padding.Right;
        var wrap = available > 0 && needed + toolsWidth > available;
        foreach (var tool in tools)
        {
            Grid.SetRow(tool, wrap ? 2 : 0);
            Grid.SetRowSpan(tool, wrap ? 1 : 2);
        }

        Grid.SetColumnSpan(HeaderIdentity, wrap ? 5 : 1);
        Grid.SetColumnSpan(OrganizationCaption, wrap ? 5 : 4);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_model is not null)
        {
            _model.SearchQuery = SearchBox.Text;
        }
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            // Escape clears a filter first; with nothing to clear it is left to close the flyout.
            case Windows.System.VirtualKey.Escape when SearchBox.Text.Length > 0:
                SearchBox.Text = string.Empty;
                e.Handled = true;
                break;
            case Windows.System.VirtualKey.Down:
                e.Handled = (List.ContainerFromIndex(0) as Control)?.Focus(FocusState.Keyboard) == true;
                break;
            // Enter takes the top match, but only once something was typed: on the unfiltered list
            // it would open whichever role happens to be first.
            case Windows.System.VirtualKey.Enter when SearchBox.Text.Length > 0:
                if (_groups.SelectMany(g => g).OfType<RoleRow>().FirstOrDefault(CanActivate) is { } top)
                {
                    Activate(top);
                    e.Handled = true;
                }

                break;
            default:
                break;
        }
    }

    /// <summary>Arrow keys move between rows on their own (the ListView's doing); this adds Enter, and Up from the first row back to the filter.</summary>
    private void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Only a focused row: Enter on a button inside one already presses that button.
        if (FocusManager.GetFocusedElement(XamlRoot) is not ListViewItem item)
        {
            return;
        }

        if (e.Key == Windows.System.VirtualKey.Enter && item.Content is RoleRow row && CanActivate(row))
        {
            Activate(row);
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Up && List.IndexFromContainer(item) == 0)
        {
            FocusSearch();
            e.Handled = true;
        }
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (_model is { } model && Row(sender) is { IsSummary: false } row)
        {
            model.SetFavorite(row.RoleKey, row.FavoriteName, !model.IsFavorite(row.RoleKey));
        }
    }

    private void OnCategoryClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CategoryRow row)
        {
            _model?.ToggleCategory(row.Tenant, row.Tab);
        }
    }

    private void OnRarelyUsedClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RarelyUsedRow row)
        {
            _model?.ToggleRarelyUsed(row.Tenant, row.Tab);
        }
    }

    private void OnSelectToggle(object sender, RoutedEventArgs e)
    {
        if (_model is not null)
        {
            _model.SelectMode = SelectToggle.IsChecked == true;
        }
    }

    private void OnPivotChanged(object? sender, PanelTab tab)
    {
        if (_model is not null)
        {
            _model.PanelTab = tab;
        }
    }

    private void DrawNotice(AppModel model)
    {
        if (model.PanelNotice(Sidebar.IsSignInVisible) is { } notice)
        {
            // As content, so an unbroken address wraps by character inside the column instead of clipping; kept when the text is unchanged.
            if (NoticeBar.Content is not TextBlock { } shown || shown.Text != notice)
            {
                NoticeBar.Content = new TextBlock { Text = notice, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(0, 6, 0, 8) };
            }

            NoticeBar.IsOpen = true;
        }
        else
        {
            NoticeBar.IsOpen = false;
        }
    }

    private void OnNoticeClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (_model is not null && args.Reason == InfoBarCloseReason.CloseButton)
        {
            _model.Notice = null;
        }
    }

    private void OnUpdateClosed(InfoBar sender, InfoBarClosedEventArgs args) => _model?.DismissUpdate();

    /// <summary>Only the close button dismisses for the account; Draw closes the bar programmatically when the hint moves on.</summary>
    private void OnTokenHintClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
        {
            _model?.DismissTokenHint();
        }
    }

    private void OnTokenHintCopy(object sender, RoutedEventArgs e)
    {
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(TokenCacheHint.AzureCliCommand);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        TokenHintCopy.Content = "Copied";
    }

    private void OnUpdateOpen(object sender, RoutedEventArgs e)
    {
        if (_model?.UpdateAvailable is { } update)
        {
            _ = Windows.System.Launcher.LaunchUriAsync(update.Url);
        }
    }

    /// <summary>Whether Ctrl is held: the quick-activate modifier, read at click time like the macOS Option check.</summary>
    internal static bool IsControlDown() =>
        InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    // MARK: Profiles

    private void OnBulkProfile(object sender, RoutedEventArgs e)
    {
        if (_model is null || _model.Selection.Count == 0)
        {
            return;
        }

        App.Current.OpenSaveProfile((RoleKey[])[.. _model.Selection.OrderBy(k => k.ToString(), StringComparer.Ordinal)]);
    }

    // MARK: Approvals

    private static ApprovalRow? ApprovalOf(object sender) => (sender as FrameworkElement)?.DataContext as ApprovalRow;

    private void OnApproveClick(object sender, RoutedEventArgs e)
    {
        if (ApprovalOf(sender) is { } row)
        {
            App.Current.OpenDecision(row.RequestId, approve: true);
        }
    }

    private void OnDenyClick(object sender, RoutedEventArgs e)
    {
        if (ApprovalOf(sender) is { } row)
        {
            App.Current.OpenDecision(row.RequestId, approve: false);
        }
    }

    private void OnNoteConfigure(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is NoteRow { ConfigureTenant: { } key })
        {
            App.Current.OpenConfigureRoles(key);
        }
    }

    // MARK: Row actions

    private static RoleRow? Row(object sender) => (sender as FrameworkElement)?.DataContext as RoleRow;

    private void OnActivateClick(object sender, RoutedEventArgs e)
    {
        if (Row(sender) is { } row)
        {
            Activate(row);
        }
    }

    /// <summary>Whether the row offers Activate or Extend right now; what Enter may press.</summary>
    private static bool CanActivate(RoleRow row) =>
        row.ActivateVisibility == Visibility.Visible || row.ExtendVisibility == Visibility.Visible;

    private async void Activate(RoleRow row)
    {
        // Ctrl-click activates with the last reason and duration when the policy allows it.
        if (IsControlDown() && _model is not null && await _model.QuickActivateAsync(row.RoleKey))
        {
            return;
        }

        // The card opens under the row that was clicked; the window is for bulk and the toast's Extend.
        _model?.ExpandActivation(row.RoleKey, row.Place);
    }

    private void OnCollapseClick(object sender, RoutedEventArgs e) => _model?.CollapseActivation();

    /// <summary>Extend re-uses the last duration and reason in one click, and opens the form when they cannot be re-used.</summary>
    private async void OnExtendClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RoleRow row && _model is not null && !await _model.QuickActivateAsync(row.RoleKey))
        {
            _model.ExpandActivation(row.RoleKey, row.Place);
        }
    }

    private void OnChangeExtendClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RoleRow row)
        {
            _model?.ExpandActivation(row.RoleKey, row.Place);
        }
    }

    private void OnDeactivateClick(object sender, RoutedEventArgs e)
    {
        if (Row(sender) is { } row && _model is not null)
        {
            // Exactly the assignment on this row, looked up again now: never whichever comes first for the role.
            if (row.Instance is not { } id)
                _ = _model.DeactivateAsync(row.RoleKey);
            else if (_model.Active.Instance(id) is { Status.Kind: Elevate.Core.Models.AssignmentStatusKind.Active } assignment)
                _ = DeactivateRowAsync(assignment);
            else
                _ = _model.DeactivateAsync(id);
        }
    }

    private async Task DeactivateRowAsync(Elevate.Core.Models.ActiveAssignment assignment)
    {
        if (_model is null) return;
        var error = await _model.DeactivateAssignmentAsync(assignment);
        if (error is not null) _model.Notice = error;
    }

    private void OnCancelPendingClick(object sender, RoutedEventArgs e)
    {
        if (Row(sender) is { } row && _model is not null)
        {
            _ = _model.CancelPendingAsync(row.RoleKey);
        }
    }

    private void OnSelectClick(object sender, RoutedEventArgs e)
    {
        if (Row(sender) is { } row && _model is not null)
        {
            _model.ToggleSelection(row.RoleKey);
        }
    }

    private static ScopeRow? Scope(object sender) => (sender as FrameworkElement)?.DataContext as ScopeRow;

    /// <summary>
    /// The subtree checkbox: every eligibility under this scope in one press. The model finds the
    /// node again from the current tree rather than the row holding one, so a refresh that arrived
    /// between the draw and the click cannot select something that is no longer there.
    /// </summary>
    private void OnScopeSelectClick(object sender, RoutedEventArgs e)
    {
        if (Scope(sender) is not { } row || _model is null || Node(row) is not { } node)
        {
            return;
        }

        _model.ToggleSubtree(node);
    }

    private void OnScopeChevronClick(object sender, RoutedEventArgs e)
    {
        if (Scope(sender) is not { } row || _model is null || Node(row) is not { } node)
        {
            return;
        }

        _model.ToggleScope(row.TenantKey, node);
    }

    /// <summary>The tree node a scope row stands for, in the main tree or the Rarely used one it was drawn from.</summary>
    private ScopeNode? Node(ScopeRow row) =>
        _model?.ScopeNodeIn(row.TenantKey, row.Scope, row.Rare);

    private void OnBulkActivate(object sender, RoutedEventArgs e)
    {
        if (_model is null || _model.SelectionToActivate is not { Count: > 0 } keys)
        {
            return;
        }

        App.Current.OpenActivation((RoleKey[])[.. keys]);
    }

    // MARK: Group actions

    private static PanelGroup? Group(object sender) => (sender as FrameworkElement)?.DataContext as PanelGroup;

    private void OnToggleGroup(object sender, RoutedEventArgs e)
    {
        if (Group(sender) is not { } group || _model is null)
        {
            return;
        }

        switch (group.Kind)
        {
            case GroupKind.Approvals:
                _model.ToggleApprovals();
                break;
            case GroupKind.ActiveNow when group.TenantKey is { } tenant:
                _model.ToggleActiveGroup(tenant);
                break;
            case GroupKind.ActiveNow:
                _model.ToggleActive();
                break;
            case GroupKind.Identity when group.IdentityId is { } id:
                _model.ToggleIdentity(id);
                break;
            case GroupKind.Tenant when group.TenantKey is { } key:
                _model.ToggleTenant(key);
                break;
            default:
                break;
        }
    }

    private void OnAccessPackagesClick(object sender, RoutedEventArgs e)
    {
        if (_model is not null && Group(sender) is { TenantKey: { } key })
        {
            _model.OpenAccessPackages(key);
        }
    }

    /// <summary>The status glyph's flyout: every limitation with its full reason, selectable.</summary>
    private void OnIssuesClick(object sender, RoutedEventArgs e)
    {
        if (Group(sender) is not { } group || group.Issues.Count == 0 || sender is not FrameworkElement anchor)
        {
            return;
        }

        var resources = Application.Current.Resources;
        var list = new StackPanel { Spacing = 10, Width = 320 };
        foreach (var issue in group.Issues)
        {
            var entry = new StackPanel { Spacing = 2 };
            entry.Children.Add(new TextBlock { Text = issue.Title, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            entry.Children.Add(new TextBlock
            {
                Text = issue.Detail,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)resources["TextFillColorSecondaryBrush"],
            });
            list.Children.Add(entry);
        }

        new Flyout { Content = list, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom }.ShowAt(anchor);
    }

    private void OnGroupMenu(object sender, RoutedEventArgs e)
    {
        if (Group(sender) is not { } group || _model is null || sender is not FrameworkElement anchor)
        {
            return;
        }

        if (group.Kind == GroupKind.Identity && group.IdentityId is { } identityId && _model.Identity(identityId) is { } identity)
        {
            var sole = group.TenantKey is { } soleKey ? _model.Tenant(soleKey) : null;
            PanelMenus.IdentityMenu(_model, identity, sole, XamlRoot).ShowAt(anchor);
        }
        else if (group.Kind == GroupKind.Tenant && group.TenantKey is { } key && _model.Tenant(key) is { } tenant)
        {
            PanelMenus.TenantMenu(_model, tenant, XamlRoot).ShowAt(anchor);
        }
    }

    /// <summary>The account row's Sign in button: re-runs the account's own sign-in method and clears the flag.</summary>
    private void OnSignInAgainClick(object sender, RoutedEventArgs e)
    {
        if (_model is not null && Group(sender) is { IdentityId: { } identityId })
        {
            PanelMenus.RetrySignIn(_model, identityId);
        }
    }

    // MARK: Footer

    private void OnAddAccount(object sender, RoutedEventArgs e) => App.Current.OpenAddAccount();

    private void OnContinueWithCli(object sender, RoutedEventArgs e) => App.Current.OpenAddAccount(SignInMethod.AzureCLI);

    /// <summary>
    /// The shared-app quick start: the no-SLA caveat first, then the shared id through the normal
    /// client-id change path. The setup panel only shows with no accounts, so nothing is signed out.
    /// </summary>
    private async void OnQuickStartShared(object sender, RoutedEventArgs e)
    {
        if (_model is null || !await SharedAppConsent.ConfirmAsync(XamlRoot))
        {
            return;
        }

        SetupError.Visibility = Visibility.Collapsed;
        try
        {
            _model.ApplyClientId(AppSettings.SharedClientId);
        }
        catch (Exception ex) when (ex is PimException or InvalidOperationException)
        {
            SetupError.Text = ex is PimException pim ? pim.UserMessage : ex.Message;
            SetupError.Visibility = Visibility.Visible;
        }
    }

    private void OnGrantSharedConsent(object sender, RoutedEventArgs e)
    {
        if (_model?.SharedAppAdminConsentUrl() is { } url)
        {
            _ = Windows.System.Launcher.LaunchUriAsync(url);
        }
    }

    private void OnSettings(object sender, RoutedEventArgs e) => App.Current.OpenSettings();

    private void OnQuit(object sender, RoutedEventArgs e) => App.Current.Quit();
}
