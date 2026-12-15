namespace Elevate.Core.Models;

/// <summary>A screen of the Add account dialog. Port of the Swift <c>AddAccountScreen</c>.</summary>
public enum AddAccountScreen
{
    /// <summary>The registration configured in Settings, one click from sign-in.</summary>
    DefaultSignIn,

    /// <summary>
    /// Makes the shared Elevate app the Settings registration, after its full disclosure. Offered
    /// only while no default is usable and the user may change the registration.
    /// </summary>
    SharedApp,

    /// <summary>The list of permitted alternatives.</summary>
    Options,
    AzureCLI,
    AzurePowerShell,

    /// <summary>A registration the account keeps for itself ("Custom Elevate registration").</summary>
    Pinned,

    /// <summary>Any other public-client registration, through the browser ("Other application").</summary>
    Custom,

    /// <summary>Nothing can be offered: the organization notice, or a pointer to Settings.</summary>
    Blocked,
}

/// <summary>
/// Which Add account screens the current policy and configuration permit, and how the dialog
/// moves between them. Pure, so the eligibility rules and the navigation are testable without a
/// window; the app rebuilds it from live state on every read. Port of the Swift <c>AddAccountRoutes</c>.
/// </summary>
public sealed record AddAccountRoutes
{
    public AddAccountRoutes(bool defaultUsable, bool canPin, bool azureCli, bool azurePowerShell, bool custom, bool settingsCanHelp, bool sharedApp = false)
    {
        DefaultUsable = defaultUsable;
        SettingsCanHelp = settingsCanHelp && !defaultUsable;
        var routes = new List<AddAccountScreen>();

        // A setup choice, not a sign-in: it only exists until a default registration is usable.
        if (sharedApp && SettingsCanHelp)
        {
            routes.Add(AddAccountScreen.SharedApp);
        }

        if (azureCli)
        {
            routes.Add(AddAccountScreen.AzureCLI);
        }

        if (azurePowerShell)
        {
            routes.Add(AddAccountScreen.AzurePowerShell);
        }

        if (canPin)
        {
            routes.Add(AddAccountScreen.Pinned);
        }

        if (custom)
        {
            routes.Add(AddAccountScreen.Custom);
        }

        Alternatives = routes;
    }

    /// <summary>The Settings registration is permitted, configured and has a transport.</summary>
    public bool DefaultUsable { get; }

    /// <summary>Permitted routes other than the default, in the order the options list shows them.</summary>
    public IReadOnlyList<AddAccountScreen> Alternatives { get; }

    /// <summary>The Settings registration is permitted but unconfigured, and the user may configure it.</summary>
    public bool SettingsCanHelp { get; }

    /// <summary>"Other sign-in options" is offered only when there is something behind it.</summary>
    public bool ShowsOptionsLink => DefaultUsable && Alternatives.Count > 0;

    public static string Title(AddAccountScreen screen) => screen switch
    {
        AddAccountScreen.DefaultSignIn => "Sign in to Elevate",
        AddAccountScreen.SharedApp => "Use the shared Elevate app",
        AddAccountScreen.Options => "Other sign-in options",
        AddAccountScreen.AzureCLI => "Azure CLI",
        AddAccountScreen.AzurePowerShell => "Azure PowerShell",
        AddAccountScreen.Pinned => "Custom Elevate registration",
        AddAccountScreen.Custom => "Other application",
        _ => "Sign-in unavailable",
    };

    /// <summary>The line under the title, and under the row on the options list.</summary>
    public static string Subtitle(AddAccountScreen screen) => screen switch
    {
        AddAccountScreen.DefaultSignIn => "Use your Microsoft work or school account.",
        AddAccountScreen.SharedApp => "Requires tenant admin consent. No service guarantee.",
        AddAccountScreen.Options => "Choose how Elevate connects to your account.",
        AddAccountScreen.AzureCLI => "Uses Microsoft's preauthorized CLI permissions.",
        AddAccountScreen.AzurePowerShell => "Uses the Azure PowerShell app's permissions.",
        AddAccountScreen.Pinned => "Use a dedicated registration for this account.",
        AddAccountScreen.Custom => "Available features depend on the app's permissions.",
        _ => string.Empty,
    };

    /// <summary>
    /// The screen <paramref name="method"/> signs in from, or null when it is not permitted right
    /// now. A method that still needs input (a client id) has a screen; a forbidden one does not.
    /// </summary>
    public AddAccountScreen? ScreenFor(SignInMethod method)
    {
        var screen = method.Kind switch
        {
            SignInMethodKind.OwnApp => method.IsPinned ? AddAccountScreen.Pinned : AddAccountScreen.DefaultSignIn,
            SignInMethodKind.AzureCLI => AddAccountScreen.AzureCLI,
            SignInMethodKind.AzurePowerShell => AddAccountScreen.AzurePowerShell,
            _ => AddAccountScreen.Custom,
        };
        var permitted = screen == AddAccountScreen.DefaultSignIn ? DefaultUsable : Alternatives.Contains(screen);
        return permitted ? screen : null;
    }

    /// <summary>
    /// Where the dialog opens: a valid preselection, else the usable default, else the only
    /// alternative, else the list — and the notice when nothing is permitted.
    /// </summary>
    public AddAccountScreen Initial(SignInMethod? preselected = null)
    {
        if (preselected is { } method && ScreenFor(method) is { } screen)
        {
            return screen;
        }

        if (DefaultUsable)
        {
            return AddAccountScreen.DefaultSignIn;
        }

        return Alternatives.Count switch
        {
            0 => AddAccountScreen.Blocked,
            1 => Alternatives[0],
            _ => AddAccountScreen.Options,
        };
    }

    /// <summary>Where Back leads from <paramref name="screen"/>, or null when it is the first screen.</summary>
    public AddAccountScreen? Back(AddAccountScreen screen) => screen switch
    {
        AddAccountScreen.DefaultSignIn or AddAccountScreen.Blocked => null,
        AddAccountScreen.Options => DefaultUsable ? AddAccountScreen.DefaultSignIn : null,
        _ => DefaultUsable || Alternatives.Count > 1 ? AddAccountScreen.Options : null,
    };
}
