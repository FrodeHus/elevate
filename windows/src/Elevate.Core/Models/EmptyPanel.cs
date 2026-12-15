namespace Elevate.Core.Models;

/// <summary>What the panel body shows in place of roles. Port of the Swift <c>EmptyPanel</c>.</summary>
public enum EmptyPanelKind
{
    /// <summary>Saved accounts are still being read: nothing, so a returning user never sees a welcome flash.</summary>
    Loading,

    /// <summary>Sign-in could not be set up; shown ahead of any prompt to sign in.</summary>
    StartupError,

    /// <summary>No account yet, and Add account has at least one permitted route.</summary>
    Welcome,

    /// <summary>No account and no permitted route, but setting a registration in Settings would help.</summary>
    NeedsSettings,

    /// <summary>No account and nothing the user may do here: the organization's notice.</summary>
    Unavailable,
}

/// <summary>Pure, so the precedence is testable; both the body and the sidebar read it.</summary>
public static class EmptyPanel
{
    /// <summary>The body to show, or null when there are accounts and their roles are shown.</summary>
    public static EmptyPanelKind? Make(bool loaded, string? startupError, bool hasAccounts, AddAccountRoutes routes)
    {
        if (!loaded)
        {
            return EmptyPanelKind.Loading;
        }

        if (startupError is not null)
        {
            return EmptyPanelKind.StartupError;
        }

        if (hasAccounts)
        {
            return null;
        }

        if (routes.Initial() != AddAccountScreen.Blocked)
        {
            return EmptyPanelKind.Welcome;
        }

        return routes.SettingsCanHelp ? EmptyPanelKind.NeedsSettings : EmptyPanelKind.Unavailable;
    }
}
