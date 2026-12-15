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
        DialogWindows.Configure(this, isBulk ? "Review activation" : "Activate role", isBulk ? 600 : 420, isBulk ? 520 : 440, Root, autoHeight: true);
        if (!isBulk)
        {
            LoadSingle(keys[0]);
            return;
        }

        DialogWindows.DefaultButton(Root, SubmitButton);
        DialogWindows.ReasonFirst(Reason, SubmitButton, enterSubmits: false);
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

    /// <summary>Every role this window has sent. Their rows show an outcome; only a failed one can be sent again.</summary>
    private readonly HashSet<RoleKey> _submitted = [];

    /// <summary>The set the user last saw on the button. A set that moved since is confirmed before it is sent.</summary>
    private HashSet<RoleKey> _reviewed = [];

    /// <summary>Why a row is left out of this run; null for a row this window sent, which shows its outcome.</summary>
    private string? SkipReason(RoleKey key) => _submitted.Contains(key) ? null : _model.ActivationSkipReason(key);

    /// <summary>
    /// What the button would send: before a run every row that can be asked for, afterwards only
    /// confirmed failures. A sibling that succeeded, waits or is unknown is never sent again.
    /// </summary>
    private List<Item> Sendable => _items
        .Where(i => _model.ActivationSkipReason(i.Role.Key) is null
            && (_submitted.Count == 0 || (_submitted.Contains(i.Role.Key) && i.Result is ActivationResult.Failed)))
        .ToList();

    private int SkippedCount => _items.Count(i => SkipReason(i.Role.Key) is not null);

    /// <summary>Sent, finished, and the service never answered: neither a success nor a failure to retry.</summary>
    private List<Item> Unknown => _running ? [] : _items.Where(i => _submitted.Contains(i.Role.Key) && i.Result is null).ToList();

    private bool ChangedSinceReview => _submitted.Count == 0 && !_running && !_reviewed.SetEquals(Sendable.Select(i => i.Role.Key));

    // Policy is aggregated over what will be sent: a skipped role's ticket rule asks nothing of this run.
    private bool NeedsTicket => Sendable.Any(i => i.Role.Policy.RequiresTicket);

    private bool JustificationRequired => Sendable.Any(i => i.Role.Policy.RequiresJustification);

    private bool IsScheduling => StartMode.SelectedIndex == 1;

    private DateTime LocalStart
    {
        get
        {
            var date = StartDate.Date;
            return new DateTime(date.Year, date.Month, date.Day, StartTime.Time.Hours, StartTime.Time.Minutes, 0, DateTimeKind.Unspecified);
        }
    }

    private DateTimeOffset StartAt => new(LocalStart, TimeZoneInfo.Local.GetUtcOffset(LocalStart));

    /// <summary>Why the button is disabled, said beside it; null when it can be pressed.</summary>
    private string? Problem
    {
        get
        {
            if (!_model.IsOnline) return "Offline. Reconnect to submit.";
            if (Sendable.Count == 0) return _submitted.Count == 0 ? "Nothing to activate: every selected role is skipped." : null;
            var minimum = _model.Managed.MinimumJustificationLength;
            if (!ManagedPolicy.JustificationAccepted(Reason.Text, JustificationRequired, minimum))
            {
                return minimum > 0 ? $"Enter a justification of at least {minimum} characters." : "Enter a justification.";
            }

            if (NeedsTicket && string.IsNullOrWhiteSpace(TicketNumber.Text)) return "Enter a ticket number.";
            if (!IsScheduling) return null;
            // A start that has slipped into the past while the window sat open is not submittable.
            return ActivationSession.LocalStartProblem(LocalStart, TimeZoneInfo.Local) ?? (StartAt <= DateTimeOffset.Now ? "Choose a future start." : null);
        }
    }

    private bool CanSubmit => !_running && Sendable.Count > 0 && Problem is null;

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

        Heading.Text = "Review activation";
        Scope.Visibility = Visibility.Collapsed;
        var tenantKeys = _items.Select(i => i.Role.Key.TenantKey).Distinct().ToList();
        var accounts = tenantKeys.Select(t => t.IdentityId).Distinct().Count();
        Subtitle.Text = $"{_items.Count} selected · {accounts} account{(accounts == 1 ? "" : "s")} · {tenantKeys.Count} tenant{(tenantKeys.Count == 1 ? "" : "s")}";
        Reason.Text = _keys.Select(k => _model.Remembered(k)?.Justification).FirstOrDefault(j => !string.IsNullOrEmpty(j)) ?? string.Empty;
        var start = DateTimeOffset.Now.AddHours(1);
        StartDate.Date = start;
        StartTime.Time = new TimeSpan(start.Hour, start.Minute - start.Minute % 5, 0);
        _model.ClearProgress(Sendable.Select(i => i.Role.Key).ToList());
        _reviewed = [.. Sendable.Select(i => i.Role.Key)];

        BulkPane.Visibility = Visibility.Visible;
        BuildBulkRows(tenantKeys);
        UpdateSubmit();
    }

    /// <summary>A counted verb for what the button will actually send.</summary>
    private string SubmitTitle =>
        ChangedSinceReview ? "Confirm changes"
        : _submitted.Count > 0 ? $"Retry {Sendable.Count} failed"
        : PolicyNotes.SubmitTitle(Sendable.Select(i => i.Role.Policy).ToList(), IsScheduling);

    private string SummaryText =>
        ChangedSinceReview ? "The roles that can be activated changed since you last reviewed them. Check the rows, then confirm."
        : Unknown.Count > 0 ? $"{Unknown.Count} outcome{(Unknown.Count == 1 ? " is" : "s are")} unknown. Refresh before trying again."
        : _submitted.Count > 0 ? string.Join(" · ", new[] { $"{_submitted.Count} submitted", SkippedCount > 0 ? $"{SkippedCount} skipped" : null }.Where(x => x is not null))
        : PolicyNotes.SubmitSummary(Sendable.Select(i => i.Role.Policy).ToList(), SkippedCount);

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
        item.Duration.IsEnabled = _submitted.Count == 0 && !_running;
        if ((SkipReason(item.Role.Key) is { } skipped ? $"Skipped · {skipped}" : Unknown.Contains(item) ? "Unknown" : null) is { } label)
        {
            // Stays in view with its reason; it is not part of this run.
            item.Duration.IsEnabled = false;
            item.Ring.SetPhase(ActivationIconPhase.Hidden);
            item.Status.Text = label;
            item.Status.Foreground = (Microsoft.UI.Xaml.Media.Brush)resources["TextFillColorSecondaryBrush"];
            ToolTipService.SetToolTip(item.Status, null);
            return;
        }

        // A manual Azure role can be rekeyed while this dialog still holds the original key.
        var progress = _model.Progress.GetValueOrDefault(item.Role.Key) ?? item.Result;
        item.Result = progress;
        item.Ring.SetPhase(progress switch
        {
            ActivationResult.Activated => ActivationIconPhase.Success,
            null when _model.InFlight.Contains(item.Role.Key) => ActivationIconPhase.Working,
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
                if (_model.InFlight.Contains(item.Role.Key))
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
            ActivationProgressBar.Update(Segments, ProgressText, _items.Where(i => _submitted.Contains(i.Role.Key)).Select(i => i.Result).ToList(), _running);
        }

        UpdateSubmit();
    }

    private void UpdateSubmit()
    {
        var results = _submitted.Count > 0;
        Heading.Text = results ? "Activation results" : "Review activation";
        // The inputs belong to the review; a retry sends what was reviewed.
        ScheduleRow.Visibility = ReasonRow.Visibility = results ? Visibility.Collapsed : Visibility.Visible;
        TicketRow.Visibility = !results && NeedsTicket ? Visibility.Visible : Visibility.Collapsed;
        ReasonLabel.Text = JustificationRequired || _model.Managed.MinimumJustificationLength > 0 ? "Justification" : "Justification (optional)";
        SubmitButton.Content = SubmitTitle;
        SubmitButton.IsEnabled = ChangedSinceReview || CanSubmit;
        SubmitButton.Visibility = !results || Sendable.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = Problem ?? SummaryText;
        RefreshButton.Visibility = Unknown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var counter = JustificationCounter.Text(Reason.Text, _model.Managed.MinimumJustificationLength);
        ReasonCounter.Text = counter ?? string.Empty;
        ReasonCounter.Visibility = counter is null ? Visibility.Collapsed : Visibility.Visible;
        // Closing never withdraws what the service already accepted.
        CancelButton.Content = results ? "Done" : "Cancel";
        CancelButton.IsEnabled = !_running;
        Running.IsActive = _running;
        Running.Visibility = _running ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) => UpdateSubmit();

    private void OnStartDateChanged(object? sender, DatePickerValueChangedEventArgs e) => UpdateSubmit();

    private void OnStartTimeChanged(object? sender, TimePickerValueChangedEventArgs e) => UpdateSubmit();

    private void OnScheduleToggled(object sender, SelectionChangedEventArgs e)
    {
        if (StartDate is null)
        {
            // Raised while the XAML is still loading.
            return;
        }

        StartDate.Visibility = StartTime.Visibility = IsScheduling ? Visibility.Visible : Visibility.Collapsed;
        UpdateSubmit();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        foreach (var tenantKey in Unknown.Select(i => i.Role.Key.TenantKey).Distinct())
        {
            _ = _model.RefreshAsync(tenantKey, interactive: false);
        }
    }

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        if (ChangedSinceReview)
        {
            _reviewed = [.. Sendable.Select(i => i.Role.Key)];
            OnModelChanged(this, EventArgs.Empty);
            return;
        }

        if (!CanSubmit)
        {
            return;
        }

        // Frozen here: what the button showed is what is asked for, and nothing joins it later.
        var sending = Sendable;
        var ticket = NeedsTicket && !string.IsNullOrWhiteSpace(TicketNumber.Text)
            ? new TicketInfo(TicketNumber.Text.Trim(), TicketSystem.Text.Trim())
            : null;
        // Two minutes of headroom: a start the service sees as "now" would activate immediately.
        DateTimeOffset? start = IsScheduling ? Max(StartAt, DateTimeOffset.Now.AddMinutes(2)) : null;
        var requests = sending.Select(i => new ActivationRequest(
            i.Role.Key, i.Duration.Duration, Reason.Text.Trim(), ticket, i.Role.Policy.AuthenticationContext, start)).ToList();
        foreach (var item in sending)
        {
            item.Result = null;
            _submitted.Add(item.Role.Key);
        }

        _model.ClearProgress(requests.Select(r => r.RoleKey).ToList());
        _running = true;
        Failure.IsOpen = false;
        OnModelChanged(this, EventArgs.Empty);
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

        // Left out at dispatch (it gained access or a request meanwhile): back to a skipped row with its reason.
        foreach (var item in sending.Where(i => i.Result is null && !_model.Progress.ContainsKey(i.Role.Key) && _model.ActivationSkipReason(i.Role.Key) is not null))
        {
            _submitted.Remove(item.Role.Key);
        }

        OnModelChanged(this, EventArgs.Empty);
        var activated = sending.Where(i => i.Result is ActivationResult.Activated).Select(i => i.Role.Key).ToList();
        if (activated.Count > 0)
        {
            var dwell = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled ? ActivationIconPlayback.MorphDuration + .15 : .4;
            await Task.Delay(TimeSpan.FromSeconds(dwell));

            // Hold for the first probe rather than ending on the service's word. A role still
            // propagating after this is the panel row's business.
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
        // Only a run where every role was granted closes by itself: a pending, scheduled, failed
        // or unknown outcome stays up until the user has seen it.
        if (activated.Count == sending.Count)
        {
            Close();
        }
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
