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
    private readonly ObservableCollection<PanelGroup> _reviewGroups = [];
    // The "Discard selection?" dialog is up; the model's flag stays set until it is answered.
    private bool _askingDiscard;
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
        ReviewSource.Source = _reviewGroups;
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
        // Rows built in code pick their brushes when drawn: a theme change redraws them.
        ActualThemeChanged += (_, _) => Refresh();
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

        DrawRecovery(_model);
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
        DrawAccessBar(_model);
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
        // On the access packages page the line is about that page's own data.
        var (state, text) = PackagesView.Visibility == Visibility.Visible && _boundPackages is { } packages
            ? model.AccessPackagesSyncStatus(packages, DateTimeOffset.UtcNow)
            : model.SyncStatus(DateTimeOffset.UtcNow);
        if (FooterHint.Text != text) FooterHint.Text = text;
        SyncDot.Fill = (Microsoft.UI.Xaml.Media.Brush)Shell.ThemeController.Resource(state switch
        {
            SyncState.Synced => "ElevateActiveBrush",
            SyncState.Attention => "ElevateAttentionBrush",
            SyncState.Offline => "TextFillColorTertiaryBrush",
            _ => "TextFillColorSecondaryBrush",
        });
    }

    /// <summary>Active access: the three lists with their counts, and the account and tenant they show.</summary>
    private void DrawAccessBar(AppModel model)
    {
        var shown = List.Visibility == Visibility.Visible && model.PanelContent is PanelContent.Home && model.Identities.Count > 0;
        AccessBar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown)
        {
            return;
        }

        foreach (var (button, view, title) in new[]
        {
            (AccessActiveButton, AccessView.Active, "Active"),
            (AccessMineButton, AccessView.Mine, "My requests"),
            (AccessReviewButton, AccessView.Review, "To review"),
        })
        {
            var count = model.AccessCount(view);
            button.Content = $"{title} {count}";
            button.IsChecked = model.AccessView == view;
            AutomationProperties.SetName(button, $"{title}, {count}");
        }

        var scope = model.AccessScope is { } key ? model.AccessScopeLabel(key) : "All accounts and tenants";
        AccessScopeButton.Content = scope;
        AutomationProperties.SetName(AccessScopeButton, "Showing: " + scope);
        AccessScopeButton.Visibility = model.AccessScopeChoices.Count > 1 || model.AccessScope is not null ? Visibility.Visible : Visibility.Collapsed;
        AllTenantsButton.Visibility = model.AccessScope is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnAccessViewClick(object sender, RoutedEventArgs e)
    {
        if (_model is not null && sender is FrameworkElement { Tag: string tag } && Enum.TryParse<AccessView>(tag, out var view))
        {
            _model.AccessView = view;
        }

        Refresh();
    }

    private void OnAllTenants(object sender, RoutedEventArgs e)
    {
        if (_model is not null)
        {
            _model.AccessScope = null;
        }
    }

    /// <summary>Status and Subscription menus, filled when opened so they always show the model's current choices.</summary>
    private void BuildFilterMenus()
    {
        var access = new MenuFlyout();
        access.Opening += (_, _) =>
        {
            access.Items.Clear();
            if (_model is not { } model)
            {
                return;
            }

            var all = new RadioMenuFlyoutItem { Text = "All accounts and tenants", GroupName = "access", IsChecked = model.AccessScope is null };
            all.Click += (_, _) => model.AccessScope = null;
            access.Items.Add(all);
            foreach (var tenant in model.AccessScopeChoices)
            {
                var key = tenant.Key;
                var item = new RadioMenuFlyoutItem { Text = model.AccessScopeLabel(key), GroupName = "access", IsChecked = model.AccessScope == key };
                item.Click += (_, _) => model.AccessScope = key;
                access.Items.Add(item);
            }
        };
        AccessScopeButton.Flyout = access;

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
        // One global banner at a time; Settings → General still reports an update this hides.
        var banner = model.GlobalBanner(Sidebar.IsSignInVisible);
        OfflineBar.IsOpen = banner == PanelBanner.Offline;
        RefreshButton.IsEnabled = model.IsOnline;
        // The ring takes the icon's place while the tenant shown (or, elsewhere, any tenant) is being read.
        var refreshing = model.PanelContent is PanelContent.Tenant shownTenant ? model.Busy.Contains(shownTenant.Key) : model.Busy.Count > 0;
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
            UpdateBar.IsOpen = banner == PanelBanner.Update;
        }
        else
        {
            UpdateBar.IsOpen = false;
        }

        if (model.StartupError is { } fatal)
        {
            StartupErrorBar.Message = fatal;
            StartupErrorBar.IsOpen = banner == PanelBanner.StartupError;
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

        // Same precedence as the macOS panel (EmptyPanel): nothing until the saved accounts are
        // read, then a startup failure (the error bar above is what the user sees), then the
        // welcome, then the list. Settings is reachable in every one of those states.
        var inSettings = model.PanelContent is PanelContent.Settings;
        var empty = inSettings ? null : model.EmptyPanel;
        var welcome = empty is EmptyPanelKind.Welcome or EmptyPanelKind.NeedsSettings or EmptyPanelKind.Unavailable;
        var bodyHidden = empty is not null || inSettings;
        SettingsHost.Visibility = inSettings ? Visibility.Visible : Visibility.Collapsed;
        if (!inSettings)
        {
            SettingsHost.Content = null;
        }
        else if (SettingsHost.Content is null)
        {
            SettingsHost.Content = new SettingsView(model);
        }

        WelcomeView.Visibility = welcome ? Visibility.Visible : Visibility.Collapsed;
        if (welcome)
        {
            DrawWelcome(model, empty!.Value);
        }

        var content = model.PanelContent;
        var profileId = !bodyHidden && content is PanelContent.Profile p ? p.Id : (Guid?)null;
        var inPackages = !bodyHidden && content is PanelContent.AccessPackages or PanelContent.RequestPackage;
        var review = !bodyHidden && content is PanelContent.ReviewSelection;
        var request = !bodyHidden && content is PanelContent.ReviewRequest rr ? rr.Key : null;
        var deactivating = !bodyHidden && content is PanelContent.DeactivateProfile dp ? dp.Id : (Guid?)null;
        var knownRoles = !bodyHidden && content is PanelContent.KnownRoles ? model.KnownRolesDraft : null;
        var profilesPage = !bodyHidden && content is PanelContent.Profiles pp ? pp.Page : null;
        ProfilesHost.Visibility = profilesPage is null ? Visibility.Collapsed : Visibility.Visible;
        if (profilesPage is null)
        {
            ProfilesHost.Content = null;
        }
        else if (model.AddingProfileRoles && profilesPage is ProfilesPage.Edit adding && model.Profile(adding.Id) is { } target)
        {
            if ((ProfilesHost.Content as AddRolesContent)?.ProfileId != adding.Id)
            {
                ProfilesHost.Content = new AddRolesContent(model, target);
            }
        }
        else if (ProfilesHost.Content is not ManageProfilesContent)
        {
            ProfilesHost.Content = new ManageProfilesContent(model);
        }

        KnownRolesHost.Visibility = knownRoles is null ? Visibility.Collapsed : Visibility.Visible;
        if (knownRoles is null)
        {
            KnownRolesHost.Content = null;
        }
        else if ((KnownRolesHost.Content as ConfigureRolesContent)?.Draft != knownRoles)
        {
            KnownRolesHost.Content = new ConfigureRolesContent(model, knownRoles);
        }

        DeactivationHost.Visibility = deactivating is null ? Visibility.Collapsed : Visibility.Visible;
        if (deactivating is not { } deactivate)
        {
            DeactivationHost.Content = null;
        }
        else if ((DeactivationHost.Content as DeactivationContent)?.ProfileId != deactivate)
        {
            DeactivationHost.Content = new DeactivationContent(model, deactivate);
        }

        RequestHost.Visibility = request is null ? Visibility.Collapsed : Visibility.Visible;
        if (request is null)
        {
            RequestHost.Content = null;
        }
        else if ((RequestHost.Content as DecisionContent)?.Key != request)
        {
            RequestHost.Content = new DecisionContent(model, request);
        }

        var tenantKey = !bodyHidden && content is PanelContent.Tenant shown ? shown.Key : (TenantKey?)null;
        var rolesState = tenantKey is { } stateKey ? model.RolesState(stateKey) : null;
        // A manual-roles tenant keeps its own "No roles configured." and its Configure link.
        var tenantBody = rolesState?.Body is { } b
            && !(b == TenantRolesBody.NoRoles && model.Tenant(tenantKey!.Value)?.DiscoveryMode == DiscoveryMode.ManualRoles) ? b : (TenantRolesBody?)null;
        DrawTenantStatus(model, tenantKey, rolesState, tenantBody);
        List.Visibility = bodyHidden || profileId is not null || inPackages || review || request is not null || deactivating is not null || knownRoles is not null || profilesPage is not null || tenantBody is not null ? Visibility.Collapsed : Visibility.Visible;
        List.IsItemClickEnabled = model.SelectMode;
        var step = review ? model.SelectionStep : null;
        StepHost.Visibility = step is null ? Visibility.Collapsed : Visibility.Visible;
        if (step is null)
        {
            StepHost.Content = null;
        }
        else if (StepHost.Content is null)
        {
            // Activation lists every checked role: one already active or on its way stays in view as skipped.
            StepHost.Content = step == SelectionStep.Activate
                ? new BulkActivationContent(model, (RoleKey[])[.. model.SelectionToSave])
                : new SaveProfileContent(model, (RoleKey[])[.. model.SelectionToSave]);
        }

        ReviewList.Visibility = review && step is null ? Visibility.Visible : Visibility.Collapsed;
        if (review && step is null)
        {
            // The role list is left as it was underneath: Back finds its rows and position unchanged.
            DrawReview(model);
        }
        else if (!bodyHidden && profileId is null && !inPackages && request is null && deactivating is null && knownRoles is null && profilesPage is null)
        {
            PanelListBuilder.Reconcile(_groups, PanelListBuilder.Build(model, DateTimeOffset.UtcNow));
        }

        DrawProfile(model, profileId);
        DrawPackages(model, inPackages ? content : null);

        Sidebar.Draw(model);
        DrawNotice(model);
        LayoutHeader();

        BulkBar.Visibility = model.SelectMode && step is null && profileId is null && !inPackages && !inSettings ? Visibility.Visible : Visibility.Collapsed;
        if (model.SelectMode)
        {
            var summary = model.SelectionSummary;
            var noun = model.SelectionNoun;
            // On the role list: what is checked but out of sight, and the way to the whole selection.
            BulkOffscreenRow.Visibility = summary.Selected > 0 && !review ? Visibility.Visible : Visibility.Collapsed;
            BulkOffscreen.Text = summary.OffscreenText ?? string.Empty;
            BulkCaption.Text = summary.Text;
            // Already active (or scheduled, or pending) roles are saved to a profile; activation skips them.
            // Nothing to activate reads "Activate", never "Activate 0 roles", and saving becomes the main action.
            var toActivate = model.SelectionToActivate.Count;
            BulkActivate.Content = toActivate == 0 ? "Activate" : $"Activate {toActivate} {noun}{(toActivate == 1 ? "" : "s")}";
            BulkActivate.IsEnabled = toActivate > 0 && model.IsOnline;
            // A role that is no longer available holds both actions back until it is unchecked in review.
            BulkProfile.IsEnabled = summary.Selected > 0 && !model.SelectionBlocked;
            var saveFirst = summary.Selected > 0 && toActivate == 0;
            var resources = Shell.ThemeController.Current;
            BulkProfile.Style = (Style)resources[saveFirst ? "AccentButtonStyle" : "DefaultButtonStyle"];
            BulkActivate.Style = (Style)resources[saveFirst ? "DefaultButtonStyle" : "AccentButtonStyle"];
            if (model.ConfirmingDiscardSelection && !_askingDiscard)
            {
                _ = AskDiscardAsync(model);
            }
        }
    }

    /// <summary>The review page's rows and the line under them; redrawn by the clock too, for the countdowns.</summary>
    private void DrawReview(AppModel model)
    {
        PanelListBuilder.Reconcile(_reviewGroups, PanelListBuilder.BuildReview(model, DateTimeOffset.UtcNow));
        ReviewInfo.Text = model.ReviewNote;
    }

    /// <summary>Done or Escape with roles checked: ask once, in the flyout, before unchecking them.</summary>
    private async Task AskDiscardAsync(AppModel model)
    {
        _askingDiscard = true;
        try
        {
            var count = model.SelectionCount;
            if (await DialogWindows.ConfirmAsync(XamlRoot, "Discard selection?",
                $"{count} selected role{(count == 1 ? "" : "s")} will be unchecked.", "Discard", "Keep selecting"))
            {
                model.SelectMode = false;
            }
            else
            {
                model.ConfirmingDiscardSelection = false;
            }
        }
        catch (Exception e)
        {
            // Another dialog was already open: nothing was asked, so nothing is discarded.
            App.Log("Discard selection dialog failed: " + e.Message);
            model.ConfirmingDiscardSelection = false;
        }
        finally
        {
            _askingDiscard = false;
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
        // The package list names the page and carries tenant and account itself; the request form keeps the tenant's header.
        var packageList = model.PanelContent is PanelContent.AccessPackages;
        var review = model.PanelContent is PanelContent.ReviewSelection;
        var request = model.PanelContent is PanelContent.ReviewRequest;
        var deactivation = model.PanelContent is PanelContent.DeactivateProfile;
        var knownRolesPage = model.PanelContent is PanelContent.KnownRoles;
        var profilesTitle = model.PanelContent is PanelContent.Profiles shownPage ? shownPage.Page switch
        {
            ProfilesPage.New => "New profile",
            ProfilesPage.Edit e when model.AddingProfileRoles => "Add roles",
            ProfilesPage.Edit e => model.Profile(e.Id) is { Source: ProfileSource.Managed } m ? m.Name : "Edit profile",
            _ => "Profiles",
        } : null;
        knownRolesPage |= profilesTitle is not null;
        var tenant = key is { } shown ? model.Tenant(shown) : null;
        var identity = tenant is null ? null : model.Identity(tenant.IdentityId);
        var inSettings = model.PanelContent is PanelContent.Settings;
        // Select mode on the role list: the tenant's actions give way to the count, Clear and Done.
        var selecting = model.SelectMode && profile is null && !inPackages && !inSettings && !review;
        HeaderTitle.Text = profilesTitle ?? (knownRolesPage ? "Known roles" : null) ?? (deactivation ? "Deactivate roles" : request ? (model.RequestDecision is { } approve ? approve ? "Approve request" : "Deny request" : "Review request")
            : review ? (model.SelectionStep is { } step ? AppModel.Title(step) : "Review selection") : packageList ? "Access packages"
            : profile?.Name ?? tenant?.DisplayName ?? (inSettings ? model.SettingsTitle : model.Identities.Count == 0 ? "Elevate"
            : model.PanelContent is PanelContent.Home ? "Active access" : "All tenants"));
        ProfileIcon.Visibility = profile is null ? Visibility.Collapsed : Visibility.Visible;
        SelectToggle.Visibility = model.EmptyPanel is null && profile is null && !inPackages && !inSettings && !review && !request && !deactivation && !knownRolesPage ? Visibility.Visible : Visibility.Collapsed;
        InfoButton.Visibility = packageList ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = inPackages || review || request || deactivation || knownRolesPage ? Visibility.Visible : Visibility.Collapsed;
        HeaderTools.Visibility = selecting ? Visibility.Collapsed : Visibility.Visible;
        SelectTools.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
        SelectCount.Text = $"{model.SelectionCount} selected";
        ClearButton.IsEnabled = model.SelectionCount > 0;
        PinButton.Visibility = Visibility.Collapsed;
        // Only where the title is the tenant's name: the packages page names the tenant below its own title.
        var titled = tenant is not null && profile is null && !packageList && !review;
        HeaderMonogram.Content = titled ? TenantMonogram.Create(tenant!.DisplayName, tenant.TenantId, 24, tenant.LogoUrl, tenant.DarkLogoUrl) : null;
        HeaderMonogram.Visibility = titled ? Visibility.Visible : Visibility.Collapsed;
        // The account sits under the name, beside the monogram rather than beneath it.
        OrganizationCaption.Margin = titled ? new Thickness(30, -3, 0, 0) : new Thickness(0);
        if (profile is not null)
        {
            DrawProfileHeader(model, profile);
            return;
        }

        AutomationProperties.SetName(TenantMenuButton, "Tenant menu");
        // The tag belongs to the tenant's name, not to the packages page's title.
        HomeTag.Visibility = tenant?.Source == TenantSource.Home && !packageList ? Visibility.Visible : Visibility.Collapsed;
        // Active access says how much is held; an organization's caption stays first when there is one.
        var active = model.TotalActiveCount;
        var across = model.ActiveAccessGroups.Count;
        var held = model.PanelContent is PanelContent.Home && model.Identities.Count > 0 && active > 0
            ? $"{active} active {(active == 1 ? "assignment" : "assignments")} across {across} {(across == 1 ? "tenant" : "tenants")}"
            : null;
        var caption = review ? model.ReviewCaption : packageList ? null : tenant is not null ? identity?.Upn
            : model.HeaderCaption is { } organization && held is not null ? $"{organization} · {held}" : model.HeaderCaption ?? held;
        OrganizationCaption.Text = caption ?? string.Empty;
        OrganizationCaption.Visibility = string.IsNullOrEmpty(caption) ? Visibility.Collapsed : Visibility.Visible;
        OfflinePill.Visibility = tenant is null && !model.IsOnline ? Visibility.Visible : Visibility.Collapsed;
        AccessPackagesButton.Visibility = tenant?.AccessPackagesAvailable == true && !inPackages && !selecting ? Visibility.Visible : Visibility.Collapsed;
        TenantMenuButton.Visibility = tenant is null || selecting ? Visibility.Collapsed : Visibility.Visible;
        SearchBox.PlaceholderText = tenant is not null ? $"Search roles in {tenant.DisplayName}"
            : model.PanelContent is PanelContent.Home && model.AccessView != AccessView.Active ? "Search requester, role, scope, tenant or account"
            : "Search roles";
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
        var resources = Shell.ThemeController.Current;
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
            ProfileActions.Menu(_model, p.Id, XamlRoot).ShowAt((FrameworkElement)sender);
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
            case PanelAction.ShowReview:
                _model.OpenReview(_model.PanelContent is PanelContent.Tenant t ? t.Key : _model.AccessScope);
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
        if (ReviewList.Visibility == Visibility.Visible)
        {
            DrawReview(_model);
        }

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
        // On the access packages page the one Refresh reads that page: catalogue, requests and assignments.
        if (PackagesView.Visibility == Visibility.Visible)
        {
            PackagesView.Reload();
        }
        else if (_model is not null)
        {
            // On a tenant view, only that tenant: a full refresh can take a while.
            _ = _model.RefreshAllAsync(userInitiated: true, only: _model.PanelContent is PanelContent.Tenant t ? t.Key : null);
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
        FrameworkElement[] tools = [OfflinePill, AccessPackagesButton, PinButton, TenantMenuButton, HeaderTools, SelectTools];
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

        // Select mode: Space checks the row, once (handled here, so the list raises no click of its own); Return activates nothing.
        if (_model?.SelectMode == true && item.Content is RoleRow selectable
            && e.Key is Windows.System.VirtualKey.Space or Windows.System.VirtualKey.Enter)
        {
            if (e.Key == Windows.System.VirtualKey.Space && selectable.SelectEnabled)
            {
                _model.ToggleSelection(selectable.RoleKey);
            }

            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Enter && item.Content is RoleRow row && CanActivate(row))
        {
            Activate(row);
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Up && ReferenceEquals(sender, List) && List.IndexFromContainer(item) == 0)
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

    private void DrawRecovery(AppModel model)
    {
        if (!model.IsResetting)
        {
            RecoveryHost.Content = null;
            RecoveryHost.Visibility = Visibility.Collapsed;
            return;
        }

        if (RecoveryHost.Content is not ResetProgressView view)
        {
            RecoveryHost.Content = view = new ResetProgressView(model);
        }

        RecoveryHost.Visibility = Visibility.Visible;
        view.Update();
    }

    private Button? _noticeSettings;

    private void DrawNotice(AppModel model)
    {
        // The sign-in reminder is a global banner: it waits while a more urgent one shows.
        if (model.PanelNotice(Sidebar.IsSignInVisible) is { } notice
            && (!model.NoticeIsSignInReminder || model.GlobalBanner(Sidebar.IsSignInVisible) == PanelBanner.SignIn))
        {
            // As content, so an unbroken address wraps by character inside the column instead of clipping; kept when the text is unchanged.
            if (NoticeBar.Content is not TextBlock { } shown || shown.Text != notice)
            {
                NoticeBar.Content = new TextBlock { Text = notice, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(0, 6, 0, 8) };
            }

            // Unreadable saved state: the way to the same reset review Settings offers.
            if (notice == AppModel.UnreadableStateNotice)
            {
                if (_noticeSettings is null)
                {
                    _noticeSettings = new Button { Content = "Open Settings" };
                    _noticeSettings.Click += OnSettings;
                }

                NoticeBar.ActionButton = _noticeSettings;
            }
            else
            {
                NoticeBar.ActionButton = null;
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

    /// <summary>Only the close button dismisses the release; Draw closes the bar while a more urgent banner shows.</summary>
    private void OnUpdateClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
        {
            _model?.DismissUpdate();
        }
    }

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

    /// <summary>Every checked role, active ones included; saving never activates anything.</summary>
    private void OnBulkProfile(object sender, RoutedEventArgs e)
    {
        if (_model is null || _model.Selection.Count == 0 || _model.SelectionBlocked)
        {
            return;
        }

        _model.OpenSelectionStep(SelectionStep.SaveProfile);
    }

    private void OnReviewSelection(object sender, RoutedEventArgs e)
    {
        if (_model is not null)
        {
            _model.ReviewingSelection = true;
        }
    }

    private void OnClearSelection(object sender, RoutedEventArgs e) => _model?.ClearSelection();

    private void OnDoneSelection(object sender, RoutedEventArgs e) => _model?.LeaveSelectMode();

    /// <summary>Select mode: a click anywhere on a role's row checks or unchecks it. The checkbox handles its own clicks.</summary>
    private void OnListItemClick(object sender, ItemClickEventArgs e)
    {
        if (_model?.SelectMode == true && e.ClickedItem is RoleRow { SelectEnabled: true } row)
        {
            _model.ToggleSelection(row.RoleKey);
        }
    }

    // MARK: Approvals

    private static ApprovalRow? ApprovalOf(object sender) => (sender as FrameworkElement)?.DataContext as ApprovalRow;

    private void OnReviewClick(object sender, RoutedEventArgs e)
    {
        if (ApprovalOf(sender) is { } row)
        {
            _model?.OpenRequestReview(row.Request);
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

    /// <summary>Extend ends the current access first, so it always opens its review: no one-click path.</summary>
    private void OnExtendClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RoleRow row)
        {
            _model?.ExpandActivation(row.RoleKey, row.Place);
        }
    }

    /// <summary>Deactivate asks first, anchored to the assignment's own row, with Cancel focused.</summary>
    private void OnDeactivateClick(object sender, RoutedEventArgs e)
    {
        if (Row(sender) is not { } row || sender is not FrameworkElement anchor)
        {
            return;
        }

        var cancel = new Button { Content = "Cancel" };
        var confirm = new Button { Content = "Deactivate" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(confirm, $"Deactivate {row.Name}");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        var content = new StackPanel { Spacing = 8, MaxWidth = 300 };
        content.Children.Add(new TextBlock { Text = "End this access now?", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        // The exact assignment: its role, where it applies and how it is held, and the time it has left.
        var target = string.Join(" · ", new[] { row.Name, row.Detail, row.Countdown }.Where(x => !string.IsNullOrEmpty(x)));
        content.Children.Add(new TextBlock { Text = $"{target}. Other assignments stay as they are.", FontSize = 12, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(buttons);
        var flyout = new Flyout { Content = content };
        cancel.Click += (_, _) => flyout.Hide();
        confirm.Click += (_, _) =>
        {
            flyout.Hide();
            DeactivateRow(row);
        };
        flyout.Opened += (_, _) => cancel.Focus(FocusState.Programmatic);
        flyout.ShowAt(anchor);
    }

    private void OnCancelScheduledClick(object sender, RoutedEventArgs e) =>
        ConfirmWithdraw(sender, scheduled: true);

    /// <summary>
    /// Withdrawing or canceling asks first, naming the account, tenant, role and scope, with Keep
    /// focused. Exactly the request on the row: a row without an instance names the role's only one.
    /// </summary>
    private void ConfirmWithdraw(object sender, bool scheduled)
    {
        if (Row(sender) is not { } row || sender is not FrameworkElement anchor || _model is not { } model
            || (row.Instance ?? model.Assignment(row.RoleKey)?.Id) is not { } id)
        {
            return;
        }

        var keep = new Button { Content = scheduled ? "Keep schedule" : "Keep request" };
        var confirm = new Button { Content = scheduled ? "Cancel schedule" : "Withdraw request" };
        AutomationProperties.SetName(confirm, $"{confirm.Content} for {row.Name}");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(keep);
        buttons.Children.Add(confirm);
        var content = new StackPanel { Spacing = 8, MaxWidth = 320 };
        content.Children.Add(new TextBlock { Text = scheduled ? "Cancel this schedule?" : "Withdraw this request?", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var key = row.RoleKey;
        var tenantName = model.Tenant(key.TenantKey)?.DisplayName ?? key.TenantId;
        var caption = row.Detail?.EndsWith(" · " + tenantName, StringComparison.Ordinal) == true
            ? row.Detail[..^(" · " + tenantName).Length]
            : row.Detail;
        var lines = new[]
        {
            model.SummaryName(key),
            caption,
            model.AccessScopeLabel(key.TenantKey),
        };
        content.Children.Add(new TextBlock { Text = string.Join("\n", lines.Where(x => !string.IsNullOrEmpty(x))), FontSize = 12, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock
        {
            Text = scheduled ? "Only a schedule that has not started is canceled." : "The approvers no longer see it.",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Shell.ThemeController.Resource("TextFillColorSecondaryBrush"),
        });
        content.Children.Add(buttons);
        var flyout = new Flyout { Content = content };
        keep.Click += (_, _) => flyout.Hide();
        confirm.Click += (_, _) =>
        {
            flyout.Hide();
            _ = scheduled ? model.CancelScheduleAsync(id) : model.CancelPendingAsync(id);
        };
        flyout.Opened += (_, _) => keep.Focus(FocusState.Programmatic);
        flyout.ShowAt(anchor);
    }

    private void DeactivateRow(RoleRow row)
    {
        if (_model is null)
        {
            return;
        }

        // Exactly the assignment on this row, looked up again now: never whichever comes first for the role.
        if (row.Instance is not { } id)
            _ = _model.DeactivateAsync(row.RoleKey);
        else if (_model.Active.Instance(id) is { Status.Kind: Elevate.Core.Models.AssignmentStatusKind.Active } assignment)
            _ = DeactivateRowAsync(assignment);
        else
            _ = _model.DeactivateAsync(id);
    }

    private async Task DeactivateRowAsync(Elevate.Core.Models.ActiveAssignment assignment)
    {
        if (_model is null) return;
        var error = await _model.DeactivateAssignmentAsync(assignment);
        if (error is not null) _model.Notice = error;
    }

    private void OnCancelPendingClick(object sender, RoutedEventArgs e) =>
        ConfirmWithdraw(sender, scheduled: false);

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

        // Part of the selection is out of sight (another tenant, a filter): show all of it first.
        if (_model.ActivationNeedsReview)
        {
            _model.ReviewingSelection = true;
            return;
        }

        _model.OpenSelectionStep(SelectionStep.Activate);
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

        var resources = Shell.ThemeController.Current;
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

    /// <summary>
    /// A tenant's status: a banner above its roles when offline or when some sources failed, and in
    /// place of them before the first read or when every source answered with none. "No roles" is
    /// never said from a read that did not finish or a source that failed.
    /// </summary>
    private void DrawTenantStatus(AppModel model, TenantKey? key, TenantRolesState? state, TenantRolesBody? body)
    {
        TenantStatusBar.Children.Clear();
        TenantStatusContent.Children.Clear();
        TenantStatusView.Visibility = body is null ? Visibility.Collapsed : Visibility.Visible;
        if (key is not { } k || state is null || model.Tenant(k) is not { } tenant)
        {
            TenantStatusBar.Visibility = Visibility.Collapsed;
            return;
        }

        var reading = model.Busy.Contains(k);
        if (state.Offline)
        {
            var last = state.LastRead is { } at ? $"Last updated {at.ToLocalTime():t}. " : string.Empty;
            TenantStatusBar.Children.Add(StatusInfo("Offline · Showing saved roles", last + "Reconnect before requesting access.", InfoBarSeverity.Informational, null));
        }

        foreach (var kind in state.Failed)
        {
            var retry = new Button { Content = $"Retry {AppModel.Label(kind)}", IsEnabled = !reading };
            retry.Click += async (_, _) => await model.RefreshAsync(k, new HashSet<RoleScopeKind> { kind });
            var reason = model.ReadFailures.TryGetValue(k, out var failures) && failures.TryGetValue(kind, out var r) ? r : string.Empty;
            TenantStatusBar.Children.Add(StatusInfo($"{AppModel.Label(kind)} roles couldn't load", reason, InfoBarSeverity.Warning, retry));
        }

        TenantStatusBar.Visibility = TenantStatusBar.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (body is not { } shownBody)
        {
            return;
        }

        var upn = model.Identity(tenant.IdentityId)?.Upn ?? tenant.IdentityId;
        // The tenant ID stands in when its name could not be read.
        var name = string.IsNullOrEmpty(tenant.DisplayName) ? tenant.TenantId : tenant.DisplayName;
        var checkAgain = new Button { Content = "Check again", IsEnabled = !reading && model.IsOnline };
        checkAgain.Click += async (_, _) => await model.RefreshAsync(k);
        switch (shownBody)
        {
            case TenantRolesBody.Checking:
                TenantStatusContent.Children.Add(StatusHeading("Checking your roles"));
                TenantStatusContent.Children.Add(StatusStep("Account connected", upn));
                TenantStatusContent.Children.Add(StatusStep("Tenant found", name));
                var loading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                loading.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16 });
                loading.Children.Add(new TextBlock { Text = "Loading assignments…" });
                TenantStatusContent.Children.Add(loading);
                break;
            case TenantRolesBody.NotChecked or TenantRolesBody.NotCheckedOffline:
                var offline = shownBody == TenantRolesBody.NotCheckedOffline;
                TenantStatusContent.Children.Add(StatusHeading(offline ? "Roles not checked yet" : "Roles couldn't be checked"));
                TenantStatusContent.Children.Add(StatusText(offline
                    ? $"Elevate is offline and has no saved roles for {name}. Your roles will load when the connection is back."
                    : model.TenantErrors.GetValueOrDefault(k) ?? $"Elevate could not read {name} for {upn}."));
                TenantStatusContent.Children.Add(checkAgain);
                break;
            default:
                TenantStatusContent.Children.Add(StatusHeading($"No roles found in {name}"));
                TenantStatusContent.Children.Add(StatusText($"{upn} has no eligible or active roles here. Check another tenant or ask your administrator about eligible assignments for this account."));
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var discover = new Button { Content = "Discover tenants…" };
                discover.Click += (_, _) => App.Current.OpenDiscoverTenants(tenant.IdentityId);
                actions.Children.Add(discover);
                actions.Children.Add(checkAgain);
                TenantStatusContent.Children.Add(actions);
                break;
        }
    }

    private static InfoBar StatusInfo(string title, string message, InfoBarSeverity severity, Button? action) => new()
    {
        Title = title,
        Message = message,
        Severity = severity,
        IsOpen = true,
        IsClosable = false,
        ActionButton = action,
    };

    private static TextBlock StatusHeading(string text)
    {
        var heading = new TextBlock { Text = text, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        return heading;
    }

    private static TextBlock StatusText(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true,
        Foreground = (Microsoft.UI.Xaml.Media.Brush)Shell.ThemeController.Resource("TextFillColorSecondaryBrush"),
    };

    private static StackPanel StatusStep(string title, string detail)
    {
        var step = new StackPanel { Spacing = 1 };
        step.Children.Add(new TextBlock { Text = "✓ " + title });
        step.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = (Microsoft.UI.Xaml.Media.Brush)Shell.ThemeController.Resource("TextFillColorSecondaryBrush") });
        return step;
    }

    private void DrawWelcome(AppModel model, EmptyPanelKind state)
    {
        var unavailable = state == EmptyPanelKind.Unavailable;
        WelcomeTitle.Text = unavailable ? "Sign-in is unavailable" : "Welcome to Elevate";
        WelcomeOrganizationLine.Text = model.FirstRunLine ?? string.Empty;
        WelcomeOrganizationLine.Visibility = model.HasFirstRunLine ? Visibility.Visible : Visibility.Collapsed;
        WelcomeMessage.Text = state switch
        {
            EmptyPanelKind.NeedsSettings => "Set the application (client) ID your IT team supplied in Settings to sign in.",
            EmptyPanelKind.Unavailable => "Your organization hasn't enabled a sign-in method for this device.",
            _ => "See your eligible roles across tenants and request access when you need it.",
        };
        var tagged = state == EmptyPanelKind.Welcome && model.AddAccountRoutes.DefaultUsable;
        WelcomeTag.Visibility = tagged ? Visibility.Visible : Visibility.Collapsed;
        WelcomeTagText.Text = model.Settings.IsClientIdManaged ? "Managed by your organization"
            : model.UsesSharedApp ? "Shared Elevate app" : "Elevate app registration";
        WelcomeAddAccount.Visibility = state == EmptyPanelKind.Welcome ? Visibility.Visible : Visibility.Collapsed;
        WelcomeImport.Visibility = state == EmptyPanelKind.Unavailable ? Visibility.Collapsed : Visibility.Visible;
        WelcomeOpenSettings.Visibility = state == EmptyPanelKind.NeedsSettings ? Visibility.Visible : Visibility.Collapsed;
        WelcomeConsent.Visibility = state == EmptyPanelKind.Welcome && model.SharedAppAdminConsentUrl() is not null
            ? Visibility.Visible : Visibility.Collapsed;
        // Only the organization's own help; never a way around its policy.
        WelcomeSupportLink.Content = model.SupportLinkLabel ?? string.Empty;
        WelcomeSupportLink.NavigateUri = model.SupportDestination;
        WelcomeSupportLink.Visibility = model.HasSupportLink ? Visibility.Visible : Visibility.Collapsed;
        WelcomeDocs.Visibility = model.HasFirstRunLine ? Visibility.Collapsed : Visibility.Visible;
    }

    // MARK: Footer

    private void OnAddAccount(object sender, RoutedEventArgs e) => App.Current.OpenAddAccount();

    private async void OnWelcomeImport(object sender, RoutedEventArgs e)
    {
        if (await App.Current.PickOpenFileAsync() is { } path)
        {
            var model = App.Current.Model!;
            model.OpenSettings(SettingsSection.General);
            await model.OpenImportFileAsync(path, fromWelcome: true);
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
