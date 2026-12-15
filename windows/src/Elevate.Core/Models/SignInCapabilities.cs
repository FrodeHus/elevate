using Elevate.Core.Auth;

namespace Elevate.Core.Models;

/// <summary>
/// Whether a sign-in can do something in a tenant. <see cref="Unknown"/> is its own answer: no
/// evidence is never recorded as a refusal.
/// </summary>
public enum Capability
{
    Available,
    Unavailable,
    Unknown,
}

/// <summary>
/// What an account's sign-in can do with Microsoft Graph in one tenant, judged only from the scopes
/// the token service reported alongside the token. The access token itself is never read. A
/// capability says the app holds a permission; the service still decides each request.
/// Port of the Swift <c>SignInCapabilities</c>.
/// </summary>
public sealed record SignInCapabilities
{
    public static SignInCapabilities Unknown { get; } = new((IEnumerable<string>?)null);

    /// <summary>Scopes any one of which lets the caller list its eligible Entra directory roles.</summary>
    public static IReadOnlyList<string> EntraReadScopes { get; } =
    [
        "RoleEligibilitySchedule.Read.Directory", "RoleEligibilitySchedule.ReadWrite.Directory",
        "RoleManagement.Read.Directory", "RoleManagement.Read.All", "RoleManagement.ReadWrite.Directory",
    ];

    /// <summary>Scopes any one of which lets the caller self-activate Entra directory roles.</summary>
    public static IReadOnlyList<string> EntraActivationScopes { get; } =
        ["RoleAssignmentSchedule.ReadWrite.Directory", "RoleManagement.ReadWrite.Directory", "PrivilegedAccess.ReadWrite.AzureAD"];

    /// <summary>Scopes any one of which lets the caller list its eligible PIM for Groups memberships.</summary>
    public static IReadOnlyList<string> GroupScopes { get; } =
    [
        "PrivilegedEligibilitySchedule.Read.AzureADGroup", "PrivilegedEligibilitySchedule.ReadWrite.AzureADGroup",
        "PrivilegedAccess.Read.AzureADGroup", "PrivilegedAccess.ReadWrite.AzureADGroup",
    ];

    public static IReadOnlyList<string> AccessPackageScopes { get; } = [Scopes.EntitlementClaim];

    /// <param name="granted">Scope names as the token service reported them, or null when it reported none.</param>
    public SignInCapabilities(IEnumerable<string>? granted)
    {
        // An empty report is no evidence either: every issued token carries at least one scope.
        var names = granted is null ? null : Normalized(granted);
        if (names is { Count: 0 })
        {
            names = null;
        }

        Capability Judge(IReadOnlyList<string> wanted) =>
            names is null ? Capability.Unknown
            : names.Overlaps(Normalized(wanted)) ? Capability.Available
            : Capability.Unavailable;

        EntraRead = Judge(EntraReadScopes);
        EntraActivation = Judge(EntraActivationScopes);
        Groups = Judge(GroupScopes);
        AccessPackages = Judge(AccessPackageScopes);
    }

    public Capability EntraRead { get; }

    public Capability EntraActivation { get; }

    public Capability Groups { get; }

    public Capability AccessPackages { get; }

    /// <summary>
    /// The service reports a scope bare ("User.Read") or resource-qualified
    /// ("https://graph.microsoft.com/User.Read"), in either case: compare bare and lowercased.
    /// </summary>
    private static HashSet<string> Normalized(IEnumerable<string> scopes) =>
        [.. scopes.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s[(s.LastIndexOf('/') + 1)..].ToLowerInvariant())];
}
