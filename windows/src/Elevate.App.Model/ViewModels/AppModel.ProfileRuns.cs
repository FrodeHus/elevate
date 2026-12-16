using Elevate.Core.Coordination;
using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

public sealed partial class AppModel
{
    public Dictionary<RoleKey, string> DeactivationErrors { get; } = [];

    public Dictionary<RoleKey, ActivationIconPhase> DeactivationPhases { get; } = [];

    /// <summary>What was deactivated here and when, so a read that still lists it cannot bring it back.</summary>
    internal Dictionary<RoleKey, (ActiveAssignment Assignment, DateTimeOffset At)> Deactivated { get; } = [];

    /// <summary>
    /// Whether a freshly read assignment is the one deactivated here: the same schedule, or one that
    /// began before the deactivation. A read started earlier, or served by a replica that has not
    /// caught up, still lists it, and would re-arm its expiry toasts. The record counts for five
    /// minutes only: past that the service is believed, so a deactivation that did not take, or an
    /// activation made elsewhere while this clock ran fast, cannot stay hidden.
    /// </summary>
    internal static bool IsStaleRead(ActiveAssignment a, (ActiveAssignment Assignment, DateTimeOffset At)? deactivated, DateTimeOffset? now = null) =>
        deactivated is { } d
        && (now ?? DateTimeOffset.UtcNow) - d.At < TimeSpan.FromMinutes(5)
        // A different schedule is a sibling instance, not the one that was ended.
        && (!string.IsNullOrEmpty(a.ScheduleId) && !string.IsNullOrEmpty(d.Assignment.ScheduleId)
            ? a.ScheduleId == d.Assignment.ScheduleId
            : a.StartDateTime <= d.At);

    public IReadOnlyList<ProfileRun> ProfileRuns(Guid profileId) =>
        State.ProfileRuns.Where(r => r.ProfileId == profileId && r.Entries.Any(e => !e.Completed))
            .OrderByDescending(r => r.StartedAt).ToList();

    private readonly Lock _profileRunGate = new();

    private void RecordProfileOutcome(Guid? runId, ActivationOutcome outcome)
    {
        lock (_profileRunGate)
        {
            if (runId is null || State.ProfileRuns.Find(r => r.Id == runId) is not { } run
                || AssignmentOf(outcome.Result) is not { } assignment
                || run.Entries.Any(e => e.Assignment.RoleKey == assignment.RoleKey)) return;
            run.Entries.Add(new ProfileRun.Entry(assignment, SummaryName(outcome.RoleKey)));
            Persist();
        }
    }

    /// <summary>
    /// Preview verdict for one snapshot assignment against the cached state. The assignment-state
    /// checks come from <see cref="ProfileRun.Entry.Disposition"/> so the review matches macOS and
    /// the write path; account, in-flight and connectivity checks only apply to an otherwise ready
    /// entry, so a terminal skip or an assignment-state block is still explained while offline.
    /// </summary>
    public ProfileRun.Disposition DeactivationDisposition(ActiveAssignment expected, DateTimeOffset? at = null)
    {
        var entry = new ProfileRun.Entry(expected, SummaryName(expected.RoleKey), ProfileAssignmentCompleted(expected));
        // The run's own instance when the entitlement has several, as the write picks it.
        var own = Active.Instances(expected.RoleKey).FirstOrDefault(a => ProfileRun.Matches(expected, a));
        // Several live instances and none is the run's: which one replaced it cannot be told.
        if (own is null && !entry.Completed && Active.HasSeveralActive(expected.RoleKey)) return ProfileRun.Disposition.Blocked(ReplacedOrAmbiguous);
        var current = own ?? Active.GetValueOrDefault(expected.RoleKey);
        var disposition = entry.Disposition(current, at ?? DateTimeOffset.UtcNow);
        if (disposition.Kind != ProfileRun.DispositionKind.Ready) return disposition;
        if (Identity(expected.RoleKey.IdentityId) is null) return ProfileRun.Disposition.Blocked("Account unavailable");
        if (InFlight.Contains(expected.RoleKey)) return ProfileRun.Disposition.Blocked("Operation in progress");
        if (!IsOnline) return ProfileRun.Disposition.Blocked("Offline");
        return disposition;
    }

    public const string ReplacedOrAmbiguous = "Assignment replaced or ambiguous";

    /// <summary>The review line for an entry; null when it is ready to deactivate.</summary>
    public string? DeactivationRefusal(ActiveAssignment expected, DateTimeOffset? at = null) => DeactivationDisposition(expected, at) switch
    {
        { Kind: ProfileRun.DispositionKind.Completed } => "Already handled · skipped",
        var disposition => disposition.Reason,
    };

    /// <summary>
    /// Whether a pass over <paramref name="remaining"/> could change anything. Skipped entries count:
    /// a pass records them as handled. Blocked and completed ones do not, and nothing does offline.
    /// </summary>
    public bool CanDeactivateAny(IEnumerable<ActiveAssignment> remaining, DateTimeOffset? at = null) =>
        IsOnline && remaining.Any(a => DeactivationDisposition(a, at).Kind is not (ProfileRun.DispositionKind.Blocked or ProfileRun.DispositionKind.Completed));

    /// <summary>
    /// Names here describe shared access, not ownership: another profile listing the role does not
    /// make its run the owner of this assignment.
    /// </summary>
    public IReadOnlyList<string> SharedProfileNames(RoleKey key, Guid excludingProfileId) =>
        [.. Profiles.Where(p => p.Id != excludingProfileId && p.Entries.Any(e => e.RoleKey == key)).Select(p => p.Name).Distinct()];

    /// <summary>Entries another profile also lists start unchecked: ending one can interrupt other work.</summary>
    public IReadOnlySet<RoleKey> ProfileRunSharedEntries(ProfileRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Entries.Select(e => e.Assignment.RoleKey).Where(k => SharedProfileNames(k, run.ProfileId).Count > 0).ToHashSet();
    }

    /// <summary>The entries of a run a pass may target: checked, not handled, and ready by the preview's rules.</summary>
    public IReadOnlySet<RoleKey> ProfileRunTargets(ProfileRun run, IReadOnlySet<RoleKey> excluded, DateTimeOffset? at = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(excluded);
        return run.Entries
            .Where(e => !e.Completed && !excluded.Contains(e.Assignment.RoleKey)
                && DeactivationDisposition(e.Assignment, at).Kind == ProfileRun.DispositionKind.Ready)
            .Select(e => e.Assignment.RoleKey).ToHashSet();
    }

    /// <summary>
    /// Checked entries the preview says have already ended or been replaced. A pass verifies them
    /// with the provider and marks them handled, so a run does not linger on them; nothing is written.
    /// </summary>
    public IReadOnlySet<RoleKey> ProfileRunEnded(ProfileRun run, IReadOnlySet<RoleKey> excluded, DateTimeOffset? at = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(excluded);
        return run.Entries
            .Where(e => !e.Completed && !excluded.Contains(e.Assignment.RoleKey)
                && DeactivationDisposition(e.Assignment, at).Kind == ProfileRun.DispositionKind.Skipped)
            .Select(e => e.Assignment.RoleKey).ToHashSet();
    }

    /// <summary>
    /// Only confirmed provider success completes an entry; retries leave successful entries alone.
    /// <paramref name="only"/> restricts one pass to the roles the user kept selected; entries left
    /// out are untouched and remain available to a later pass.
    /// </summary>
    public async Task<IReadOnlyDictionary<RoleKey, string?>> DeactivateProfileRunAsync(Guid runId, CancellationToken ct = default, IReadOnlySet<RoleKey>? only = null)
    {
        var results = new Dictionary<RoleKey, string?>();
        if (State.ProfileRuns.Find(r => r.Id == runId) is not { } run) return results;
        foreach (var entry in run.Entries.ToList())
        {
            if (entry.Completed || only?.Contains(entry.Assignment.RoleKey) == false) continue;
            var key = entry.Assignment.RoleKey;
            results[key] = await DeactivateAssignmentAsync(entry.Assignment, ct);
            if (results[key] is null)
            {
                var index = run.Entries.IndexOf(entry);
                if (index >= 0) run.Entries[index] = entry with { Completed = true };
                Persist();
            }
            Touch();
        }
        return results;
    }

    public bool ProfileAssignmentCompleted(ActiveAssignment expected) => State.ProfileRuns
        .SelectMany(r => r.Entries).Any(e => e.Assignment == expected && e.Completed);

    private void CompleteSkippedAssignment(ActiveAssignment expected)
    {
        foreach (var run in State.ProfileRuns)
            for (var i = 0; i < run.Entries.Count; i++)
                if (run.Entries[i].Assignment == expected) run.Entries[i] = run.Entries[i] with { Completed = true };
        Persist();
    }

    public async Task<string?> DeactivateAssignmentAsync(ActiveAssignment expected, CancellationToken ct = default)
    {
        DeactivationErrors.Remove(expected.RoleKey);
        var result = await DeactivateAssignmentCoreAsync(expected, ct);
        if (result is not null) DeactivationErrors[expected.RoleKey] = result;
        Touch();
        return result;
    }

    private async Task<string?> DeactivateAssignmentCoreAsync(ActiveAssignment expected, CancellationToken ct)
    {
        var generation = ConfigGeneration;
        var key = expected.RoleKey;
        if (ProfileAssignmentCompleted(expected)) return "Already handled · skipped";
        if (!IsOnline) return "Offline";
        if (InFlight.Contains(key)) return "Operation in progress";
        if (Identity(key.IdentityId) is not { } identity || Tenant(key.TenantKey) is not { } tenant)
            return "Account or tenant unavailable";
        if (Coordinator.Provider(key.Scope.Kind) is not { } provider) return "Provider unavailable";
        InFlight.Add(key);
        DeactivationPhases[key] = ActivationIconPhase.Working;
        Touch();
        try
        {
            // Cached state is a preview only. Re-read the exact instance before every write,
            // including each retry, so another client cannot leave a replacement vulnerable.
            var fresh = (await provider.ActiveAssignmentsAsync(identity, tenant, ct))
                .Where(a => !IsStaleRead(a, Deactivated.TryGetValue(a.RoleKey, out var d) ? d : null)).ToList();
            if (generation != ConfigGeneration) return "Account configuration changed";
            // The provider's truth for this entitlement, siblings included; the write below names one instance.
            var visible = fresh.Where(a => a.RoleKey == key).ToList();
            if (visible.Count > 0) Active.Replace(key, visible);
            else Active.RemoveAll(cached => cached.RoleKey == key && ProfileRun.Matches(expected, cached));
            Touch();
            var now = DateTimeOffset.UtcNow;
            if (expected.EndDateTime <= now)
            {
                CompleteSkippedAssignment(expected);
                return "Expired · skipped";
            }
            if (expected.Status.Kind is AssignmentStatusKind.PendingApproval or AssignmentStatusKind.PendingProvisioning
                && expected.EndDateTime is null)
                return "Original activation interval could not be verified; deactivate this role individually";
            var assignment = fresh.FirstOrDefault(a => ProfileRun.Matches(expected, a));
            if (assignment is null)
            {
                // Several live instances and none is the run's: not handled, and nothing is written.
                if (fresh.Count(a => a.RoleKey == key && a.Status.Kind == AssignmentStatusKind.Active && (a.EndDateTime is not { } end || end > now)) > 1)
                    return ReplacedOrAmbiguous;
                if (expected.Status.Kind == AssignmentStatusKind.Active || fresh.Any(a => a.RoleKey == key && a.Status.Kind == AssignmentStatusKind.Active))
                {
                    CompleteSkippedAssignment(expected);
                    return "No matching active assignment · skipped";
                }
                return "No matching active assignment · refresh and retry";
            }
            if (assignment.Status.Kind != AssignmentStatusKind.Active) return "Not active · retry after activation";
            if (assignment.EndDateTime <= now) { CompleteSkippedAssignment(expected); return "Expired · skipped"; }
            var remaining = assignment.StartDateTime.AddMinutes(5) - now;
            if (remaining > TimeSpan.Zero) return $"Available in {Math.Ceiling(remaining.TotalSeconds)} s (5-minute minimum)";
            // The re-read may have shown a sibling that the button on the row never saw.
            if (Active.IsAmbiguous(assignment)) return AmbiguousDeactivation;
            await Coordinator.DeactivateAsync(assignment, identity, ct);
            if (generation != ConfigGeneration) return "Account configuration changed";

            foreach (var run in State.ProfileRuns)
                for (var i = 0; i < run.Entries.Count; i++)
                    if (ProfileRun.Matches(run.Entries[i].Assignment, assignment))
                        run.Entries[i] = run.Entries[i] with { Completed = true };
            Persist();
            if (key.Scope.Kind == RoleScopeKind.Group) RefreshRolesAfterGroupChange([key.TenantKey]);
            Deactivated[key] = (assignment, DateTimeOffset.UtcNow);
            DeactivationPhases[key] = ActivationIconPhase.Success;
            Touch();
            // Keep the active summary row mounted while the confirmed result morphs in place.
            await Task.Delay(TimeSpan.FromSeconds(ActivationIconPlayback.MorphDuration + .15));
            if (generation == ConfigGeneration) Active.RemoveAll(current => current.RoleKey == key && ProfileRun.Matches(assignment, current));
            try { await RescheduleNotificationsAsync(); }
            catch (Exception ex) { LogError($"Notifications: {Describe(ex)}"); }
            return null;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            var message = Describe(ex);
            TenantErrors[key.TenantKey] = message;
            LogError($"{SummaryName(key)}: {message}");
            return message;
        }
        finally { DeactivationPhases.Remove(key); InFlight.Remove(key); Touch(); }
    }
}
