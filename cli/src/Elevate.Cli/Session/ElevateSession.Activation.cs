using Elevate.Core.Coordination;
using Elevate.Core.Models;

namespace Elevate.Cli.Session;

/// <summary>Activation, extension, deactivation and cancellation. Port of <c>AppModel.Activation</c>.</summary>
public sealed partial class ElevateSession
{
    /// <summary>
    /// Sends the requests. With <paramref name="deactivateFirst"/> an already active role is
    /// deactivated before it is re-activated, which is how Extend works. Outcomes come back in
    /// request order; the state (memory, rekeyed manual roles, consent latches) is persisted.
    /// With <paramref name="rememberDuration"/> off the reason is remembered but the duration is
    /// not: <c>elevate run</c> activates for minutes and must not change what <c>activate</c> proposes.
    /// </summary>
    public async Task<IReadOnlyList<ActivationOutcome>> ActivateAsync(
        IReadOnlyList<ActivationRequest> requests, bool deactivateFirst, Action<ActivationOutcome>? onProgress = null, CancellationToken ct = default,
        bool rememberDuration = true)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var deactivated = new HashSet<RoleKey>();
        var early = new List<ActivationOutcome>();
        var attempted = new List<ActivationRequest>();
        foreach (var r in requests)
        {
            if (!deactivateFirst || Active.GetValueOrDefault(r.RoleKey) is not { } existing
                || existing.Status.Kind != AssignmentStatusKind.Active || Identity(r.RoleKey.IdentityId) is not { } identity)
            {
                attempted.Add(r);
                continue;
            }

            if (Active.HasSeveralActive(r.RoleKey))
            {
                // Ending "the" assignment would pick one the user never named.
                early.Add(new ActivationOutcome(r.RoleKey, new ActivationResult.Failed(
                    new PimException(PimErrorKind.Unexpected, ActiveStore.ExtendNeedsOneAssignment))));
                continue;
            }

            try
            {
                await Coordinator.DeactivateAsync(existing, identity, ct).ConfigureAwait(false);
                Mutate(() => Active.Remove(existing.Id));
                deactivated.Add(r.RoleKey);
                attempted.Add(r);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                var message = Describe(e);
                LogError($"{RoleName(r.RoleKey)}: could not deactivate before re-activating: {message}");
                early.Add(new ActivationOutcome(r.RoleKey, new ActivationResult.Failed(
                    new PimException(PimErrorKind.Unexpected, $"Could not end access: {message} No replacement was requested."))));
            }
        }

        var outcomes = await Coordinator.ActivateAsync(attempted, State.Identities, onProgress, ct).ConfigureAwait(false);
        var consentBlocked = new HashSet<TenantKey>();

        // A refusal alone may be a role, a policy or Conditional Access: only a sign-in known to lack
        // the write scope makes the tenant's Entra rows view-only. Asked here, outside the lock.
        var lacksWriteScope = new HashSet<TenantKey>();
        foreach (var refusedKey in outcomes
            .Where(o => o.Result is ActivationResult.Failed { Error.Kind: PimErrorKind.Forbidden } && o.RoleKey.Scope.Kind == RoleScopeKind.EntraDirectory)
            .Select(o => o.RoleKey))
        {
            if (Identity(refusedKey.IdentityId) is { SignInMethod.IsOwnApp: false } refused
                && (await CapabilitiesAsync(refused, refusedKey.TenantId).ConfigureAwait(false)).EntraActivation == Capability.Unavailable)
            {
                lacksWriteScope.Add(refusedKey.TenantKey);
            }
        }

        lock (_sync)
        {
            foreach (var outcome in outcomes)
            {
                if (attempted.FirstOrDefault(r => r.RoleKey == outcome.RoleKey) is not { } request)
                {
                    continue;
                }

                switch (outcome.Result)
                {
                    case ActivationResult.Activated or ActivationResult.PendingApproval or ActivationResult.Scheduled:
                        var a = AssignmentOf(outcome.Result)!;
                        if (a.RoleKey != request.RoleKey)
                        {
                            Rekey(request.RoleKey, a.RoleKey);
                        }

                        Active[a.RoleKey] = a;
                        State.RoleUsage = State.RoleUsage.MarkUsed(a.RoleKey, direct: false, Clock());
                        State.Remember(a.RoleKey, request.Justification, rememberDuration ? request.Duration : State.MemoryFor(a.RoleKey)?.LastDuration);
                        break;
                    case ActivationResult.Failed { Error: var error }:
                        // The failed request leaves; an assignment that is still active stays.
                        Active.RemoveAll(x => x.RoleKey == request.RoleKey && x.Status.Kind != AssignmentStatusKind.Active);
                        LogError($"{RoleName(request.RoleKey)}: {error.UserMessage}");
                        if (error.Kind == PimErrorKind.ConsentRequired)
                        {
                            consentBlocked.Add(request.RoleKey.TenantKey);
                        }

                        if (error.Kind == PimErrorKind.Forbidden
                            && request.RoleKey.Scope.Kind == RoleScopeKind.EntraDirectory
                            && lacksWriteScope.Contains(request.RoleKey.TenantKey)
                            && Tenant(request.RoleKey.TenantKey) is { } t)
                        {
                            State.UpsertTenant(t with { EntraActivation = EntraActivationSupport.Unsupported(error.UserMessage) });
                        }

                        break;
                    default:
                        break;
                }
            }

            foreach (var tenantKey in consentBlocked)
            {
                if (Tenant(tenantKey) is not { } t)
                {
                    continue;
                }

                var method = Identity(tenantKey.IdentityId)?.SignInMethod ?? SignInMethod.OwnApp;
                State.UpsertTenant(t with
                {
                    DiscoveryMode = DiscoveryMode.ManualRoles,
                    LastDiscoveryError = method.UsesMsal
                        ? "Activation not permitted in this tenant until an admin consents."
                        : $"Activation not permitted in this tenant for the {method.DisplayName}; try your own app registration instead.",
                });
            }

            _store.Save(State);
        }

        // Report a failed re-activation of something we deactivated for what it is.
        var reported = outcomes.Select(o =>
            o.Result is ActivationResult.Failed f && deactivated.Contains(o.RoleKey)
                ? new ActivationOutcome(o.RoleKey, new ActivationResult.Failed(new PimException(
                    PimErrorKind.Unexpected, $"Access ended · Replacement failed: {f.Error.UserMessage}")))
                : o);
        return [.. early, .. reported];
    }

    public async Task DeactivateAsync(RoleKey key, CancellationToken ct = default)
    {
        // The CLI names a role, not one of its assignments: with several it refuses rather than pick one.
        if (Active.Instances(key).Count > 1)
        {
            throw new PimException(PimErrorKind.Unexpected,
                "That role has more than one active assignment (directly and through a group, for example). Deactivate the one you mean in the Elevate app or the portal.");
        }

        var assignment = Active.GetValueOrDefault(key) ?? throw new PimException(PimErrorKind.Unexpected, "That role is not active");
        var identity = Identity(key.IdentityId) ?? throw new PimException(PimErrorKind.Unexpected, "Unknown account");
        await Coordinator.DeactivateAsync(assignment, identity, ct).ConfigureAwait(false);
        Mutate(() => Active.Remove(assignment.Id));
    }

    public async Task CancelPendingAsync(RoleKey key, CancellationToken ct = default)
    {
        var assignment = Active.Instances(key).FirstOrDefault(a => a.Status.Kind != AssignmentStatusKind.Active) ?? Active.GetValueOrDefault(key)
            ?? throw new PimException(PimErrorKind.Unexpected, "That role has no pending request");
        var identity = Identity(key.IdentityId) ?? throw new PimException(PimErrorKind.Unexpected, "Unknown account");
        await Coordinator.CancelPendingRequestAsync(assignment, identity, ct).ConfigureAwait(false);
        Mutate(() => Active.Remove(assignment.Id));
    }

    public static ActiveAssignment? AssignmentOf(ActivationResult result) => result switch
    {
        ActivationResult.Activated r => r.Assignment,
        ActivationResult.PendingApproval r => r.Assignment,
        ActivationResult.Scheduled r => r.Assignment,
        _ => null,
    };

    /// <summary>Moves a manual role from the key the user typed to the key the provider resolved it to.</summary>
    private void Rekey(RoleKey old, RoleKey @new)
    {
        var tenantKey = old.TenantKey;
        if (tenantKey != @new.TenantKey)
        {
            return;
        }

        var manualIndex = State.ManualRoles.FindIndex(m => m.TenantKey == tenantKey && m.Scope == old.Scope);
        if (manualIndex >= 0)
        {
            State.ManualRoles[manualIndex] = State.ManualRoles[manualIndex] with { Scope = @new.Scope };
        }

        if (State.MemoryFor(old) is { } remembered)
        {
            State.Memory.RemoveAll(m => m.RoleKey == old);
            State.Remember(@new, remembered.Justification, remembered.LastDuration);
        }

        if (Roles.TryGetValue(tenantKey, out var list))
        {
            var index = list.FindIndex(r => r.Key == old);
            if (index >= 0)
            {
                list[index] = list[index] with { Key = @new };
            }
        }

        if (PolicyCache.Remove(old, out var policy))
        {
            PolicyCache[@new] = policy;
        }

        Active.Remove(old);
        foreach (var profile in State.Profiles)
        {
            for (var i = 0; i < profile.Entries.Count; i++)
            {
                if (profile.Entries[i].RoleKey == old)
                {
                    profile.Entries[i] = profile.Entries[i] with { RoleKey = @new };
                }
            }
        }
    }
}
