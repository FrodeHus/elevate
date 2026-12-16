import Foundation

/// A screen of the Add account dialog.
public enum AddAccountScreen: Hashable, Sendable {
    /// The registration configured in Settings, one click from sign-in.
    case defaultSignIn
    /// No default yet: the organization's app (in Settings), the shared app, or the other options.
    case setup
    /// Makes the shared Elevate app the Settings registration, after its full disclosure.
    /// Offered only while no default is usable and the user may change the registration.
    case sharedApp
    /// The list of permitted alternatives.
    case options
    case azureCLI, azurePowerShell
    /// A registration the account keeps for itself ("Custom Elevate registration").
    case pinned
    /// Any other public-client registration, through the browser ("Other application").
    case custom
    /// Nothing can be offered: the organization notice, or a pointer to Settings.
    case blocked

    public var title: String {
        switch self {
        case .defaultSignIn: "Sign in to Elevate"
        case .setup: "Add account"
        case .sharedApp: "Use the shared Elevate app"
        case .options: "Other sign-in options"
        case .azureCLI: "Azure CLI"
        case .azurePowerShell: "Azure PowerShell"
        case .pinned: "Custom Elevate registration"
        case .custom: "Other application"
        case .blocked: "Sign-in unavailable"
        }
    }

    /// The line under the title, and under the row on the options list.
    public var subtitle: String {
        switch self {
        case .defaultSignIn: "Use your Microsoft work or school account."
        case .setup: "Choose how to connect your Microsoft account."
        case .sharedApp: "Requires tenant admin consent. No service guarantee."
        case .options: "Choose how Elevate connects to your account."
        case .azureCLI: "Uses Microsoft's preauthorized CLI permissions."
        case .azurePowerShell: "Uses the Azure PowerShell app's permissions."
        case .pinned: "Use a dedicated registration for this account."
        case .custom: "Available features depend on the app's permissions."
        case .blocked: ""
        }
    }
}

/// Which Add account screens the current policy and configuration permit, and how the dialog
/// moves between them. Pure, so both the eligibility rules and the navigation are testable
/// without a window; the app rebuilds it from live state on every read.
public struct AddAccountRoutes: Equatable, Sendable {
    /// The Settings registration is permitted, configured and has a transport in this build.
    public let defaultUsable: Bool
    /// Permitted sign-in routes other than the default, in the order the options list shows them.
    public let alternatives: [AddAccountScreen]
    /// The Settings registration is permitted but unconfigured, and the user may configure it.
    public let settingsCanHelp: Bool
    /// The shared app is offered as a setup choice: only until a default registration is usable.
    public let offersSharedApp: Bool

    public init(defaultUsable: Bool, canPin: Bool, azureCLI: Bool, azurePowerShell: Bool, custom: Bool,
                settingsCanHelp: Bool, sharedApp: Bool = false) {
        self.defaultUsable = defaultUsable
        self.settingsCanHelp = settingsCanHelp && !defaultUsable
        offersSharedApp = sharedApp && self.settingsCanHelp
        var routes: [AddAccountScreen] = []
        if azureCLI { routes.append(.azureCLI) }
        if azurePowerShell { routes.append(.azurePowerShell) }
        if canPin { routes.append(.pinned) }
        if custom { routes.append(.custom) }
        alternatives = routes
    }

    /// The screen `method` signs in from, or nil when it is not permitted right now. A method
    /// that still needs input (a client id) has a screen; a forbidden one does not.
    public func screen(for method: SignInMethod) -> AddAccountScreen? {
        let screen: AddAccountScreen = switch method {
        case .ownApp: .defaultSignIn
        case .pinnedApp: .pinned
        case .azureCLI: .azureCLI
        case .azurePowerShell: .azurePowerShell
        case .custom: .custom
        }
        return screen == .defaultSignIn ? (defaultUsable ? screen : nil) : (alternatives.contains(screen) ? screen : nil)
    }

    /// Where the dialog opens: a valid preselection, else the usable default, else the setup
    /// chooser, else the only alternative, else the list — and the notice when nothing is permitted.
    public func initial(preselected: SignInMethod? = nil) -> AddAccountScreen {
        if let preselected, let screen = screen(for: preselected) { return screen }
        if defaultUsable { return .defaultSignIn }
        if hasSetup { return .setup }
        switch alternatives.count {
        case 0: return .blocked
        case 1: return alternatives[0]
        default: return .options
        }
    }

    /// "Other sign-in options" is offered only when there is something behind it.
    public var showsOptionsLink: Bool { defaultUsable && !alternatives.isEmpty }

    /// The setup chooser opens the dialog while Settings can still help and it has more than that to offer.
    private var hasSetup: Bool { settingsCanHelp && (offersSharedApp || !alternatives.isEmpty) }

    /// Where Back leads from `screen`, or nil when the screen is the first one and has no Back.
    public func back(from screen: AddAccountScreen) -> AddAccountScreen? {
        switch screen {
        case .defaultSignIn, .setup, .blocked: nil
        case .options: defaultUsable ? .defaultSignIn : hasSetup ? .setup : nil
        case .sharedApp: hasSetup ? .setup : nil
        default: defaultUsable || hasSetup || alternatives.count > 1 ? .options : nil
        }
    }
}
