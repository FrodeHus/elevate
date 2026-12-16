using System.Text.Json;
using Elevate.App.Notifications;
using Elevate.App.Services;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Storage;

namespace Elevate.App.ViewModels;

/// <summary>How the last Clear cache ended, for the line under its row.</summary>
public enum CacheClearOutcome
{
    /// <summary>Deleted; nothing was refreshed, or the refresh did not read every account.</summary>
    Cleared,
    Refreshed,
    Offline,
    Failed,
}

/// <summary>Where Reset Elevate stands. Review lives inside Settings → General; the other two block the panel.</summary>
public enum ResetPhase
{
    None,
    Review,
    Resetting,
    Incomplete,
}

/// <summary>A reset that stopped part-way: only what was verified gone is listed as cleared.</summary>
public sealed record ResetReport(IReadOnlyList<string> Cleared, IReadOnlyList<string> Remaining, string? Remedy);

/// <summary>
/// Settings → General → Data &amp; recovery: Clear cache and Reset Elevate (package 11). Views only
/// call in here; every file, credential and registration change happens in this coordinator.
/// </summary>
public sealed partial class AppModel
{
    public const string ClearingLabel = "Clearing…";
    public const string UnreadableStateNotice = "Saved state could not be read; it was moved to state.json.bak";
    public const string LocalDataResetNotice = "Local data was reset.";
    public const string WaitingForRequest = "Waiting for a request in progress to finish…";
    public const string LockedRemedy = "Close other running copies of Elevate, then retry.";
    public const string OwnershipRemedy = "Elevate couldn't confirm it owns some saved data, so it left it in place.";
    public const string ResetNotStarted = "Elevate couldn't record its progress, so nothing was removed.";
    public const string ResetSummaryChanged = "The summary changed. Check it, then choose Reset Elevate again.";

    /// <summary>Set once a reset begins: this model starts no work and writes nothing again. The app replaces it after success.</summary>
    private bool _resetting;
    private bool _stateUnreadable;
    private ResetPhase _resetPhase;
    private Dictionary<ResetStep, ResetStepStatus>? _resetSteps;

    /// <summary>Bumped by Clear cache, so a refresh that started before it cannot put the old rows back.</summary>
    private int _cacheGeneration;

    private readonly Action? _releaseTokenCache;

    internal IStartupRegistration Startup { get; }

    /// <summary>How long a reset waits for a request in flight before giving up untouched. Settable for tests.</summary>
    internal TimeSpan ResetWaitLimit { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Raised once a reset is verified; the app replaces this model with a fresh one.</summary>
    public event EventHandler? ResetCompleted;

    // MARK: Clear cache

    public bool ClearingCache { get; private set; }

    public CacheClearOutcome? CacheOutcome { get; private set; }

    public static string Message(CacheClearOutcome outcome) => outcome switch
    {
        CacheClearOutcome.Refreshed => "Cache cleared. Roles and policies have been refreshed.",
        CacheClearOutcome.Offline => "Cache cleared. Reconnect to reload roles and policies.",
        CacheClearOutcome.Failed => "Couldn't clear all cached data.",
        _ => "Cache cleared.",
    };

    public void DismissCacheOutcome()
    {
        CacheOutcome = null;
        Touch();
    }

    /// <summary>
    /// Drops the replaceable discovery data (eligible role lists, policies, read times) in memory
    /// and <c>roles-cache.json</c> on disk, then runs one silent refresh. Keeps accounts, tenants,
    /// manual roles, profiles, tracking, pending operations, per-account errors, preferences and
    /// the managed-profiles snapshot. Never opens a sign-in.
    /// </summary>
    public async Task ClearCacheAsync()
    {
        if (ClearingCache || IsResetting || _resetting || TransferBusy)
        {
            return;
        }

        ClearingCache = true;
        CacheOutcome = null;
        Touch();
        try
        {
            _cacheGeneration += 1;
            PolicyCache.Clear();
            RolesReadAt.Clear();
            foreach (var key in Roles.Keys.ToList())
            {
                // Manual roles are the user's, not cache: their rows stay; discovered ones go until read again.
                var manual = ManualRoleSource.EligibleRoles(State.ManualRoles, key);
                if (manual.Count == 0)
                {
                    Roles.Remove(key);
                }
                else
                {
                    Roles[key] = [.. manual];
                }
            }

            try
            {
                OwnedFiles.Delete(_store.Directory, RolesCacheFile);
                OwnedFiles.Delete(_store.Directory, RolesCacheFile + ".tmp");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                CacheOutcome = CacheClearOutcome.Failed;
                LogError("Clear cache: the roles cache could not be deleted");
                return;
            }

            var eligible = State.Tenants.Select(t => t.Key).Where(k => !SignInNeeded.Contains(k.IdentityId)).ToList();
            if (!IsOnline)
            {
                CacheOutcome = CacheClearOutcome.Offline;
                return;
            }

            if (eligible.Count == 0)
            {
                CacheOutcome = CacheClearOutcome.Cleared;
                return;
            }

            await RefreshAllAsync(userInitiated: false);
            // Refreshed only when every account read again: a tenant still waiting is "not read yet", not lost access.
            CacheOutcome = eligible.All(k => RolesReadAt.ContainsKey(k) && !TenantErrors.ContainsKey(k) && !TenantsAwaitingSignIn.Contains(k))
                ? CacheClearOutcome.Refreshed
                : CacheClearOutcome.Cleared;
        }
        finally
        {
            ClearingCache = false;
            Touch();
        }
    }

    // MARK: Reset review

    /// <summary>The review counts only while Settings → General shows it; leaving General abandons it.</summary>
    public ResetPhase ResetPhase =>
        _resetPhase == ResetPhase.Review && !(PanelContent is PanelContent.Settings && SettingsSection == SettingsSection.General)
            ? ResetPhase.None
            : _resetPhase;

    /// <summary>Resetting or incomplete: the panel is blocked, and toasts, the shortcut and deep links are ignored.</summary>
    public bool IsResetting => _resetPhase is ResetPhase.Resetting or ResetPhase.Incomplete;

    /// <summary>The saved state could not be read at launch; the review shows categories without counts.</summary>
    public bool StateUnreadable => _stateUnreadable;

    public ResetInventory ResetInventory =>
        _stateUnreadable || !IsStateLoaded
            ? ResetInventory.Unreadable(!Managed.IsEmpty)
            : ResetInventory.From(State, IsSidebarFavorite, !Managed.IsEmpty);

    /// <summary>Why the review's confirm did not start: a request still in flight, or no marker could be written.</summary>
    public string? ResetError { get; private set; }

    /// <summary>A line under "Resetting Elevate…" while it waits for a request in flight.</summary>
    public string? ResetStatus { get; private set; }

    public ResetReport? ResetReport { get; private set; }

    /// <summary>The reset was verified; this model is spent and the app replaces it.</summary>
    public bool ResetSucceeded { get; private set; }

    public void OpenResetReview()
    {
        if (_resetPhase != ResetPhase.None || ClearingCache || TransferBusy)
        {
            return;
        }

        EndTransfer();
        ResetExportSavedShown = false;
        _resetPhase = ResetPhase.Review;
        ResetError = null;
        Touch();
    }

    /// <summary>Cancel, Back, Escape or leaving: nothing changes.</summary>
    public void CancelResetReview()
    {
        if (_resetPhase != ResetPhase.Review)
        {
            return;
        }

        _resetPhase = ResetPhase.None;
        ResetError = null;
        ResetExportSavedShown = false;
        if (_export is { FromReset: true, Saving: false })
        {
            _export = null;
        }

        Touch();
    }

    /// <summary>
    /// The deliberate press on the review's Reset Elevate. <paramref name="reviewed"/> is the summary
    /// the user was shown: when it no longer holds, nothing happens and the review shows the new one
    /// for another press. Returns whether the reset ran (successfully or not).
    /// </summary>
    public async Task<bool> ConfirmResetAsync(ResetInventory reviewed)
    {
        if (ResetPhase != ResetPhase.Review || _export is not null || TransferBusy)
        {
            return false;
        }

        if (reviewed != ResetInventory)
        {
            ResetError = ResetSummaryChanged;
            Touch();
            return false;
        }

        _resetPhase = ResetPhase.Resetting;
        ResetError = null;
        Touch();

        // 1. A sign-in, activation or decision cannot be interrupted safely: wait, never replay.
        if (!await WaitForRequestsAsync())
        {
            _resetPhase = ResetPhase.Review;
            ResetError = RequestInFlightNotice;
            Touch();
            return false;
        }

        // 2. The marker before anything destructive; without it, nothing is deleted.
        var steps = ResetMarker.Fresh();
        try
        {
            ResetMarker.Write(_store.Directory, steps);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _resetPhase = ResetPhase.Review;
            ResetError = ResetNotStarted;
            LogError("Reset: the progress marker could not be written; nothing was removed");
            Touch();
            return false;
        }

        await RunResetAsync(steps);
        return true;
    }

    /// <summary>Reset incomplete → Retry cleanup: runs only the steps that are not done.</summary>
    public async Task RetryResetAsync()
    {
        if (_resetPhase != ResetPhase.Incomplete)
        {
            return;
        }

        _resetPhase = ResetPhase.Resetting;
        ResetReport = null;
        Touch();
        await RunResetAsync(_resetSteps ?? ResetMarker.Fresh());
    }

    private bool ResetMustWait => IsRequestInFlight || AddAccountDraft is { Working: true } || RegistrationDraft is { Working: true };

    private async Task<bool> WaitForRequestsAsync()
    {
        var deadline = DateTimeOffset.UtcNow + ResetWaitLimit;
        while (ResetMustWait)
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                ResetStatus = null;
                return false;
            }

            if (ResetStatus is null)
            {
                ResetStatus = WaitingForRequest;
                Touch();
            }

            await Task.Delay(200);
        }

        ResetStatus = null;
        return true;
    }

    // MARK: Reset steps

    /// <summary>A step runs once those it depends on are done: credentials need the metadata the files and preferences hold.</summary>
    private static bool Ready(ResetStep step, IReadOnlyDictionary<ResetStep, ResetStepStatus> steps) => step switch
    {
        ResetStep.StopWork => true,
        ResetStep.Files or ResetStep.Preferences => steps[ResetStep.Credentials] == ResetStepStatus.Done,
        ResetStep.Verify => steps.Where(s => s.Key != ResetStep.Verify).All(s => s.Value == ResetStepStatus.Done),
        _ => steps[ResetStep.StopWork] == ResetStepStatus.Done,
    };

    /// <summary>Runs the steps not yet done, in order, recording each in the marker. Idempotent: absent counts as removed.</summary>
    private async Task RunResetAsync(Dictionary<ResetStep, ResetStepStatus> steps)
    {
        _resetSteps = steps;
        var failures = new List<Exception>();
        // Stopping work is in-memory, so it runs in every process, done in the marker or not.
        steps[ResetStep.StopWork] = ResetStepStatus.Pending;
        foreach (var step in Enum.GetValues<ResetStep>())
        {
            if (steps[step] == ResetStepStatus.Done || !Ready(step, steps))
            {
                continue;
            }

            try
            {
                await RunStepAsync(step);
                steps[step] = ResetStepStatus.Done;
                if (step == ResetStep.Verify)
                {
                    break;
                }
            }
            catch (Exception e)
            {
                steps[step] = ResetStepStatus.Failed;
                failures.Add(e);
                // The step only: messages can carry paths or account names.
                LogError($"Reset: step {ResetMarker.Id(step)} did not complete");
            }

            try
            {
                ResetMarker.Write(_store.Directory, steps);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures.Add(e);
            }
        }

        if (steps[ResetStep.Verify] == ResetStepStatus.Done)
        {
            State = new AppState();
            Roles.Clear();
            PolicyCache.Clear();
            Active.RemoveAll(_ => true);
            Selection.Clear();
            _resetPhase = ResetPhase.None;
            ResetSucceeded = true;
            Touch();
            ResetCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }

        var shown = Enum.GetValues<ResetStep>().Where(s => s is not (ResetStep.StopWork or ResetStep.Verify)).ToList();
        ResetReport = new ResetReport(
            [.. shown.Where(s => steps[s] == ResetStepStatus.Done).Select(Category)],
            [.. shown.Where(s => steps[s] != ResetStepStatus.Done).Select(Category)],
            Remedy(failures));
        _resetPhase = ResetPhase.Incomplete;
        Touch();
    }

    public static string Category(ResetStep step) => step switch
    {
        ResetStep.Credentials => "Saved sign-ins",
        ResetStep.Notifications => "Expiry alerts",
        ResetStep.Integrations => "Shortcut and start at sign-in",
        ResetStep.Files => "Accounts, profiles, history and cached data",
        ResetStep.Preferences => "Preferences and app registration settings",
        _ => ResetMarker.Id(step),
    };

    /// <summary>The remedy for the actual error; never one that suggests deleting a folder or a shared cache.</summary>
    private static string? Remedy(IEnumerable<Exception> failures)
    {
        var all = failures.SelectMany(Flatten).ToList();
        if (all.Any(e => e is IOException and not OwnershipException and not FileNotFoundException and not DirectoryNotFoundException))
        {
            return LockedRemedy;
        }

        return all.Any(e => e is OwnershipException or UnauthorizedAccessException) ? OwnershipRemedy : null;
    }

    private static IEnumerable<Exception> Flatten(Exception e)
    {
        for (var current = e; current is not null; current = current.InnerException)
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Flatten))
                {
                    yield return inner;
                }
            }
        }
    }

    private async Task RunStepAsync(ResetStep step)
    {
        var directory = _store.Directory;
        switch (step)
        {
            case ResetStep.StopWork:
                StopWorkForReset();
                await SavesSettledAsync();
                break;
            case ResetStep.Credentials:
                await RemoveCredentialsAsync();
                break;
            case ResetStep.Notifications:
                await Notifier.ClearAllAsync();
                break;
            case ResetStep.Integrations:
                HotKeys.OnFire = null;
                HotKeys.Unregister();
                // Only when the user turned it on: no Run value means nothing to undo.
                if (Startup.IsEnabled)
                {
                    Startup.Set(false);
                }

                if (Startup.IsEnabled)
                {
                    throw new InvalidOperationException("Start at sign-in is still registered");
                }

                break;
            case ResetStep.Files:
                DeleteAll(directory, OwnedFiles.Data);
                break;
            case ResetStep.Preferences:
                DeleteAll(directory, OwnedFiles.Preferences);
                break;
            case ResetStep.Verify:
                if (!OwnedFiles.Data.Concat(OwnedFiles.Preferences).All(name => OwnedFiles.IsGone(directory, name)))
                {
                    throw new OwnershipException();
                }

                if (Startup.IsEnabled)
                {
                    throw new InvalidOperationException("Start at sign-in is still registered");
                }

                // Last: only a verified reset lets the next launch start normally.
                ResetMarker.Remove(directory);
                break;
        }
    }

    /// <summary>Every name is tried, so one locked file does not keep the others; then the failures are reported.</summary>
    private static void DeleteAll(string directory, IEnumerable<string> names)
    {
        var failures = new List<Exception>();
        foreach (var name in names)
        {
            try
            {
                OwnedFiles.Delete(directory, name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures.Add(e);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException(failures);
        }
    }

    /// <summary>
    /// Ends this session's work for good: no saves, no cache or settings writes, no timers, watches,
    /// network-triggered refreshes or toasts. In-flight reads see the new generations and drop their results.
    /// </summary>
    private void StopWorkForReset()
    {
        _resetting = true;
        _store.SuspendWrites();
        _profileFetcher?.SuspendWrites();
        Settings.SuspendWrites();
        ConfigGeneration += 1;
        _cacheGeneration += 1;
        _timers?.Cancel();
        StopAllPropagationWatches();
        _network.Changed -= OnNetworkChanged;
        HotKeys.OnFire = null;
    }

    /// <summary>
    /// Removes every app-owned account from the local token caches, across the own registration,
    /// the tools and every pinned or custom one this machine has used, then checks none is left and
    /// detaches the cache file so the files step can delete it. Local only: no browser sign-out, no
    /// revocation. With the broker, MSAL's RemoveAsync drops this client's link to the account; the
    /// Windows account itself stays.
    /// </summary>
    private async Task RemoveCredentialsAsync()
    {
        IReadOnlyList<Identity> saved = State.Identities;
        if (!IsStateLoaded)
        {
            // Resumed at launch: the state has not been loaded and may already be gone.
            try
            {
                saved = _store.Load().Identities;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                saved = [];
            }
        }

        var methods = new List<SignInMethod> { SignInMethod.AzureCLI, SignInMethod.AzurePowerShell };
        if (AppSettings.IsValidClientId(Settings.CustomClientId))
        {
            methods.Add(SignInMethod.Custom(Settings.CustomClientId));
        }

        if (AppSettings.IsValidClientId(Settings.PinnedClientId))
        {
            methods.Add(SignInMethod.PinnedApp(Settings.PinnedClientId));
        }

        methods.AddRange(saved.Select(i => i.SignInMethod));
        foreach (var method in methods.Distinct())
        {
            // Creating the provider is what makes its accounts enumerable.
            _ = method.PinnedClientId is { } pinned ? _pinned?.Provider(pinned) : _firstParty.Provider(method);
        }

        var failures = new List<Exception>();
        foreach (var identity in await Tokens.IdentitiesAsync(CancellationToken.None))
        {
            try
            {
                await Tokens.SignOutAsync(identity, CancellationToken.None);
            }
            catch (Exception e)
            {
                failures.Add(e);
            }
        }

        if ((await Tokens.IdentitiesAsync(CancellationToken.None)).Count > 0)
        {
            failures.Add(new InvalidOperationException("Some saved sign-ins are still present"));
        }

        if (failures.Count > 0)
        {
            throw new AggregateException(failures);
        }

        _releaseTokenCache?.Invoke();
    }

    /// <summary>
    /// The model's view of the notifier: once a reset begins, nothing this session schedules or
    /// posts reaches Windows any more, so a late refresh cannot bring an old alert back.
    /// </summary>
    private sealed class ResetGatedNotifier(IExpiryNotifier inner, Func<bool> closed) : IExpiryNotifier
    {
        public Task RescheduleAsync(IReadOnlyList<ActiveAssignment> assignments, IReadOnlyDictionary<RoleKey, string> names, IReadOnlyDictionary<TenantKey, string> tenantNames) =>
            closed() ? Task.CompletedTask : inner.RescheduleAsync(assignments, names, tenantNames);

        public Task SetPackageExpiriesAsync(IReadOnlyList<PackageExpiry> expiries) =>
            closed() ? Task.CompletedTask : inner.SetPackageExpiriesAsync(expiries);

        public Task NotifyAsync(string title, string body) =>
            closed() ? Task.CompletedTask : inner.NotifyAsync(title, body);

        public Task NotifyApprovalAsync(string title, string body, ApprovalKey request) =>
            closed() ? Task.CompletedTask : inner.NotifyApprovalAsync(title, body, request);

        public Task ClearAllAsync() => inner.ClearAllAsync();

        public void SetHidesDetails(bool hide)
        {
            if (!closed())
            {
                inner.SetHidesDetails(hide);
            }
        }
    }
}
