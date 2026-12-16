using Elevate.Core.Auth;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Providers;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

/// <summary>Reading roles and assignments per tenant. Port of <c>AppModel+Refresh.swift</c>.</summary>
public sealed partial class AppModel
{
    // MARK: Refresh

    /// <summary>Called when the flyout opens. Runs on its own so closing the flyout cannot cancel it.</summary>
    public void PanelOpened()
    {
        // A stale filter must never survive a reopen: the panel always opens showing everything.
        // The one exception is a return from reviewing a request, which comes back to its list.
        // So does a request's review page, with its draft: the flyout closes when it loses focus.
        var returning = _keepsAccessView || (RolesSelection is PanelSelection.AllTenants && ReviewingRequest is not null && _accessView == AccessView.Review);
        _keepsAccessView = false;
        if (!returning)
        {
            SearchQuery = string.Empty;
            _activeOverview = false;
            _accessView = AccessView.Active;
            _accessScope = null;
            _accessOutcome = null;
            LastReviewed = null;
            ClearRequestReview();
        }

        RequestErrors.Clear();
        Browsing = false;
        ForgetVanishedProfiles();
        ReopenProfileSelection();
        // Last: a redraw before this must not count unseen results as read while the panel is still closed.
        PanelIsOpen = true;
        Touch();
        CountPanelOpenForTrackers();
        if (!Bootstrapped || !IsOnline || Identities.Count == 0)
        {
            return;
        }

        _ = PollAccessPackagesIfDueAsync();
        if (DateTimeOffset.UtcNow - LastRefresh <= TimeSpan.FromSeconds(30))
        {
            return;
        }

        _ = RefreshAllAsync();
    }

    /// <summary>Developer switch <c>--no-refresh</c>: keeps the seeded rows as they are, for screenshots.</summary>
    public bool RefreshDisabled { get; set; }

    /// <summary>
    /// Re-reads every tenant. Only a user-initiated refresh may open a sign-in prompt; the timer,
    /// wake, launch, network restore and panel open stay silent, and a tenant that would need a
    /// prompt joins <see cref="TenantsAwaitingSignIn"/> instead. <paramref name="only"/> limits the
    /// refresh to one tenant (Refresh on a tenant view), leaving the others and the refresh timer alone.
    /// </summary>
    public async Task RefreshAllAsync(bool userInitiated = false, TenantKey? only = null)
    {
        if (RefreshDisabled)
        {
            return;
        }

        if (userInitiated)
        {
            if (only is { } one)
            {
                DeclinedTenants.Remove(one);
            }
            else
            {
                DeclinedTenants.Clear();
            }

            // Consent granted since the refusal is only noticed by asking again; a read that is still refused latches again.
            foreach (var tenant in State.Tenants.Where(t => t.GroupsUnavailableReason is not null && (only is null || t.Key == only)).ToList())
            {
                State.UpsertTenant(tenant with { GroupsUnavailableReason = null });
            }
        }

        if (only is null)
        {
            LastRefresh = DateTimeOffset.UtcNow;
        }

        var generation = ConfigGeneration;
        var keys = State.Tenants.Select(t => t.Key).Where(k => only is null || k == only).ToList();
        await Task.WhenAll(keys.Select(async key =>
        {
            if (ConfigGeneration != generation)
            {
                return;
            }

            await RefreshAsync(key, interactive: userInitiated);
        }));
        if (generation == ConfigGeneration)
        {
            PruneSeenApprovals();
        }
    }

    /// <summary>
    /// Re-reads one tenant. <paramref name="interactive"/> allows one sign-in prompt per tenant per
    /// session when silent acquisition fails; the default suits callers acting on a user gesture.
    /// Background callers pass false: a tenant that then needs a sign-in keeps its known rows and
    /// joins <see cref="TenantsAwaitingSignIn"/>.
    /// </summary>
    public async Task RefreshAsync(TenantKey key, IReadOnlySet<RoleScopeKind>? requestedKinds = null, bool interactive = true)
    {
        if (RefreshDisabled)
        {
            return;
        }

        if (_resetting)
        {
            return;
        }

        var generation = ConfigGeneration;
        if (Identity(key.IdentityId) is not { } identity || Tenant(key) is not { } tenant)
        {
            return;
        }

        // An account without a saved sign-in would only prompt on every refresh; it waits for "Sign in again".
        if (SignInNeeded.Contains(identity.Id))
        {
            return;
        }

        if (!Busy.Add(key))
        {
            return;
        }

        Touch();
        try
        {
            // The read races a deadline: a call that never returns (a sign-in nobody answers, a list
            // that never ends) would otherwise leave the tenant busy, and every later refresh a no-op, for good.
            // One source for both ends of the race: it stops the timer when the read wins, and tells
            // the read it was given up on when the timer does.
            var settled = new CancellationTokenSource();
            var work = RefreshCoreAsync(key, identity, tenant, requestedKinds, interactive, generation, settled.Token);
            // Only a read that got nowhere for a whole deadline is stuck: a large tenant's first load
            // can take longer than that and still be reading.
            var seen = _refreshProgress.GetValueOrDefault(key);
            var finished = false;
            while (!(finished = await Task.WhenAny(work, Task.Delay(RefreshDeadline, settled.Token)) == work))
            {
                var now = _refreshProgress.GetValueOrDefault(key);
                if (now == seen)
                {
                    break;
                }

                seen = now;
            }

            await settled.CancelAsync();
            if (finished)
            {
                await work;
            }
            else
            {
                // shortcut: the read is abandoned, not cancelled: no token runs through the providers,
                // so its requests run on. It checks the token before its final write, so nothing it
                // reads late lands on top of a newer refresh; plumb the token further if such reads pile up.
                _ = work.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
                if (generation == ConfigGeneration && Tenant(key) is not null)
                {
                    var message = $"Refresh timed out: nothing was read for {Countdown.Label(RefreshDeadline)}. Try again.";
                    TenantErrors[key] = message;
                    foreach (var source in Sources.Keys.Where(s => s.Tenant == key).ToList())
                    {
                        Sources[source] = Sources[source] with { Problem = new AccessProblem(AccessProblemKind.Failed, message) };
                    }

                    LogError($"{tenant.DisplayName}: {message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The tenant was removed while it was being read.
        }
        finally
        {
            Busy.Remove(key);
            ReplanUnloadedRows(key);
            PruneActivationSessions(reportingFailures: true);
            Touch();
        }
    }

    private async Task RefreshCoreAsync(TenantKey key, Identity identity, TenantContext tenant, IReadOnlySet<RoleScopeKind>? requestedKinds, bool interactive, int generation, CancellationToken abandoned)
    {
        var cacheGeneration = _cacheGeneration;
        // The logo is read again only when the user asked (adding a tenant, Refresh), not on every timer
        // tick; a failed read keeps the logo already known.
        if (interactive && requestedKinds is null)
        {
            try
            {
                var (light, dark) = await Discovery.TenantLogosAsync(key.TenantId, abandoned);
                if (generation != ConfigGeneration || Tenant(key) is null)
                {
                    return;
                }

                if (tenant.LogoUrl != light || tenant.DarkLogoUrl != dark)
                {
                    tenant = tenant with { LogoUrl = light, DarkLogoUrl = dark };
                    State.UpsertTenant(tenant);
                    Persist();
                }
            }
            catch (OperationCanceledException) when (abandoned.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is PimException or HttpRequestException or OperationCanceledException)
            {
            }
        }

        // A kinds-restricted refresh re-reads only some providers, so it must not clear errors it cannot re-earn.
        if (requestedKinds is null)
        {
            TenantErrors.Remove(key);
        }

        // Set when a silent read needed a sign-in this pass; decides the tenant's flag at the end.
        var awaitingSignIn = false;
        async Task<T> Acquire<T>(IReadOnlyList<string> scopes, Func<Task<T>> operation)
        {
            if (interactive)
            {
                return await AcquireAsync(key, identity, scopes, operation);
            }

            try
            {
                return await AcquireSilentlyAsync(key, operation);
            }
            catch (PimException e) when (e.Kind == PimErrorKind.InteractionRequired)
            {
                awaitingSignIn = true;
                throw;
            }
        }

        // A tenant with no Azure at all is not worth a request per refresh; the breaker is cleared by Retry discovery.
        // A first-party sign-in (Azure CLI / PowerShell) is not known to hold any Graph PIM scope, so
        // its Graph providers are read only where the token service reported one; otherwise they are
        // skipped and the account stays Azure-only.
        // Every kind this identity can read at all, before any per-refresh restriction.
        var eligibleKinds = tenant.AzureUnavailableReason is null
            ? new List<RoleScopeKind> { RoleScopeKind.EntraDirectory, RoleScopeKind.AzureResource, RoleScopeKind.Group, RoleScopeKind.AppRole }
            : [RoleScopeKind.EntraDirectory, RoleScopeKind.Group, RoleScopeKind.AppRole];
        if (!identity.SignInMethod.IsPreauthorisedForEntraActivation)
        {
            var reported = await CapabilitiesAsync(identity, key.TenantId);
            if (generation != ConfigGeneration || Tenant(key) is null)
            {
                return;
            }

            // No evidence this time (offline, a sign-in needed) keeps the last answer instead of dropping rows.
            var known = reported == Core.Models.SignInCapabilities.Unknown
                ? SignInCapabilities.GetValueOrDefault(key) ?? reported
                : reported;
            SignInCapabilities[key] = known;
            if (known.EntraRead != Capability.Available)
            {
                eligibleKinds.Remove(RoleScopeKind.EntraDirectory);
            }

            if (known.Groups != Capability.Available)
            {
                eligibleKinds.RemoveAll(k => k is RoleScopeKind.Group or RoleScopeKind.AppRole);
            }
        }

        if (tenant.GroupsUnavailableReason is not null)
        {
            // App roles are read with the group permissions, so a tenant that refused those has neither.
            eligibleKinds.Remove(RoleScopeKind.Group);
            eligibleKinds.Remove(RoleScopeKind.AppRole);
        }

        // A kinds-restricted refresh reads only these providers.
        var kinds = eligibleKinds.ToList();
        if (requestedKinds is not null)
        {
            kinds.RemoveAll(k => !requestedKinds.Contains(k));
        }

        var providers = kinds.Select(Coordinator.Provider).OfType<IPimProvider>().ToList();
        // Start from what we already know so a transient failure never blanks a provider's rows, and so a
        // kinds-restricted refresh keeps the rows of the kinds it does not re-read. Kinds this identity
        // cannot read at all (a first-party account's Entra rows, a consent-refused tenant's groups) still drop.
        var discoveredByKind = RolesFor(key)
            .Where(r => r.Source == RoleSource.Discovered && eligibleKinds.Contains(r.Key.Scope.Kind))
            .GroupBy(r => r.Key.Scope.Kind)
            .ToDictionary(g => g.Key, g => g.ToList());
        var errors = new List<string>();
        // The same failures by source, so the view can name them and retry one.
        var failedKinds = new Dictionary<RoleScopeKind, string>();
        var consentBlocked = tenant.DiscoveryMode != DiscoveryMode.Automatic;
        var kindsWithActive = new HashSet<RoleScopeKind>();
        var current = new List<ActiveAssignment>();
        var azureOff = false;
        var failedAssignments = new Dictionary<RoleScopeKind, Exception>();
        var readAssignments = new HashSet<RoleScopeKind>();

        foreach (var provider in providers)
        {
            var kind = provider.Kind;
            var isEntra = kind == RoleScopeKind.EntraDirectory;
            var isAzure = kind == RoleScopeKind.AzureResource;
            var isGroup = kind == RoleScopeKind.Group;
            var tenantSnapshot = tenant;
            // Eligible roles. Entra honours the consent block; ARM consent is user-consentable.
            if (!(isEntra && consentBlocked))
            {
                try
                {
                    var found = await Acquire(provider.Scopes, () => provider.EligibleRolesAsync(identity, tenantSnapshot));
                    NoteRefreshProgress(key);
                    var withPolicies = await ApplyPoliciesAsync(found, identity);
                    if (generation != ConfigGeneration)
                    {
                        return;
                    }

                    discoveredByKind[kind] = withPolicies.ToList();
                    if (kind == RoleScopeKind.AppRole)
                    {
                        AppRolesRefused.Remove(key);
                    }

                    if (isEntra && await ProbeEntraActivationAsync(identity, key.TenantId) is { } support
                        && support != tenant.EntraActivation)
                    {
                        if (generation != ConfigGeneration || Tenant(key) is null)
                        {
                            return;
                        }

                        tenant = tenant with { EntraActivation = support };
                        State.UpsertTenant(tenant);
                        Persist();
                    }

                    if (isEntra && await ProbeAccessPackagesAsync(identity, key.TenantId) is { } available
                        && available != tenant.AccessPackagesAvailable)
                    {
                        if (generation != ConfigGeneration || Tenant(key) is null)
                        {
                            return;
                        }

                        tenant = tenant with { AccessPackagesAvailable = available };
                        State.UpsertTenant(tenant);
                        Persist();
                    }
                }
                catch (PimException e) when (isEntra && e.Kind == PimErrorKind.ConsentRequired)
                {
                    if (generation != ConfigGeneration)
                    {
                        return;
                    }

                    discoveredByKind[kind] = [];
                    consentBlocked = true;
                    tenant = tenant with
                    {
                        DiscoveryMode = DiscoveryMode.ManualRoles,
                        LastDiscoveryError = "Role discovery not permitted in this tenant. Configure known roles or ask an admin to consent.",
                    };
                    State.UpsertTenant(tenant);
                    Persist();
                }
                catch (PimException e) when (isGroup && IsGroupConsentFailure(e))
                {
                    if (generation != ConfigGeneration || Tenant(key) is null)
                    {
                        return;
                    }

                    discoveredByKind[kind] = [];
                    tenant = LatchGroupsOff(tenant, e, identity);
                    // Claim the kind so the tail filter drops group rows we read before consent was refused.
                    kindsWithActive.Add(kind);
                    continue; // skip the active read for this provider
                }
                catch (PimException e) when (kind == RoleScopeKind.AppRole && e.Kind == PimErrorKind.Forbidden)
                {
                    // Not a refresh failure: a tenant without the preview answers this way every time.
                    if (generation != ConfigGeneration)
                    {
                        return;
                    }

                    discoveredByKind[kind] = [];
                    AppRolesRefused.Add(key);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (PimException e) when (e.Kind is PimErrorKind.SignInDeclined or PimErrorKind.InteractionRequired)
                {
                    // A silent refresh that needs a sign-in is not a failure; the flag says so.
                    if (interactive)
                    {
                        AddDeclined(errors);
                    }
                }
                catch (PimException e) when (isAzure && AzureUnavailableReason(e) is { } reason)
                {
                    if (generation != ConfigGeneration)
                    {
                        return;
                    }

                    azureOff = true;
                    tenant = tenant with { AzureUnavailableReason = reason };
                    State.UpsertTenant(tenant);
                    Persist();
                }
                catch (Exception e)
                {
                    failedKinds[kind] = Describe(e);
                    errors.Add($"{Label(kind)}: {Describe(e)}");
                }
            }

            // Active assignments. Whatever Azure rows we already know stay as they are.
            if (isAzure && azureOff)
            {
                continue;
            }

            try
            {
                var snapshot = tenant;
                var found = isEntra && consentBlocked
                    ? await provider.ActiveAssignmentsAsync(identity, snapshot)
                    : await Acquire(provider.Scopes, () => provider.ActiveAssignmentsAsync(identity, snapshot));
                NoteRefreshProgress(key);
                if (generation != ConfigGeneration)
                {
                    return;
                }

                current.AddRange(found);
                kindsWithActive.Add(kind);
                readAssignments.Add(kind);
            }
            catch (PimException e) when (isEntra && consentBlocked && e.Kind is PimErrorKind.InteractionRequired or PimErrorKind.ConsentRequired)
            {
                failedAssignments[kind] = new PimException(PimErrorKind.ConsentRequired);
            }
            catch (PimException e) when (e.Kind is PimErrorKind.SignInDeclined or PimErrorKind.InteractionRequired)
            {
                failedAssignments[kind] = e;
                if (interactive)
                {
                    AddDeclined(errors);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (PimException e) when (isGroup && IsGroupConsentFailure(e))
            {
                if (generation != ConfigGeneration || Tenant(key) is null)
                {
                    return;
                }

                tenant = LatchGroupsOff(tenant, e, identity);
                // Claim the kind so the tail filter drops any group rows read before consent was refused.
                kindsWithActive.Add(kind);
            }
            catch (PimException e) when (isAzure && AzureUnavailableReason(e) is { } reason)
            {
                if (generation != ConfigGeneration)
                {
                    return;
                }

                azureOff = true;
                tenant = tenant with { AzureUnavailableReason = reason };
                State.UpsertTenant(tenant);
                Persist();
            }
            catch (Exception e)
            {
                failedAssignments[kind] = e;
                failedKinds.TryAdd(kind, Describe(e));
                errors.Add($"{Label(kind)}: {Describe(e)}");
            }
        }

        if (generation != ConfigGeneration)
        {
            return;
        }

        // Approvals are opportunistic: a 403, a missing consent or a network failure leaves the
        // previous list for that tenant and kind in place. To review says so beside that list; it is
        // not a failure of the refresh. `kinds` already excludes Entra and groups for a first-party
        // sign-in, so those accounts read only the Azure approvals.
        var readApprovals = new Dictionary<RoleScopeKind, List<ApprovalRequest>>();
        var failedApprovals = new Dictionary<RoleScopeKind, Exception>();
        var readsBefore = new Dictionary<AccessSource, int>(ApprovalReads);
        foreach (var kind in kinds)
        {
            if ((kind == RoleScopeKind.AzureResource && azureOff) || (kind == RoleScopeKind.EntraDirectory && consentBlocked)
                || !ApprovalProviders.TryGetValue(kind, out var approvalProvider))
            {
                continue;
            }

            var snapshot = tenant;
            try
            {
                var found = await Acquire(approvalProvider.Scopes, () => approvalProvider.PendingApprovalsAsync(identity, snapshot));
                NoteRefreshProgress(key);
                readApprovals[kind] = [.. found];
            }
            catch (OperationCanceledException) when (Tenant(key) is null || abandoned.IsCancellationRequested)
            {
                // The tenant was removed while it was being read, or the read was given up on.
                return;
            }
            catch (Exception e)
            {
                // A timeout lands here too: the list stays, marked as not read again.
                failedApprovals[kind] = e;
            }
        }

        if (generation != ConfigGeneration || abandoned.IsCancellationRequested)
        {
            return;
        }

        if (Tenant(key) is not null)
        {
            foreach (var kind in readAssignments)
            {
                MarkRead(new AccessSource(key, kind, AccessList.Mine));
            }

            foreach (var (kind, error) in failedAssignments)
            {
                MarkFailed(new AccessSource(key, kind, AccessList.Mine), error);
            }

            foreach (var (kind, error) in failedApprovals)
            {
                MarkFailed(new AccessSource(key, kind, AccessList.Review), error);
            }

            foreach (var (kind, list) in readApprovals)
            {
                var source = new AccessSource(key, kind, AccessList.Review);
                // A decision replaced this list while it was being read: the newer one stands.
                if (ApprovalReads.GetValueOrDefault(source) != readsBefore.GetValueOrDefault(source))
                {
                    continue;
                }

                StoreApprovals(list, source);
            }

            // Kinds this sign-in can no longer read keep their last list, which can no longer be trusted.
            if (requestedKinds is null && Approvals.TryGetValue(key, out var byKind))
            {
                foreach (var kind in byKind.Keys.Where(k => !readApprovals.ContainsKey(k) && !failedApprovals.ContainsKey(k)).ToList())
                {
                    MarkFailed(new AccessSource(key, kind, AccessList.Review), new PimException(PimErrorKind.ConsentRequired));
                }
            }

            if (readApprovals.Count > 0)
            {
                await AnnounceNewApprovalsAsync();
            }
        }

        // Given up on: a newer refresh may have run since, and a late result must not land on top of
        // it. Nor on a cleared cache: rows read before Clear cache are exactly what it threw away.
        if (generation != ConfigGeneration || cacheGeneration != _cacheGeneration || abandoned.IsCancellationRequested)
        {
            return;
        }

        var manual = ManualRoleSource.EligibleRoles(State.ManualRoles, key)
            .Select(role => PolicyCache.TryGetValue(role.Key, out var policy) ? role with { Policy = policy } : role)
            .ToList();
        var discovered = discoveredByKind.Values.SelectMany(v => v)
            .OrderBy(r => r.DisplayName, StringComparer.Ordinal)
            .ToList();
        Roles[key] = [.. ManualRoleSource.Merge(discovered, manual)];
        SaveRolesCache();
        // Only a full, error-free discovery may move the new-role baseline: a partial or failed
        // read would otherwise report the missing kinds as new when they come back.
        if (requestedKinds is null && errors.Count == 0 && !consentBlocked)
        {
            await ObserveDiscoveredRolesAsync(key, discovered);
            if (generation != ConfigGeneration)
            {
                return;
            }
        }
        else if (Tenant(key) is not null)
        {
            // Still stamps roles seen for the first time, but drops nothing: every key already
            // recorded for this tenant is in the set.
            var observedBefore = State.RoleUsage;
            State.RoleUsage = State.RoleUsage.Observe(
                key,
                Roles[key].Select(r => r.Key).Concat(State.RoleUsage.Entries.Select(e => e.RoleKey).Where(k => k.TenantKey == key)).ToHashSet(),
                UsageNow());
            if (!State.RoleUsage.Equals(observedBefore))
            {
                Persist();
            }
        }

        // Replace only the kinds we successfully re-read; keep the rest.
        foreach (var roleKey in Active.Keys.Where(k => k.TenantKey == key && kindsWithActive.Contains(k.Scope.Kind)).ToList())
        {
            Active.Remove(roleKey);
        }

        foreach (var a in current.Where(a => !IsStaleRead(a, Deactivated.TryGetValue(a.RoleKey, out var d) ? d : null)))
        {
            Active[a.RoleKey] = a;
        }

        // Seen active, e.g. activated in the portal: it is in use even though we did not activate it.
        // A day's precision is ample against the 90-day window, and keeps a refresh from rewriting the state every time.
        var usageBefore = State.RoleUsage;
        var stamp = UsageNow();
        foreach (var a in current.Where(a => a.Status.Kind == AssignmentStatusKind.Active
            && (State.RoleUsage.Entry(a.RoleKey)?.LastUsed is not { } last || last < stamp - TimeSpan.FromDays(1))))
        {
            State.RoleUsage = State.RoleUsage.MarkUsed(a.RoleKey, direct: false, stamp);
        }

        if (State.RoleUsage != usageBefore)
        {
            Persist();
        }

        if (errors.Count > 0)
        {
            var message = string.Join(" · ", errors);
            TenantErrors[key] = message;
            LogError($"{tenant.DisplayName}: {message}");
        }
        else
        {
            LatchScopeDefaults(key);
        }

        if (Tenant(key) is not null)
        {
            // A restricted refresh answers only for the sources it read.
            var failures = requestedKinds is null || !ReadFailures.TryGetValue(key, out var previous)
                ? new Dictionary<RoleScopeKind, string>()
                : previous.Where(f => !kinds.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value);
            foreach (var (kind, reason) in failedKinds)
            {
                failures[kind] = reason;
            }

            if (failures.Count == 0)
            {
                ReadFailures.Remove(key);
            }
            else
            {
                ReadFailures[key] = failures;
            }

            RolesReadAt[key] = DateTimeOffset.Now;
            ResolvePendingRoleAlert(key);
        }

        // A user refresh that signed in, or a silent one that succeeded on its own, lifts the flag.
        if (awaitingSignIn)
        {
            TenantsAwaitingSignIn.Add(key);
        }
        else
        {
            TenantsAwaitingSignIn.Remove(key);
        }

        Touch();
        await RescheduleNotificationsAsync();
    }

    /// <summary>
    /// Runs a provider read; prompts at most once per tenant per session, never for a tenant that
    /// was removed meanwhile.
    /// </summary>
    private async Task<T> AcquireAsync<T>(TenantKey key, Identity identity, IReadOnlyList<string> scopes, Func<Task<T>> operation)
    {
        if (Tenant(key) is null)
        {
            throw new OperationCanceledException();
        }

        if (DeclinedTenants.Contains(key))
        {
            return await operation();
        }

        try
        {
            return await InteractionRetry.RunAsync(Tokens, identity, key.TenantId, scopes, operation);
        }
        catch (PimException e) when (IsDeclinedSignIn(e))
        {
            if (Tenant(key) is null)
            {
                throw new OperationCanceledException();
            }

            DeclinedTenants.Add(key);
            throw new PimException(PimErrorKind.SignInDeclined);
        }
    }

    /// <summary>
    /// Runs a provider read without <see cref="InteractionRetry"/>, so no browser or broker dialog
    /// can open. A read that needs a sign-in (an interaction-required or claims-challenge answer to
    /// the silent token request) surfaces as <see cref="PimErrorKind.InteractionRequired"/> for
    /// the caller to flag; never for a tenant that was removed meanwhile.
    /// </summary>
    private async Task<T> AcquireSilentlyAsync<T>(TenantKey key, Func<Task<T>> operation)
    {
        if (Tenant(key) is null)
        {
            throw new OperationCanceledException();
        }

        try
        {
            return await operation();
        }
        catch (PimException e) when (e.Kind is PimErrorKind.InteractionRequired or PimErrorKind.ClaimsChallenge)
        {
            if (Tenant(key) is null)
            {
                throw new OperationCanceledException();
            }

            throw new PimException(PimErrorKind.InteractionRequired);
        }
    }

    // MARK: Refresh helpers

    private static void AddDeclined(List<string> errors)
    {
        var message = new PimException(PimErrorKind.SignInDeclined).UserMessage;
        if (!errors.Contains(message))
        {
            errors.Add(message);
        }
    }

    private static bool IsDeclinedSignIn(PimException e) => e.Kind switch
    {
        PimErrorKind.InteractionRequired => true,
        PimErrorKind.Network => (e.Detail ?? string.Empty).Contains("cancel", StringComparison.OrdinalIgnoreCase)
            || (e.Detail ?? string.Empty).Contains("timed out", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>
    /// Latches PIM for Groups off for this tenant. Callers must already have checked the
    /// generation and that the tenant still exists.
    /// </summary>
    private TenantContext LatchGroupsOff(TenantContext tenant, PimException error, Identity identity)
    {
        tenant = tenant with { GroupsUnavailableReason = GroupsOffReason(error, identity.SignInMethod.IsOwnApp) };
        State.UpsertTenant(tenant);
        Persist();
        return tenant;
    }

    /// <summary>
    /// A group read refused for permissions: the tenant has no PIM for Groups we can reach. A
    /// first-party or custom app without the group scopes answers 403 rather than a consent
    /// challenge, which the transport reports as Forbidden.
    /// </summary>
    /// <summary>
    /// Why groups are off. An app registration refused for anything but a missing permission scope
    /// gets Graph's own reason; consent would not help there.
    /// </summary>
    internal static string GroupsOffReason(PimException error, bool ownApp) =>
        ownApp && error.Kind == PimErrorKind.Forbidden
            ? $"PIM for Groups is off in this tenant: {error.Detail}"
            : "PIM for Groups is not permitted in this tenant until an admin consents to the group permissions.";

    private static bool IsGroupConsentFailure(PimException e) =>
        e.Kind is PimErrorKind.ConsentRequired or PimErrorKind.Forbidden;

    /// <summary>
    /// Spec §1: a tenant without Azure access shows no Azure rows and no error. These failures from
    /// an Azure list call mean "there is nothing here for this user", not "this refresh failed".
    /// </summary>
    private static string? AzureUnavailableReason(PimException e) => e.Kind switch
    {
        PimErrorKind.PolicyViolation => "No Azure access in this tenant",
        PimErrorKind.InteractionRequired or PimErrorKind.ConsentRequired => "Azure sign-in was not completed",
        _ => null,
    };

    public static string Label(RoleScopeKind kind) => kind switch
    {
        RoleScopeKind.EntraDirectory => "Entra",
        RoleScopeKind.AzureResource => "Azure",
        RoleScopeKind.Group => "Groups",
        _ => "App roles",
    };

    /// <summary>
    /// Fills in policies, reusing the cache and fetching at most four at a time. A failed fetch
    /// keeps the cached policy when there is one, otherwise the manual default.
    /// </summary>
    private async Task<IReadOnlyList<EligibleRole>> ApplyPoliciesAsync(IReadOnlyList<EligibleRole> roles, Identity identity)
    {
        var generation = ConfigGeneration;
        var cacheGeneration = _cacheGeneration;
        var pending = roles.Where(r => !PolicyCache.ContainsKey(r.Key)).ToList();
        var fetched = new Dictionary<RoleKey, RolePolicy>();
        if (pending.Count > 0)
        {
            using var gate = new SemaphoreSlim(4);
            var results = await Task.WhenAll(pending.Select(async role =>
            {
                if (Coordinator.Provider(role.Key.Scope.Kind) is not { } provider)
                {
                    return (role.Key, (RolePolicy?)null);
                }

                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    var policy = await provider.PolicyAsync(role, identity).ConfigureAwait(false);
                    NoteRefreshProgress(role.Key.TenantKey);
                    return (role.Key, policy);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    return (role.Key, null);
                }
                finally
                {
                    gate.Release();
                }
            }));
            foreach (var (roleKey, policy) in results)
            {
                if (policy is not null)
                {
                    fetched[roleKey] = policy;
                }
            }
        }

        if (generation != ConfigGeneration || cacheGeneration != _cacheGeneration)
        {
            return roles;
        }

        foreach (var (roleKey, policy) in fetched)
        {
            PolicyCache[roleKey] = policy;
        }

        return
        [
            .. roles.Select(role => role with { Policy = PolicyCache.GetValueOrDefault(role.Key) ?? RolePolicy.ManualDefault })
                .OrderBy(r => r.DisplayName, StringComparer.Ordinal),
        ];
    }

    // MARK: Notifications

    internal async Task RescheduleNotificationsAsync()
    {
        var names = new Dictionary<RoleKey, string>();
        foreach (var list in Roles.Values)
        {
            foreach (var r in list)
            {
                names[r.Key] = r.DisplayName;
            }
        }

        // "Contoso · alex@contoso.com": the toast body names the tenant and the account it belongs to.
        var tenantNames = State.Tenants.ToDictionary(
            t => t.Key,
            t => Identity(t.IdentityId) is { } identity ? $"{t.DisplayName} · {identity.Upn}" : t.DisplayName);
        try
        {
            await Notifier.RescheduleAsync([.. Active.All], names, tenantNames);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogError($"Notifications: {e.Message}");
        }
    }
}
