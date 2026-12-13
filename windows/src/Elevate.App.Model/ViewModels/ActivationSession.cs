using CommunityToolkit.Mvvm.ComponentModel;
using Elevate.Core.Coordination;
using Elevate.Core.Managed;
using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>
/// Which row hosts a role's activation card: a role can be listed twice (under "Active now", as a row
/// or as the expiring-soon card, and in the eligible list), and the card opens only under the one
/// clicked. The expiring-soon card is <see cref="ActiveNow"/> too: the first active row turns into
/// it and back on the clock, and an open form must stay put across that.
/// </summary>
public enum ActivationCardPlace
{
    RoleList,
    ActiveNow,
}

public readonly record struct ActivationCardHost(RoleKey Key, ActivationCardPlace Place);

/// <summary>
/// One role's activation form, kept in the app model rather than a window or a row: the flyout hides
/// whenever it loses focus (an MFA step opens the browser) and neither a typed reason nor a result
/// may go with it. Never persisted. Port of <c>ActivationSession.swift</c>.
/// </summary>
public sealed class ActivationSession : ObservableObject
{
    private EligibleRole _role;
    private TimeSpan _duration;
    private string _justification;
    private string _ticketNumber = string.Empty;
    private string _ticketSystem = string.Empty;
    private bool _scheduleStart;
    private DateTimeOffset _startAt = DateTimeOffset.Now.AddHours(1);
    private bool _running;
    private bool _checking;
    private ActivationResult? _result;
    private string? _failure;

    public ActivationSession(EligibleRole role, TimeSpan duration, string justification)
    {
        ArgumentNullException.ThrowIfNull(role);
        _role = role;
        _duration = duration;
        _justification = justification ?? string.Empty;
    }

    public RoleKey RoleKey => Role.Key;

    /// <summary>Follows the role list: a kept draft takes the role's current policy after a refresh.</summary>
    public EligibleRole Role
    {
        get => _role;
        internal set
        {
            if (SetProperty(ref _role, value))
            {
                OnPropertyChanged(nameof(NeedsTicket));
                OnPropertyChanged(nameof(JustificationRequired));
            }
        }
    }

    /// <summary>
    /// The assignment an Extend is replacing. Activation deactivates it first, which takes the role
    /// out of the active list: "Active now" keeps its row from this while the form runs.
    /// </summary>
    public ActiveAssignment? Extending { get; internal set; }

    public TimeSpan Duration { get => _duration; set => SetProperty(ref _duration, value); }

    public string Justification { get => _justification; set => SetProperty(ref _justification, value ?? string.Empty); }

    public string TicketNumber { get => _ticketNumber; set => SetProperty(ref _ticketNumber, value ?? string.Empty); }

    public string TicketSystem { get => _ticketSystem; set => SetProperty(ref _ticketSystem, value ?? string.Empty); }

    public bool ScheduleStart { get => _scheduleStart; set => SetProperty(ref _scheduleStart, value); }

    public DateTimeOffset StartAt { get => _startAt; set => SetProperty(ref _startAt, value); }

    public bool Running { get => _running; internal set => SetProperty(ref _running, value); }

    /// <summary>True while the form is holding for the first propagation probe.</summary>
    public bool Checking { get => _checking; internal set => SetProperty(ref _checking, value); }

    public ActivationResult? Result
    {
        get => _result;
        internal set
        {
            if (SetProperty(ref _result, value))
            {
                OnPropertyChanged(nameof(Failed));
            }
        }
    }

    /// <summary>The message of an exception that stopped the activation before it produced an outcome.</summary>
    public string? Failure
    {
        get => _failure;
        internal set
        {
            if (SetProperty(ref _failure, value))
            {
                OnPropertyChanged(nameof(Failed));
            }
        }
    }

    public bool Failed => Result is ActivationResult.Failed || Failure is not null;

    /// <summary>What to show for a failure, or null when there is none.</summary>
    public string? FailureMessage => Result is ActivationResult.Failed { Error: var error } ? error.UserMessage : Failure;

    public bool NeedsTicket => Role.Policy.RequiresTicket;

    public bool JustificationRequired => Role.Policy.RequiresJustification;

    /// <summary>The organization's floor for the reason's length; 0 when not managed.</summary>
    public int MinimumJustification { get; internal set; }

    /// <summary>An Extend deactivates first, so a scheduled start would revoke access now: scheduling is ignored there.</summary>
    public bool CanSubmit(bool isExtend, DateTimeOffset now) =>
        !Running
        && ManagedPolicy.JustificationAccepted(Justification, JustificationRequired, MinimumJustification)
        && (!NeedsTicket || !string.IsNullOrWhiteSpace(TicketNumber))
        // A start that has slipped into the past while the flyout sat hidden is not submittable.
        && !(ScheduleStart && !isExtend && StartAt <= now);
}

/// <summary>The line under a reason field while the organization's minimum length is not met.</summary>
public static class JustificationCounter
{
    /// <summary>Null when there is nothing to say: no minimum, or the reason is long enough.</summary>
    public static string? Text(string? reason, int minimum)
    {
        var count = (reason ?? string.Empty).Trim().Length;
        return count < minimum ? $"{count} / {minimum} characters. Your organization requires at least {minimum}." : null;
    }
}
