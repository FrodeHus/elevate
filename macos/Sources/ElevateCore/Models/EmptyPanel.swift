import Foundation

/// What the panel body shows in place of roles: before the saved accounts are read, when sign-in
/// cannot start, and when there is no account yet. Pure, so the precedence is testable; both
/// the body and the sidebar read it.
public enum EmptyPanel: Equatable, Sendable {
    /// Saved accounts are still being read: nothing, so a returning user never sees a welcome flash.
    case loading
    /// Sign-in could not be set up; shown ahead of any prompt to sign in.
    case startupError(String)
    /// No account yet, and Add account has at least one permitted route.
    case welcome
    /// No account and no permitted route, but setting a registration in Settings would help.
    case needsSettings
    /// No account and nothing the user may do here: the organization's notice.
    case unavailable

    /// The body to show, or nil when there are accounts and their roles are shown.
    public static func make(loaded: Bool, startupError: String?, hasAccounts: Bool,
                            routes: AddAccountRoutes) -> EmptyPanel? {
        guard loaded else { return .loading }
        if let startupError { return .startupError(startupError) }
        if hasAccounts { return nil }
        if routes.initial() != .blocked { return .welcome }
        return routes.settingsCanHelp ? .needsSettings : .unavailable
    }
}
