using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>One profile in the Profiles window's list.</summary>
public sealed class ProfileListItem(Guid id) : ObservableObject
{
    private string _name = string.Empty;
    private string _caption = string.Empty;
    private string _glyph = "";
    private string _starLabel = "Not pinned";
    private Brush? _starBrush;

    public Guid Id { get; } = id;

    public string Name { get => _name; set => SetProperty(ref _name, value); }

    public string Caption { get => _caption; set => SetProperty(ref _caption, value); }

    public string Glyph { get => _glyph; set => SetProperty(ref _glyph, value); }

    public string StarLabel { get => _starLabel; set => SetProperty(ref _starLabel, value); }

    public Brush? StarBrush { get => _starBrush; set => SetProperty(ref _starBrush, value); }

    public void Update(ActivationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Name = profile.Name;
        Caption = ProfileSummary.Caption(profile.Entries);
        // A published profile's pin is the organization's choice, so its row carries a building
        // marker instead of a star the user could act on.
        if (profile.Source == ProfileSource.Managed)
        {
            Glyph = "";
            StarLabel = "Published by your organization";
            StarBrush = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
            return;
        }

        Glyph = profile.Pinned ? "" : "";
        StarLabel = profile.Pinned ? "Pinned" : "Not pinned";
        StarBrush = (Brush)Application.Current.Resources[profile.Pinned ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush"];
    }
}

/// <summary>
/// The Profiles window: every profile on the left, the selected one edited in place on the right.
/// Changes apply as they are made; Done only closes. Port of the macOS <c>ManageProfilesView</c>.
/// </summary>
public sealed partial class ManageProfilesWindow : Window
{
    private const double DurationColumn = 130;
    private const double RemoveColumn = 36;

    private readonly AppModel _model;
    private readonly ObservableCollection<ProfileListItem> _items = [];
    private readonly ObservableCollection<ProfileListItem> _published = [];
    private Guid? _selected;
    /// <summary>A new profile exists only as this draft until Create succeeds; Cancel leaves nothing behind.</summary>
    private bool _drafting;
    private bool _filling;
    private string _rolesSignature = string.Empty;
    /// <summary>The profile the editor currently shows, so a switch resets the name box and a model change does not.</summary>
    private Guid? _shown;

    public ManageProfilesWindow(AppModel model)
    {
        InitializeComponent();
        _model = model;
        DialogWindows.Configure(this, "Profiles", 760, 480, Root);
        ProfileList.ItemsSource = _items;
        PublishedList.ItemsSource = _published;
        _selected = model.ProfileToEdit ?? model.Profiles.FirstOrDefault()?.Id;
        model.ProfileToEdit = null;
        FillList();
        ShowEditor();
        _model.Changed += OnModelChanged;
        Closed += (_, _) => _model.Changed -= OnModelChanged;
    }

    private ActivationProfile? Selected => _selected is { } id ? _model.Profile(id) : null;

    private List<ActivationProfile> Matching(IEnumerable<ActivationProfile> profiles) =>
        [.. profiles.Where(p => PanelFilter.Matches(Search.Text, p.Name))];

    private void OnModelChanged(object? sender, EventArgs e)
    {
        if (_model.ProfileToEdit is { } wanted)
        {
            _selected = wanted;
            _drafting = false;
            _model.ProfileToEdit = null;
            Search.Text = string.Empty;
        }

        if (!_drafting && _selected is { } current && _model.Profile(current) is null)
        {
            _selected = _model.Profiles.FirstOrDefault()?.Id;
        }

        FillList();
        ShowEditor();
    }

    // MARK: The list

    private void FillList()
    {
        _filling = true;
        try
        {
            var mine = Matching(_model.State.Profiles);
            var published = Matching(_model.ManagedProfiles);
            Reconcile(_items, mine);
            Reconcile(_published, published);

            // Reordering only makes sense over the whole list; while filtering the handles are off.
            var unfiltered = Search.Text.Trim().Length == 0;
            ProfileList.CanReorderItems = unfiltered;
            ProfileList.CanDragItems = unfiltered;
            ProfileList.SelectedItem = _items.FirstOrDefault(i => i.Id == _selected);
            PublishedList.SelectedItem = _published.FirstOrDefault(i => i.Id == _selected);

            MineHeader.Visibility = ProfileList.Visibility = mine.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            PublishedHeader.Visibility = PublishedList.Visibility = published.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ListEmpty.Visibility = mine.Count + published.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ListEmpty.Text = unfiltered ? "No profiles yet." : $"No profile matches \"{Search.Text.Trim()}\".";
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>Reconciles by id so the ListView keeps its elements, its selection and its scroll position.</summary>
    private static void Reconcile(ObservableCollection<ProfileListItem> items, List<ActivationProfile> wanted)
    {
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (!wanted.Any(p => p.Id == items[i].Id))
            {
                items.RemoveAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var profile = wanted[i];
            var at = -1;
            for (var j = i; j < items.Count; j++)
            {
                if (items[j].Id == profile.Id)
                {
                    at = j;
                    break;
                }
            }

            if (at < 0)
            {
                items.Insert(i, new ProfileListItem(profile.Id));
            }
            else if (at != i)
            {
                items.Move(at, i);
            }

            items[i].Update(profile);
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => FillList();

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling)
        {
            return;
        }

        // The two lists share one selection; a deselection caused by the other list is not a choice.
        if (((ListView)sender).SelectedItem is not ProfileListItem picked)
        {
            return;
        }

        // A refused rename keeps its editor, with the name typed and the reason, instead of being left behind.
        if (!_drafting && !CommitName())
        {
            FillList();
            return;
        }

        _drafting = false;
        _selected = picked.Id;
        FillList();
        ShowEditor();
    }

    private void OnReordered(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.Items.FirstOrDefault() is not ProfileListItem moved)
        {
            return;
        }

        var from = _model.State.Profiles.FindIndex(p => p.Id == moved.Id);
        var to = _items.IndexOf(moved);
        if (from < 0 || to < 0 || from == to)
        {
            return;
        }

        // SwiftUI move semantics: the destination is the slot before the move, so a move down skips itself.
        _model.MoveProfiles((int[])[from], to > from ? to + 1 : to);
    }

    // MARK: The draft

    private void OnNewProfile(object sender, RoutedEventArgs e)
    {
        if (!_drafting && !CommitName())
        {
            return;
        }

        _drafting = true;
        _selected = null;
        DraftName.Text = string.Empty;
        FillList();
        ShowEditor();
        DraftName.Focus(FocusState.Programmatic);
    }

    private void OnDraftNameChanged(object sender, TextChangedEventArgs e)
    {
        DraftCreate.IsEnabled = !string.IsNullOrWhiteSpace(DraftName.Text);
        DraftRefusal.Visibility = Visibility.Collapsed;
    }

    private void OnDraftNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            OnDraftCreate(sender, e);
            e.Handled = true;
        }
    }

    private void OnDraftCancel(object sender, RoutedEventArgs e)
    {
        _drafting = false;
        _selected = _model.Profiles.FirstOrDefault()?.Id;
        FillList();
        ShowEditor();
    }

    private void OnDraftCreate(object sender, RoutedEventArgs e)
    {
        // Checked first, so a refused name stores nothing and leaves the panel's notice alone.
        var refusal = _model.ProfileNameRefusal(DraftName.Text);
        var created = refusal is null ? _model.SaveProfile(DraftName.Text, []) : null;
        if (created is null)
        {
            DraftRefusal.Text = refusal ?? "The profile could not be created.";
            DraftRefusal.Visibility = Visibility.Visible;
            DraftName.Focus(FocusState.Programmatic);
            DraftName.SelectAll();
            return;
        }

        _drafting = false;
        Search.Text = string.Empty;
        _selected = created.Id;
        FillList();
        ShowEditor();
    }

    // MARK: The editor

    private void ShowEditor()
    {
        var profile = _drafting ? null : Selected;
        Draft.Visibility = _drafting ? Visibility.Visible : Visibility.Collapsed;
        Editor.Visibility = profile is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyEditor.Visibility = profile is null && !_drafting ? Visibility.Visible : Visibility.Collapsed;
        if (profile is null)
        {
            _shown = null;
            EmptyTitle.Text = _model.Profiles.Count == 0 ? "No profiles yet" : "Select a profile";
            _rolesSignature = string.Empty;
            return;
        }

        _filling = true;
        try
        {
            // A rename in progress, or one that was refused, must not be thrown away by a model change.
            if (profile.Id != _shown)
            {
                _shown = profile.Id;
                NameBox.Text = profile.Name;
                NameRefusal.Visibility = Visibility.Collapsed;
            }
            else if (NameBox.FocusState == FocusState.Unfocused && NameRefusal.Visibility == Visibility.Collapsed
                && !string.Equals(NameBox.Text, profile.Name, StringComparison.Ordinal))
            {
                NameBox.Text = profile.Name;
            }

            // Everything that would change the organization's document is out: the name, the pin,
            // the roles, the durations and Delete. Run and the shortcut stay.
            var managed = profile.Source == ProfileSource.Managed;
            ManagedCaption.Visibility = managed ? Visibility.Visible : Visibility.Collapsed;
            NameBox.IsEnabled = !managed;
            PinBlock.Visibility = managed ? Visibility.Collapsed : Visibility.Visible;
            AddRolesButton.Visibility = managed ? Visibility.Collapsed : Visibility.Visible;
            NextRunCaption.Visibility = profile.Entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowSaveHint(managed);
            DurationHint.Text = managed
                ? "Durations come from your organization; you can still change them on the run."
                : "Durations are what the next run proposes; you can still change them then. Removing a role changes the profile only, never current access.";
            PinSwitch.IsOn = profile.Pinned;
            HotKeySwitch.IsOn = _model.Settings.HotKeyProfileId == profile.Id;
            HotKeyCaption.Text = _model.Settings.HotKey is { } key ? key.Display : "No shortcut recorded.";
            RunButton.IsEnabled = profile.Entries.Count > 0;
            ToolTipService.SetToolTip(RunButton, profile.Entries.Count > 0 ? "Review and activate this profile's roles" : "Add roles before running");
            var signature = profile.Id + "|" + string.Join(",", profile.Entries.Select(e => $"{e.RoleKey}:{e.LastDuration}"))
                + "|" + _model.Roles.Values.Sum(l => l.Count) + "|" + _model.Busy.Count + "|" + string.Join("|", Warnings(profile));
            if (signature != _rolesSignature)
            {
                _rolesSignature = signature;
                BuildRoles(profile);
            }
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>"Changes saved" only while nothing typed is waiting on a refusal.</summary>
    private void ShowSaveHint(bool managed)
    {
        var refused = NameRefusal.Visibility == Visibility.Visible;
        SaveHint.Text = managed ? "Managed by your organization. Read-only here." : refused ? "Name not saved" : "✓ Changes saved";
        SaveHint.Foreground = (Brush)Application.Current.Resources[refused && !managed ? "ElevateDangerBrush" : "TextFillColorSecondaryBrush"];
    }

    /// <summary>Why a published profile's entries are missing: never replaced by a similarly named role.</summary>
    private IEnumerable<string> Warnings(ActivationProfile profile) => profile.Source == ProfileSource.Managed
        ? _model.ManagedProfileWarnings.Where(w => w.StartsWith(profile.Name + ": ", StringComparison.Ordinal))
        : [];

    private void BuildRoles(ActivationProfile profile)
    {
        var managed = profile.Source == ProfileSource.Managed;
        RoleGroups.Children.Clear();
        var resources = Application.Current.Resources;
        var secondary = (Brush)resources["TextFillColorSecondaryBrush"];
        if (profile.Entries.Count == 0)
        {
            // A managed profile's entries appear as the tenants they name load; there is no Add roles.
            RoleGroups.Children.Add(new TextBlock
            {
                Text = managed
                    ? "No roles resolved yet. They appear once the tenants they name have loaded and you are eligible there."
                    : "No roles yet. Add roles picks from every account and tenant. An empty profile cannot run.",
                FontSize = 12,
                Foreground = secondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4),
            });
        }

        foreach (var warning in Warnings(profile))
        {
            RoleGroups.Children.Add(new TextBlock
            {
                Text = warning,
                FontSize = 12,
                Foreground = (Brush)resources["ElevateAttentionBrush"],
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 0, 4, 0),
            });
        }

        var divider = (Brush)resources["DividerStrokeColorDefaultBrush"];
        var id = profile.Id;
        foreach (var tenantKey in profile.Entries.Select(e => e.RoleKey.TenantKey).Distinct())
        {
            var box = TenantGroupBox.Create(_model, tenantKey, out var rows);
            var first = true;
            foreach (var entry in profile.Entries.Where(e => e.RoleKey.TenantKey == tenantKey))
            {
                var key = entry.RoleKey;
                var role = _model.Role(key);
                var policy = role?.Policy ?? RolePolicy.ManualDefault;
                var grid = TenantGroupBox.RowGrid(DurationColumn, RemoveColumn);
                if (!first)
                {
                    grid.BorderBrush = divider;
                    grid.BorderThickness = new Thickness(0, 1, 0, 0);
                }

                first = false;
                var scope = Caption(key, role, policy);
                grid.Children.Add(TenantGroupBox.NameCell(_model.SummaryName(key), scope, key, _model.IsPrivileged(key)));

                var picker = new DurationPicker { Maximum = policy.MaximumDuration, Duration = Proposed(entry, policy), IsEnabled = !managed };
                picker.VerticalAlignment = VerticalAlignment.Center;
                picker.HorizontalAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetName(picker, $"Next run duration for {_model.SummaryName(key)}, {scope}");
                picker.SelectionChanged += (_, _) =>
                {
                    if (!_filling)
                    {
                        _model.SetProfileEntryDuration(id, key, picker.Duration);
                    }
                };
                Grid.SetColumn(picker, 1);
                grid.Children.Add(picker);

                var remove = new Button
                {
                    Style = (Style)resources["SubtleButtonStyle"],
                    Width = 28,
                    Height = 28,
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = new FontIcon { Glyph = "", FontSize = 12 },
                };
                AutomationProperties.SetName(remove, $"Remove {_model.SummaryName(key)}, {scope}, from profile");
                ToolTipService.SetToolTip(remove, "Remove from profile. Current access is not changed.");
                remove.Click += (_, _) => _model.RemoveProfileEntry(id, key);
                Grid.SetColumn(remove, 2);
                grid.Children.Add(remove);
                rows.Children.Add(grid);
            }

            RoleGroups.Children.Add(box);
        }
    }

    /// <summary>The typed scope, with the parent subscription for anything nested under one, then the policy's notes.</summary>
    private string Caption(RoleKey key, EligibleRole? role, RolePolicy policy)
    {
        var scope = role is not null ? RoleCaption.Text(role, null, _model.SubscriptionName(key)) : key.Scope.Kind switch
        {
            RoleScopeKind.EntraDirectory => "Entra",
            RoleScopeKind.AzureResource => "Azure",
            RoleScopeKind.Group => "Group",
            _ => "App",
        } + " · not loaded";
        return PolicyNotes.Caption(policy) is { } notes ? $"{scope} · {notes}" : scope;
    }

    /// <summary>What the next run would propose today: the entry's own duration, else memory, else the policy.</summary>
    private TimeSpan Proposed(ActivationProfile.Entry entry, RolePolicy policy)
    {
        var wanted = entry.LastDuration ?? _model.Remembered(entry.RoleKey)?.LastDuration ?? policy.DefaultDuration;
        return wanted < policy.MaximumDuration ? wanted : policy.MaximumDuration;
    }

    /// <summary>Stores the name; false when it was refused, with the name typed and the reason left in place.</summary>
    private bool CommitName()
    {
        if (Selected is not { } profile || profile.Source == ProfileSource.Managed)
        {
            return true;
        }

        var trimmed = NameBox.Text.Trim();
        string? refusal = null;
        if (trimmed.Length == 0)
        {
            NameBox.Text = profile.Name;
        }
        else if (!string.Equals(trimmed, profile.Name, StringComparison.Ordinal))
        {
            refusal = _model.RenameProfile(profile.Id, trimmed);
        }

        NameRefusal.Text = refusal ?? string.Empty;
        NameRefusal.Visibility = refusal is null ? Visibility.Collapsed : Visibility.Visible;
        ShowSaveHint(managed: false);
        if (refusal is null)
        {
            // The list shows the new name at once; a rename alone does not raise Changed.
            FillList();
        }

        return refusal is null;
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (!_filling && NameRefusal.Visibility == Visibility.Visible)
        {
            NameRefusal.Visibility = Visibility.Collapsed;
            ShowSaveHint(managed: false);
        }
    }

    private void OnNameLostFocus(object sender, RoutedEventArgs e) => CommitName();

    private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            CommitName();
            e.Handled = true;
        }
    }

    private void OnPinToggled(object sender, RoutedEventArgs e)
    {
        if (_filling || Selected is not { } profile)
        {
            return;
        }

        if (_model.SetPinned(profile.Id, PinSwitch.IsOn))
        {
            PinHint.Visibility = Visibility.Collapsed;
            return;
        }

        PinHint.Text = ProfileActions.PinRefusedHint;
        PinHint.Visibility = Visibility.Visible;
        _filling = true;
        PinSwitch.IsOn = false;
        _filling = false;
    }

    private async void OnHotKeyToggled(object sender, RoutedEventArgs e)
    {
        if (_filling || Selected is not { } profile)
        {
            return;
        }

        // Taking the shortcut from another profile is asked first, naming that profile.
        if (HotKeySwitch.IsOn && _model.Settings.HotKeyProfileId is { } held && held != profile.Id && _model.Profile(held) is { } holder)
        {
            var move = await DialogWindows.ConfirmAsync(Root.XamlRoot, "Move the global shortcut?",
                $"{_model.Settings.HotKey?.Display ?? "The shortcut"} currently runs \"{holder.Name}\". It can run one profile at a time.",
                $"Use for \"{profile.Name}\"");
            if (!move || _model.Profile(profile.Id) is null)
            {
                _filling = true;
                HotKeySwitch.IsOn = _model.Settings.HotKeyProfileId == Selected?.Id;
                _filling = false;
                return;
            }
        }

        _model.SetHotKeyProfile(HotKeySwitch.IsOn ? profile.Id : null);
    }

    private void OnSettings(object sender, RoutedEventArgs e) => App.Current.OpenSettings(SettingsSection.Shortcut);

    private void OnRun(object sender, RoutedEventArgs e)
    {
        // Runs what is stored: a refused rename keeps the editor here instead of running the old name.
        if (Selected is not { } profile || !CommitName())
        {
            return;
        }

        _ = ProfileActions.RunAsync(_model, profile.Id, silentlyIfPossible: false, inPanel: false);
    }

    private async void OnAddRoles(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile || !CommitName())
        {
            return;
        }

        var dialog = new AddRolesDialog(_model, profile) { XamlRoot = Root.XamlRoot };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && _model.Profile(profile.Id) is not null)
        {
            _model.AddProfileEntries(profile.Id, dialog.Picked);
        }
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile)
        {
            return;
        }

        var id = profile.Id;
        var menu = new MenuFlyout();
        void Add(string text, Action action, bool enabled = true)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        var managed = profile.Source == ProfileSource.Managed;
        if (!managed)
        {
            // The keyboard's alternative to dragging; published profiles keep their place.
            var mine = _model.State.Profiles;
            Add("Move up", () => _model.MoveProfile(id, up: true), mine.FirstOrDefault()?.Id != id);
            Add("Move down", () => _model.MoveProfile(id, up: false), mine.LastOrDefault()?.Id != id);
            menu.Items.Add(new MenuFlyoutSeparator());
        }

        Add("Deactivate roles from run…", () => ProfileActions.OpenDeactivation(_model, id), _model.ProfileRuns(id).Count > 0);
        if (!managed)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            Add("Delete profile…", () => _ = ProfileActions.ConfirmDeleteAsync(_model, id, Root.XamlRoot));
        }

        menu.ShowAt(MoreButton);
    }

    private void OnDone(object sender, RoutedEventArgs e)
    {
        if (CommitName())
        {
            Close();
        }
    }
}
