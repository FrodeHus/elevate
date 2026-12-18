using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using Elevate.Core.Auth;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Storage;

namespace Elevate.App.Services;

/// <summary>Which list the panel shows. Persisted so the flyout reopens where it was left.</summary>
public enum PanelTab
{
    All,
    Roles,
    Azure,
    Groups,
    Apps,
}

/// <summary>Settings → General → Theme. Windows has no Liquid Glass; a stored "liquidGlass" reads as System.</summary>
public enum AppTheme
{
    System,
    Light,
    Dark,
    Neumorphism,
}

/// <summary>Neumorphism's own Appearance choice.</summary>
public enum ThemeAppearance
{
    System,
    Light,
    Dark,
}

/// <summary>
/// User-editable configuration, in <c>%LOCALAPPDATA%\Elevate\settings.json</c>. The client id is
/// the only required value. Port of the macOS <c>AppSettings</c> (UserDefaults there).
/// </summary>
public sealed class AppSettings : ObservableObject
{
    public const string LoopbackRedirectUri = "http://localhost";

    /// <summary>
    /// The project-provided shared Elevate app registration, for quick starts and testing; see
    /// <see cref="SharedApp"/>. Never printed in diagnostics, where only "shared Elevate app" appears.
    /// </summary>
    public const string SharedClientId = SharedApp.ClientId;

    /// <summary>Admin consent <c>redirect_uri</c> for the shared registration: its consent result page.</summary>
    public const string SharedConsentRedirectUri = SharedApp.ConsentRedirectUri;

    private static readonly JsonSerializerOptions FileOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;
    private string _clientId = string.Empty;
    private string _customClientId = string.Empty;
    private string _pinnedClientId = string.Empty;
    private PanelTab _panelTab = PanelTab.All;
    private bool _collapsedActive;
    private HashSet<string> _seenApprovalIds = new(StringComparer.Ordinal);
    private HashSet<ApprovalKey> _seenApprovals = [];
    private HotKeyBinding? _hotKey;
    private Guid? _hotKeyProfileId;
    private DateTimeOffset? _lastUpdateCheck;
    private string? _dismissedUpdateVersion;
    // True until a settings file says otherwise: a fresh installation hides notification details.
    private bool _hideNotificationDetails = true;
    private HashSet<string> _dismissedTokenHintAccounts = new(StringComparer.Ordinal);
    private DateTimeOffset? _managedProfilesFetchedAt;
    private TenantKey? _panelTenant;
    private bool _collapsedProfiles;
    private bool _collapsedTenants;
    private double _panelWidth = DefaultPanelWidth;
    private double _panelHeight = DefaultPanelHeight;
    private HashSet<string> _collapsedCategories = new(StringComparer.Ordinal);
    private HashSet<string> _expandedRarelyUsed = new(StringComparer.Ordinal);
    private AppTheme _theme;
    private ThemeAppearance _neumorphismAppearance;

    /// <param name="managed">
    /// The organization's managed configuration; the platform default source (Windows policy) when
    /// omitted. Read once at construction: managed configuration does not change under a running app.
    /// </param>
    public AppSettings(string? directory = null, ManagedConfiguration? managed = null)
    {
        Directory = directory ?? AppStateStore.DefaultDirectory;
        System.IO.Directory.CreateDirectory(Directory);
        _path = Path.Combine(Directory, "settings.json");
        Managed = managed ?? ManagedConfiguration.Load(ManagedConfigurationSources.Default());
        Load();
    }

    /// <summary>The managed configuration in effect; <see cref="ManagedConfiguration.IsEmpty"/> when there is none.</summary>
    public ManagedConfiguration Managed { get; }

    /// <summary>True when the client id comes from managed configuration and cannot be edited here.</summary>
    public bool IsClientIdManaged => Managed.ClientId is { Length: > 0 };

    /// <summary>True when the organization turned the update check off; the app then never calls GitHub.</summary>
    public bool UpdateCheckDisabled => Managed.DisableUpdateCheck;

    /// <summary>The persisted shape; every field optional so an older file still loads.</summary>
    private sealed record FileModel(
        string? ClientId = null,
        string? CustomClientId = null,
        string? PinnedClientId = null,
        PanelTab? PanelTab = null,
        bool? CollapsedActive = null,
        List<string>? SeenApprovalIds = null,
        List<ApprovalKey>? SeenApprovals = null,
        HotKeyBinding? HotKey = null,
        Guid? HotKeyProfileId = null,
        DateTimeOffset? LastUpdateCheck = null,
        string? DismissedUpdateVersion = null,
        List<string>? DismissedTokenHintAccounts = null,
        DateTimeOffset? ManagedProfilesFetchedAt = null,
        TenantKey? PanelTenant = null,
        bool? CollapsedProfiles = null,
        bool? CollapsedTenants = null,
        double? PanelWidth = null,
        double? PanelHeight = null,
        string[]? CollapsedCategories = null,
        string[]? ExpandedRarelyUsed = null,
        Dictionary<string, PanelTab>? TenantTabs = null,
        Dictionary<string, bool>? ScopeExpansion = null,
        bool? HideNotificationDetails = null,
        // Strings, not enums: a value from a newer version (or "liquidGlass" from a Mac) must not fail the whole read.
        string? Theme = null,
        string? NeumorphismAppearance = null);

    public string Directory { get; }

    public string FilePath => _path;

    /// <summary>
    /// Application (client) id of the user's own app registration; empty until configured. The
    /// managed id wins over the stored one, and a write is ignored while it is managed —
    /// <see cref="ViewModels.AppModel.ApplyClientId"/> throws instead, so the user gets a reason
    /// rather than a silently discarded edit. The stored value itself is never touched, so
    /// removing the policy brings the user's own id back.
    /// </summary>
    public string ClientId
    {
        get => Managed.ClientId ?? _clientId;
        set
        {
            if (IsClientIdManaged)
            {
                return;
            }

            if (SetProperty(ref _clientId, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(IsConfigured));
                Save();
            }
        }
    }

    /// <summary>
    /// Last client id typed into "Other app (browser sign-in)" in Add account, so the next account
    /// from the same other app needs no retyping. Not a configuration value in its own right.
    /// </summary>
    public string CustomClientId
    {
        get => _customClientId;
        set
        {
            if (SetProperty(ref _customClientId, value ?? string.Empty))
            {
                Save();
            }
        }
    }

    /// <summary>
    /// Last client id typed into "Use a different registration" — in Add account or in Change app
    /// registration — so the next account on the same registration needs no retyping. Not a
    /// configuration value in its own right.
    /// </summary>
    public string PinnedClientId
    {
        get => _pinnedClientId;
        set
        {
            if (SetProperty(ref _pinnedClientId, value ?? string.Empty))
            {
                Save();
            }
        }
    }

    /// <summary>The flyout's last-used pivot.</summary>
    /// <summary>
    /// What is written for the tab. Apps is left out: releases before app roles cannot parse it,
    /// fail the whole settings read and then save defaults over the client ID and hot key.
    /// </summary>
    private static PanelTab? PersistedTab(PanelTab tab) => tab is PanelTab.All or PanelTab.Apps ? null : tab;

    public PanelTab PanelTab
    {
        get => _panelTab;
        set
        {
            if (SetProperty(ref _panelTab, value))
            {
                Save();
            }
        }
    }

    /// <summary>The tenant the panel is scoped to; null means all tenants.</summary>
    public TenantKey? PanelTenant
    {
        get => _panelTenant;
        set
        {
            if (SetProperty(ref _panelTenant, value))
            {
                Save();
            }
        }
    }

    /// <summary>Whether the sidebar's Profiles section is collapsed; remembered between launches.</summary>
    public bool CollapsedProfiles
    {
        get => _collapsedProfiles;
        set
        {
            if (SetProperty(ref _collapsedProfiles, value))
            {
                Save();
            }
        }
    }

    public const double DefaultPanelWidth = 630;
    public const double DefaultPanelHeight = 650;
    public const double MinPanelHeight = 420;

    // Fitting a small monitor must not overwrite the preferred height on a larger one.
    public static double FitPanelHeight(double requested, double available) =>
        Math.Min(Math.Max(requested, MinPanelHeight), Math.Floor(available * 0.85));

    public double PanelHeight
    {
        get => _panelHeight;
        set
        {
            if (SetProperty(ref _panelHeight, Math.Max(value, MinPanelHeight))) Save();
        }
    }

    private Dictionary<string, PanelTab> _tenantTabs = new(StringComparer.Ordinal);
    private Dictionary<string, bool> _scopeExpansion = new(StringComparer.Ordinal);

    /// <summary>The kind last shown in one tenant's own view; All tenants keeps <see cref="PanelTab"/>.</summary>
    public PanelTab TenantTab(TenantKey key) => _tenantTabs.GetValueOrDefault($"{key.IdentityId}|{key.TenantId}", PanelTab.All);

    public void SetTenantTab(TenantKey key, PanelTab tab)
    {
        var id = $"{key.IdentityId}|{key.TenantId}";
        if (tab == PanelTab.All ? _tenantTabs.Remove(id) : !_tenantTabs.TryGetValue(id, out var old) || old != tab)
        {
            if (tab != PanelTab.All) _tenantTabs[id] = tab;
            Save();
        }
    }

    /// <summary>A scope heading the user opened (true) or closed (false) by hand; null while the default applies.</summary>
    public bool? ScopeExpanded(string scopeKey) => _scopeExpansion.TryGetValue(scopeKey, out var open) ? open : null;

    public void SetScopeExpanded(string scopeKey, bool expanded)
    {
        _scopeExpansion[scopeKey] = expanded;
        Save();
    }

    private static string CategoryKey(TenantKey key, PanelTab tab) => $"{key.IdentityId}|{key.TenantId}|{tab}";

    public bool IsCategoryCollapsed(TenantKey key, PanelTab tab) => _collapsedCategories.Contains(CategoryKey(key, tab));

    public void ToggleCategory(TenantKey key, PanelTab tab)
    {
        var id = CategoryKey(key, tab);
        if (!_collapsedCategories.Remove(id)) _collapsedCategories.Add(id);
        Save();
    }

    /// <summary>The Rarely used row is collapsed unless the user opened it, so what is stored is what is expanded.</summary>
    public bool IsRarelyUsedExpanded(TenantKey key, PanelTab tab) => _expandedRarelyUsed.Contains(CategoryKey(key, tab));

    public void ToggleRarelyUsed(TenantKey key, PanelTab tab)
    {
        var id = CategoryKey(key, tab);
        if (!_expandedRarelyUsed.Remove(id)) _expandedRarelyUsed.Add(id);
        Save();
    }

    public const double MinPanelWidth = 516;
    public const double MaxPanelWidth = 900;

    /// <summary>
    /// The flyout's width as the user last dragged it. Clamped on the way in and out, so a stale or
    /// hand-edited value cannot break the layout.
    /// </summary>
    public double PanelWidth
    {
        get => _panelWidth;
        set
        {
            if (SetProperty(ref _panelWidth, Math.Clamp(value, MinPanelWidth, MaxPanelWidth)))
            {
                Save();
            }
        }
    }

    /// <summary>Whether the sidebar's Tenants section is collapsed; remembered between launches.</summary>
    public bool CollapsedTenants
    {
        get => _collapsedTenants;
        set
        {
            if (SetProperty(ref _collapsedTenants, value))
            {
                Save();
            }
        }
    }

    /// <summary>Whether the flyout's "Active now" group is collapsed; remembered between launches.</summary>
    public bool CollapsedActive
    {
        get => _collapsedActive;
        set
        {
            if (SetProperty(ref _collapsedActive, value))
            {
                Save();
            }
        }
    }

    /// <summary>
    /// Requests already notified about, by their full key, so a relaunch does not notify again.
    /// Pruned after each full refresh to what is still pending or could not be read.
    /// </summary>
    public IReadOnlySet<ApprovalKey> SeenApprovals
    {
        get => _seenApprovals;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!_seenApprovals.SetEquals(value))
            {
                _seenApprovals = [.. value];
                OnPropertyChanged();
                Save();
            }
        }
    }

    /// <summary>
    /// Bare request ids older versions stored. Read only, so those requests are not announced
    /// again; emptied once every list has been read under the new keys.
    /// </summary>
    public IReadOnlySet<string> SeenApprovalIds
    {
        get => _seenApprovalIds;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!_seenApprovalIds.SetEquals(value))
            {
                _seenApprovalIds = new HashSet<string>(value, StringComparer.Ordinal);
                OnPropertyChanged();
                Save();
            }
        }
    }

    /// <summary>The global shortcut. Null means no shortcut is registered.</summary>
    public HotKeyBinding? HotKey
    {
        get => _hotKey;
        set
        {
            if (SetProperty(ref _hotKey, value))
            {
                Save();
            }
        }
    }

    /// <summary>The profile the global shortcut runs. Without it the shortcut stays unregistered.</summary>
    public Guid? HotKeyProfileId
    {
        get => _hotKeyProfileId;
        set
        {
            if (SetProperty(ref _hotKeyProfileId, value))
            {
                Save();
            }
        }
    }

    /// <summary>When the automatic update check last ran, so it can be throttled to once a day.</summary>
    public DateTimeOffset? LastUpdateCheck
    {
        get => _lastUpdateCheck;
        set
        {
            if (SetProperty(ref _lastUpdateCheck, value))
            {
                Save();
            }
        }
    }

    /// <summary>The release version the user dismissed in the flyout; that version is never offered again.</summary>
    public string? DismissedUpdateVersion
    {
        get => _dismissedUpdateVersion;
        set
        {
            if (SetProperty(ref _dismissedUpdateVersion, value))
            {
                Save();
            }
        }
    }

    /// <summary>
    /// Ids of the accounts for which the stale-token hint after an Azure or group activation was
    /// dismissed. Same key as the CLI's settings, so a shared data directory shares the choice.
    /// </summary>
    public IReadOnlySet<string> DismissedTokenHintAccounts
    {
        get => _dismissedTokenHintAccounts;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!_dismissedTokenHintAccounts.SetEquals(value))
            {
                _dismissedTokenHintAccounts = new HashSet<string>(value, StringComparer.Ordinal);
                OnPropertyChanged();
                Save();
            }
        }
    }

    /// <summary>
    /// When the organization's published profile document was last fetched successfully, so the
    /// once-a-day throttle survives a relaunch. Null until the first successful fetch.
    /// </summary>
    public DateTimeOffset? ManagedProfilesFetchedAt
    {
        get => _managedProfilesFetchedAt;
        set
        {
            if (SetProperty(ref _managedProfilesFetchedAt, value))
            {
                Save();
            }
        }
    }

    /// <summary>
    /// Toasts say only that something happened, with no role, tenant, account or package names and
    /// no quick actions. On for a fresh installation; an upgrade keeps detailed toasts until changed.
    /// </summary>
    public bool HideNotificationDetails
    {
        get => _hideNotificationDetails;
        set
        {
            if (SetProperty(ref _hideNotificationDetails, value))
            {
                Save();
            }
        }
    }

    /// <summary>The theme, on this PC only: not exported, kept by Clear cache and import, removed by Reset.</summary>
    public AppTheme Theme
    {
        get => _theme;
        set
        {
            if (SetProperty(ref _theme, value))
            {
                Save();
            }
        }
    }

    /// <summary>Neumorphism's Appearance, kept while another theme is in use.</summary>
    public ThemeAppearance NeumorphismAppearance
    {
        get => _neumorphismAppearance;
        set
        {
            if (SetProperty(ref _neumorphismAppearance, value))
            {
                Save();
            }
        }
    }

    /// <summary>Light or Dark when the theme fixes one, System when the window should follow Windows.</summary>
    public ThemeAppearance EffectiveAppearance => _theme switch
    {
        AppTheme.Light => ThemeAppearance.Light,
        AppTheme.Dark => ThemeAppearance.Dark,
        AppTheme.Neumorphism => _neumorphismAppearance,
        _ => ThemeAppearance.System,
    };

    /// <summary>The stored literal to a theme; anything unknown is System.</summary>
    public static AppTheme ParseTheme(string? value) => value switch
    {
        "light" => AppTheme.Light,
        "dark" => AppTheme.Dark,
        "neumorphism" => AppTheme.Neumorphism,
        _ => AppTheme.System,
    };

    public static ThemeAppearance ParseAppearance(string? value) => value switch
    {
        "light" => ThemeAppearance.Light,
        "dark" => ThemeAppearance.Dark,
        _ => ThemeAppearance.System,
    };

    private static string? Literal(AppTheme theme) => theme == AppTheme.System ? null : JsonNamingPolicy.CamelCase.ConvertName(theme.ToString());

    private static string? Literal(ThemeAppearance appearance) => appearance == ThemeAppearance.System ? null : JsonNamingPolicy.CamelCase.ConvertName(appearance.ToString());

    public bool IsConfigured => IsValidClientId(ClientId);

    /// <summary>
    /// True when the client id in effect (managed or stored) is the shared Elevate app registration,
    /// ignoring case and surrounding whitespace.
    /// </summary>
    public bool UsesSharedClientId => SharedApp.IsSharedClientId(ClientId);

    /// <summary>The redirect URI the Windows broker (WAM) expects the registration to list for a client id.</summary>
    public static string BrokerRedirectUri(string clientId) =>
        $"ms-appx-web://microsoft.aad.brokerplugin/{(clientId ?? string.Empty).Trim()}";

    /// <summary>
    /// What a client-id field keeps from pasted text: the one GUID in it when the text is not a GUID
    /// by itself, as when a row of the Entra overview ("Application (client) ID : …") is copied.
    /// </summary>
    public static string PastedClientId(string text)
    {
        if (IsValidClientId(text))
        {
            return text;
        }

        var guids = System.Text.RegularExpressions.Regex.Matches(text, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        return guids.Count == 1 ? guids[0].Value : text;
    }

    public static bool IsValidClientId(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        return Guid.TryParseExact(trimmed, "D", out var guid) && guid != Guid.Empty;
    }

    private void Load()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllBytes(_path), FileOptions);
            if (model is null)
            {
                return;
            }

            _clientId = model.ClientId ?? string.Empty;
            _customClientId = model.CustomClientId ?? string.Empty;
            _pinnedClientId = model.PinnedClientId ?? string.Empty;
            // The previous release wrote "roles" on every save and had no collapsedProfiles, so that pair is "never chose".
            _panelTab = model.PanelTab is null || (model.PanelTab == PanelTab.Roles && model.CollapsedProfiles is null) ? PanelTab.All : model.PanelTab.Value;
            _collapsedActive = model.CollapsedActive ?? false;
            // collapsedApprovals and lastApprovalJustification of older versions are left unread: a
            // stored reason must never fill in the next decision.
            _seenApprovalIds = new HashSet<string>(model.SeenApprovalIds ?? [], StringComparer.Ordinal);
            _seenApprovals = [.. model.SeenApprovals ?? []];
            _hotKey = model.HotKey;
            _hotKeyProfileId = model.HotKeyProfileId;
            _lastUpdateCheck = model.LastUpdateCheck;
            _dismissedUpdateVersion = model.DismissedUpdateVersion;
            _dismissedTokenHintAccounts = new HashSet<string>(model.DismissedTokenHintAccounts ?? [], StringComparer.Ordinal);
            _managedProfilesFetchedAt = model.ManagedProfilesFetchedAt;
            _panelTenant = model.PanelTenant;
            _collapsedProfiles = model.CollapsedProfiles ?? false;
            _collapsedTenants = model.CollapsedTenants ?? false;
            _panelWidth = Math.Clamp(model.PanelWidth ?? DefaultPanelWidth, MinPanelWidth, MaxPanelWidth);
            _panelHeight = Math.Max(model.PanelHeight ?? DefaultPanelHeight, MinPanelHeight);
            _collapsedCategories = new HashSet<string>(model.CollapsedCategories ?? [], StringComparer.Ordinal);
            _expandedRarelyUsed = new HashSet<string>(model.ExpandedRarelyUsed ?? [], StringComparer.Ordinal);
            _tenantTabs = new Dictionary<string, PanelTab>(model.TenantTabs ?? [], StringComparer.Ordinal);
            _scopeExpansion = new Dictionary<string, bool>(model.ScopeExpansion ?? [], StringComparer.Ordinal);
            // A file from before the setting is an upgrade: it keeps detailed alerts until the user changes it.
            _hideNotificationDetails = model.HideNotificationDetails ?? false;
            _theme = ParseTheme(model.Theme);
            _neumorphismAppearance = ParseAppearance(model.NeumorphismAppearance);
        }
        catch (JsonException)
        {
            // A corrupt settings file is not worth blocking the app for: start from defaults and
            // the next save overwrites it.
        }
    }

    private bool _suspended;

    /// <summary>
    /// Stops every later write of <c>settings.json</c>, for good: Reset Elevate deletes the file,
    /// and a late setter (panel geometry, a seen approval) must not bring it back. In memory the
    /// values still change. Called on the UI thread, like every setter.
    /// </summary>
    public void SuspendWrites() => _suspended = true;

    private void Save()
    {
        if (_suspended)
        {
            return;
        }

        var model = new FileModel(
            _clientId, _customClientId, _pinnedClientId, PersistedTab(_panelTab), _collapsedActive,
            _seenApprovalIds.Count == 0 ? null : [.. _seenApprovalIds.Order(StringComparer.Ordinal)],
            _seenApprovals.Count == 0 ? null : [.. _seenApprovals.OrderBy(k => k.TenantKey.IdentityId, StringComparer.Ordinal).ThenBy(k => k.TenantKey.TenantId, StringComparer.Ordinal).ThenBy(k => k.Kind).ThenBy(k => k.RequestId, StringComparer.Ordinal)],
            _hotKey, _hotKeyProfileId, _lastUpdateCheck, _dismissedUpdateVersion,
            _dismissedTokenHintAccounts.Count == 0 ? null : [.. _dismissedTokenHintAccounts.Order(StringComparer.Ordinal)],
            _managedProfilesFetchedAt, _panelTenant, _collapsedProfiles, _collapsedTenants,
            _panelWidth == DefaultPanelWidth ? null : _panelWidth,
            _panelHeight == DefaultPanelHeight ? null : _panelHeight,
            _collapsedCategories.Count == 0 ? null : [.. _collapsedCategories.Order(StringComparer.Ordinal)],
            _expandedRarelyUsed.Count == 0 ? null : [.. _expandedRarelyUsed.Order(StringComparer.Ordinal)],
            _tenantTabs.Count == 0 ? null : _tenantTabs,
            _scopeExpansion.Count == 0 ? null : _scopeExpansion,
            _hideNotificationDetails,
            Literal(_theme), Literal(_neumorphismAppearance));
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(model, FileOptions));
        File.Move(temp, _path, overwrite: true);
    }
}
