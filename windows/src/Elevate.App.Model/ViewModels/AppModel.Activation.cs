using Elevate.Core.Auth;
using Elevate.Core.Coordination;
using Elevate.Core.Models;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

/// <summary>Activation, deactivation and cancellation. Port of <c>AppModel+Activation.swift</c>.</summary>
public sealed partial class AppModel
{
    // MARK: Entra activation capability

    /// <summary>
    /// Why Entra roles in this tenant are view-only, or null when they can be activated. A tenant
    /// that has been probed answers from its token; otherwise the sign-in method's known
    /// capabilities decide, so a first-party account is view-only from the moment it is added.
    /// </summary>
    public string? EntraViewOnlyReason(TenantKey key)
    {
        if (Identity(key.IdentityId) is not { } identity)
        {
            return null;
        }

        if (Tenant(key)?.EntraActivation is { } support)
        {
            return support.Reason;
        }

        return identity.SignInMethod.EntraViewOnlyReason;
    }

    /// <summary>Whether the account may activate this role in its tenant. Azure and group roles always may.</summary>
    public bool CanActivate(RoleKey key) =>
        key.Scope.Kind != RoleScopeKind.EntraDirectory || EntraViewOnlyReason(key.TenantKey) is null;

    /// <summary>
    /// What the token service reported for this tenant's token for the scopes' resource. Silent only:
    /// never prompts, and unknown when no token is at hand or the service reported no scopes. The
    /// token itself is not read.
    /// </summary>
    internal async Task<SignInCapabilities> CapabilitiesAsync(Identity identity, string tenantId, IReadOnlyList<string>? scopes = null)
    {
        scopes ??= Scopes.GraphAll;
        try
        {
            await Tokens.AccessTokenAsync(identity, tenantId, scopes, CancellationToken.None);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Core.Models.SignInCapabilities.Unknown;
        }

        return new SignInCapabilities(Tokens.GrantedScopes(identity, tenantId, scopes));
    }

    /// <summary>
    /// Whether the account's sign-in holds a scope that permits Entra activation here; null when
    /// there is no evidence, in which case the caller keeps what it knew.
    /// </summary>
    internal async Task<EntraActivationSupport?> ProbeEntraActivationAsync(Identity identity, string tenantId)
    {
        switch ((await CapabilitiesAsync(identity, tenantId)).EntraActivation)
        {
            case Capability.Available:
                return EntraActivationSupport.Supported;
            case Capability.Unavailable:
                var reason = identity.SignInMethod.EntraViewOnlyReason
                    ?? $"The app registration used for this account ({identity.SignInMethod.DisplayName}) was not granted RoleAssignmentSchedule.ReadWrite.Directory in this tenant, so it supports activation of Azure resource roles only here; Entra roles are listed but cannot be activated.";
                return EntraActivationSupport.Unsupported(reason);
            default:
                return null;
        }
    }

    // MARK: Activation

    /// <summary>
    /// Why an ordinary activation leaves this role out, or null when it can be asked for. Access that
    /// exists, or a request that is still open, is never touched by anything but its own action.
    /// </summary>
    public string? ActivationSkipReason(RoleKey key)
    {
        if (InFlight.Contains(key)) return "Request in progress";
        // An imported account acts only after the same account has signed in here; say so rather than drop it.
        if (State.Identities.Find(i => i.Id == key.IdentityId) is { Disconnected: true }) return "Sign in to this account first";
        if (!CanActivate(key)) return "View-only";
        foreach (var a in Active.Instances(key))
        {
            switch (a.Status.Kind)
            {
                case AssignmentStatusKind.Active: return "Already active";
                case AssignmentStatusKind.PendingApproval: return "Awaiting approval";
                case AssignmentStatusKind.PendingProvisioning: return "Provisioning";
                case AssignmentStatusKind.Scheduled: return "Scheduled";
            }
        }

        return null;
    }

    public const string ExtensionTargetChanged = "This assignment changed since you reviewed it. Nothing was ended. Refresh and review again.";

    /// <summary>
    /// Activates the requests. Never ends access: a role that is active, waiting, scheduled or in
    /// flight is left out, whatever the caller reviewed. Returns the outcomes of the requests that
    /// were sent; empty when the run was abandoned because the configuration changed under it.
    /// </summary>
    public Task<IReadOnlyList<ActivationOutcome>> ActivateAsync(IReadOnlyList<ActivationRequest> requests, CancellationToken ct = default, Guid? profileRunId = null) =>
        DispatchAsync(requests, null, ct, profileRunId);

    /// <summary>
    /// The one path that ends access: ends exactly <paramref name="replacing"/>, the assignment the user
    /// confirmed, then asks for the role again. Nothing is ended when it is gone, expired, or no longer the only one.
    /// </summary>
    public Task<IReadOnlyList<ActivationOutcome>> ExtendAsync(ActivationRequest request, AssignmentId replacing, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return replacing.RoleKey == request.RoleKey
            ? DispatchAsync([request], replacing, ct, null)
            : Task.FromResult<IReadOnlyList<ActivationOutcome>>([]);
    }

    private async Task<IReadOnlyList<ActivationOutcome>> DispatchAsync(IReadOnlyList<ActivationRequest> requested, AssignmentId? replacing, CancellationToken ct, Guid? profileRunId)
    {
        ArgumentNullException.ThrowIfNull(requested);
        // Read here, after every caller's preflight: another run may have finished while it yielded.
        var seen = new HashSet<RoleKey>();
        var requests = requested
            .Where(r => seen.Add(r.RoleKey) && !InFlight.Contains(r.RoleKey) && (replacing is not null || ActivationSkipReason(r.RoleKey) is null))
            .ToList();
        var generation = ConfigGeneration;
        foreach (var r in requests)
        {
            DeactivationErrors.Remove(r.RoleKey);
            Deactivated.Remove(r.RoleKey);
            Progress.Remove(r.RoleKey);
            InFlight.Add(r.RoleKey);
        }

        Touch();
        try
        {
            return await ActivateCoreAsync(requests, replacing, generation, ct, profileRunId);
        }
        finally
        {
            foreach (var r in requests)
            {
                InFlight.Remove(r.RoleKey);
            }

            Touch();
        }
    }

    private async Task<IReadOnlyList<ActivationOutcome>> ActivateCoreAsync(IReadOnlyList<ActivationRequest> requests, AssignmentId? replacing, int generation, CancellationToken ct, Guid? profileRunId)
    {
        var extended = new Dictionary<RoleKey, ActiveAssignment>();
        if (replacing is { } target && requests is [var replacement])
        {
            var key = replacement.RoleKey;
            // An extension's refusals outlive this call: the form reads them from Progress.
            string? refused = null;
            if (Active.Instance(target) is { } existing
                && existing.Status.Kind == AssignmentStatusKind.Active
                && !Active.HasSeveralActive(key)
                && !Active.IsAmbiguous(existing)
                && (existing.EndDateTime is not { } end || end > DateTimeOffset.UtcNow)
                && Identity(key.IdentityId) is { } identity)
            {
                try
                {
                    await Coordinator.DeactivateAsync(existing, identity, ct);
                    if (generation != ConfigGeneration)
                    {
                        return [];
                    }

                    Active.Remove(existing.Id);
                    extended[key] = existing;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    if (generation != ConfigGeneration)
                    {
                        return [];
                    }

                    var message = Describe(e);
                    TenantErrors[key.TenantKey] = message;
                    refused = $"Could not end access: {message} No replacement was requested. Refresh to verify the original assignment.";
                    // Whether the old assignment still stands is the service's to say.
                    _ = RefreshAsync(key.TenantKey, interactive: false);
                }
            }
            else
            {
                refused = Active.HasSeveralActive(key) ? ActiveStore.ExtendNeedsOneAssignment : ExtensionTargetChanged;
            }

            if (refused is not null)
            {
                Progress[key] = new ActivationResult.Failed(new PimException(PimErrorKind.Unexpected, refused));
                LogError($"{SummaryName(key)}: {refused}");
                Touch();
                return [];
            }

            Touch();
        }

        var attempted = requests;
        var outcomes = await Coordinator.ActivateAsync(attempted, State.Identities, outcome => Post(() =>
        {
            // This hop can land after the final loop below, which is authoritative; only fill a gap.
            if (generation != ConfigGeneration)
            {
                return;
            }

            RecordProfileOutcome(profileRunId, outcome);
            Progress.TryAdd(outcome.RoleKey, outcome.Result);
            Touch();
        }), ct);

        if (generation != ConfigGeneration)
        {
            return [];
        }

        var consentBlocked = new HashSet<TenantKey>();
        var lostEligibility = new HashSet<TenantKey>();
        foreach (var outcome in outcomes)
        {
            RecordProfileOutcome(profileRunId, outcome);
            Progress[outcome.RoleKey] = outcome.Result;
            if (attempted.FirstOrDefault(r => r.RoleKey == outcome.RoleKey) is not { } request)
            {
                continue;
            }

            switch (outcome.Result)
            {
                case ActivationResult.Activated or ActivationResult.PendingApproval or ActivationResult.Scheduled:
                    var a = AssignmentOf(outcome.Result)!;
                    // A manual Azure role is keyed by role name; the provider answers with the resolved
                    // definition id, so move the stored role, its memory and its row onto that key.
                    if (a.RoleKey != request.RoleKey)
                    {
                        Rekey(request.RoleKey, a.RoleKey);
                    }

                    Active[a.RoleKey] = a;
                    State.RoleUsage = State.RoleUsage.MarkUsed(a.RoleKey, direct: profileRunId is null, UsageNow());
                    State.Remember(a.RoleKey, request.Justification, request.Duration);
                    // Activated some other way (quick activate, a profile run, the window): a draft for it is moot.
                    DropActivationSession(request.RoleKey);
                    if (extended.TryGetValue(request.RoleKey, out var ended) && a.Status.Kind != AssignmentStatusKind.Active)
                    {
                        // The old access is gone whatever a read begun before the removal says, and the
                        // new one is not here yet: said outright, since the row now only reads "pending".
                        Deactivated[request.RoleKey] = (ended, DateTimeOffset.UtcNow);
                        Notice = $"{SummaryName(request.RoleKey)}: access ended. The new request is {(a.Status.Kind == AssignmentStatusKind.Scheduled ? "scheduled" : "awaiting approval")}.";
                    }

                    break;
                case ActivationResult.Failed { Error: var error }:
                    // The failed request's own leftovers go; another instance that is still active stays.
                    Active.RemoveAll(x => x.RoleKey == request.RoleKey && x.Status.Kind != AssignmentStatusKind.Active);
                    LogError($"{SummaryName(request.RoleKey)}: {error.UserMessage}");
                    if (extended.TryGetValue(request.RoleKey, out var old))
                    {
                        // The role is off now, whatever a read begun before the deactivation says.
                        Deactivated[request.RoleKey] = (old, DateTimeOffset.UtcNow);
                        Progress[request.RoleKey] = new ActivationResult.Failed(new PimException(
                            PimErrorKind.Unexpected, $"Access ended · Replacement failed: {error.UserMessage} Review eligibility before making a new request."));
                    }

                    // Typically a row from the launch cache for a role the user has since lost: say so, and re-read the list.
                    if (error.Kind == PimErrorKind.NotEligible)
                    {
                        const string ineligible = "You are no longer eligible for this role. The role list is being refreshed.";
                        // An extension already ended the old access: that stays said.
                        Progress[request.RoleKey] = new ActivationResult.Failed(new PimException(
                            PimErrorKind.Unexpected, extended.ContainsKey(request.RoleKey) ? "Access ended · " + ineligible : ineligible));
                        lostEligibility.Add(request.RoleKey.TenantKey);
                    }

                    // Spec §8 step 4: an activation refused for consent puts the tenant in manual mode.
                    if (error.Kind == PimErrorKind.ConsentRequired)
                    {
                        consentBlocked.Add(request.RoleKey.TenantKey);
                    }

                    // A refusal alone may be a role, a policy or Conditional Access: the tenant's Entra rows
                    // become view-only only when the sign-in is also known to lack the write scope.
                    if (error.Kind == PimErrorKind.Forbidden
                        && request.RoleKey.Scope.Kind == RoleScopeKind.EntraDirectory
                        && Identity(request.RoleKey.IdentityId) is { SignInMethod.IsOwnApp: false } refused
                        && (await CapabilitiesAsync(refused, request.RoleKey.TenantId)).EntraActivation == Capability.Unavailable
                        && Tenant(request.RoleKey.TenantKey) is { } t)
                    {
                        State.UpsertTenant(t with { EntraActivation = EntraActivationSupport.Unsupported(error.UserMessage) });
                    }

                    break;
                default:
                    break;
            }
        }

        foreach (var tenantKey in lostEligibility)
        {
            _ = RefreshAsync(tenantKey, interactive: false);
        }

        foreach (var tenantKey in consentBlocked)
        {
            if (Tenant(tenantKey) is not { } t)
            {
                continue;
            }

            // Only an own-app registration can be consented to; the first-party client ids are
            // Microsoft's and are not ours to request consent for.
            var method = State.Identities.FirstOrDefault(i => i.Id == tenantKey.IdentityId)?.SignInMethod ?? SignInMethod.OwnApp;
            State.UpsertTenant(t with
            {
                DiscoveryMode = DiscoveryMode.ManualRoles,
                LastDiscoveryError = method.UsesMsal
                    ? "Activation not permitted in this tenant until an admin consents."
                    : $"Activation not permitted in this tenant for the {method.DisplayName}; try your own app registration instead.",
            });
        }

        Persist();
        NoteTokenHint(outcomes);
        // "Active" is the service's own view; the access follows minutes later. The rows stay
        // marked as propagating until a probe says otherwise.
        WatchPropagation(outcomes);
        var changedGroupTenants = outcomes
            .Where(o => o.RoleKey.Scope.Kind == RoleScopeKind.Group && o.Result is ActivationResult.Activated)
            .Select(o => o.RoleKey.TenantKey)
            .ToHashSet();
        RefreshRolesAfterGroupChange(changedGroupTenants);
        // The activation step shows its results first; it leaves select mode when it is closed.
        if (SelectionStep != ViewModels.SelectionStep.Activate)
        {
            SelectMode = false;
        }
        await RescheduleNotificationsAsync();
        // Runs independently so a slow policy fetch cannot hold the activation spinner; it only
        // updates cached policy/role data afterwards, never InFlight.
        _ = LearnPoliciesForManualRolesAsync(outcomes);
        return outcomes;
    }

    // MARK: Stale token hint

    private readonly List<string> _tokenHintAccounts = [];

    /// <summary>
    /// The account whose cached Azure CLI, Azure PowerShell and kubelogin tokens the last Azure or
    /// group activation left behind, for the flyout's hint banner; null when there is none or the
    /// hint was dismissed for that account. One account at a time: dismissing shows the next.
    /// </summary>
    public (string IdentityId, string Account)? TokenHint =>
        _tokenHintAccounts.Count == 0 ? null : (_tokenHintAccounts[0], Identity(_tokenHintAccounts[0])?.Upn ?? _tokenHintAccounts[0]);

    /// <summary>Raises the hint for each account the outcomes affect, unless it was dismissed for that account.</summary>
    internal void NoteTokenHint(IReadOnlyList<ActivationOutcome> outcomes)
    {
        var dismissed = Settings.DismissedTokenHintAccounts;
        foreach (var id in TokenCacheHint.AffectedAccounts(outcomes, id => Identity(id)?.SignInMethod))
        {
            if (!dismissed.Contains(id) && !_tokenHintAccounts.Contains(id))
            {
                _tokenHintAccounts.Add(id);
            }
        }

        Touch();
    }

    /// <summary>
    /// Drops the hint for one account without remembering the dismissal: used when the account
    /// moves to a registration that no longer shares any tool's token cache.
    /// </summary>
    internal void ClearTokenHint(string identityId) => _tokenHintAccounts.Remove(identityId);

    /// <summary>Hides the hint for the account it names and remembers not to raise it again for that account.</summary>
    public void DismissTokenHint()
    {
        if (TokenHint is not { } hint)
        {
            return;
        }

        _tokenHintAccounts.Remove(hint.IdentityId);
        Settings.DismissedTokenHintAccounts = new HashSet<string>(Settings.DismissedTokenHintAccounts, StringComparer.Ordinal) { hint.IdentityId };
        Touch();
    }

    // MARK: Quick activate

    /// <summary>
    /// The Ctrl-click path. Returns false when the dialog is needed; the caller opens it. Nothing
    /// opens a dialog while offline or while the same role is already being activated: returning
    /// true says the click was handled.
    /// </summary>
    public async Task<bool> QuickActivateAsync(RoleKey key)
    {
        if (!IsOnline || InFlight.Contains(key))
        {
            return true;
        }

        // No shortcut extends: a role with access or an open request goes to its form.
        if (ActivationSkipReason(key) is not null || Role(key) is not { } role)
        {
            return false;
        }

        if (QuickActivate.Decide(role, Remembered(key), Managed.MinimumJustificationLength) is not QuickActivateDecision.Ready ready)
        {
            return false;
        }

        var outcomes = await ActivateAsync(ready.Requests);
        await NotifyOutcomeAsync(role.DisplayName, outcomes, ready.Requests.Count);
        return true;
    }

    public async Task<bool> QuickRunAsync(Guid profileId)
    {
        if (!IsOnline)
        {
            return true;
        }

        if (Profile(profileId) is not { } profile)
        {
            return false;
        }

        var items = Plan(profileId);
        // A tenant that was never read (its account needs a sign-in) plans as not eligible. The dialog
        // has to show that; a shortcut must not quietly run the rest of the profile.
        if (items.Any(i => i.Role is null && !Roles.ContainsKey(i.RoleKey.TenantKey)))
        {
            return false;
        }

        if (QuickActivate.Decide(items, profile.LastJustification, Managed.MinimumJustificationLength) is not QuickActivateDecision.Ready ready)
        {
            return false;
        }

        if (ready.Requests.Any(r => InFlight.Contains(r.RoleKey)))
        {
            return true;
        }

        var outcomes = await RunProfileAsync(profileId, items, ready.Requests[0].Justification, null);
        await NotifyOutcomeAsync(profile.Name, outcomes, ready.Requests.Count);
        return true;
    }

    /// <summary>
    /// Reports on the outcomes the activation returned rather than on <see cref="Progress"/>, which
    /// a later refresh may already have cleared or moved onto a rekeyed role. <paramref name="attempted"/>
    /// is the number of requests the run set out to make, so an empty outcome list can be told
    /// apart from having had nothing to do at all.
    /// </summary>
    private async Task NotifyOutcomeAsync(string title, IReadOnlyList<ActivationOutcome> outcomes, int attempted)
    {
        try
        {
            await Notifier.NotifyAsync(title, ActivationSummary.Body(outcomes, attempted, SummaryName));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogError($"Notifications: {e.Message}");
        }
    }

    // MARK: Activation helpers

    /// <summary>The assignment an outcome carries, or null for a failure.</summary>
    public static ActiveAssignment? AssignmentOf(ActivationResult result) => result switch
    {
        ActivationResult.Activated r => r.Assignment,
        ActivationResult.PendingApproval r => r.Assignment,
        ActivationResult.Scheduled r => r.Assignment,
        _ => null,
    };

    /// <summary>
    /// Moves a manual role from the key the user typed to the key the provider resolved it to.
    /// The row keeps its manual source and detail; <see cref="Core.Catalogue.ManualRoleSource.Merge"/>
    /// drops it once discovery returns the same scope and name.
    /// </summary>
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

        if (Progress.Remove(old, out var progress))
        {
            Progress[@new] = progress;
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

    /// <summary>A manual role has no policy until Entra accepts an activation; that is the moment we can read one.</summary>
    private async Task LearnPoliciesForManualRolesAsync(IReadOnlyList<ActivationOutcome> outcomes)
    {
        var generation = ConfigGeneration;
        foreach (var outcome in outcomes)
        {
            if (outcome.Result is not ActivationResult.Activated
                || Role(outcome.RoleKey) is not { Source: RoleSource.Manual } role
                || Identity(outcome.RoleKey.IdentityId) is not { } identity
                || Coordinator.Provider(outcome.RoleKey.Scope.Kind) is not { } provider)
            {
                continue;
            }

            RolePolicy policy;
            try
            {
                policy = await provider.PolicyAsync(role, identity);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                continue;
            }

            if (generation != ConfigGeneration)
            {
                return;
            }

            PolicyCache[outcome.RoleKey] = policy;
            if (Roles.TryGetValue(outcome.RoleKey.TenantKey, out var list))
            {
                var index = list.FindIndex(r => r.Key == outcome.RoleKey);
                if (index >= 0)
                {
                    list[index] = list[index] with { Policy = policy };
                }
            }

            Touch();
        }
    }

    // MARK: Deactivation

    public const string ScheduleStarted = "This schedule has already started, so nothing was canceled. Deactivate it if you no longer need it.";
    public const string ScheduleTooClose = "The schedule could not be canceled and starts within a minute, so nothing else was tried. Check it again once it starts.";

    /// <summary>A fallback deactivation is sent only this far ahead of the start, so it can never land after it.</summary>
    private static readonly TimeSpan ScheduleMargin = TimeSpan.FromMinutes(1);

    /// <summary>The later of the model's clock and real time: a start is never taken as still ahead because a clock lags.</summary>
    private DateTimeOffset Now => Clock > DateTimeOffset.UtcNow ? Clock : DateTimeOffset.UtcNow;

    /// <summary>What went wrong withdrawing or canceling a request, under its row.</summary>
    public Dictionary<AssignmentId, string> RequestErrors { get; } = [];

    /// <summary>Withdraws exactly this request, and only while it still waits for an approver.</summary>
    public Task CancelPendingAsync(AssignmentId id, CancellationToken ct = default)
    {
        if (Active.Instance(id) is not { Status.Kind: AssignmentStatusKind.PendingApproval } a)
        {
            return Task.CompletedTask;
        }

        return WithdrawAsync(a, "Request withdrawn", async identity =>
        {
            if (await ReadAgainAsync(a, identity, ct) is { } live && live.Status.Kind != AssignmentStatusKind.PendingApproval)
            {
                return NoLongerPending;
            }

            await Coordinator.CancelPendingRequestAsync(a, identity, ct);
            return null;
        }, ct);
    }

    /// <summary>
    /// Cancels exactly this schedule, and only before it starts: once access is in effect the same
    /// call would end it, which nobody asked for.
    /// </summary>
    public Task CancelScheduleAsync(AssignmentId id, CancellationToken ct = default)
    {
        if (Active.Instance(id) is not { Status.Kind: AssignmentStatusKind.Scheduled } a)
        {
            return Task.CompletedTask;
        }

        bool Started(ActiveAssignment live) => live.Status.Kind != AssignmentStatusKind.Scheduled || live.StartDateTime <= Now;
        return WithdrawAsync(a, "Schedule canceled", async identity =>
        {
            if (Started(a) || (await ReadAgainAsync(a, identity, ct) is { } seen && Started(seen)))
            {
                return ScheduleStarted;
            }

            try
            {
                await Coordinator.CancelPendingRequestAsync(a, identity, ct);
            }
            catch (PimException e) when (e.Kind != PimErrorKind.Network)
            {
                // Providers differ on whether cancel is accepted once the schedule exists, so a
                // deactivation is tried instead, but only on a schedule just seen still waiting and
                // well before its start. A network failure may have delivered the cancel: no fallback.
                if (await ReadAgainAsync(a, identity, ct) is not { } live)
                {
                    throw;
                }

                if (Started(live))
                {
                    return ScheduleStarted;
                }

                if (live.StartDateTime <= Now + ScheduleMargin)
                {
                    return ScheduleTooClose;
                }

                await Coordinator.DeactivateAsync(live, identity, ct);
            }

            return null;
        }, ct);
    }

    /// <summary>
    /// The same assignment as the service has it now; null when it lists none. The service can lag
    /// behind a request sent a moment ago, so null alone does not mean the request is gone.
    /// </summary>
    private async Task<ActiveAssignment?> ReadAgainAsync(ActiveAssignment a, Identity identity, CancellationToken ct)
    {
        if (Coordinator.Provider(a.RoleKey.Scope.Kind) is not { } provider || Tenant(a.RoleKey.TenantKey) is not { } tenant)
        {
            return null;
        }

        var found = await InteractionRetry.RunAsync(Tokens, identity, tenant.TenantId, provider.Scopes,
            () => provider.ActiveAssignmentsAsync(identity, tenant, ct), ct: ct);
        return found.FirstOrDefault(x => x.IsSameInstance(a));
    }

    /// <summary>Runs <paramref name="send"/>, which returns why it sent nothing when the request turned out to be settled.</summary>
    private async Task WithdrawAsync(ActiveAssignment a, string done, Func<Identity, Task<string?>> send, CancellationToken ct)
    {
        var key = a.RoleKey;
        if (InFlight.Contains(key) || Identity(key.IdentityId) is not { } identity)
        {
            return;
        }

        if (!IsOnline)
        {
            RequestErrors[a.Id] = "Offline. Reconnect to make changes.";
            Touch();
            return;
        }

        var generation = ConfigGeneration;
        RequestErrors.Remove(a.Id);
        AccessOutcome = null;
        InFlight.Add(key);
        Touch();
        try
        {
            var settled = await send(identity);
            if (generation != ConfigGeneration)
            {
                return;
            }

            if (settled is null)
            {
                Active.Remove(a.Id);
            }

            if (!Active.ContainsKey(key))
            {
                StopWatchingPropagation(key);
            }

            AccessOutcome = settled ?? done;
            await RescheduleNotificationsAsync();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            if (generation != ConfigGeneration)
            {
                return;
            }

            var message = Describe(e);
            RequestErrors[a.Id] = message;
            LogError($"{SummaryName(key)}: {message}");
        }
        finally
        {
            InFlight.Remove(key);
            Touch();
        }

        // The list, the role's row and the counts all follow what the service says next.
        RefreshWhenIdle(key.TenantKey, key.Scope.Kind);
    }

    public const string AmbiguousDeactivation =
        "This role has more than one active assignment here and the service does not say which is which. Deactivate it in the portal.";

    /// <summary>
    /// Why this assignment's Deactivate is withheld: the service is told which schedule to end, and
    /// without one it could end a sibling instead. Null when the target is exact.
    /// </summary>
    public string? DeactivationUnavailableReason(ActiveAssignment a) =>
        Active.IsAmbiguous(a) ? AmbiguousDeactivation : null;

    /// <summary>The entitlement's one assignment. With several instances the caller must name one.</summary>
    public Task DeactivateAsync(RoleKey key, CancellationToken ct = default)
    {
        var all = Active.Instances(key);
        if (all.Count > 1)
        {
            LogError($"{SummaryName(key)}: {AmbiguousDeactivation}");
            Touch();
            return Task.CompletedTask;
        }

        return DeactivateAsync(new AssignmentId(key, all.Count == 1 ? all[0].Id.Instance : ""), ct);
    }

    /// <summary>Deactivates exactly this instance: account, tenant, scope and the provider's own identifier.</summary>
    public async Task DeactivateAsync(AssignmentId id, CancellationToken ct = default)
    {
        var key = id.RoleKey;
        if (!IsOnline)
        {
            LogError($"{SummaryName(key)}: Offline. Reconnect to deactivate this role.");
            Touch();
            return;
        }

        var generation = ConfigGeneration;
        InFlight.Add(key);
        Touch();
        try
        {
            // Looked up by identity at the moment of the write: a refresh since the click may have replaced or removed it.
            if (Active.Instance(id) is not { } a || Identity(key.IdentityId) is not { } identity)
            {
                return;
            }

            if (Active.IsAmbiguous(a))
            {
                LogError($"{SummaryName(key)}: {AmbiguousDeactivation}");
                return;
            }

            // A schedule is canceled through CancelScheduleAsync, which checks it has not started.
            if (a.Status.Kind == AssignmentStatusKind.Scheduled)
            {
                LogError($"{SummaryName(key)}: a scheduled activation is canceled, not deactivated");
                return;
            }

            try
            {
                await Coordinator.DeactivateAsync(a, identity, ct);

                if (generation != ConfigGeneration)
                {
                    return;
                }

                Active.Remove(a.Id);
                Deactivated[key] = (a, DateTimeOffset.UtcNow);
                if (!Active.ContainsKey(key))
                {
                    StopWatchingPropagation(key);
                }
                if (key.Scope.Kind == RoleScopeKind.Group)
                {
                    RefreshRolesAfterGroupChange([key.TenantKey]);
                }

                await RescheduleNotificationsAsync();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                if (generation != ConfigGeneration)
                {
                    return;
                }

                var message = Describe(e);
                TenantErrors[key.TenantKey] = message;
                LogError($"{SummaryName(key)}: {message}");
            }
        }
        finally
        {
            InFlight.Remove(key);
            Touch();
        }
    }

    /// <summary>Membership changes carry roles with them; give the directory a moment, then re-read roles only.</summary>
    private void RefreshRolesAfterGroupChange(IEnumerable<TenantKey> keys)
    {
        var tenantKeys = keys.ToHashSet();
        if (tenantKeys.Count == 0)
        {
            return;
        }

        var generation = ConfigGeneration;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Post(async () =>
            {
                if (generation != ConfigGeneration)
                {
                    return;
                }

                // A refresh already in flight would make RefreshAsync return without re-reading; wait it out once.
                if (tenantKeys.Any(Busy.Contains))
                {
                    await Task.Delay(TimeSpan.FromSeconds(5));
                    if (generation != ConfigGeneration)
                    {
                        return;
                    }
                }

                foreach (var key in tenantKeys.Where(k => Tenant(k) is not null))
                {
                    await RefreshAsync(key, new HashSet<RoleScopeKind> { RoleScopeKind.EntraDirectory, RoleScopeKind.AzureResource });
                }
            });
        });
    }

    public void ClearProgress(IEnumerable<RoleKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach (var k in keys)
        {
            Progress.Remove(k);
        }

        Touch();
    }
}
