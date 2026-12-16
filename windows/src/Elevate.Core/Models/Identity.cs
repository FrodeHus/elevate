using System.Text.Json.Serialization;

namespace Elevate.Core.Models;

/// <summary>
/// A signed-in Entra user. <see cref="Id"/> is MSAL's home account identifier. <see cref="State"/>
/// is set on an account imported from a configuration file until the user signs in here as that
/// same home account and home tenant; null, and absent from <c>state.json</c>, otherwise. Same
/// field and values as the macOS app, and older readers (the CLI's included) ignore it.
/// </summary>
public sealed record Identity(
    string Id,
    string Upn,
    string DisplayName,
    string HomeTenantId,
    SignInMethod SignInMethod = default,
    AccountState? State = null)
{
    /// <summary>An imported account never used silently: no refresh, token lookup, activation, profile run or shortcut.</summary>
    [JsonIgnore]
    public bool Disconnected => State is not null;
}

/// <summary>An imported account's step to connect. Stored as "disconnected" or "setupRequired".</summary>
public enum AccountState
{
    /// <summary>Its sign-in method is known: Sign in.</summary>
    Disconnected,
    /// <summary>Its registration was left for later: Set up chooses one, then signs in.</summary>
    SetupRequired,
}

/// <summary>Identifies one identity acting in one tenant.</summary>
public readonly record struct TenantKey(string IdentityId, string TenantId);

public enum TenantSource { Home, Discovered, Manual }

public enum DiscoveryMode { Automatic, ManualRoles }

/// <summary>
/// Whether the signed-in account may activate Entra directory roles in a tenant, as proven by the
/// scopes Microsoft actually put in its Graph token (or by a refused activation).
/// <see cref="Reason"/> is null when activation is supported.
/// </summary>
public sealed record EntraActivationSupport(string? Reason)
{
    public static readonly EntraActivationSupport Supported = new((string?)null);

    public static EntraActivationSupport Unsupported(string reason) => new(reason);

    [JsonIgnore]
    public bool IsSupported => Reason is null;
}

/// <summary>One tenant an identity can act in. The same identity may have many.</summary>
public sealed record TenantContext(
    string IdentityId,
    string TenantId,
    string DisplayName,
    TenantSource Source,
    DiscoveryMode DiscoveryMode = DiscoveryMode.Automatic,
    // Object id of the identity inside this tenant (guests differ per tenant).
    string? PrincipalObjectId = null,
    string? LastDiscoveryError = null,
    // Set when Azure resource reads are pointless in this tenant; the provider is skipped while set.
    string? AzureUnavailableReason = null,
    // What the Graph token in this tenant allows for Entra roles; null until a refresh has looked at one.
    EntraActivationSupport? EntraActivation = null,
    // Set when group PIM reads are not permitted in this tenant (missing admin consent).
    string? GroupsUnavailableReason = null,
    // Whether the Graph token in this tenant carries the entitlement management scope, so access
    // packages can be read. Null until a refresh has looked at a token.
    bool? AccessPackagesAvailable = null,
    // The square logo from the tenant's company branding, shown in place of its monogram. Null when
    // the tenant has none (Microsoft's default) or it has not been read yet. Named as on macOS.
    [property: JsonPropertyName("logoURL")] Uri? LogoUrl = null,
    // The same logo drawn for a dark background, used in dark mode.
    [property: JsonPropertyName("darkLogoURL")] Uri? DarkLogoUrl = null)
{
    [JsonIgnore]
    public TenantKey Key => new(IdentityId, TenantId);
}
