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

        var session = new ActivationSession(role, duration, remembered?.Justification ?? string.Empty);
        _activationSessions[key] = session;
        ClearProgress([key]);
        return session;
    }

    /// <summary>Opens the card under one row. One card at a time; another role's draft stays in its session.</summary>
    public void ExpandActivation(RoleKey key, ActivationCardPlace place)
    {
        // A role's form is in one place at a time: not under a row while its window is open.
        if (SelectMode || ActivationWindowsOpen.Contains(key) || ActivationSessionFor(key) is null)
        {
            return;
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

    public bool IsExtend(RoleKey key) => Assignment(key)?.Status.Kind == AssignmentStatusKind.Active;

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

    /// <summary>
    /// The card is visible, or the role's window is. A card whose row is filtered or tabbed away still
    /// counts. shortcut: no toast for that case, upgrade by having the card report its visibility.
    /// </summary>
    public bool ActivationIsOnScreen(RoleKey key) =>
        ActivationWindowsOpen.Contains(key) || (PanelIsOpen && ExpandedActivation?.Key == key);

    /// <summary>
    /// Activates from the role's session. Success ends the session and its card; a failure keeps both,
    /// with the draft, and never opens a card that was collapsed.
    /// </summary>
    public async Task SubmitActivationAsync(RoleKey key, bool animationsEnabled = false)
    {
        // Enter in the reason field and the default button can both land here.
        if (!_activationSessions.TryGetValue(key, out var session) || !session.CanSubmit(IsExtend(key), DateTimeOffset.Now) || !IsOnline)
        {
            return;
        }

        session.Result = null;
        session.Failure = null;
        session.Running = true;
        Touch();
        var ticket = session.NeedsTicket && !string.IsNullOrWhiteSpace(session.TicketNumber)
            ? new TicketInfo(session.TicketNumber.Trim(), session.TicketSystem.Trim())
            : null;
        // Two minutes of headroom: a start the service sees as "now" would activate immediately.
        var earliest = DateTimeOffset.Now.AddMinutes(2);
        DateTimeOffset? start = session.ScheduleStart && !IsExtend(key) ? (session.StartAt > earliest ? session.StartAt : earliest) : null;
        var request = new ActivationRequest(
            key, session.Duration, session.Justification.Trim(), ticket, session.Role.Policy.AuthenticationContext, start);
        IReadOnlyList<ActivationOutcome> outcomes = [];
        try
        {
            outcomes = await ActivateAsync([request]);
            // Progress first: activation rewrites some failures there that the outcomes do not carry.
            // A manual Azure role is rekeyed by its activation; the session stays under the key it was asked for.
            session.Result = Progress.TryGetValue(key, out var shown) ? shown : outcomes.FirstOrDefault()?.Result;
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
            session.Failure = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            LogError($"Activation: {Describe(ex)}");
        }
        finally
        {
            session.Checking = false;
            session.Running = false;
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
        if (!onScreen && session.Failure is null)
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

    /// <summary>A refresh may have taken a role off the list: its card and draft go with it.</summary>
    public void PruneActivationSessions()
    {
        foreach (var key in _activationSessions.Keys.Where(k => Role(k) is null).ToList())
        {
            DropActivationSession(key);
        }
    }
}
