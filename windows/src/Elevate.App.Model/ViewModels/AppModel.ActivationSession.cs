using Elevate.Core.Coordination;
using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>Single-role activation forms that live in the model. Port of <c>AppModel+ActivationSession.swift</c>.</summary>
public sealed partial class AppModel
{
    private readonly Dictionary<RoleKey, ActivationSession> _activationSessions = [];

    public IReadOnlyDictionary<RoleKey, ActivationSession> ActivationSessions => _activationSessions;

    /// <summary>The row whose activation card is open. One at a time.</summary>
    public ActivationCardHost? ExpandedActivation { get; private set; }

    /// <summary>
    /// The card that is drawn right now, as the form itself reports: an expanded card whose row is
    /// filtered, tabbed or scrolled away is not on screen.
    /// </summary>
    public ActivationCardHost? ActivationCardOnScreen { get; set; }

    /// <summary>Roles whose activation window is open: their form is there, not under a row.</summary>
    public ISet<RoleKey> ActivationWindowsOpen { get; } = new HashSet<RoleKey>();

    /// <summary>
    /// How long a form waits for the first propagation probe before ending anyway. A little over the
    /// watcher's first interval, so the common case ends on "Ready".
    /// </summary>
    public TimeSpan ActivationInEffectHold { get; set; } = TimeSpan.FromSeconds(6);

    /// <summary>The role's form: the one in progress, else a fresh one from the remembered reason and duration. Null when the role is not listed.</summary>
    public ActivationSession? ActivationSessionFor(RoleKey key)
    {
        if (_activationSessions.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (Role(key) is not { } role)
        {
            return null;
        }

        var remembered = Remembered(key);
        var duration = remembered?.LastDuration ?? role.Policy.DefaultDuration;
        if (duration > role.Policy.MaximumDuration)
        {
            duration = role.Policy.MaximumDuration;
        }

        var session = new ActivationSession(role, duration, remembered?.Justification ?? string.Empty)
        {
            MinimumJustification = Managed.MinimumJustificationLength,
        };
        _activationSessions[key] = session;
        ClearProgress([key]);
        return session;
    }

    /// <summary>Opens the card under one row. One card at a time; another role's draft stays in its session.</summary>
    public void ExpandActivation(RoleKey key, ActivationCardPlace place)
    {
        // A role's form is in one place at a time: not under a row while its window is open.
        if (SelectMode || ActivationWindowsOpen.Contains(key) || ActivationSessionFor(key) is not { } session)
        {
            return;
        }

        // A draft can sit collapsed for hours: a start that has passed moves forward, as a fresh form's would.
        if (session.StartAt <= DateTimeOffset.Now)
        {
            session.StartAt = DateTimeOffset.Now.AddHours(1);
        }

        ExpandedActivation = new ActivationCardHost(key, place);
        Touch();
    }

    public void CollapseActivation()
    {
        if (ExpandedActivation is null)
        {
            return;
        }

        ExpandedActivation = null;
        Touch();
    }

    /// <summary>Cancel and Escape: the card goes, and the draft with it unless the activation is under way.</summary>
    public void CancelActivation(RoleKey key)
    {
        if (ExpandedActivation?.Key == key)
        {
            ExpandedActivation = null;
        }

        DropActivationSession(key);
        Touch();
    }

    /// <summary>The live assignment an Extend of this role would end; null when the role is not active.</summary>
    public ActiveAssignment? ExtensionTarget(RoleKey key) =>
        Assignment(key) is { Status.Kind: AssignmentStatusKind.Active } a ? a : null;

    /// <summary>The role's form moves to its window.</summary>
    public void ActivationWindowOpened(RoleKey key)
    {
        ActivationWindowsOpen.Add(key);
        if (ExpandedActivation?.Key == key)
        {
            ExpandedActivation = null;
        }

        _ = ActivationSessionFor(key);
        Touch();
    }

    /// <summary>The window went away, and a draft goes with it as it always has; a run under way finishes.</summary>
    public void ActivationWindowClosed(RoleKey key)
    {
        ActivationWindowsOpen.Remove(key);
        DropActivationSession(key);
        Touch();
    }

    /// <summary>The role's window is open, or its card is expanded and drawn in the open flyout.</summary>
    public bool ActivationIsOnScreen(RoleKey key) =>
        ActivationWindowsOpen.Contains(key)
        || (PanelIsOpen && ExpandedActivation?.Key == key && ActivationCardOnScreen == ExpandedActivation);

    /// <summary>
    /// Activates from the role's session. Success ends the session and its card; a failure keeps both,
    /// with the draft, and never opens a card that was collapsed.
    /// </summary>
    public async Task SubmitActivationAsync(RoleKey key, bool animationsEnabled = false)
    {
        // Enter in the reason field and the default button can both land here.
        // Read once: what is sent is what the form showed when the button was pressed.
        var extending = ExtensionTarget(key);
        if (!_activationSessions.TryGetValue(key, out var session) || !session.CanSubmit(extending?.Id, DateTimeOffset.Now) || !IsOnline)
        {
            return;
        }

        session.Result = null;
        session.Failure = null;
        session.Extending = extending;
        session.Acknowledged = null;
        session.Running = true;
        Touch();
        var ticket = session.NeedsTicket && !string.IsNullOrWhiteSpace(session.TicketNumber)
            ? new TicketInfo(session.TicketNumber.Trim(), session.TicketSystem.Trim())
            : null;
        // Two minutes of headroom: a start the service sees as "now" would activate immediately.
        var earliest = DateTimeOffset.Now.AddMinutes(2);
        DateTimeOffset? start = session.ScheduleStart && extending is null ? (session.StartAt > earliest ? session.StartAt : earliest) : null;
        var request = new ActivationRequest(
            key, session.Duration, session.Justification.Trim(), ticket, session.Role.Policy.AuthenticationContext, start);
        IReadOnlyList<ActivationOutcome> outcomes = [];
        var threw = false;
        try
        {
            outcomes = extending is null ? await ActivateAsync([request]) : await ExtendAsync(request, extending.Id);
            // Progress first: activation rewrites some failures there that the outcomes do not carry.
            // A manual Azure role is rekeyed by its activation; the session stays under the key it was asked for.
            session.Result = Progress.TryGetValue(key, out var shown) ? shown : outcomes.FirstOrDefault()?.Result;
            // The form redraws on Changed: the result must show for the dwell that follows.
            Touch();
            if (session.Result is ActivationResult.Activated { Assignment: var assignment })
            {
                await Task.Delay(TimeSpan.FromSeconds(animationsEnabled ? ActivationIconPlayback.MorphDuration + .15 : .4));

                // Hold for the first probe rather than ending on the service's word.
                session.Checking = true;
                Touch();
                var inEffect = await SettledInEffectAsync([assignment.RoleKey], ActivationInEffectHold);
                session.Checking = false;
                if (inEffect)
                {
                    await Task.Delay(TimeSpan.FromSeconds(.5));
                }
            }
        }
        catch (Exception ex)
        {
            // Cancellations too: a session left Running is exempt from every drop rule and never ends.
            threw = true;
            session.Failure = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            LogError($"Activation: {Describe(ex)}");
        }
        finally
        {
            session.Checking = false;
            session.Running = false;
            session.Extending = null;
        }

        if (session.Result is null && session.Failure is null)
        {
            // Left out at dispatch (the role gained access or a request while the form was open), or
            // abandoned (the configuration changed under it): say so, not a silent return to idle.
            session.Failure = ActivationSkipReason(key) is { } reason
                ? $"Not sent: {reason.ToLowerInvariant()}. Nothing was changed."
                : "Not completed. Try again.";
        }

        // An Extend deactivates first. If the re-activation then failed the role is no longer active, so
        // the "Active now" row or hero card that hosted the form is gone: the card is not on screen,
        // and the user, who just lost the access, must be told.
        if (session.Failed && ExpandedActivation is { } host && host.Key == key && host.Place != ActivationCardPlace.RoleList && Assignment(key) is null)
        {
            ExpandedActivation = null;
        }

        var onScreen = ActivationIsOnScreen(key);
        if (session.Result is ActivationResult.Activated or ActivationResult.Scheduled or ActivationResult.PendingApproval)
        {
            DropActivationSession(key);
        }

        Touch();
        // An exception posts no toast: empty outcomes would read as a success. It stays on the session.
        if (!onScreen && !threw)
        {
            await NotifyOutcomeAsync(session.Role.DisplayName, outcomes, 1);
        }
    }

    /// <summary>Ends a role's form wherever it is; one under way is left to finish.</summary>
    internal void DropActivationSession(RoleKey key)
    {
        if (!_activationSessions.TryGetValue(key, out var session) || session.Running)
        {
            return;
        }

        _activationSessions.Remove(key);
        if (ExpandedActivation?.Key == key)
        {
            ExpandedActivation = null;
        }
    }

    /// <summary>
    /// A role may have left the list: its card and draft go with it. After a refresh a failure that was
    /// still showing moves to the flyout's notice, since "no longer eligible" is itself what triggers
    /// the refresh that removes the role.
    /// </summary>
    public void PruneActivationSessions(bool reportingFailures = false)
    {
        foreach (var (key, session) in _activationSessions.Where(p => !p.Value.Running).ToList())
        {
            if (Role(key) is not { } current)
            {
                if (reportingFailures && session.FailureMessage is { } message)
                {
                    Notice = $"{session.Role.DisplayName}: {message}";
                }

                DropActivationSession(key);
                continue;
            }

            // A kept draft follows the role: its policy may have changed since the draft was made.
            if (session.Role != current)
            {
                session.Role = current;
                if (session.Duration > current.Policy.MaximumDuration)
                {
                    session.Duration = current.Policy.MaximumDuration;
                }
            }
        }
    }
}
