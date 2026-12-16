using Elevate.App.Services;
using Elevate.Core.Discovery;
using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>The pages of Settings, in sidebar order.</summary>
public enum SettingsSection
{
    General,
    Accounts,
    Registration,
    Shortcut,
    Organization,
    About,
}

/// <summary>A page of Settings → Accounts for one account. Port of the macOS <c>AccountPage</c>.</summary>
public abstract record AccountPage(string IdentityId)
{
    public sealed record Discover(string IdentityId) : AccountPage(IdentityId);

    public sealed record AddTenant(string IdentityId) : AccountPage(IdentityId);

    /// <summary>Which app registration the account signs in with.</summary>
    public sealed record Registration(string IdentityId) : AccountPage(IdentityId);

    public string Title => this switch
    {
        Discover => "Discover tenants",
        Registration => "App registration",
        _ => "Add tenant",
    };
}

/// <summary>Settings: its pages, the accounts list, the reviewed default-registration change and scoped tenant tracking. Port of <c>AppModel+Settings.swift</c>.</summary>
public sealed partial class AppModel
{
    public const string OfflineDiscoveryMessage = "You are offline. Connect to the internet and try again.";

    private SettingsSection _settingsSection;
    private AccountPage? _accountPage;
    private bool _accountPageReturnsToCaller;
    private bool _reviewingSharedApp;

    public static string Title(SettingsSection section) => section switch
    {
        SettingsSection.Registration => "App registration",
        SettingsSection.About => "About & support",
        _ => section.ToString(),
    };

    /// <summary>Organization is listed only while a policy is in effect.</summary>
    public IReadOnlyList<SettingsSection> SettingsSections =>
        [.. Enum.GetValues<SettingsSection>().Where(s => s != SettingsSection.Organization || !Managed.IsEmpty)];

    /// <summary>The page on screen: Organization falls back to General once the policy is gone.</summary>
    public SettingsSection SettingsSection => SettingsSections.Contains(_settingsSection) ? _settingsSection : SettingsSection.General;

    /// <summary>The page of Settings → Accounts on top of the account list; null once its account is gone.</summary>
    public AccountPage? AccountPage
    {
        get => _accountPage is { } page && Identity(page.IdentityId) is not null ? page : null;
        set
        {
            _accountPage = value;
            Touch();
        }
    }

    /// <summary>The account whose tenants are being discovered; null when another page is shown.</summary>
    public string? SettingsDiscover => AccountPage is AccountPage.Discover d ? d.IdentityId : null;

    /// <summary>Settings → App registration shows the shared app's disclosure in place of its form.</summary>
    public bool ReviewingSharedApp
    {
        get => _reviewingSharedApp;
        set
        {
            _reviewingSharedApp = value;
            Touch();
        }
    }

    /// <summary>The heading over Settings: its page, or the subpage on top of it.</summary>
    public string SettingsTitle =>
        AccountPage?.Title ?? (AddAccountDraft is not null && SettingsSection == SettingsSection.Accounts ? "Add account" : null) ?? (_reviewingSharedApp ? SharedAppTitle : Title(SettingsSection));

    public const string SharedAppTitle = "Use the shared Elevate app?";

    public void OpenSettings(SettingsSection section)
    {
        CancelResetReview();
        EndTransfer();
        ExportSaved = false;
        _settingsSection = section;
        _accountPage = null;
        _accountPageReturnsToCaller = false;
        _reviewingSharedApp = false;
        ClearAccountDrafts();
        _showingSettings = true;
        Touch();
    }

    public void CloseSettings()
    {
        if (!_showingSettings && _accountPage is null && !_reviewingSharedApp)
        {
            return;
        }

        _showingSettings = false;
        _accountPage = null;
        _accountPageReturnsToCaller = false;
        _reviewingSharedApp = false;
        ClearAccountDrafts();
        CancelResetReview();
        EndTransfer();
        Touch();
    }

    /// <summary>A sign-in in flight keeps its draft, so its outcome has somewhere to land.</summary>
    private void ClearAccountDrafts()
    {
        if (AddAccountDraft is not { Working: true })
        {
            AddAccountDraft = null;
        }

        if (RegistrationDraft is not { Working: true })
        {
            RegistrationDraft = null;
        }
    }

    /// <summary>
    /// A page of Settings → Accounts for one account, from anywhere in the panel. Opened from outside
    /// Settings, backing out returns to that caller rather than to the account list.
    /// </summary>
    public void OpenAccountPage(AccountPage page)
    {
        var fromOutside = !_showingSettings;
        OpenSettings(SettingsSection.Accounts);
        _accountPageReturnsToCaller = fromOutside;
        AccountPage = page;
    }

    /// <summary>One Back step out of an account page.</summary>
    public void CloseAccountPage()
    {
        if (RegistrationDraft is { Working: true })
        {
            return;   // never while the account is signing in
        }

        RegistrationDraft = null;
        if (_accountPageReturnsToCaller)
        {
            CloseSettings();
        }
        else
        {
            AccountPage = null;
        }
    }

    // MARK: Accounts

    /// <summary>
    /// Every account with the tenants the query matches. An account that matches by name, sign-in
    /// name or id keeps all its tenants; otherwise only its matching tenants are listed, under it.
    /// </summary>
    public IReadOnlyList<(Identity Identity, IReadOnlyList<TenantContext> Tenants)> SettingsAccounts(string query)
    {
        var q = (query ?? string.Empty).Trim();
        bool Has(string text) => text.Contains(q, StringComparison.OrdinalIgnoreCase);
        var result = new List<(Identity, IReadOnlyList<TenantContext>)>();
        foreach (var identity in Identities)
        {
            var all = TenantsFor(identity.Id);
            if (q.Length == 0 || Has(identity.Upn) || Has(identity.DisplayName) || Has(identity.Id))
            {
                result.Add((identity, all));
                continue;
            }

            var matches = all.Where(t => Has(t.DisplayName) || Has(t.TenantId)).ToList();
            if (matches.Count > 0)
            {
                result.Add((identity, matches));
            }
        }

        return result;
    }

    /// <summary>Whether any of the account's tenants is being read right now.</summary>
    public bool IsAccountLoading(string identityId) => Busy.Any(k => k.IdentityId == identityId);

    /// <summary>
    /// What Elevate itself holds for the tenants <paramref name="match"/> picks, for a removal
    /// confirmation: "2 configured roles and 1 profile entry", or null when there is nothing but the tenant.
    /// </summary>
    public string? LocalEntries(Func<TenantKey, bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var roles = State.ManualRoles.Count(r => match(r.TenantKey));
        var entries = State.Profiles.Sum(p => p.Entries.Count(e => match(e.RoleKey.TenantKey)));
        var parts = new List<string>();
        if (roles > 0)
        {
            parts.Add($"{roles} configured role{(roles == 1 ? "" : "s")}");
        }

        if (entries > 0)
        {
            parts.Add($"{entries} profile entr{(entries == 1 ? "y" : "ies")}");
        }

        return parts.Count == 0 ? null : string.Join(" and ", parts);
    }

    // MARK: Default registration

    /// <summary>
    /// The accounts a change of the default registration signs out: those that follow it. Accounts
    /// with a registration of their own and tool sign-ins (Azure CLI, Azure PowerShell) are not here.
    /// </summary>
    public IReadOnlyList<Identity> DefaultRegistrationAccounts => [.. State.Identities.Where(i => i.SignInMethod == SignInMethod.OwnApp)];

    /// <summary>Whether an activation, deactivation, decision or sign-in is running for any account, so the default registration must not change now.</summary>
    public bool IsRequestInFlight => InFlight.Count > 0 || DecisionInFlight.Count > 0 || SignInInFlight.Count > 0;

    public const string RequestInFlightNotice = "Wait for the request in progress to finish.";

    /// <summary>
    /// Applies a reviewed change of the default registration. <paramref name="reviewed"/> is the ids
    /// of the accounts the user was shown; false, with nothing changed, when that list no longer
    /// holds, so the caller shows the new one and asks again.
    /// </summary>
    /// <exception cref="InvalidOperationException">The organization manages the client id, or a request is in flight.</exception>
    /// <exception cref="PimException">The id is not a GUID, or is already the default.</exception>
    public bool ChangeDefaultRegistration(string raw, IEnumerable<string> reviewed)
    {
        ArgumentNullException.ThrowIfNull(reviewed);
        if (Settings.IsClientIdManaged)
        {
            throw new InvalidOperationException("The client ID is managed by your organization");
        }

        var id = (raw ?? string.Empty).Trim();
        if (!AppSettings.IsValidClientId(id))
        {
            throw new PimException(PimErrorKind.Unexpected, "Enter the application (client) ID as a GUID");
        }

        if (SignInMethod.NormalizeClientId(id) == SignInMethod.NormalizeClientId(Settings.ClientId))
        {
            throw new PimException(PimErrorKind.Unexpected, "That is already the default registration");
        }

        if (!DefaultRegistrationAccounts.Select(i => i.Id).SequenceEqual(reviewed))
        {
            return false;
        }

        ApplyClientId(id);
        return true;
    }

    // MARK: Discovery

    /// <summary>
    /// Tracks the chosen tenants for one account, reading its memberships again first: a tenant the
    /// account has left, or one policy no longer permits, fails on its own while the rest are
    /// tracked. Returns why each failed tenant failed, by tenant id; empty when all went through.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> TrackDiscoveredAsync(string identityId, IReadOnlyCollection<string> tenantIds)
    {
        ArgumentNullException.ThrowIfNull(tenantIds);
        Dictionary<string, string> All(string message) => tenantIds.ToDictionary(id => id, _ => message);
        if (!IsOnline)
        {
            return All(OfflineDiscoveryMessage);
        }

        IReadOnlyList<DiscoveredTenant> current;
        try
        {
            current = await DiscoverTenantsAsync(identityId);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return All(Describe(e));
        }

        var failures = new Dictionary<string, string>();
        var allowed = new List<DiscoveredTenant>();
        foreach (var id in tenantIds.Where(id => Tenant(new TenantKey(identityId, id)) is null))
        {
            if (!IsTenantAllowed(id))
            {
                failures[id] = DisallowedTenantCaption;
            }
            else if (current.FirstOrDefault(t => t.TenantId == id) is { } found)
            {
                allowed.Add(found);
            }
            else
            {
                failures[id] = "This account is no longer a member of this tenant";
            }
        }

        await TrackTenantsAsync(identityId, allowed);
        return failures;
    }
}
