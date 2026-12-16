using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Elevate.App.Auth;
using Elevate.App.Notifications;
using Elevate.App.Services;
using Elevate.Core.Auth;
using Elevate.Core.Catalogue;
using Elevate.Core.Coordination;
using Elevate.Core.Discovery;
using Elevate.Core.Models;
using Elevate.Core.Networking;
using Elevate.Core.Providers;
using Elevate.Core.Storage;
using Elevate.Core.Support;

namespace Elevate.App.ViewModels;

/// <summary>
/// The application view model: accounts, tenants, roles, assignments and the session state the
/// flyout shows. Port of the macOS <c>AppModel</c> and its <c>AppModel+*.swift</c> extensions.
/// </summary>
/// <remarks>
/// Every member must be called on the thread that constructed the model (the UI thread). The
/// model captures that thread's <see cref="SynchronizationContext"/> so callbacks arriving from
/// the coordinator or the network monitor are marshalled back before touching state.
/// </remarks>
public sealed partial class AppModel : ObservableObject, IDisposable
{
    // MARK: Roles and assignments — AppModel.Refresh, AppModel.Activation

    /// <summary>Persisted state. Mutated by the Accounts, Refresh and Activation parts.</summary>
    public AppState State { get; internal set; } = new();

    public Dictionary<TenantKey, List<EligibleRole>> Roles { get; } = [];

    public ActiveStore Active { get; } = new();

    public HashSet<TenantKey> Busy { get; } = [];

    public Dictionary<TenantKey, string> TenantErrors { get; } = [];

    /// <summary>
    /// Sources whose last read failed, per tenant, with the reason; retried one at a time from the
    /// tenant's view. Not the sources an account may not read at all: those are not failures.
    /// </summary>
    public Dictionary<TenantKey, Dictionary<RoleScopeKind, string>> ReadFailures { get; } = [];

    /// <summary>When each tenant's roles were last read this session, for "Last updated" while offline.</summary>
    public Dictionary<TenantKey, DateTimeOffset> RolesReadAt { get; } = [];

    /// <summary>Tenants whose last app role eligibility read Graph refused; the Apps pivot says so.</summary>
    public HashSet<TenantKey> AppRolesRefused { get; } = [];

    public Dictionary<RoleKey, ActivationResult> Progress { get; } = [];

    /// <summary>Roles with an activation or deactivation request currently in flight; rows show a busy indicator.</summary>
    public HashSet<RoleKey> InFlight { get; } = [];

    // MARK: Panel — AppModel.Panel

    private bool _selectMode;
    private string _searchQuery = string.Empty;
    private string? _startupError;
    private string? _notice;
    private string? _signInReminder;

    public string? PanelNotice(Func<string, bool> signInVisible)
    {
        if (Notice is null || Notice != _signInReminder) return Notice;
        // An imported account was never signed in here; its card and the import result say what to do.
        var missing = Identities.Where(i => NeedsSignIn(i.Id) && i.State is null && (!IsMethodAllowed(i.SignInMethod) || !signInVisible(i.Id)))
            .Select(i => i.Upn).ToArray();
        return missing.Length == 0 ? null : "Sign in again from Accounts: " + string.Join(", ", missing);
    }

    /// <summary>Whether the notice is the reminder that a saved sign-in is gone: one of the global banners.</summary>
    public bool NoticeIsSignInReminder => Notice is not null && Notice == _signInReminder;

    /// <summary>The one global banner the panel shows; see <see cref="ChooseBanner"/>.</summary>
    public PanelBanner GlobalBanner(Func<string, bool> signInVisible) =>
        ChooseBanner(StartupError is not null, !IsOnline, NoticeIsSignInReminder && PanelNotice(signInVisible) is not null, UpdateAvailable is not null);

    /// <summary>
    /// One global banner at a time, the most urgent: they do not stack. An update a more urgent
    /// banner hides is still reported in Settings → General. Account-scoped hints are not among them.
    /// </summary>
    public static PanelBanner ChooseBanner(bool startupFailed, bool offline, bool signInNeeded, bool updateAvailable) =>
        startupFailed ? PanelBanner.StartupError
        : offline ? PanelBanner.Offline
        : signInNeeded ? PanelBanner.SignIn
        : updateAvailable ? PanelBanner.Update
        : PanelBanner.None;

    private RoleKey? _pendingExtend;

    public bool SelectMode
    {
        get => _selectMode;
        set
        {
            if (SetProperty(ref _selectMode, value))
            {
                if (value)
                {
                    // Select mode hides the row buttons; an open activation card goes with them.
                    ExpandedActivation = null;
                }
                else
                {
                    Selection.Clear();
                    _reviewingSelection = false;
                    _selectionStep = null;
                    _confirmingDiscardSelection = false;
                }
            }

            Touch();
        }
    }

    private bool _reviewingSelection;
    private bool _confirmingDiscardSelection;
    private string _accessPackagesQuery = string.Empty;

    /// <summary>The review page of the bulk selection is showing instead of the role list.</summary>
    public bool ReviewingSelection
    {
        get => _reviewingSelection;
        set
        {
            _reviewingSelection = value;
            if (!value)
            {
                _selectionStep = null;
            }

            Touch();
        }
    }

    /// <summary>Done or Escape was pressed with roles checked: the panel asks before letting them go.</summary>
    public bool ConfirmingDiscardSelection
    {
        get => _confirmingDiscardSelection;
        set
        {
            _confirmingDiscardSelection = value;
            Touch();
        }
    }

    /// <summary>The access packages search; held here so Escape can clear it before stepping back.</summary>
    public string AccessPackagesQuery
    {
        get => _accessPackagesQuery;
        set
        {
            if (SetProperty(ref _accessPackagesQuery, value ?? string.Empty))
            {
                Touch();
            }
        }
    }

    /// <summary>Panel search. Not persisted. It only hides rows: what is checked in select mode stays checked.</summary>
    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value ?? string.Empty))
            {
                Touch();
            }
        }
    }

    /// <summary>Collapsed state lives here, not in the views: list rows are recreated as they scroll.</summary>
    public HashSet<TenantKey> CollapsedTenants { get; } = [];

    public HashSet<string> CollapsedIdentities { get; } = [];

    /// <summary>
    /// Scope nodes of the Azure pivot the user has closed, keyed by <c>ScopeNodeKey</c>. Scopes
    /// start open, like tenants do, so nothing an account is eligible for is hidden on first sight.
    /// </summary>
    /// <summary>Subscription defaults fixed at first sight this session, so a later activation does not reshuffle the tree.</summary>
    internal Dictionary<string, bool> ScopeDefaults { get; } = new(StringComparer.Ordinal);

    public HashSet<RoleKey> Selection { get; } = [];

    public string? StartupError
    {
        get => _startupError;
        set
        {
            if (SetProperty(ref _startupError, value))
            {
                Touch();
            }
        }
    }

    /// <summary>Transient, dismissible message (failed sign-in, unreadable state file). Never blocks the panel.</summary>
    public string? Notice
    {
        get => _notice;
        set
        {
            if (SetProperty(ref _notice, value))
            {
                Touch();
            }
        }
    }

    /// <summary>Set by the expiry toast's Extend action; the shell opens the activation window for it.</summary>
    public RoleKey? PendingExtend
    {
        get => _pendingExtend;
        set
        {
            if (SetProperty(ref _pendingExtend, value))
            {
                Touch();
            }
        }
    }

    // MARK: Refresh — AppModel.Refresh

    /// <summary>Tenants whose interactive sign-in the user dismissed this session; refreshes stay silent for them until Refresh or Retry discovery.</summary>
    internal HashSet<TenantKey> DeclinedTenants { get; } = [];

    /// <summary>
    /// Tenants whose last background refresh needed a sign-in that a silent read could not provide.
    /// Session only. No browser or broker dialog was opened for them; the rows shown are from the
    /// last successful read, and the tenant pill says so. Cleared by a user refresh that signs in,
    /// by a later silent refresh that succeeds on its own, and when the identity is removed.
    /// </summary>
    public HashSet<TenantKey> TenantsAwaitingSignIn { get; } = [];

    /// <summary>
    /// Accounts kept in the list without a usable saved sign-in: the token cache no longer knew
    /// them at launch. Session only. Their tenants and configured roles stay, refreshes skip them,
    /// and "Sign in again" clears the flag; signing out removes the account. See
    /// <see cref="NeedsSignIn"/> and <see cref="RetrySignInAsync"/>.
    /// </summary>
    internal HashSet<string> SignInNeeded { get; } = [];

    /// <summary>Accounts whose "Sign in again" is in progress, so the row can show it and refuse a second click.</summary>
    public HashSet<string> SignInInFlight { get; } = [];

    internal bool Bootstrapped { get; private set; }

    /// <summary>The saved accounts have been read, so an empty list means there are none.</summary>
    public bool IsStateLoaded { get; private set; }

    /// <summary>
    /// How long one tenant's refresh may go without reading anything before it is given up on and
    /// reported. Generous: an interactive refresh can include a sign-in in the browser. Settable for tests.
    /// </summary>
    internal TimeSpan RefreshDeadline { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Bumped whenever a tenant's refresh reads something, so a slow read is told from a stuck one.
    /// Concurrent: the policy reads report from the thread pool.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<TenantKey, int> _refreshProgress = new();

    private void NoteRefreshProgress(TenantKey key) => _refreshProgress.AddOrUpdate(key, 1, (_, n) => n + 1);

    internal DateTimeOffset LastRefresh { get; set; } = DateTimeOffset.MinValue;

    /// <summary>Policies are stable per role; fetching them again on every refresh is wasted quota.</summary>
    internal Dictionary<RoleKey, RolePolicy> PolicyCache { get; } = [];

    /// <summary>Coarse "now" for the tray icon, which must not drive its own timer; ticks every 30 s.</summary>
    public DateTimeOffset Clock { get; private set; } = DateTimeOffset.UtcNow;

    private CancellationTokenSource? _timers;

    /// <summary>
    /// Bumped by <see cref="ApplyClientId"/>; in-flight refreshes started under an older client id
    /// check this before writing to state so they cannot repopulate what was just cleared.
    /// </summary>
    internal int ConfigGeneration { get; private set; }

    /// <summary>
    /// The last errors the user was shown, for "Copy diagnostics". Session only: a support report
    /// describes this launch, and a persisted log would be one more file holding service messages
    /// we cannot vet.
    /// </summary>
    public ErrorLog ErrorLog { get; } = new();

    /// <summary>One global hot key, created with the model and reconfigured by <see cref="ApplyHotKey"/>.</summary>
    internal IHotKeyCenter HotKeys { get; }

    // MARK: Dependencies

    public AppSettings Settings { get; }

    public ITokenProvider Tokens { get; private set; }

    public ActivationCoordinator Coordinator { get; private set; }

    public TenantDiscovery Discovery { get; private set; }

    private readonly AppStateStore _store;

    public IExpiryNotifier Notifier { get; }

    private readonly INetworkMonitor _network;

    public IHttpClient Http { get; }

    /// <summary>The own-app half of <see cref="Tokens"/>, swapped by <see cref="ApplyClientId"/>.</summary>
    private IOwnAppTokenProvider? _ownApp;

    private readonly IFirstPartyProviders _firstParty;

    /// <summary>
    /// The providers for accounts pinned to a registration of their own; null when this build
    /// cannot sign in with an Entra app registration at all, which also disables pinning.
    /// </summary>
    private readonly IPinnedProviders? _pinned;

    /// <summary>Builds the own-app provider for a client id; null when the build cannot sign in that way.</summary>
    private readonly Func<string, IOwnAppTokenProvider>? _ownAppFactory;

    private readonly SynchronizationContext? _context;

    /// <summary>Mutation order for saves, so a slow write cannot land after a newer one.</summary>
    private ulong _saveGeneration;
    private Task _lastSave = Task.CompletedTask;

    /// <summary>Raised on the model's thread after any change the views should redraw for.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the app has a usable client id and a provider for it. The first-party methods work without it.</summary>
    public bool IsConfigured => Settings.IsConfigured && _ownApp is not null;

    public AppModel(
        ITokenProvider tokens,
        IHttpClient http,
        AppStateStore store,
        IExpiryNotifier notifier,
        INetworkMonitor network,
        AppSettings settings,
        IFirstPartyProviders firstParty,
        IOwnAppTokenProvider? ownApp = null,
        Func<string, IOwnAppTokenProvider>? ownAppFactory = null,
        IHotKeyCenter? hotKeys = null,
        IPinnedProviders? pinned = null,
        IStartupRegistration? startup = null,
        Action? releaseTokenCache = null)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(firstParty);

        Tokens = tokens;
        Http = http;
        _store = store;
        Notifier = new ResetGatedNotifier(notifier, () => _resetting);
        _network = network;
        Startup = startup ?? new NoopStartupRegistration();
        _releaseTokenCache = releaseTokenCache;
        Settings = settings;
        _firstParty = firstParty;
        _pinned = pinned;
        _ownApp = ownApp;
        _ownAppFactory = ownAppFactory;
        _context = SynchronizationContext.Current;
        HotKeys = hotKeys ?? new NoopHotKeyCenter();
        Coordinator = MakeCoordinator(tokens);
        ApprovalProviders = MakeApprovalProviders(http, tokens);
        Packages = MakeAccessPackageProvider(http, tokens);
        Discovery = new TenantDiscovery(http, tokens);
        LoadInlineProfiles();
        Notifier.SetHidesDetails(settings.HideNotificationDetails);
        _network.Changed += OnNetworkChanged;
    }

    private ActivationCoordinator MakeCoordinator(ITokenProvider tokens) => new(
        [new EntraDirectoryProvider(Http, tokens), new AzureResourceProvider(Http, tokens), new GroupProvider(Http, tokens), new AppRoleProvider(Http, tokens)],
        tokens);

    /// <summary>
    /// Saves a new client id. The own-app token cache is per client, so every account that follows
    /// the Settings registration loses its saved sign-in and is asked to sign in again, keeping its
    /// tenants, configured roles and profiles; accounts with a registration of their own, and the
    /// first-party ones, keep their own caches and are untouched.
    /// </summary>
    /// <exception cref="InvalidOperationException">The organization manages the client id, or a request is in flight.</exception>
    /// <exception cref="PimException">The id is not a GUID, or this build cannot sign in with an own app.</exception>
    public void ApplyClientId(string raw)
    {
        // Settings disables the field when the id is managed, so this is the belt to that braces:
        // a refusal with a reason rather than an edit that silently does nothing.
        if (Settings.IsClientIdManaged)
        {
            throw new InvalidOperationException("The client ID is managed by your organization");
        }

        var id = (raw ?? string.Empty).Trim();
        if (!AppSettings.IsValidClientId(id))
        {
            throw new PimException(PimErrorKind.Unexpected, "Enter the application (client) ID as a GUID");
        }

        // The change clears in-flight state for every account, so it would throw away a request
        // for an account it does not even affect (own registration, Azure CLI).
        if (IsRequestInFlight)
        {
            throw new InvalidOperationException(RequestInFlightNotice);
        }

        // Construct the new provider before mutating anything, so a throwing factory leaves the
        // current client id, tokens and session state untouched.
        var factory = _ownAppFactory ?? throw new PimException(PimErrorKind.Unexpected, "Sign-in is unavailable in this build");
        var replacement = factory(id);

        // Deliberately not IsOwnApp: an account pinned to a registration of its own does not
        // follow Settings, and its tokens live in its own client's cache slot.
        var ownApp = State.Identities.Where(i => i.SignInMethod == SignInMethod.OwnApp).ToList();
        // The old client's cache is unusable under the new client id; drop it silently. A browser
        // sign-out here would only interrupt the user.
        var previous = _ownApp;
        if (previous is not null && ownApp.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await previous.RemoveCachedAccountsAsync(ownApp, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Best effort: the accounts are gone from state either way.
                }
            });
        }

        ConfigGeneration += 1;
        // The accounts keep their tenants, roles and profiles; they sign in again under the new id.
        foreach (var identity in ownApp)
        {
            DropRuntime(identity.Id);
            SignInNeeded.Add(identity.Id);
        }

        LastRefresh = DateTimeOffset.MinValue;
        Selection.Clear();
        Busy.Clear();
        InFlight.Clear();
        DecisionInFlight.Clear();
        ApprovalErrors.Clear();
        AccessPackageErrors.Clear();
        DeactivationErrors.Clear();
        DeactivationPhases.Clear();
        StopAllPropagationWatches();
        PendingExtend = null;
        SelectMode = false;
        Persist();
        Settings.ClientId = id;
        _ownApp = replacement;
        var composite = new CompositeTokenProvider(replacement, _firstParty, _pinned);
        Tokens = composite;
        Coordinator = MakeCoordinator(composite);
        ApprovalProviders = MakeApprovalProviders(Http, composite);
        Packages = MakeAccessPackageProvider(Http, composite);
        Discovery = new TenantDiscovery(Http, composite);
        Notice = null;
        StartupError = null;
        OnPropertyChanged(nameof(IsConfigured));
        _ = RescheduleNotificationsAsync();
        Touch();
    }

    /// <summary>Drops one identity and everything derived from it, in state and in memory.</summary>
    internal void ForgetIdentity(string identityId)
    {
        State.RemoveIdentity(identityId);
        SignInNeeded.Remove(identityId);
        DropRuntime(identityId);
    }

    /// <summary>
    /// Drops what this session read or started for an account, keeping the account itself, its
    /// tenants, configured roles, profile entries and role memory. Used when its registration
    /// changes and everything read under the old one is stale.
    /// </summary>
    internal void DropRuntime(string identityId)
    {
        foreach (var key in Roles.Keys.Where(k => k.IdentityId == identityId).ToList())
        {
            Roles.Remove(key);
        }

        // A selection never outlives the sign-in session it was made in.
        Selection.RemoveWhere(k => k.IdentityId == identityId);
        PruneActivationSessions();

        SaveRolesCache();

        Active.RemoveAll(a => a.RoleKey.IdentityId == identityId);
        RemoveWhere(Progress, k => k.IdentityId == identityId);
        RemoveWhere(TenantErrors, k => k.IdentityId == identityId);
        RemoveWhere(ReadFailures, k => k.IdentityId == identityId);
        RemoveWhere(RolesReadAt, k => k.IdentityId == identityId);
        RemoveWhere(AccessPackageErrors, k => k.IdentityId == identityId);
        RemoveWhere(DeactivationErrors, k => k.IdentityId == identityId);
        RemoveWhere(DeactivationPhases, k => k.IdentityId == identityId);
        TenantsAwaitingSignIn.RemoveWhere(k => k.IdentityId == identityId);
        DeclinedTenants.RemoveWhere(k => k.IdentityId == identityId);
        DropApprovals(k => k.IdentityId == identityId);
        DropPolicies(k => k.IdentityId == identityId);
    }

    // MARK: Derived

    public IReadOnlyList<Identity> Identities => State.Identities;

    /// <summary>
    /// Accounts that follow the Settings client id and would need to sign in again after it
    /// changes; the pinned and first-party ones are unaffected.
    /// </summary>
    public int OwnAppIdentityCount => State.Identities.Count(i => i.SignInMethod == SignInMethod.OwnApp);

    /// <summary>False when the machine has no usable network path; reads and requests are held back.</summary>
    public bool IsOnline => _network.IsOnline;

    public IReadOnlyList<TenantContext> TenantsFor(string identityId) => State.TenantsFor(identityId);

    public IReadOnlyList<EligibleRole> RolesFor(TenantKey tenantKey) =>
        Roles.TryGetValue(tenantKey, out var list) ? list : [];

    /// <summary>
    /// What the token service last reported an Azure CLI / PowerShell account's Graph token may do,
    /// per tenant. In memory only, so it is read again after every launch; a tenant not listed is unknown.
    /// </summary>
    internal Dictionary<TenantKey, SignInCapabilities> SignInCapabilities { get; } = [];

    /// <summary>Why the Groups pivot is empty by construction for this tenant, or null when groups are read normally.</summary>
    public string? GroupsUnavailableReason(TenantKey key)
    {
        if (Identity(key.IdentityId) is not { } identity)
        {
            return null;
        }

        if (!identity.SignInMethod.IsPreauthorisedForEntraActivation
            && SignInCapabilities.GetValueOrDefault(key)?.Groups != Capability.Available)
        {
            return $"The {identity.SignInMethod.DisplayName} supports Azure resource roles only; PIM for Groups needs your own or another app registration.";
        }

        return Tenant(key)?.GroupsUnavailableReason;
    }

    public EligibleRole? Role(RoleKey key) =>
        Roles.TryGetValue(key.TenantKey, out var list) ? list.FirstOrDefault(r => r.Key == key) : null;

    public ActiveAssignment? Assignment(RoleKey key) => Active.GetValueOrDefault(key);

    public RoleMemory? Remembered(RoleKey key) => State.MemoryFor(key);

    public Identity? Identity(string id) => State.Identities.FirstOrDefault(i => i.Id == id);

    public TenantContext? Tenant(TenantKey key) => State.Tenants.FirstOrDefault(t => t.Key == key);

    public IReadOnlyList<ManualRole> ManualRoles(TenantKey key) =>
        [.. State.ManualRoles.Where(r => r.TenantKey == key)];

    /// <summary>
    /// Only own-app accounts can be consented to: the first-party client ids are Microsoft's,
    /// already consented tenant-wide, and are not ours to request consent for. An account with a
    /// registration of its own is consented for that registration, not the one in Settings.
    /// </summary>
    public Uri? AdminConsentUrl(string identityId, string tenantId)
    {
        if (Identity(identityId)?.SignInMethod is not { IsOwnApp: true } method)
        {
            return null;
        }

        if (method.PinnedClientId is { } pinned)
        {
            return SharedApp.AdminConsentUri(pinned, tenantId);
        }

        // The shared registration redirects to its consent result page; own registrations keep
        // the loopback-friendly nativeclient URI. SharedApp.AdminConsentUri picks by client id.
        return IsConfigured ? SharedApp.AdminConsentUri(Settings.ClientId, tenantId) : null;
    }

    /// <summary>True when the configured client id is the project-provided shared Elevate app registration.</summary>
    public bool UsesSharedApp => Settings.UsesSharedClientId;

    /// <summary>
    /// Admin consent for the shared Elevate app registration, under the <c>organizations</c>
    /// segment rather than one tenant, since the shared app is not scoped to a tenant here. Null
    /// unless the shared id is configured and usable.
    /// </summary>
    public Uri? SharedAppAdminConsentUrl() =>
        IsConfigured && UsesSharedApp ? SharedApp.AdminConsentUri(Settings.ClientId, "organizations") : null;

    // MARK: Lifecycle

    public async Task BootstrapAsync()
    {
        if (Bootstrapped)
        {
            return;
        }

        Bootstrapped = true;
        // A reset that did not finish comes before anything else: no state load, cache read,
        // managed refresh or notification work while its marker exists.
        if (ResetMarker.Read(_store.Directory) is { } unfinished)
        {
            _resetPhase = ResetPhase.Resetting;
            Touch();
            await RunResetAsync(unfinished);
            return;
        }

        // An import cut short is undone before anything reads the state it may have half written.
        RecoverInterruptedImport();
        try
        {
            State = await Task.Run(_store.Load);
        }
        catch (JsonException e)
        {
            // Never write over a file we could not read; move it aside first.
            try
            {
                _store.QuarantineCorruptFile();
            }
            catch (IOException)
            {
                // Nothing more to do: the load already failed.
            }

            State = new AppState();
            _stateUnreadable = true;
            Notice = UnreadableStateNotice;
            LogError($"Saved state could not be read: {e.Message}");
        }

        IsStateLoaded = true;
        // Imported accounts stay out of every silent path until they sign in as themselves.
        foreach (var identity in State.Identities.Where(i => i.Disconnected))
        {
            SignInNeeded.Add(identity.Id);
        }

        Touch();

        // Reconcile with the token caches: an identity, own-app or first-party, whose provider no
        // longer knows the account must sign in again. The account, its tenants and its configured
        // roles stay; a lost token may be transient (a cleared cache, a revoked session) and is not
        // the user asking to remove the account. A failed read must not be mistaken for "no
        // account", which would flag real accounts on a transient error: fail open and keep them as is.
        foreach (var identity in State.Identities.Where(i => !i.Disconnected))
        {
            if (identity.SignInMethod.PinnedClientId is { } pinnedClientId)
            {
                _ = _pinned?.Provider(pinnedClientId);
            }
            else
            {
                _ = _firstParty.Provider(identity.SignInMethod);
            }
        }

        IReadOnlyList<Identity>? known = null;
        try
        {
            known = await Tokens.IdentitiesAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Notice = "Could not read saved sign-ins; your accounts were kept.";
            LogError($"Could not read saved sign-ins: {e.Message}");
        }

        if (known is not null)
        {
            var ids = known.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
            var needsSignIn = new List<string>();
            foreach (var identity in State.Identities.Where(i => !i.Disconnected))
            {
                // Only reconcilable when the provider holding this account's tokens exists: the
                // pinned registry for a registration of its own, the Settings provider otherwise.
                var reconcilable = identity.SignInMethod.IsPinned
                    ? _pinned is not null
                    : !identity.SignInMethod.UsesMsal || _ownApp is not null;
                if (!reconcilable)
                {
                    continue;
                }

                if (!ids.Contains(identity.Id))
                {
                    SignInNeeded.Add(identity.Id);
                    needsSignIn.Add(identity.Upn);
                }
            }

            if (needsSignIn.Count > 0)
            {
                var upns = string.Join(", ", needsSignIn);
                _signInReminder = $"{upns} needs to sign in again: its saved sign-in is gone. Use Sign in on the account, or sign it out to remove it.";
                Notice = _signInReminder;
                LogError($"Sign-in needed (no saved sign-in): {upns}");
            }
        }

        LoadRolesCache();
        Persist();
        // Neither the timers nor the hot key needs the network, and both are started first so a
        // slow tenant lookup cannot delay the shortcut the user may already be pressing.
        StartTimers();
        ApplyHotKey();
        // Managed tenants before the refresh: resolving may remove tenants the organization no
        // longer permits and add pinned ones, and RefreshAllAsync should see the final list. It
        // never throws; offline it resolves nothing and OnNetworkChanged retries it once the path
        // comes back.
        await ResolveManagedTenantsAsync();
        // The published profile document, from the cache and then over the network. It restricts
        // nothing, so a failure here is a warning in Settings and never blocks the refresh.
        await RefreshManagedProfilesAsync();
        if (IsOnline)
        {
            await RefreshAllAsync();
        }

        // Fire and forget: an update check must never hold up the first flyout open.
        _ = CheckForUpdatesAsync();
        Touch();
    }

    // MARK: Timers

    private void StartTimers()
    {
        _timers?.Cancel();
        var cts = new CancellationTokenSource();
        _timers = cts;
        _ = RunClockAsync(cts.Token);
        _ = RunRefreshTimerAsync(cts.Token);
        _ = RunAccessPackageTimerAsync(cts.Token);
    }

    private async Task RunClockAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                Clock = DateTimeOffset.UtcNow;
                Touch();
                await DropLapsedAssignmentsAsync(Clock);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// How long past its end an activation is kept, so the "expired" toast — due a few seconds
    /// after the end — fires before the reschedule below would withdraw it.
    /// </summary>
    private static readonly TimeSpan LapseGrace = TimeSpan.FromMinutes(1);

    /// <summary>
    /// A refresh that cannot read a tenant (a sign-in it cannot renew silently, a failed request)
    /// keeps that tenant's known rows. The end times are known, though: once one has passed, the
    /// row is gone whatever the service would say, and must not linger with a Deactivate button.
    /// </summary>
    internal async Task DropLapsedAssignmentsAsync(DateTimeOffset now)
    {
        var cutoff = now - LapseGrace;
        var lapsed = Active.All.Where(a => a.HasLapsed(cutoff)).ToList();
        if (lapsed.Count == 0)
        {
            return;
        }

        foreach (var a in lapsed)
        {
            Active.Remove(a.Id);
            // A sibling instance still stands: the entitlement is still in effect.
            if (!Active.ContainsKey(a.RoleKey))
            {
                StopWatchingPropagation(a.RoleKey);
            }
        }

        Touch();
        await RescheduleNotificationsAsync();
    }

    private async Task RunRefreshTimerAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                // Pending approvals live in Active too, and they need polling to flip to active.
                if (!IsOnline || Active.Count == 0)
                {
                    continue;
                }

                await RefreshAllAsync();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => Post(() =>
    {
        OnPropertyChanged(nameof(IsOnline));
        Touch();
        if (IsOnline && Bootstrapped && !_resetting)
        {
            // The managed tenants first, if they never resolved, so the refresh sees the final
            // tenant list.
            _ = ResumeAfterReconnectAsync();
        }
    });

    /// <summary>Picks up the work held back while the machine had no network path, once it comes back.</summary>
    private async Task ResumeAfterReconnectAsync()
    {
        if (!ManagedTenantsResolved)
        {
            await ResolveManagedTenantsAsync();
        }

        await RefreshManagedProfilesAsync();
        if (Identities.Count > 0)
        {
            await RefreshAllAsync();
        }
    }

    public void Dispose()
    {
        _timers?.Cancel();
        _timers?.Dispose();
        _timers = null;
        StopAllPropagationWatches();
        _network.Changed -= OnNetworkChanged;
    }

    // MARK: Housekeeping

    /// <summary>Policies belong to the role they were fetched for; drop them when that role can no longer be trusted.</summary>
    internal void DropPolicies(Func<RoleKey, bool> matches)
    {
        foreach (var key in PolicyCache.Keys.Where(matches).ToList())
        {
            PolicyCache.Remove(key);
        }
    }

    public const string RolesCacheFile = "roles-cache.json";

    /// <summary>One tenant's rows in <see cref="RolesCacheFile"/>; a list because JSON keys must be strings.</summary>
    internal sealed record CachedTenantRoles(TenantKey Tenant, List<EligibleRole> Roles);

    private string RolesCachePath => Path.Combine(_store.Directory, RolesCacheFile);

    /// <summary>
    /// Seeds <see cref="Roles"/> with last session's discovered rows so the flyout is usable at once;
    /// the first refresh replaces them. Policies stay out of <c>PolicyCache</c>, so that refresh
    /// still re-reads them. A role the user has since lost fails at activation with a clear message.
    /// </summary>
    private void LoadRolesCache()
    {
        List<CachedTenantRoles>? cached;
        try
        {
            cached = File.Exists(RolesCachePath) ? JsonSerializer.Deserialize<List<CachedTenantRoles>>(File.ReadAllBytes(RolesCachePath), Core.Json.Options) : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return;
        }

        // Only tenants still configured, and not accounts that must sign in first: refresh skips those.
        foreach (var entry in cached ?? [])
        {
            if (Tenant(entry.Tenant) is null || SignInNeeded.Contains(entry.Tenant.IdentityId) || Roles.ContainsKey(entry.Tenant))
            {
                continue;
            }

            var discovered = entry.Roles.Where(r => r.Source == RoleSource.Discovered).ToList();
            Roles[entry.Tenant] = [.. ManualRoleSource.Merge(discovered, ManualRoleSource.EligibleRoles(State.ManualRoles, entry.Tenant))];
        }
    }

    /// <summary>Rewrites the cache from <see cref="Roles"/>; also run on removals so signed-out rows leave the disk.</summary>
    internal void SaveRolesCache()
    {
        if (!Bootstrapped || _resetting)
        {
            return;
        }

        try
        {
            var entries = Roles.Select(kv => new CachedTenantRoles(kv.Key, kv.Value)).ToList();
            var temp = RolesCachePath + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(entries, Core.Json.Options));
            File.Move(temp, RolesCachePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A cache only: the next refresh writes it again.
        }
    }

    internal void Persist()
    {
        if (_resetting)
        {
            Touch();
            return;
        }

        _saveGeneration += 1;
        var snapshot = State.Clone();
        var generation = _saveGeneration;
        _lastSave = Task.Run(() =>
        {
            try
            {
                _store.Save(snapshot, generation);
            }
            catch (Exception)
            {
                // A failed save is not worth interrupting the user for; the next mutation retries.
            }
        });
        Touch();
    }

    /// <summary>
    /// Completes once the most recently requested save has landed. The store refuses to overwrite a
    /// newer generation with an older one, so the file is settled as soon as the last-issued save
    /// finishes, regardless of the order the writes are scheduled in. Tests await this before
    /// reading the store back.
    /// </summary>
    internal Task SavesSettledAsync() => Volatile.Read(ref _lastSave);

    /// <summary>
    /// Records one user-visible failure. Called wherever a tenant error or a failure notice is set;
    /// purely informational notices are not errors and are not logged.
    /// </summary>
    public void LogError(string message)
    {
        var trimmed = (message ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        ErrorLog.Append(Text.Prefix(trimmed, 300));
    }

    /// <summary>Tells the views something changed. Always raised on the model's thread.</summary>
    internal void Touch()
    {
        MirrorProgressIntoRunSessions();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Runs <paramref name="action"/> on the model's thread.</summary>
    internal void Post(Action action)
    {
        if (_context is null || SynchronizationContext.Current == _context)
        {
            action();
        }
        else
        {
            _context.Post(_ => action(), null);
        }
    }

    private static void RemoveWhere<TKey, TValue>(Dictionary<TKey, TValue> dictionary, Func<TKey, bool> matches)
        where TKey : notnull
    {
        foreach (var key in dictionary.Keys.Where(matches).ToList())
        {
            dictionary.Remove(key);
        }
    }

    public static string Describe(Exception error) =>
        error is PimException pim ? pim.UserMessage : error.Message;
}
