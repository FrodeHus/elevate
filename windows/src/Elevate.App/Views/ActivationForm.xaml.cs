using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Elevate.App.Views;

/// <summary>
/// The single-role activation form over the model's <see cref="ActivationSession"/>: every field is
/// read from and written to the session, so the flyout hiding loses nothing. Hosted by the card
/// under a role row and by <see cref="ActivationWindow"/>. Port of <c>ActivationForm.swift</c>.
/// </summary>
public sealed partial class ActivationForm : UserControl
{
    private AppModel? _model;
    private RoleKey? _key;
    private ActivationSession? _session;

    /// <summary>True while the controls are being filled from the session, so their change events do not write back.</summary>
    private bool _loading;

    /// <summary>Under a panel row, which animates the request itself.</summary>
    private bool _compact;

    public ActivationForm()
    {
        InitializeComponent();
        Reason.Loaded += (_, _) => FocusFirst();
        // In a row template nobody calls Bind: the form binds itself to its row while its card shows.
        DataContextChanged += (_, _) => SyncWithRow();
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => SyncWithRow());
        Unloaded += (_, _) => { if (_inRow) { Unbind(); NoLongerShown(); } };
        Loaded += (_, _) => SyncWithRow();
    }

    private bool _inRow;

    /// <summary>The card this form told the model it is drawing.</summary>
    private ActivationCardHost? _shown;

    private void NoLongerShown()
    {
        if (_shown is { } shown && App.Current.Model is { } model && model.ActivationCardOnScreen == shown)
        {
            model.ActivationCardOnScreen = null;
        }

        _shown = null;
    }

    /// <summary>The card that was last scrolled into view and focused; one card is open at a time.</summary>
    private static ActivationCardHost? s_revealed;

    /// <summary>Raised after a submit that ended the session, and after Cancel; the window closes on it.</summary>
    public event EventHandler? Done;

    public Button Submit => SubmitButton;

    /// <summary>Shows the role's session. The caller has made sure one exists.</summary>
    public void Bind(AppModel model, RoleKey key, bool compact)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (ReferenceEquals(_model, model) && _key == key && _session is not null && model.ActivationSessions.GetValueOrDefault(key) == _session)
        {
            return;
        }

        Unbind();
        if (!model.ActivationSessions.TryGetValue(key, out var session))
        {
            return;
        }

        _model = model;
        _key = key;
        _session = session;
        _compact = compact;
        Root.Spacing = compact ? 6 : 10;
        Fill(session);
        model.Changed += OnModelChanged;
        Refresh();
    }

    public void Unbind()
    {
        if (_model is not null)
        {
            _model.Changed -= OnModelChanged;
        }

        _model = null;
        _key = null;
        _session = null;
    }

    private void SyncWithRow()
    {
        var row = DataContext as RoleRow;
        if (row is null)
        {
            // A recycled container has no row: it must not keep listening to the model.
            if (_inRow)
            {
                Unbind();
                NoLongerShown();
            }

            return;
        }

        _inRow = true;
        if (Visibility == Visibility.Visible && IsLoaded && App.Current.Model is { } model && row.Expanded)
        {
            // Once per opening, not each time a virtualized row comes back into view while scrolling.
            var host = new ActivationCardHost(row.RoleKey, row.Place);
            var fresh = s_revealed != host;
            Bind(model, row.RoleKey, compact: true);
            if (_session is not null)
            {
                // The model asks whether the card is drawn before deciding to notify.
                _shown = host;
                model.ActivationCardOnScreen = host;
            }

            if (fresh && _session is not null)
            {
                s_revealed = host;
                // After layout, when the card has its height: the whole card comes into view.
                DispatcherQueue.TryEnqueue(() =>
                {
                    StartBringIntoView();
                    FocusFirst();
                });
            }
        }
        else
        {
            // A recycled or collapsed container must never keep another role's form.
            Unbind();
            NoLongerShown();
            if (App.Current.Model?.ExpandedActivation is null)
            {
                s_revealed = null;
            }
        }
    }

    /// <summary>A review that ends access opens on Cancel, in the card and the window alike; anything else on the reason.</summary>
    private void FocusFirst()
    {
        if (Extending)
        {
            CancelButton.Focus(FocusState.Programmatic);
            return;
        }

        Reason.Focus(FocusState.Programmatic);
        Reason.SelectAll();
    }

    /// <summary>Whether submitting ends the role's current access first (an extension review).</summary>
    public bool Extending => _model is { } model && _key is { } key && model.ExtensionTarget(key) is not null;

    private void Fill(ActivationSession session)
    {
        _loading = true;
        var policy = session.Role.Policy;
        Duration.Maximum = policy.MaximumDuration;
        Duration.Duration = session.Duration;
        StartMode.SelectedIndex = session.ScheduleStart ? 1 : 0;
        // The pickers show wall-clock time here, whatever offset the start was stored with.
        var start = session.StartAt.ToLocalTime();
        StartDate.Date = start;
        StartTime.Time = new TimeSpan(start.Hour, start.Minute - start.Minute % 5, 0);
        Reason.Text = session.Justification;
        TicketNumber.Text = session.TicketNumber;
        TicketSystem.Text = session.TicketSystem;
        _loading = false;
    }

    private void OnModelChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        if (_model is not { } model || _key is not { } key || _session is not { } session)
        {
            return;
        }

        // Read on every refresh, not once: a kept draft follows its role's policy.
        var current = session.Role.Policy;
        TicketRow.Visibility = session.NeedsTicket ? Visibility.Visible : Visibility.Collapsed;
        ApprovalNotice.Visibility = current.RequiresApproval ? Visibility.Visible : Visibility.Collapsed;
        MfaNotice.Visibility = current.RequiresMfa ? Visibility.Visible : Visibility.Collapsed;
        ConditionalAccessNotice.Visibility = current.AuthenticationContext is null ? Visibility.Collapsed : Visibility.Visible;
        ConditionalAccessText.Text = $"Conditional Access applies (context {current.AuthenticationContext}); a step-up sign-in may follow";
        ApprovalText.Text = "Requires approval. " + (session.ScheduleStart ? "The requested start is not guaranteed." : "Access starts only after approval.");
        // The live assignment, not a flag from when the form opened: a role that became active under
        // an open form turns into an extension review, unacknowledged.
        var extending = model.ExtensionTarget(key);
        SubmitButton.Content = PolicyNotes.SubmitTitle(current, session.ScheduleStart, extending is not null);
        // Ending access is not styled as a routine activation.
        SubmitButton.Style = (Style)Shell.ThemeController.Resource(extending is null ? "AccentButtonStyle" : "DefaultButtonStyle");
        DurationLabel.Text = extending is null ? "Duration" : "New duration";
        ExtendWarning.IsOpen = extending is not null;
        ExtendWarning.Message = extending is null ? string.Empty
            : $"{(extending.EndDateTime is { } ends ? Countdown.Until(ends, DateTimeOffset.UtcNow) + " left. " : string.Empty)}Elevate will then request a new activation. You may lose access if approval is delayed or the request fails. The new duration starts at the replacement, not when the current access would have expired.";
        Acknowledge.Visibility = extending is null ? Visibility.Collapsed : Visibility.Visible;
        _loading = true;
        Acknowledge.IsChecked = extending is not null && session.Acknowledged == extending.Id;
        _loading = false;
        Target.Visibility = _compact ? Visibility.Visible : Visibility.Collapsed;
        Target.Text = $"{model.Tenant(key.TenantKey)?.DisplayName ?? key.TenantId} · {model.Identity(key.IdentityId)?.Upn ?? key.IdentityId} · {RoleCaption.Text(session.Role, extending, model.SubscriptionName(key))}";
        Reason.Header = session.JustificationRequired || session.MinimumJustification > 0 ? "Justification" : "Justification (optional)";
        // Extend re-activates by deactivating first, so a scheduled start would revoke access now.
        ScheduleRow.Visibility = extending is not null ? Visibility.Collapsed : Visibility.Visible;
        var scheduling = extending is null && session.ScheduleStart;
        StartDate.Visibility = StartTime.Visibility = scheduling ? Visibility.Visible : Visibility.Collapsed;
        var now = DateTimeOffset.Now;
        Timing.Text = (scheduling ? $"Requested start · {ActivationSession.Timing(session.StartAt)}\n" : string.Empty)
            + $"Requested end · {ActivationSession.Timing((scheduling ? session.StartAt : now) + session.Duration)}";
        var running = session.Running;
        Duration.IsEnabled = StartMode.IsEnabled = StartDate.IsEnabled = StartTime.IsEnabled = Acknowledge.IsEnabled = !running;
        Reason.IsEnabled = TicketNumber.IsEnabled = TicketSystem.IsEnabled = !running;
        CancelButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        var problem = !model.IsOnline ? "Offline. Reconnect to submit." : session.Problem(extending?.Id, now);
        SubmitButton.IsEnabled = !running && problem is null;
        var counter = JustificationCounter.Text(session.Justification, session.MinimumJustification);
        ReasonCounter.Text = counter ?? string.Empty;
        ReasonCounter.Visibility = counter is null ? Visibility.Collapsed : Visibility.Visible;

        Error.Message = session.FailureMessage ?? string.Empty;
        Error.IsOpen = session.FailureMessage is not null;

        // While running the model's progress is the news; afterwards the session holds the result.
        var result = session.Result ?? (running ? model.Progress.GetValueOrDefault(key) : null);
        Ring.SetPhase(result switch
        {
            ActivationResult.Activated => ActivationIconPhase.Success,
            null when running && !_compact => ActivationIconPhase.Working,
            _ => ActivationIconPhase.Hidden,
        });
        var settled = model.Propagation.TryGetValue(key, out var state) ? state : (PropagationState?)null;
        Status.Text = result switch
        {
            // "Active" is the service's own word; the form says what it can stand behind.
            ActivationResult.Activated when session.Checking && settled == PropagationState.Propagating => "Checking it is in effect…",
            ActivationResult.Activated => settled == PropagationState.Ready ? "Ready" : "Activated",
            ActivationResult.Scheduled => "Scheduled",
            ActivationResult.PendingApproval => "Pending approval",
            null when running && !_compact => "Activating…",
            // A disabled button says why, beside it.
            null when !running && session.FailureMessage is null => problem ?? string.Empty,
            _ => string.Empty,
        };
    }

    private void OnDurationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && _session is { } session)
        {
            session.Duration = Duration.Duration;
        }
    }

    private void OnScheduleChanged(object sender, SelectionChangedEventArgs e) => WriteStart();

    private void OnStartDateChanged(object? sender, DatePickerValueChangedEventArgs e) => WriteStart();

    private void OnStartTimeChanged(object? sender, TimePickerValueChangedEventArgs e) => WriteStart();

    private void WriteStart()
    {
        if (_loading || _session is not { } session)
        {
            return;
        }

        var later = StartMode.SelectedIndex == 1;
        // A start that passed while the form sat open is no start: begin an hour out again.
        if (later && !session.ScheduleStart && session.StartAt <= DateTimeOffset.Now)
        {
            session.ScheduleStart = true;
            session.StartAt = DateTimeOffset.Now.AddHours(1);
            Fill(session);
            Refresh();
            return;
        }

        session.ScheduleStart = later;
        var date = StartDate.Date;
        // Rejects a local time the clock change skips or repeats, until another is chosen.
        session.SetLocalStart(new DateTime(date.Year, date.Month, date.Day, StartTime.Time.Hours, StartTime.Time.Minutes, 0, DateTimeKind.Unspecified));
        Refresh();
    }

    private void OnAcknowledgeChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading && _model is { } model && _key is { } key && _session is { } session)
        {
            session.Acknowledged = Acknowledge.IsChecked == true ? model.ExtensionTarget(key)?.Id : null;
            Refresh();
        }
    }

    private void OnReasonChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loading && _session is { } session)
        {
            session.Justification = Reason.Text;
            Refresh();
        }
    }

    private void OnTicketChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loading && _session is { } session)
        {
            session.TicketNumber = TicketNumber.Text;
            session.TicketSystem = TicketSystem.Text;
            Refresh();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (_model is { } model && _key is { } key)
        {
            model.CancelActivation(key);
        }

        Done?.Invoke(this, EventArgs.Empty);
    }

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        if (_model is not { } model || _key is not { } key)
        {
            return;
        }

        await model.SubmitActivationAsync(key, new Windows.UI.ViewManagement.UISettings().AnimationsEnabled);
        if (!model.ActivationSessions.ContainsKey(key))
        {
            Done?.Invoke(this, EventArgs.Empty);
        }
    }
}
