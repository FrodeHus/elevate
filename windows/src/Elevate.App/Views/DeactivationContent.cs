using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>
/// Ends roles one recorded run activated. The list is that run's snapshot, never today's profile
/// entries: a role the run found already active was never its own and is not offered here. Port
/// of the macOS <c>DeactivateProfileView</c>. A page over the profile in the flyout: the run's roles
/// scroll, the count and the buttons stay below.
/// </summary>
internal sealed class DeactivationContent : UserControl
{
    private sealed record Row(ActiveAssignment Assignment, TextBlock Status, ActivationStatusIcon Icon, CheckBox Include)
    {
        /// <summary>Deactivated by this window; shown as the result until it closes.</summary>
        public bool Done { get; set; }
        public string? Error { get; set; }
        /// <summary>An unchecked role is kept for this pass only; it stays in the run for a later one.</summary>
        public bool Included => Include.IsChecked == true;
    }

    private readonly AppModel _model;
    private readonly List<ProfileRun> _runs;
    private readonly ComboBox _picker = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly List<Row> _rows = [];
    private readonly TextBlock _offline = new()
    {
        Text = "You are offline. Nothing can be deactivated until the connection is back.",
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly TextBlock _count = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _submit = new() { MinWidth = 150 };
    private readonly Button _cancel = new() { Content = "Cancel", MinWidth = 90 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private ProfileRun? _run;
    private bool _running;
    private bool _attempted;

    public DeactivationContent(AppModel model, Guid profileId)
    {
        _model = model;
        ProfileId = profileId;
        _runs = [.. model.ProfileRuns(profileId)];
        var resources = Shell.ThemeController.Current;
        var secondary = (Brush)resources["TextFillColorSecondaryBrush"];
        var root = new Grid { Padding = new Thickness(12, 12, 12, 8), RowSpacing = 8 };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var content = new StackPanel { Spacing = 12 };
        root.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        // The run as it was captured: its name then, and when it started, in local time with the zone.
        foreach (var run in _runs)
        {
            var local = run.StartedAt.ToLocalTime();
            _picker.Items.Add($"{run.ProfileName} · {local:g} UTC{local:zzz}");
        }

        _picker.Header = "Run";
        _picker.SelectionChanged += (_, _) => ShowRun();
        content.Children.Add(_picker);
        content.Children.Add(new TextBlock
        {
            Text = "Only roles activated by this run can be ended here. Roles that were already active when it ran stay active.",
            FontSize = 13,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(_list);
        _offline.Foreground = (Brush)resources["ElevateAttentionBrush"];
        content.Children.Add(_offline);

        _count.Foreground = secondary;
        // The destructive verb in the critical colour; Cancel stays neutral.
        _submit.Style = (Style)resources["AccentButtonStyle"];
        foreach (var state in (string[])["", "PointerOver", "Pressed"])
        {
            _submit.Resources["AccentButtonBackground" + state] = resources["ElevateCriticalBrush"];
            _submit.Resources["AccentButtonForeground" + state] = resources["ElevateOnPrimaryBrush"];
        }

        var footer = new Grid
        {
            ColumnSpacing = 8,
            Padding = new Thickness(0, 8, 0, 0),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = (Brush)resources["DividerStrokeColorDefaultBrush"],
        };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(_count);
        Grid.SetColumn(_cancel, 1);
        footer.Children.Add(_cancel);
        Grid.SetColumn(_submit, 2);
        footer.Children.Add(_submit);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);

        // The same one Back step as Escape and the header's arrow.
        _cancel.Click += (_, _) => _model.HandleEscape();
        _submit.Click += async (_, _) => await SubmitAsync();
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
        _picker.SelectedIndex = _runs.Count > 0 ? 0 : -1;
        Refresh();
    }

    public Guid ProfileId { get; }

    private void ShowRun()
    {
        _run = _picker.SelectedIndex >= 0 ? _runs[_picker.SelectedIndex] : null;
        _attempted = false;
        _cancel.Content = "Cancel";
        _rows.Clear();
        _list.Children.Clear();
        if (_run is not { } run)
        {
            return;
        }

        var resources = Shell.ThemeController.Current;
        var shared = _model.ProfileRunSharedEntries(run);
        foreach (var tenant in run.Entries.Select(e => e.Assignment.RoleKey.TenantKey).Distinct())
        {
            var box = TenantGroupBox.Create(_model, tenant, out var rows);
            foreach (var entry in run.Entries.Where(e => e.Assignment.RoleKey.TenantKey == tenant))
            {
                var key = entry.Assignment.RoleKey;
                var grid = new Grid { Padding = new Thickness(10, 6, 10, 6), ColumnSpacing = 10, MinHeight = 40 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });

                // Another profile listing the role starts it unchecked: ending it can interrupt other work.
                var include = new CheckBox { IsChecked = !shared.Contains(key), MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
                AutomationProperties.SetName(include, $"End {entry.DisplayName}");
                include.Checked += (_, _) => Refresh();
                include.Unchecked += (_, _) => Refresh();
                grid.Children.Add(include);

                var name = TenantGroupBox.NameCell(entry.DisplayName,
                    _model.Role(key) is { } role ? RoleCaption.Text(role, null, _model.SubscriptionName(key)) : null, key, _model.IsPrivileged(key));
                var others = _model.SharedProfileNames(key, run.ProfileId);
                if (others.Count > 0)
                {
                    // Sharing a definition is not ownership: this still ends only this run's assignment.
                    name.Children.Add(new TextBlock
                    {
                        Text = $"⚠ Also used by {string.Join(", ", others)}. Ending this assignment can interrupt other work.",
                        FontSize = 12,
                        Foreground = (Brush)resources["ElevateAttentionBrush"],
                        TextWrapping = TextWrapping.Wrap,
                    });
                }

                Grid.SetColumn(name, 1);
                grid.Children.Add(name);

                // Why and when, in text: a tooltip alone would hide it from the keyboard.
                var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                var icon = new ActivationStatusIcon { Downward = true, VerticalAlignment = VerticalAlignment.Center };
                var result = new Grid { ColumnSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                result.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                result.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                result.Children.Add(icon);
                Grid.SetColumn(status, 1);
                result.Children.Add(status);
                Grid.SetColumn(result, 2);
                grid.Children.Add(result);
                rows.Children.Add(grid);
                _rows.Add(new Row(entry.Assignment, status, icon, include));
            }

            _list.Children.Add(box);
        }

        Refresh();
        _ = RefreshAssignmentsAsync();
    }

    private async Task RefreshAssignmentsAsync()
    {
        foreach (var tenant in _rows.Select(r => r.Assignment.RoleKey.TenantKey).Distinct().ToList())
            await _model.RefreshAsync(tenant);
        Refresh();
    }

    private HashSet<RoleKey> Excluded => [.. _rows.Where(r => !r.Included).Select(r => r.Assignment.RoleKey)];

    /// <summary>Recomputed every second and on every change, so readiness always follows the last read.</summary>
    private void Refresh()
    {
        if (_running) return;
        var resources = Shell.ThemeController.Current;
        foreach (var row in _rows)
        {
            var handled = !row.Done && _model.ProfileAssignmentCompleted(row.Assignment);
            var refusal = row.Done || handled || !row.Included ? null : row.Error ?? _model.DeactivationRefusal(row.Assignment);
            row.Include.IsEnabled = !row.Done && !handled;
            row.Status.Text = row.Done ? "Deactivated" : handled ? "Already handled" : !row.Included ? "Keep active" : refusal ?? "Active";
            row.Status.Foreground = (Brush)resources[
                row.Done ? "ElevateActiveBrush"
                : handled || !row.Included ? "TextFillColorSecondaryBrush"
                : row.Error is not null ? "ElevateDangerBrush"
                : refusal is not null ? "ElevateAttentionBrush"
                : "ElevateActiveBrush"];
        }

        var targets = _run is { } run ? _model.ProfileRunTargets(run, Excluded) : new HashSet<RoleKey>();
        _picker.IsEnabled = true;
        _offline.Visibility = _model.IsOnline ? Visibility.Collapsed : Visibility.Visible;
        _count.Text = $"{targets.Count} selected";
        // Already ended or replaced: verified and marked handled in the same pass, never written to.
        var ended = _run is { } current ? _model.ProfileRunEnded(current, Excluded).Count : 0;
        _submit.Content = targets.Count == 0 && ended > 0 ? "Clear ended roles"
            : $"{(_attempted ? "Retry" : "Deactivate")} {SaveProfileContent.Plural(targets.Count, "role")}";
        // Nothing to submit offline, or while every checked role is blocked or already handled.
        _submit.IsEnabled = _model.IsOnline && (targets.Count > 0 || ended > 0);
    }

    private async Task SubmitAsync()
    {
        if (_run is not { } run) return;
        // Only checked, verified entries; a completed one is never in the set, so a retry cannot repeat it.
        var targets = _model.ProfileRunTargets(run, Excluded).Union(_model.ProfileRunEnded(run, Excluded)).ToHashSet();
        _running = true;
        _model.ProfileDeactivationBusy = true;
        _submit.IsEnabled = _cancel.IsEnabled = _picker.IsEnabled = false;
        foreach (var row in _rows) row.Include.IsEnabled = false;
        foreach (var row in _rows.Where(r => targets.Contains(r.Assignment.RoleKey)))
        {
            row.Error = null;
            row.Status.Text = "Deactivating…";
            row.Status.Foreground = (Brush)Shell.ThemeController.Resource("TextFillColorSecondaryBrush");
            row.Icon.SetPhase(ActivationIconPhase.Working);
            try
            {
                row.Error = await _model.DeactivateAssignmentAsync(row.Assignment);
                row.Done = row.Error is null;
            }
            catch (Exception ex) { row.Error = ex.Message; }
            row.Icon.SetPhase(row.Done ? ActivationIconPhase.Success : ActivationIconPhase.Hidden);
            row.Status.Text = row.Done ? "Deactivated" : row.Error;
        }
        _running = false;
        _model.ProfileDeactivationBusy = false;
        _attempted = true;
        _cancel.IsEnabled = true;
        _cancel.Content = "Done";
        Refresh();
    }
}
