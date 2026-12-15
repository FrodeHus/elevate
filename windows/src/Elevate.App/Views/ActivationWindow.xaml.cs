using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Coordination;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Elevate.App.Views;

/// <summary>
/// Single and bulk activation in one window. Duration is a ComboBox in 30-minute steps capped at
/// the policy maximum, the reason is prefilled from the last activation, ticket fields appear only
/// when a policy demands them, and the Status column shows each row's outcome in place. Port of
/// the macOS <c>ActivationView</c>.
/// </summary>
public sealed partial class ActivationWindow : Window
{
    private sealed class Item
    {
        public required EligibleRole Role { get; init; }

        public required DurationPicker Duration { get; init; }

        public TextBlock? Status { get; init; }

        public ActivationStatusIcon? Ring { get; init; }

        public ActivationResult? Result { get; set; }
    }

    private readonly AppModel _model;
    private readonly IReadOnlyList<RoleKey> _keys;
    private readonly List<Item> _items = [];
    private bool _running;

    /// <summary>True while the dialog is holding for the first propagation probe.</summary>
    private bool _checking;

    public ActivationWindow(AppModel model, IReadOnlyList<RoleKey> keys)
    {
        InitializeComponent();
        _model = model;
        _keys = keys;
        var isBulk = keys.Count > 1;
        DialogWindows.Configure(this, isBulk ? $"Activate {keys.Count} roles" : "Activate role", isBulk ? 600 : 420, isBulk ? 520 : 440, Root, autoHeight: true);
        if (!isBulk)
        {
            LoadSingle(keys[0]);
            return;
        }

        DialogWindows.DefaultButton(Root, SubmitButton);
        DialogWindows.ReasonFirst(Reason, SubmitButton);
        Load();
        _model.Changed += OnModelChanged;
        Closed += (_, _) => _model.Changed -= OnModelChanged;
    }

    /// <summary>One role: the heading, then the shared form over the model's session. A role's form is in one place at a time.</summary>
    private void LoadSingle(RoleKey key)
    {
        var role = _model.Role(key);
        Heading.Text = role?.DisplayName ?? "Activate role";
        Scope.Text = role?.Detail ?? string.Empty;
        Scope.Visibility = role?.Detail is null ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(Scope, key.Scope is AzureResourceScope azure ? azure.Scope : role?.Detail);
        Subtitle.Text = $"{_model.Tenant(key.TenantKey)?.DisplayName ?? key.TenantId} · {_model.Identity(key.IdentityId)?.Upn ?? key.IdentityId}";
        foreach (var child in Root.Children.OfType<FrameworkElement>().Where(c => Grid.GetRow(c) >= 1))
        {
            child.Visibility = Visibility.Collapsed;
        }

        SingleForm.Visibility = Visibility.Visible;
        _model.ActivationWindowOpened(key);
        SingleForm.Bind(_model, key, compact: false);
        DialogWindows.DefaultButton(Root, SingleForm.Submit);
        SingleForm.Done += (_, _) => Close();
        Closed += (_, _) =>
        {
            SingleForm.Unbind();
            _model.ActivationWindowClosed(key);
        };
    }

    public IReadOnlyList<RoleKey> Keys => _keys;

    private bool IsBulk => _keys.Count > 1;

    /// <summary>
    /// Extend re-activates by deactivating first, so a scheduled start would revoke access now and
    /// hand it back later. The row is hidden, and scheduling forced off, whenever anything in the
    /// window is already active.
    /// </summary>
    private bool HasActiveItem => _items.Any(i => _model.Assignment(i.Role.Key)?.Status.Kind == AssignmentStatusKind.Active);

    private bool NeedsTicket => _items.Any(i => i.Role.Policy.RequiresTicket);

    private bool JustificationRequired => _items.Any(i => i.Role.Policy.RequiresJustification);

    private bool IsScheduling => ScheduleToggle.IsOn && !HasActiveItem;

    private DateTimeOffset StartAt
    {
        get
        {
            var date = StartDate.Date;
            return new DateTimeOffset(date.Year, date.Month, date.Day, StartTime.Time.Hours, StartTime.Time.Minutes, 0, DateTimeOffset.Now.Offset);
        }
    }

    private bool CanSubmit =>
        !_running && _items.Count > 0
        && ManagedPolicy.JustificationAccepted(Reason.Text, JustificationRequired, _model.Managed.MinimumJustificationLength)
        && (!NeedsTicket || !string.IsNullOrWhiteSpace(TicketNumber.Text))
        // A start that has slipped into the past while the window sat open is not submittable.
        && !(IsScheduling && StartAt <= DateTimeOffset.Now)
        && _model.IsOnline;

    private void Load()
    {
        foreach (var key in _keys)
        {
            if (_model.Role(key) is not { } role)
            {
                continue;
            }

            var remembered = _model.Remembered(key)?.LastDuration;
            var duration = remembered is { } r && r < role.Policy.DefaultDuration ? r : role.Policy.DefaultDuration;
            if (duration > role.Policy.MaximumDuration)
            {
                duration = role.Policy.MaximumDuration;
            }

            var picker = new DurationPicker { Maximum = role.Policy.MaximumDuration };
            picker.Duration = remembered ?? role.Policy.DefaultDuration;
            _items.Add(new Item { Role = role, Duration = picker, Status = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, Ring = new ActivationStatusIcon() });
        }

        Heading.Text = IsBulk ? $"Activate {_keys.Count} roles" : _items.FirstOrDefault()?.Role.DisplayName ?? "Activate role";
        var scope = IsBulk ? null : _items.FirstOrDefault()?.Role;
        Scope.Text = scope?.Detail ?? string.Empty;
        Scope.Visibility = scope?.Detail is null ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(Scope, scope?.Key.Scope is AzureResourceScope azure ? azure.Scope : scope?.Detail);
        var tenantKeys = _items.Select(i => i.Role.Key.TenantKey).Distinct().ToList();
        Subtitle.Text = tenantKeys.Count == 1
            ? $"{_model.Tenant(tenantKeys[0])?.DisplayName ?? tenantKeys[0].TenantId} · {_model.Identity(tenantKeys[0].IdentityId)?.Upn ?? tenantKeys[0].IdentityId}"
            : $"{tenantKeys.Count} tenants";
        Reason.Text = _keys.Select(k => _model.Remembered(k)?.Justification).FirstOrDefault(j => !string.IsNullOrEmpty(j)) ?? string.Empty;
        TicketRow.Visibility = NeedsTicket ? Visibility.Visible : Visibility.Collapsed;
        ScheduleRow.Visibility = HasActiveItem ? Visibility.Collapsed : Visibility.Visible;
        var start = DateTimeOffset.Now.AddHours(1);
        StartDate.Date = start;
        StartTime.Time = new TimeSpan(start.Hour, start.Minute - start.Minute % 5, 0);
        SubmitButton.Content = SubmitTitle;
        _model.ClearProgress(_keys);

        BulkPane.Visibility = Visibility.Visible;
        BuildBulkRows(tenantKeys);
        UpdateSubmit();
    }

    /// <summary>"Request" when every role in the window waits for an approver; otherwise the plain verb.</summary>
    private string SubmitTitle
    {
        get
        {
            var allApproval = _items.Count > 0 && _items.All(i => i.Role.Policy.RequiresApproval);
            var verb = allApproval ? "Request" : "Activate";
            return IsBulk ? $"{verb} all" : verb;
        }
    }

    // Fixed columns: the picker and the status keep their width even when a row has nothing to
    // report, so the rows line up; "7 h 30 min" fits the picker without truncation.
    private const double DurationColumn = 130;
    private const double StatusColumn = 160;

    private void BuildBulkRows(IReadOnlyList<TenantKey> tenantKeys)
    {
        BulkRows.Children.Clear();
        HeaderRow(BulkHeader);
        foreach (var tenantKey in tenantKeys)
        {
            var box = TenantGroupBox.Create(_model, tenantKey, out var boxRows);
            var first = true;
            foreach (var item in _items.Where(i => i.Role.Key.TenantKey == tenantKey))
            {
                boxRows.Children.Add(Row(item, first));
                first = false;
            }

            BulkRows.Children.Add(box);
        }
    }

    private static void HeaderRow(Grid grid)
    {
        grid.Children.Clear();
        grid.ColumnDefinitions.Clear();
        grid.Padding = new Thickness(10, 0, 10, 0);
        grid.ColumnSpacing = 10;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DurationColumn) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StatusColumn) });
        grid.Children.Add(Cell("Role", 0));
        grid.Children.Add(Cell("Duration", 1));
        grid.Children.Add(Cell("Status", 2));
    }

    private static TextBlock Cell(string text, int column)
    {
        var block = new TextBlock { Text = text, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        block.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        Grid.SetColumn(block, column);
        return block;
    }

    private Grid Row(Item item, bool first)
    {
        var grid = TenantGroupBox.RowGrid(DurationColumn, StatusColumn);
        if (!first)
        {
            grid.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"];
            grid.BorderThickness = new Thickness(0, 1, 0, 0);
        }

        // Where the role applies, as the list says it. The policy's demands live in the status column.
        var caption = $"{RoleCaption.Text(item.Role, null, _model.SubscriptionName(item.Role.Key))} · max {DurationPicker.Label(item.Role.Policy.MaximumDuration)}";
        grid.Children.Add(TenantGroupBox.NameCell(item.Role.DisplayName, caption, item.Role.Key, _model.IsPrivileged(item.Role.Key)));
        Grid.SetColumn(item.Duration, 1);
        item.Duration.VerticalAlignment = VerticalAlignment.Center;
        item.Duration.HorizontalAlignment = HorizontalAlignment.Stretch;
        grid.Children.Add(item.Duration);
        var status = TenantGroupBox.StatusCell(item.Ring, item.Status!, HorizontalAlignment.Left);
        Grid.SetColumn(status, 2);
        grid.Children.Add(status);
        UpdateStatus(item);
        return grid;
    }

    private static string Kind(RoleKey key) => key.Scope.Kind switch
    {
        RoleScopeKind.EntraDirectory => "Entra directory role",
        RoleScopeKind.AzureResource => "Azure resource role",
        RoleScopeKind.Group => "Group",
        _ => "App role",
    };

    private void UpdateStatus(Item item)
    {
        if (item.Status is null || item.Ring is null)
        {
            return;
        }

        var resources = Application.Current.Resources;
        // A manual Azure role can be rekeyed while this dialog still holds the original key.
        var progress = _model.Progress.GetValueOrDefault(item.Role.Key) ?? item.Result;
        item.Result = progress;
        item.Ring.SetPhase(progress switch
        {
            ActivationResult.Activated => ActivationIconPhase.Success,
            null when _running || _model.InFlight.Contains(item.Role.Key) => ActivationIconPhase.Working,
            _ => ActivationIconPhase.Hidden,
        });
        ToolTipService.SetToolTip(item.Status, null);
        switch (progress)
        {
            case ActivationResult.Activated:
                // "Active" is the service's own word and the reason people think an activation did
                // nothing; this dialog says what it can stand behind.
                var settled = _model.Propagation.TryGetValue(item.Role.Key, out var state) ? state : (PropagationState?)null;
                item.Status.Text = _checking && settled == PropagationState.Propagating
                    ? "Checking it is in effect…"
                    : settled == PropagationState.Ready ? "Ready" : "Activated";
                item.Status.Foreground = (Microsoft.UI.Xaml.Media.Brush)resources[
                    settled == PropagationState.Ready ? "SystemFillColorSuccessBrush" : "TextFillColorSecondaryBrush"];
                ToolTipService.SetToolTip(item.Status, settled switch
                {
                    PropagationState.Ready => "A probe confirmed the access works.",
                    PropagationState.Propagating => "PIM has recorded the activation; the access usually follows within minutes.",
                    _ => "PIM has recorded the activation. The panel row shows whether the access is in effect.",
                });
                break;
            case ActivationResult.Scheduled:
                item.Status.Text = "Scheduled";
                item.Status.Foreground = (Microsoft.UI.Xaml.Media.Brush)resources["AccentFillColorDefaultBrush"];
                break;
            case ActivationResult.PendingApproval:
                item.Status.Text = "Pending approval";
                item.Status.Foreground = (Microsoft.UI.Xaml.Media.Brush)resources["SystemFillColorCautionBrush"];
                break;
            case ActivationResult.Failed failed:
                item.Status.Text = failed.Error.UserMessage;
                item.Status.Foreground = (Microsoft.UI.Xaml.Media.Brush)resources["SystemFillColorCriticalBrush"];
                item.Status.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTipService.SetToolTip(item.Status, failed.Error.UserMessage);
                break;
            default:
                if (_running || _model.InFlight.Contains(item.Role.Key))
                {
                    item.Status.Text = "Activating…";
                    item.Status.Foreground = (Microsoft.UI.Xaml.Media.Brush)resources["TextFillColorSecondaryBrush"];
                }
                else
                {
                    // Before anything runs, the column says what the policy will ask for: "approval · MFA · Conditional Access".
                    var notes = PolicyNotes.Caption(item.Role.Policy);
                    item.Status.Text = notes ?? "Ready";
                    item.Status.TextTrimming = TextTrimming.CharacterEllipsis;
                    item.Status.Foreground = (Microsoft.UI.Xaml.Media.Brush)resources[item.Role.Policy.RequiresApproval ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush"];
                    ToolTipService.SetToolTip(item.Status, PolicyNotes.Explanation(item.Role.Policy));
                }

                break;
        }
    }

    private void OnModelChanged(object? sender, EventArgs e)
    {
        foreach (var item in _items)
        {
            UpdateStatus(item);
        }

        // With one or two roles the rows already are the progress.
        var showProgress = IsBulk && _items.Count >= 3 && (_running || _items.Any(i => i.Result is not null));
        ProgressRow.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
        if (showProgress)
        {
            ActivationProgressBar.Update(Segments, ProgressText, _items.Select(i => i.Result).ToList(), _running);
        }

        UpdateSubmit();
    }

    private void UpdateSubmit()
    {
        SubmitButton.IsEnabled = CanSubmit;
        var counter = JustificationCounter.Text(Reason.Text, _model.Managed.MinimumJustificationLength);
        ReasonCounter.Text = counter ?? string.Empty;
        ReasonCounter.Visibility = counter is null ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.IsEnabled = !_running;
        Running.IsActive = _running;
        Running.Visibility = _running ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) => UpdateSubmit();

    private void OnScheduleToggled(object sender, RoutedEventArgs e)
    {
        var on = ScheduleToggle.IsOn;
        StartDate.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        StartTime.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateSubmit();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        if (!CanSubmit)
        {
            return;
        }

        foreach (var item in _items) item.Result = null;
        _model.ClearProgress(_keys);
        _running = true;
        Failure.IsOpen = false;
        UpdateSubmit();
        OnModelChanged(this, EventArgs.Empty);
        var ticket = NeedsTicket && !string.IsNullOrWhiteSpace(TicketNumber.Text)
            ? new TicketInfo(TicketNumber.Text.Trim(), TicketSystem.Text.Trim())
            : null;
        // Two minutes of headroom: a start the service sees as "now" would activate immediately.
        DateTimeOffset? start = IsScheduling ? Max(StartAt, DateTimeOffset.Now.AddMinutes(2)) : null;
        var requests = _items.Select(i => new ActivationRequest(
            i.Role.Key, i.Duration.Duration, Reason.Text.Trim(), ticket, i.Role.Policy.AuthenticationContext, start)).ToList();
        try
        {
            var outcomes = await _model.ActivateAsync(requests);
            foreach (var outcome in outcomes)
            {
                if (_items.FirstOrDefault(i => i.Role.Key == outcome.RoleKey) is { } item) item.Result = outcome.Result;
            }
        }
        catch (Exception ex)
        {
            Failure.Message = ex.Message;
            Failure.IsOpen = true;
        }

        OnModelChanged(this, EventArgs.Empty);
        var allOk = _items.All(i => i.Result is ActivationResult.Activated or ActivationResult.Scheduled or ActivationResult.PendingApproval);
        var activated = _items.Where(i => i.Result is ActivationResult.Activated).Select(i => i.Role.Key).ToList();
        if (allOk && activated.Count > 0)
        {
            var dwell = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled ? ActivationIconPlayback.MorphDuration + .15 : .4;
            await Task.Delay(TimeSpan.FromSeconds(dwell));

            // Hold for the first probe rather than closing on the service's word. Whatever it says
            // the dialog closes: a role still propagating after this is the panel row's business.
            _checking = true;
            OnModelChanged(this, EventArgs.Empty);
            var inEffect = await _model.SettledInEffectAsync(activated, _model.ActivationInEffectHold);
            _checking = false;
            OnModelChanged(this, EventArgs.Empty);
            if (inEffect)
            {
                await Task.Delay(TimeSpan.FromSeconds(.5));
            }
        }

        _running = false;
        OnModelChanged(this, EventArgs.Empty);
        if (allOk)
        {
            Close();
        }
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
