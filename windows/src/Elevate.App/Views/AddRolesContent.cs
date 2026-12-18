using Elevate.App.ViewModels;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>
/// Picks eligible roles from every account and tenant to add to a profile, as a page over its
/// editor in the flyout. Roles the profile already holds are listed but disabled, so a search that
/// finds nothing new says why. Cancel or Back adds nothing. Port of the macOS <c>AddRolesPicker</c>.
/// </summary>
internal sealed partial class AddRolesContent : UserControl
{
    private readonly AppModel _model;
    private readonly HashSet<RoleKey> _inProfile;
    private readonly HashSet<RoleKey> _picked = [];
    private readonly TextBox _search = new() { PlaceholderText = "Search roles, tenants or subscriptions" };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _add = new() { Content = "Add roles", IsEnabled = false, MinWidth = 90 };
    private readonly StackPanel _groups = new() { Spacing = 8 };
    private readonly SelectorBar _kinds = new();
    private RoleScopeKind? _kind;

    public AddRolesContent(AppModel model, ActivationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _model = model;
        ProfileId = profile.Id;
        _inProfile = profile.Entries.Select(e => e.RoleKey).ToHashSet();
        var resources = Shell.ThemeController.Current;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var content = new StackPanel { Spacing = 8, Padding = new Thickness(12, 12, 12, 8) };
        _search.TextChanged += (_, _) => Fill();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_search, "Search roles");
        content.Children.Add(_search);
        _kinds.Items.Add(new SelectorBarItem { Text = "All", Tag = null });
        _kinds.Items.Add(new SelectorBarItem { Text = "Entra", Tag = RoleScopeKind.EntraDirectory });
        _kinds.Items.Add(new SelectorBarItem { Text = "Azure", Tag = RoleScopeKind.AzureResource });
        _kinds.Items.Add(new SelectorBarItem { Text = "Groups", Tag = RoleScopeKind.Group });
        _kinds.Items.Add(new SelectorBarItem { Text = "Apps", Tag = RoleScopeKind.AppRole });
        _kinds.SelectedItem = _kinds.Items[0];
        _kinds.SelectionChanged += (s, _) =>
        {
            _kind = s.SelectedItem?.Tag as RoleScopeKind?;
            Fill();
        };
        content.Children.Add(_kinds);
        root.Children.Add(content);
        _groups.Padding = new Thickness(12, 0, 12, 12);
        var scroll = new ScrollViewer { Content = _groups, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        // Checked roles stay checked while a search hides them, so the count covers them all.
        var footer = new Grid
        {
            ColumnSpacing = 8,
            Padding = new Thickness(12, 8, 12, 8),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = (Brush)resources["DividerStrokeColorDefaultBrush"],
        };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _count.Foreground = (Brush)resources["TextFillColorSecondaryBrush"];
        footer.Children.Add(_count);
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        cancel.Click += (_, _) => _model.CloseAddProfileRoles([]);
        Grid.SetColumn(cancel, 1);
        footer.Children.Add(cancel);
        _add.Style = (Style)resources["AccentButtonStyle"];
        _add.Click += (_, _) => _model.CloseAddProfileRoles((RoleKey[])[.. _picked]);
        Grid.SetColumn(_add, 2);
        footer.Children.Add(_add);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;
        Fill();
        Loaded += (_, _) => _search.Focus(FocusState.Programmatic);
    }

    public Guid ProfileId { get; }

    private void Fill()
    {
        _groups.Children.Clear();
        var resources = Shell.ThemeController.Current;
        var secondary = (Brush)resources["TextFillColorSecondaryBrush"];
        var divider = (Brush)resources["DividerStrokeColorDefaultBrush"];
        var any = false;
        foreach (var identity in _model.Identities)
        {
            foreach (var tenant in _model.TenantsFor(identity.Id))
            {
                var roles = _model.RolesFor(tenant.Key)
                    // View-only rows could never run in a profile.
                    .Where(r => (_kind is null || r.Key.Scope.Kind == _kind) && _model.CanSelect(r.Key))
                    .Where(r => PanelFilter.Matches(_search.Text, r, tenant.DisplayName, identity.Upn, new[] { _model.SubscriptionName(r.Key) ?? string.Empty }))
                    .OrderBy(r => r.Key.Scope.Kind)
                    .ThenBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                var busy = _model.Busy.Contains(tenant.Key);
                if (roles.Count == 0 && !busy)
                {
                    continue;
                }

                any = true;
                var box = TenantGroupBox.Create(_model, tenant.Key, out var rows);
                if (busy)
                {
                    var loading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(10, 4, 10, 6) };
                    loading.Children.Add(new ProgressRing { Width = 14, Height = 14, IsActive = true });
                    loading.Children.Add(new TextBlock { Text = "loading…", FontSize = 12, Foreground = secondary, VerticalAlignment = VerticalAlignment.Center });
                    rows.Children.Add(loading);
                }

                var first = true;
                foreach (var role in roles)
                {
                    var row = Row(role);
                    if (!first)
                    {
                        row.BorderBrush = divider;
                        row.BorderThickness = new Thickness(0, 1, 0, 0);
                    }

                    first = false;
                    rows.Children.Add(row);
                }

                _groups.Children.Add(box);
            }
        }

        if (!any)
        {
            _groups.Children.Add(new TextBlock
            {
                Text = _search.Text.Trim().Length == 0 ? "No eligible roles loaded yet. Refresh the flyout and try again." : "No matches",
                FontSize = 12,
                Foreground = secondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4),
            });
        }

        UpdateButton();
    }

    private Grid Row(EligibleRole role)
    {
        var resources = Shell.ThemeController.Current;
        var key = role.Key;
        var already = _inProfile.Contains(key);
        var viewOnly = key.Scope.Kind == RoleScopeKind.EntraDirectory ? _model.EntraViewOnlyReason(key.TenantKey) : null;
        var grid = new Grid { Padding = new Thickness(10, 4, 10, 4), ColumnSpacing = 10, MinHeight = 40 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(TenantGroupBox.RoleName(role.DisplayName, PrivilegedRoles.IsPrivileged(role)));
        // The typed scope, with the parent subscription for anything nested under one.
        label.Children.Add(new TextBlock
        {
            Text = RoleCaption.Text(role, null, _model.SubscriptionName(key)),
            FontSize = 12,
            Foreground = (Brush)resources["TextFillColorSecondaryBrush"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var check = new CheckBox
        {
            Content = label,
            IsChecked = already || _picked.Contains(key),
            IsEnabled = !already && viewOnly is null,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(check, PrivilegedRoles.IsPrivileged(role) ? $"{role.DisplayName}, privileged role" : role.DisplayName);
        if (viewOnly is not null)
        {
            ToolTipService.SetToolTip(check, viewOnly);
        }

        check.Checked += (_, _) =>
        {
            _picked.Add(key);
            UpdateButton();
        };
        check.Unchecked += (_, _) =>
        {
            _picked.Remove(key);
            UpdateButton();
        };
        grid.Children.Add(check);

        // An active role is still a fine thing to add: the profile is a selection, not access.
        var status = already ? null : SaveProfileContent.Status(_model.Active.GetValueOrDefault(key));
        var trailing = new TextBlock
        {
            Text = already ? "Already included" : status?.Text ?? PolicyNotes.Caption(role.Policy) ?? string.Empty,
            FontSize = 12,
            Foreground = (Brush)resources[status?.Brush ?? "TextFillColorSecondaryBrush"],
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(trailing, 1);
        grid.Children.Add(trailing);
        return grid;
    }

    private void UpdateButton()
    {
        _count.Text = $"{_picked.Count} selected";
        _add.Content = _picked.Count == 0 ? "Add roles" : $"Add {SaveProfileContent.Plural(_picked.Count, "role")}";
        _add.IsEnabled = _picked.Count > 0;
    }
}
