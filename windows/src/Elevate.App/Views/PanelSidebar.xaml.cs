using System.Text;
using Elevate.App.Services;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>
/// Scroll navigation together while keeping account and settings actions within reach.
/// </summary>
public sealed partial class PanelSidebar : UserControl
{
    private string _signature = string.Empty;


    private readonly Dictionary<string, Button> _signInButtons = new(StringComparer.Ordinal);
    public event EventHandler? SignInVisibilityChanged;

    public PanelSidebar()
    {
        InitializeComponent();
        TenantsScroll.ViewChanged += (_, args) =>
        {
            if (!args.IsIntermediate) SignInVisibilityChanged?.Invoke(this, EventArgs.Empty);
        };
        TenantsScroll.SizeChanged += (_, _) => SignInVisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool IsSignInVisible(string id)
    {
        if (!_signInButtons.TryGetValue(id, out var button) || button.ActualHeight == 0 || !button.IsLoaded) return false;
        var top = button.TransformToVisual(TenantsScroll).TransformPoint(new Windows.Foundation.Point()).Y;
        return top >= 0 && top + button.ActualHeight <= TenantsScroll.ViewportHeight;
    }

    private static Brush Res(string key) => (Brush)Shell.ThemeController.Resource(key);

    /// <summary>Redraws from the model when anything the sidebar shows has changed.</summary>
    public void Draw(AppModel model)
    {
        // The theme too: the rows read theme brushes when they are built.
        var signature = Signature(model) + Shell.ThemeController.IsDark;
        if (signature == _signature)
        {
            return;
        }

        _signature = signature;
        var inSettings = model.PanelSelection is PanelSelection.Settings;
        SettingsScroll.Visibility = inSettings ? Visibility.Visible : Visibility.Collapsed;
        TenantsScroll.Visibility = FooterPanel.Visibility = inSettings ? Visibility.Collapsed : Visibility.Visible;
        if (inSettings)
        {
            DrawSettings(model);
            return;
        }

        var showAccounts = model.EmptyPanel is null;
        var offset = TenantsScroll.VerticalOffset;
        OverviewPanel.Children.Clear();
        FavoritesPanel.Children.Clear();
        OverviewPanel.Visibility = showAccounts ? Visibility.Visible : Visibility.Collapsed;
        DrawProfiles(model, showAccounts);
        if (showAccounts)
        {
            DrawOverview(model);
            if (!model.ProfilesCollapsed) DrawFavorites(model);
        }

        _signInButtons.Clear();
        TenantsPanel.Children.Clear();
        if (showAccounts)
        {
            DrawTenants(model);
        }

        FooterPanel.Children.Clear();
        FooterPanel.Children.Add(new Border { Height = 1, Margin = new Thickness(2, 0, 2, 0), Background = Res("ElevateDividerBrush") });
        // Omitted when policy permits no route at all; Settings stays reachable regardless.
        if (model.EmptyPanel != EmptyPanelKind.Unavailable)
        {
            var add = Row(selected: false, height: 28, "Add account", () => App.Current.OpenAddAccount());
            add.Margin = new Thickness(0, 6, 0, 6);
            add.Content = Line(Icon("", 11, "TextFillColorSecondaryBrush"), Label("Add account…", "TextFillColorSecondaryBrush", semibold: false), null);
            FooterPanel.Children.Add(add);
        }

        var settings = Row(selected: false, 30, "Settings", () => App.Current.OpenSettings());
        settings.Content = Line(Icon("\uE713", 12, "TextFillColorSecondaryBrush"), Label("Settings", "TextFillColorSecondaryBrush", false), null);
        ToolTipService.SetToolTip(settings, "Settings (Ctrl+,)");
        FooterPanel.Children.Add(settings);
        // The rebuilt content is measured now so the scroll position can be put back.
        TenantsScroll.UpdateLayout();
        TenantsScroll.ChangeView(null, offset, null, disableAnimation: true);
    }

    // MARK: Settings

    private static string SettingsGlyph(SettingsSection section) => section switch
    {
        SettingsSection.General => "\uE713",
        SettingsSection.Accounts => "\uE716",
        SettingsSection.Registration => "\uE8D7",
        SettingsSection.Shortcut => "\uE765",
        SettingsSection.Organization => "\uE825",
        _ => "\uE946",
    };

    /// <summary>Back to roles, then one row per settings page.</summary>
    private void DrawSettings(AppModel model)
    {
        SettingsPanel.Children.Clear();
        var back = Row(selected: false, 30, "Back to roles", model.CloseSettings);
        back.Content = Line(Icon("\uE72B", 12, "TextFillColorSecondaryBrush"), Label("Back to roles", "TextFillColorSecondaryBrush", false), null);
        SettingsPanel.Children.Add(back);
        SettingsPanel.Children.Add(new TextBlock
        {
            Text = "SETTINGS",
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            CharacterSpacing = 80,
            Margin = new Thickness(8, 10, 0, 4),
            Foreground = Res("TextFillColorTertiaryBrush"),
        });
        foreach (var section in model.SettingsSections)
        {
            var selected = section == model.SettingsSection;
            var fg = selected ? OnAccent : "TextFillColorPrimaryBrush";
            var title = AppModel.Title(section);
            var row = Row(selected, 32, title, () => model.OpenSettings(section));
            row.Content = Line(Icon(SettingsGlyph(section), 12, fg), Label(title, fg, selected), null);
            SettingsPanel.Children.Add(row);
        }
    }

    // MARK: Signature

    /// <summary>Everything a row shows or does, so an unrelated model change redraws nothing.</summary>
    private static string Signature(AppModel model)
    {
        var sb = new StringBuilder();
        sb.Append(model.SettingsSection).Append(model.SettingsSections.Count).Append(model.IsConfigured).Append(model.EmptyPanel).Append('#').Append(model.PanelSelection).Append(model.PanelContent.GetType().Name).Append('#').Append(model.TotalActiveCount).Append('#').Append(model.AccessView).Append(model.PendingApprovalCount)
            .Append('#').Append(model.ProfilesCollapsed).Append(model.TenantsCollapsed).Append(model.TenantsNeedAttention);
        var hotKey = model.Settings.HotKeyProfileId is { } hk && model.Settings.HotKey is { } binding ? $"{hk}:{binding.Display}" : string.Empty;
        sb.Append("#hk:").Append(hotKey).Append("#profiles:").Append(model.Profiles.Count);
        foreach (var p in model.PinnedProfiles)
        {
            sb.Append('|').Append(p.Id).Append(':').Append(p.Name).Append(':').Append(p.Entries.Count).Append(':').Append(ProfileSummary.Caption(p.Entries)).Append(p.Source);
            if (AppModel.IsSidebarFavorite(p)) sb.Append(p.Entries[0].RoleKey);
        }

        foreach (var role in model.SuggestedFavorites)
        {
            sb.Append("|s:").Append(role.Key).Append(':').Append(role.DisplayName);
        }

        foreach (var identity in model.Identities)
        {
            sb.Append("#i:").Append(identity.Id).Append(':').Append(identity.Upn)
                .Append(':').Append(model.CollapsedIdentities.Contains(identity.Id))
                .Append(':').Append(model.NeedsSignIn(identity.Id))
                .Append(':').Append(identity.SignInMethod)
                .Append(':').Append(model.IsMethodAllowed(identity.SignInMethod))
                .Append(':').Append(model.SignInInFlight.Contains(identity.Id));
            foreach (var tenant in model.TenantsFor(identity.Id))
            {
                var mark = model.SidebarMark(tenant.Key);
                sb.Append("|t:").Append(tenant.Key).Append(':').Append(tenant.DisplayName).Append(':').Append(mark.Kind).Append(mark.Count)
                    .Append(':').Append(TenantTip(model, tenant)).Append(':').Append(model.Busy.Contains(tenant.Key));
            }
        }

        return sb.ToString();
    }

    private void DrawOverview(AppModel model)
    {
        var home = model.PanelContent is PanelContent.Home;
        var active = home && model.AccessView != AccessView.Review;
        var all = model.PanelContent is PanelContent.RoleList;
        var activeRow = Row(active, 32, $"Active access, {model.TotalActiveCount}", model.OpenActiveOverview);
        var fg = active ? OnAccent : "TextFillColorPrimaryBrush";
        activeRow.Content = Line(Icon("\uE823", 12, fg), Label("Active access", fg, false), Count(model.TotalActiveCount, active));
        OverviewPanel.Children.Add(activeRow);
        // Requests waiting for you, every account and tenant; there only while there are some.
        if (model.PendingApprovalCount is > 0 and var waiting)
        {
            var reviewing = (home && model.AccessView == AccessView.Review) || model.PanelContent is PanelContent.ReviewRequest;
            var reviewRow = Row(reviewing, 32, $"To review, {waiting}", () => model.OpenReview());
            fg = reviewing ? OnAccent : "TextFillColorPrimaryBrush";
            var count = Count(waiting, reviewing);
            count.Foreground = Res("ElevateAttentionBrush");
            reviewRow.Content = Line(Icon("\uE8FA", 12, fg), Label("To review", fg, false), count);
            OverviewPanel.Children.Add(reviewRow);
        }

        var allRow = Row(all, 32, "All tenants", model.BrowseAllTenants);
        fg = all ? OnAccent : "TextFillColorPrimaryBrush";
        allRow.Content = Line(Icon("\uE80F", 12, fg), Label("All tenants", fg, false), null);
        OverviewPanel.Children.Add(allRow);
    }

    private void DrawFavorites(AppModel model)
    {
        var favorites = model.SidebarFavorites;
        var suggestions = model.SuggestedFavorites;
        foreach (var profile in favorites)
        {
            var key = profile.Entries[0].RoleKey;
            var tenant = model.Tenant(key.TenantKey)?.DisplayName ?? key.TenantId;
            var account = model.Identity(key.IdentityId)?.Upn ?? key.IdentityId;
            var selected = model.SelectedProfile == profile.Id;
            var button = Row(selected, 46, $"{profile.Name}, {tenant}, {account}",
                () => _ = ProfileActions.RunAsync(model, profile.Id, PanelView.IsControlDown()));
            var text = new StackPanel();
            text.Children.Add(Label(profile.Name, selected ? OnAccent : "TextFillColorPrimaryBrush", false));
            var detail = Label(tenant, selected ? OnAccent : "TextFillColorSecondaryBrush", false);
            detail.FontSize = 12;
            text.Children.Add(detail);
            button.Content = Line(Icon("\uE735", 12, selected ? OnAccent : "ElevateFavoriteBrush"), text, null);
            ToolTipService.SetToolTip(button, $"{profile.Name}\n{tenant} · {account}");
            button.ContextRequested += (sender, args) =>
            {
                args.Handled = true;
                ProfileActions.Menu(model, profile.Id, XamlRoot).ShowAt((FrameworkElement)sender);
            };
            FavoritesPanel.Children.Add(button);
        }

        foreach (var role in suggestions)
        {
            FavoritesPanel.Children.Add(SuggestionRow(model, role));
        }
    }

    /// <summary>A role used often enough to suggest starring: the row opens it without starring; the buttons add or dismiss.</summary>
    private static Grid SuggestionRow(AppModel model, EligibleRole role)
    {
        var key = role.Key;
        var name = role.DisplayName;
        var tenant = model.Tenant(key.TenantKey)?.DisplayName ?? key.TenantId;
        var caption = $"Suggested · {tenant}";
        var button = Row(false, 46, $"Suggested favorite: {name}, {tenant}", () => model.ShowSuggestion(key));
        // The row grows when the name needs its second line.
        button.Height = double.NaN;
        button.Padding = new Thickness(8, 5, 6, 5);
        var text = new StackPanel();
        // The buttons sit beside the name only, so the tenant caption keeps the full width.
        var title = Label(name, "TextFillColorPrimaryBrush", false);
        title.Margin = new Thickness(0, 0, 54, 0);
        // A role name is too long for the space beside the buttons: wrap it once before trimming.
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxLines = 2;
        text.Children.Add(title);
        var detail = Label(caption, "TextFillColorSecondaryBrush", false);
        detail.FontSize = 12;
        text.Children.Add(detail);
        button.Content = Line(Icon("\uE734", 12, "ElevateFavoriteBrush"), text, null);
        ToolTipService.SetToolTip(button, $"{name}\n{caption}");

        void Add() => model.SetFavorite(key, name, true);
        void Dismiss() => model.DismissSuggestion(key);
        var menu = new MenuFlyout();
        var addItem = new MenuFlyoutItem { Text = "Add to favorites" };
        addItem.Click += (_, _) => Add();
        var dismissItem = new MenuFlyoutItem { Text = "Dismiss suggestion" };
        dismissItem.Click += (_, _) => Dismiss();
        menu.Items.Add(addItem);
        menu.Items.Add(dismissItem);
        button.ContextRequested += (sender, args) =>
        {
            args.Handled = true;
            menu.ShowAt((FrameworkElement)sender);
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 4, 0),
        };
        buttons.Children.Add(SmallButton("\uE710", "Add to favorites", $"Add {name}, {tenant} to favorites", Add));
        buttons.Children.Add(SmallButton("\uE711", "Dismiss suggestion", $"Dismiss suggestion for {name}, {tenant}", Dismiss));
        var grid = new Grid();
        grid.Children.Add(button);
        grid.Children.Add(buttons);
        return grid;
    }

    private static Button SmallButton(string glyph, string tooltip, string automationName, Action click)
    {
        var button = new Button
        {
            Style = (Style)Shell.ThemeController.Resource("SubtleButtonStyle"),
            Width = 24,
            Height = 24,
            MinHeight = 24,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(5),
            Content = Icon(glyph, 11, "TextFillColorSecondaryBrush"),
        };
        ToolTipService.SetToolTip(button, tooltip);
        AutomationProperties.SetName(button, automationName);
        button.Click += (_, _) => click();
        return button;
    }

    // MARK: Profiles

    private void DrawProfiles(AppModel model, bool showAccounts)
    {
        ProfilesPanel.Children.Clear();
        QuickHeader.Children.Clear();
        var profiles = model.SidebarProfiles;
        var starred = model.SidebarFavorites.Count;
        if (!showAccounts || (profiles.Count == 0 && starred == 0 && model.SuggestedFavorites.Count == 0))
        {
            QuickPanel.Visibility = Visibility.Collapsed;
            return;
        }

        QuickPanel.Visibility = Visibility.Visible;
        var selection = model.PanelSelection;
        var pinned = model.PinnedProfiles.Where(p => !AppModel.IsSidebarFavorite(p)).ToList();
        var pinnedSelected = pinned.Any(p => selection is PanelSelection.Profile s && s.Id == p.Id);
        var allSelected = !pinnedSelected && selection is PanelSelection.Profile current && profiles.Any(p => p.Id == current.Id);
        // What the section holds while collapsed: stars and pinned profiles; a suggestion is neither yet.
        var shown = (starred + pinned.Count).ToString(System.Globalization.CultureInfo.InvariantCulture);

        var heading = new Grid();
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var collapsed = model.ProfilesCollapsed;
        heading.Children.Add(SectionHeader("Quick access", collapsed, collapsed ? Secondary(shown) : null,
            collapsed ? $"{shown} items" : null, model.ToggleProfilesSection));
        if (!collapsed && profiles.Count > 0)
        {
            var all = new Button
            {
                Style = (Style)Shell.ThemeController.Resource("SubtleButtonStyle"),
                Height = 24,
                MinHeight = 24,
                Padding = new Thickness(7, 0, 7, 0),
                CornerRadius = new CornerRadius(12),
                Content = new TextBlock { Text = $"All {profiles.Count}", FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
            };
            if (allSelected)
            {
                Fill(all, Res("ElevateSelectedBrush"), Res(OnAccent));
            }
            else
            {
                all.Foreground = Res("TextFillColorSecondaryBrush");
            }

            ToolTipService.SetToolTip(all, "All profiles: search, run, pin and manage");
            AutomationProperties.SetName(all, $"All profiles, {profiles.Count}{(allSelected ? ", selected" : string.Empty)}");
            all.Click += (_, _) => AllProfilesFlyout.Show(model, all);
            Grid.SetColumn(all, 1);
            heading.Children.Add(all);
        }

        QuickHeader.Children.Add(heading);

        if (!collapsed)
        {
            foreach (var profile in pinned)
            {
                ProfilesPanel.Children.Add(ProfileRow(model, profile, selection is PanelSelection.Profile s && s.Id == profile.Id));
            }
        }

    }

    private Button ProfileRow(AppModel model, ActivationProfile profile, bool selected)
    {
        var id = profile.Id;
        var caption = ProfileSummary.Caption(profile.Entries);
        var button = Row(selected, height: 30, $"{profile.Name}, {caption}", () => _ = ProfileActions.RunAsync(model, id, PanelView.IsControlDown()));
        var fg = selected ? OnAccent : "TextFillColorPrimaryBrush";
        var icon = Icon(profile.Source == ProfileSource.Managed ? "\uE80F" : "\uE945", 12, selected ? fg : "TextFillColorSecondaryBrush");
        button.Content = Line(icon, Label(profile.Name, fg, semibold: true), null);
        var tip = $"{profile.Name} ({caption})";
        if (model.Settings.HotKeyProfileId == id && model.Settings.HotKey is { } hotKey)
        {
            tip += " · " + hotKey.Display;
        }

        ToolTipService.SetToolTip(button, tip + "\nClick to open. Ctrl-click to run with the last reason and durations");
        button.ContextRequested += (s, e) =>
        {
            e.Handled = true;
            ProfileActions.Menu(model, id, XamlRoot).ShowAt((FrameworkElement)s);
        };
        return button;
    }

    // MARK: Tenants

    private void DrawTenants(AppModel model)
    {
        var selection = model.PanelSelection;
        var total = model.TotalActiveCount;
        var collapsed = model.TenantsCollapsed;
        FrameworkElement? summary = null;
        if (collapsed)
        {
            var marks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            if (total > 0)
            {
                marks.Children.Add(Count(total, onAccent: false));
            }

            if (model.TenantsNeedAttention)
            {
                marks.Children.Add(Icon("\uE7BA", 12, "ElevateDangerBrush"));
            }

            summary = marks;
        }

        TenantsPanel.Children.Add(SectionHeader("Tenants", collapsed, summary,
            collapsed ? $"{total} active{(model.TenantsNeedAttention ? ", needs attention" : string.Empty)}" : null, model.ToggleTenantsSection));
        if (collapsed)
        {
            return;
        }

        foreach (var identity in model.Identities)
        {
            DrawIdentity(model, identity, selection);
        }
    }

    private void DrawIdentity(AppModel model, Identity identity, PanelSelection selection)
    {
        var id = identity.Id;
        var collapsed = model.CollapsedIdentities.Contains(id);
        var needsSignIn = model.NeedsSignIn(id);
        var tenants = model.TenantsFor(id);

        // The address toggles the account's tenants; the menu stays beside it, also for an account
        // that needs to sign in, which could not be signed out or removed without it.
        var header = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var toggle = new Button
        {
            Style = (Style)Shell.ThemeController.Resource("SubtleButtonStyle"),
            Height = 24,
            MinHeight = 24,
            Padding = new Thickness(6, 0, 2, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        var chevron = Icon(collapsed ? "" : "", 8, "TextFillColorSecondaryBrush");
        var upn = new TextBlock
        {
            Text = identity.Upn,
            FontSize = 12,
            Foreground = Res("TextFillColorSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var label = new Grid { ColumnSpacing = 4 };
        label.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        label.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        label.Children.Add(chevron);
        Grid.SetColumn(upn, 1);
        label.Children.Add(upn);
        toggle.Content = label;
        ToolTipService.SetToolTip(toggle, $"{identity.Upn}, signed in with {identity.SignInMethod.DetailedName}");
        AutomationProperties.SetName(toggle, collapsed ? $"Expand account {identity.Upn}" : $"Collapse account {identity.Upn}");
        toggle.Click += (_, _) => model.ToggleIdentity(id);
        header.Children.Add(toggle);

        var sole = tenants.Count == 1 ? tenants[0] : null;
        var menu = new Button
        {
            Style = (Style)Shell.ThemeController.Resource("SubtleButtonStyle"),
            Width = 24,
            Height = 24,
            MinHeight = 24,
            Content = Icon("", 12, "TextFillColorSecondaryBrush"),
        };
        AutomationProperties.SetName(menu, $"Account menu for {identity.Upn}");
        menu.Click += (_, _) => PanelMenus.IdentityMenu(model, identity, sole, XamlRoot).ShowAt(menu);
        Grid.SetColumn(menu, 1);
        header.Children.Add(menu);
        TenantsPanel.Children.Add(header);

        if (needsSignIn)
        {
            var signIn = SignInRow(model, identity);
            _signInButtons[id] = signIn;
            // A rebuilt row is not loaded when the notice is drawn right after; ask again once it is.
            signIn.Loaded += (_, _) => SignInVisibilityChanged?.Invoke(this, EventArgs.Empty);
            TenantsPanel.Children.Add(signIn);
        }

        if (collapsed)
        {
            return;
        }

        foreach (var tenant in tenants)
        {
            var row = TenantRow(model, tenant, selection is PanelSelection.Tenant t && t.Key == tenant.Key);
            if (needsSignIn)
            {
                row.IsEnabled = false;
                row.Opacity = 0.5;
            }

            TenantsPanel.Children.Add(row);
        }
    }

    private static Button SignInRow(AppModel model, Identity identity)
    {
        var allowed = model.IsMethodAllowed(identity.SignInMethod);
        var signingIn = model.SignInInFlight.Contains(identity.Id);
        var button = Row(false, height: 28, $"Sign in, {identity.Upn}", () => PanelMenus.RetrySignIn(model, identity.Id));
        Fill(button, Res("SystemFillColorCautionBackgroundBrush"), Res("TextFillColorPrimaryBrush"));
        FrameworkElement icon = signingIn
            ? new ProgressRing { Width = 12, Height = 12, IsActive = true }
            : Icon("", 12, "ElevateAttentionBrush");
        button.Content = Line(icon, Label("Sign in", "TextFillColorPrimaryBrush", semibold: true), null);
        button.IsEnabled = allowed && !signingIn;
        ToolTipService.SetToolTip(button, allowed ? $"Sign in again as {identity.Upn}" : AppModel.DisallowedMethodCaption);
        return button;
    }

    private static string TenantTip(AppModel model, TenantContext tenant)
    {
        var lines = new List<string> { tenant.DisplayName };
        if (tenant.DiscoveryMode == DiscoveryMode.ManualRoles)
        {
            lines.Add("Roles listed by hand");
        }

        if (model.EntraViewOnlyReason(tenant.Key) is { } viewOnly)
        {
            lines.Add(viewOnly);
        }

        if (tenant.AzureUnavailableReason is { } azure)
        {
            lines.Add(azure);
        }

        if (tenant.GroupsUnavailableReason is { } groups)
        {
            lines.Add(groups);
        }

        if ((model.TenantErrors.GetValueOrDefault(tenant.Key) ?? tenant.LastDiscoveryError) is { } error)
        {
            lines.Add("Failed: " + error);
        }

        return string.Join('\n', lines);
    }

    private static Button TenantRow(AppModel model, TenantContext tenant, bool selected)
    {
        var key = tenant.Key;
        var mark = model.SidebarMark(key);
        var state = mark.Kind switch
        {
            TenantMarkKind.Active => $", {mark.Count} active",
            TenantMarkKind.Error => ", needs attention",
            _ => string.Empty,
        };
        var syncing = model.Busy.Contains(key);
        var button = Row(selected, height: 28, tenant.DisplayName + (syncing ? ", syncing" : string.Empty) + state, () => model.Select(new PanelSelection.Tenant(key)));
        FrameworkElement? trailing = mark.Kind switch
        {
            TenantMarkKind.Active => Count(mark.Count, selected),
            TenantMarkKind.Error => Icon("\uE7BA", 12, selected ? OnAccent : "ElevateDangerBrush"),
            _ => null,
        };
        if (syncing)
        {
            var ring = new ProgressRing { Width = 12, Height = 12, IsActive = true };
            ToolTipService.SetToolTip(ring, "Syncing");
            var both = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            both.Children.Add(ring);
            if (trailing is not null)
            {
                both.Children.Add(trailing);
            }

            trailing = both;
        }
        button.Content = Line(TenantMonogram.Create(tenant.DisplayName, tenant.TenantId, 16, tenant.LogoUrl, tenant.DarkLogoUrl), Label(tenant.DisplayName, selected ? OnAccent : "TextFillColorPrimaryBrush", semibold: false), trailing);
        ToolTipService.SetToolTip(button, TenantTip(model, tenant));
        return button;
    }

    // MARK: Pieces

    private static TextBlock Secondary(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = Res("TextFillColorSecondaryBrush"),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A section header that collapses its section: chevron, caption, and a summary while collapsed.</summary>
    private static Button SectionHeader(string title, bool collapsed, FrameworkElement? summary, string? summaryName, Action toggle)
    {
        var button = new Button
        {
            Style = (Style)Shell.ThemeController.Resource("SubtleButtonStyle"),
            Height = 24,
            MinHeight = 24,
            Padding = new Thickness(6, 0, 6, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var grid = new Grid { ColumnSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(Icon(collapsed ? "\uE76C" : "\uE70D", 8, "TextFillColorSecondaryBrush"));
        var caption = new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Res("TextFillColorSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(caption, 1);
        grid.Children.Add(caption);
        if (summary is not null)
        {
            Grid.SetColumn(summary, 2);
            grid.Children.Add(summary);
        }

        button.Content = grid;
        AutomationProperties.SetName(button, $"{title}, {(collapsed ? "collapsed" : "expanded")}" + (summaryName is null ? string.Empty : ", " + summaryName));
        button.Click += (_, _) => toggle();
        return button;
    }

    private static FontIcon Icon(string glyph, double size, string brush) => new()
    {
        Glyph = glyph,
        FontSize = size,
        Foreground = Res(brush),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static TextBlock Label(string text, string brush, bool semibold) => new()
    {
        Text = text,
        FontSize = 13,
        FontWeight = semibold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        Foreground = Res(brush),
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    // Text on the selected row: the token text colour, the highlight text in high contrast.
    private const string OnAccent = "ElevateOnSelectedBrush";

    private static TextBlock Count(int n, bool onAccent) => new()
    {
        Text = n.ToString(System.Globalization.CultureInfo.InvariantCulture),
        FontSize = 12,
        Foreground = Res("ElevateActiveBrush"),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Icon (12 px column), label (takes the rest and trims) and a trailing mark.</summary>
    private static Grid Line(FrameworkElement? icon, FrameworkElement label, FrameworkElement? trailing)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = icon is null ? new GridLength(0) : new GridLength(icon is Border ? 16 : 12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (icon is not null)
        {
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            grid.Children.Add(icon);
        }

        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        if (trailing is not null)
        {
            Grid.SetColumn(trailing, 2);
            grid.Children.Add(trailing);
        }

        return grid;
    }

    /// <summary>A full-width sidebar row: a flat button of fixed height, its state in the automation name.</summary>
    private static Button Row(bool selected, double height, string automationName, Action click)
    {
        var button = new Button
        {
            Style = (Style)Shell.ThemeController.Resource("SubtleButtonStyle"),
            Height = height,
            MinHeight = height,
            Padding = new Thickness(8, 0, 6, 0),
            CornerRadius = new CornerRadius(7),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        if (selected)
        {
            Fill(button, Res("ElevateSelectedBrush"), Res(OnAccent));
        }

        AutomationProperties.SetName(button, selected ? automationName + ", selected" : automationName);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Pins a button's fill in every visual state, so hovering a selected row does not swap it for the hover grey.</summary>
    private static void Fill(Button button, Brush fill, Brush text)
    {
        // SubtleButtonStyle sets a transparent Background itself, which hides the resource override at rest.
        button.Background = fill;
        button.Foreground = text;
        foreach (var name in new[] { "ButtonBackground", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" })
        {
            button.Resources[name] = fill;
        }

        foreach (var name in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed" })
        {
            button.Resources[name] = text;
        }
    }
}
