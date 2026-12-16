import Foundation
import ElevateCore

@MainActor
extension AppModel {
    /// The tenant the panel is scoped to. Only a tracked tenant whose account does not need to sign
    /// in again counts; anything else reads as nil (all tenants) without touching the stored choice.
    var scopeTenant: TenantKey? {
        get {
            guard let key = settings.panelTenant, tenant(key) != nil, !signInNeeded.contains(key.identityId) else { return nil }
            return key
        }
        // Any change of tenant, however it comes about, leaves that tenant's access packages.
        set {
            // A subscription belongs to one account and tenant: it never carries over to another.
            if newValue != settings.panelTenant { subscriptionFilter = nil }
            settings.panelTenant = newValue
            closeAccessPackages()
        }
    }

    var panelSelection: PanelSelection { showingSettings ? .settings : rolesSelection }

    /// What is selected underneath Settings, and what Back to roles returns to.
    var rolesSelection: PanelSelection {
        if let selectedProfile, profile(id: selectedProfile) != nil { return .profile(selectedProfile) }
        if let scopeTenant { return .tenant(scopeTenant) }
        return .allTenants
    }

    /// Switching tenant or going back to all tenants leaves the query and bulk selection alone;
    /// only the highlighted row goes, since it may no longer be listed.
    func select(_ selection: PanelSelection) {
        // Settings sits on top of the view it was opened from and moves nothing, so Back to roles
        // returns to the same route, filters, search and selection.
        if selection == .settings { showingSettings = true; return }
        closeSettings()
        closeAccessPackages()
        // A step that is sending keeps the page, as Escape does: its rows show how each role went.
        if !selectionStepBusy { reviewingSelection = false }
        closeRequestReview()
        deactivatingProfile = nil
        knownRolesDraft = nil
        // A name typed in the editor is stored on the way out, as Back does; a refused one stays as it was.
        commitProfileName()
        closeProfilesPages()
        showActiveOverview = false
        switch selection {
        case .settings: break
        case .allTenants:
            scopeTenant = nil
            browsing = false
            clearOpenItems()
        case .tenant(let key):
            scopeTenant = key
            clearOpenItems()
        case .profile(let id):
            selectedProfile = id
        }
    }

    /// Explicit navigation keeps the overview visible even after the last assignment expires.
    func openActiveOverview() {
        select(.allTenants)
        accessView = .active
        accessScope = nil
        accessOutcome = nil
        searchQuery = ""
        selectMode = false
        settings.collapsedActive = false
        showActiveOverview = true
    }

    private func clearOpenItems() {
        selectedProfile = nil
        highlightedRole = nil
    }

    /// Shows the tenant's access packages in the main view; from the all-tenants list this selects the tenant too.
    func openAccessPackages(_ key: TenantKey) {
        select(.tenant(key))
        accessPackagesTenant = key
        accessPackagesTab = .available
        accessPackagesQuery = ""
    }

    /// Inline confirmation cards on screen. While one is open its own Cancel is the only Escape handler.
    var confirmationIsOpen: Bool { openConfirmations > 0 }
    func confirmationOpened() { openConfirmations += 1 }
    func confirmationClosed() { openConfirmations = max(openConfirmations - 1, 0) }

    func beginPackageRequest(_ package: AccessPackage) { requestingPackage = package }
    func endPackageRequest() { requestingPackage = nil }
    /// A request sent: show it under Requested, unless the user has since moved to another form or page.
    func packageRequestSent(_ tenant: TenantKey, packageId: String) {
        guard accessPackagesTenant == tenant, requestingPackage?.id == packageId else { return }
        accessPackagesTab = .requested
        endPackageRequest()
    }

    func closeAccessPackages() {
        accessPackagesTenant = nil
        requestingPackage = nil
    }

    /// Done and Escape: leaves select mode at once when nothing is checked, else asks first.
    func leaveSelectMode() {
        if selection.isEmpty { selectMode = false } else { confirmingDiscardSelection = true }
    }

    var panelContent: PanelContent { showingSettings ? .settings : rolesContent }

    /// The view underneath Settings. The panel keeps it alive while Settings is open, so its
    /// scroll position is still there afterwards.
    var rolesContent: PanelContent {
        if let page = shownProfilesPage { return .profiles(page) }
        if selectMode && reviewingSelection { return .reviewSelection }
        if let key = accessPackagesTenant, rolesSelection == .tenant(key) {
            if let package = requestingPackage { return .requestPackage(key, package) }
            return .accessPackages(key)
        }
        switch rolesSelection {
        case .profile(let id): return deactivatingProfile == id ? .deactivateProfile(id) : .profile(id)
        case .tenant(let key): return knownRolesDraft?.tenantKey == key ? .knownRoles(key) : .tenant(key)
        case .settings: return .settings
        // Active access is searched in place; only browsing or selecting leaves it.
        case .allTenants:
            let base: PanelContent = browsing || selectMode || (homeIsEmpty && !showActiveOverview) ? .roleList : .home
            if base == .home, accessView == .review, let key = reviewingRequest { return .reviewRequest(key) }
            return base
        }
    }

    /// Roles matching the filter in every tracked tenant but the scoped one, so the list can offer to widen the search.
    var otherTenantMatchCount: Int {
        guard let scopeTenant, isFiltering else { return 0 }
        return state.tenants.filter { $0.id != scopeTenant }.reduce(0) { $0 + roles(for: $1.id, tab: panelTab).count }
    }

    func searchAllTenants() { scopeTenant = nil }

    /// Dismisses one transient thing per press and never touches the sidebar selection: the request
    /// form, access packages, a filter, a profile view (back to the tenant or All tenants it was
    /// opened from), select mode, browsing (All tenants only). False when none was left; the caller closes the panel.
    @discardableResult
    func handleEscape() -> Bool {
        guard resetPhase == nil else { return false }   // closing the panel never stops a reset
        // Branch on what is on screen: leftover fields of a view that is not shown must not swallow a press.
        let content = panelContent
        if content == .settings {
            // Only account pages and the shared-app page are transient here; the views underneath keep their state.
            // Never mid-write: the page shows how it ends.
            if transferPage != nil { if !transferBusy { transferBack() } }
            else if resetReview != nil { cancelResetReview() }
            else if reviewingSharedApp { reviewingSharedApp = false }
            else if accountPage != nil { closeAccountPage() }
            else if addAccountDraft != nil, shownSettingsSection == .accounts { addAccountBack() }
            else { return false }
        } else if case .requestPackage = content {
            endPackageRequest()
        } else if case .profiles = content {
            profilesPageBack()
        } else if case .knownRoles = content {
            // The search first, then the page; what was checked goes with it.
            if knownRolesDraft?.search.isEmpty == false { knownRolesDraft?.search = "" } else { closeKnownRoles() }
        } else if case .deactivateProfile(let id) = content {
            // Never while roles are being ended: the rows show how each one went.
            if !profileDeactivationBusy(id) { deactivatingProfile = nil }
        } else if case .reviewRequest(let key) = content {
            // Never while a decision is being sent: the page shows how it ended.
            guard !decisionInFlight.contains(key) else { return true }
            if requestDecision != nil { requestDecision = nil } else { closeRequestReview() }
        } else if case .reviewSelection = content {
            if selectionStep != nil { closeSelectionStep() }
            else { reviewingSelection = false }   // back to the list, selection as it was
        } else if case .accessPackages = content {
            // The query first, then the page.
            if accessPackagesQuery.isEmpty { closeAccessPackages() } else { accessPackagesQuery = "" }
        } else if case .profile = content {
            selectedProfile = nil   // the filter field is hidden on a profile view
        } else if let host = expandedActivation, activationCardOnScreen == host {   // a form drawn elsewhere keeps its draft
            cancelActivation(host.key)
        } else if !searchQuery.isEmpty {
            searchQuery = ""
        } else if selectMode {
            leaveSelectMode()
        } else if browsing && panelSelection == .allTenants {
            browsing = false
        } else {
            return false
        }
        return true
    }
}

/// The Activate step's form and outcomes, held by the model so a panel that closes mid-run reopens on them.
struct BulkActivationRun {
    struct Item: Identifiable {
        let role: EligibleRole
        var duration: Duration
        var id: RoleKey { role.key }
    }

    var loaded = false
    var items: [Item] = []
    var justification = ""
    var ticketNumber = ""
    var ticketSystem = ""
    var running = false
    /// True while the run is holding for the first propagation probe.
    var checking = false
    var rowResults: [RoleKey: ActivationOutcome.Result] = [:]
    var scheduleStart = false
    var startAt = Date.now.addingTimeInterval(3600)
    /// Every role this run has sent. Their rows show an outcome; only a failed one can be sent again.
    var submitted: Set<RoleKey> = []
    /// The set the user last saw on the button. A set that moved since is confirmed before it is sent.
    var reviewed: Set<RoleKey> = []
    /// Roles unchecked for this run only; the selection itself is left as it is.
    var excluded: Set<RoleKey> = []
}

/// A step that acts on the bulk selection, on the review page.
enum SelectionStep: Hashable {
    case saveProfile
    case activate

    var title: String {
        switch self { case .saveProfile: "Save as profile"; case .activate: "Activate" }
    }
}

@MainActor
extension AppModel {
    /// Opens a step on the review page, from the role list or the review page itself.
    func openSelectionStep(_ step: SelectionStep) {
        // A step still sending stays as it is: nothing is sent twice.
        guard !selectionStepBusy else { reviewingSelection = true; return }
        selectionStepFinished = false
        bulkRun = BulkActivationRun()
        selectionStepReturnsToList = !reviewingSelection
        reviewingSelection = true
        selectionStep = step
    }

    /// One Back step: to the review page, or to the list the step was opened from. Checks stay as they were.
    /// Never while the step is sending; once it has sent, the selection is done with.
    func closeSelectionStep() {
        guard !selectionStepBusy else { return }
        if selectionStepFinished { selectMode = false; return }
        selectionStep = nil
        if selectionStepReturnsToList { reviewingSelection = false }
    }
}
