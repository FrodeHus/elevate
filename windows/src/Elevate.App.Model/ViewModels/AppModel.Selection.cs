using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>Which tenant or profile the panel is pointed at, and how Escape steps back. Port of <c>AppModel+Selection.swift</c>.</summary>
public sealed partial class AppModel
{
    /// <summary>The profile open in the panel. Never persisted; change it only through <see cref="SetSelectedProfile"/>.</summary>
    public Guid? SelectedProfile { get; private set; }

    private bool _browsing;
    private bool _activeOverview;

    /// <summary>Settings is shown in the main view. Never persisted: the flyout does not reopen on it by itself.</summary>
    private bool _showingSettings;

    public void OpenActiveOverview()
    {
        Select(new PanelSelection.AllTenants());
        SearchQuery = string.Empty;
        SelectMode = false;
        Settings.CollapsedActive = false;
        _activeOverview = true;
        _accessView = AccessView.Active;
        _accessScope = null;
        _accessOutcome = null;
        Touch();
    }

    public void BrowseAllTenants()
    {
        Select(new PanelSelection.AllTenants());
        Browsing = true;
    }

    /// <summary>True once the user chose to browse the role list instead of Home. Never persisted.</summary>
    public bool Browsing
    {
        get => _browsing;
        set
        {
            if (SetProperty(ref _browsing, value))
            {
                Touch();
            }
        }
    }

    /// <summary>
    /// The tenant the panel is scoped to. Only a tracked tenant whose account does not need to sign
    /// in again counts; anything else reads as null (all tenants) without touching the stored choice.
    /// </summary>
    public TenantKey? ScopeTenant
    {
        get => Settings.PanelTenant is { } key && Tenant(key) is not null && !NeedsSignIn(key.IdentityId) ? key : null;
        set
        {
            // A subscription belongs to one tenant: the choice does not follow to another place.
            if (Settings.PanelTenant != value)
            {
                _subscriptionFilter = null;
            }

            Settings.PanelTenant = value;
            // Any change of tenant, however it comes about, leaves that tenant's access packages.
            CloseAccessPackages();
            Touch();
        }
    }

    public PanelSelection PanelSelection => _showingSettings ? new PanelSelection.Settings() : RolesSelection;

    /// <summary>What is selected underneath Settings, and what Back to roles returns to.</summary>
    public PanelSelection RolesSelection =>
        SelectedProfile is { } id && Profile(id) is not null ? new PanelSelection.Profile(id)
        : ScopeTenant is { } key ? new PanelSelection.Tenant(key)
        : new PanelSelection.AllTenants();

    private void SetSelectedProfile(Guid? id)
    {
        var previous = SelectedProfile;
        SelectedProfile = id;
        // Leaving a profile drops its draft or results; a run still going is kept.
        if (previous is { } left && left != id && _runSessions.TryGetValue(left, out var session) && !session.Running && !RunWindowsOpen.Contains(left))
        {
            _runSessions.Remove(left);
        }

        Touch();
    }

    /// <summary>Switching tenant or going back to all tenants leaves the query and bulk selection alone.</summary>
    public void Select(PanelSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        // Settings sits on top of the view it was opened from and moves nothing, so Back to roles
        // returns to the same route, filters, search and selection.
        if (selection is PanelSelection.Settings)
        {
            _showingSettings = true;
            Touch();
            return;
        }

        _showingSettings = false;
        _accountPage = null;
        _accountPageReturnsToCaller = false;
        _reviewingSharedApp = false;
        ClearAccountDrafts();
        _activeOverview = false;
        CloseAccessPackages();
        // A step that is sending keeps the page, as Escape does: its rows show how each role went.
        if (!SelectionStepBusy)
        {
            _reviewingSelection = false;
            _selectionStep = null;
        }

        ClearRequestReview();
        DeactivatingProfile = null;
        KnownRolesDraft = null;
        // A name typed in the editor is stored on the way out, as Back does; a refused one stays as it was.
        CommitProfileName();
        ClearProfilesPages();
        switch (selection)
        {
            case PanelSelection.AllTenants:
                Settings.PanelTenant = null;
                _browsing = false;
                SetSelectedProfile(null);
                break;
            case PanelSelection.Tenant t:
                Settings.PanelTenant = t.Key;
                SetSelectedProfile(null);
                break;
            case PanelSelection.Profile p:
                SetSelectedProfile(p.Id);
                break;
        }
    }

    /// <summary>The tenant whose access packages the main view shows; null when it shows something else. Never persisted.</summary>
    public TenantKey? AccessPackagesTenant { get; private set; }

    /// <summary>The package whose request form replaces the list; null when the list shows.</summary>
    public AccessPackage? RequestingPackage { get; private set; }

    private AccessPackageTab _accessPackagesTab;

    /// <summary>Lives here, not in the view, so it survives the trip through the request form.</summary>
    public AccessPackageTab AccessPackagesTab
    {
        get => _accessPackagesTab;
        set
        {
            if (SetProperty(ref _accessPackagesTab, value))
            {
                Touch();
            }
        }
    }

    /// <summary>Shows the tenant's access packages in the main view; from the all-tenants list this selects the tenant too.</summary>
    public void OpenAccessPackages(TenantKey key)
    {
        Select(new PanelSelection.Tenant(key));
        AccessPackagesTenant = key;
        _accessPackagesTab = AccessPackageTab.Available;
        _accessPackagesQuery = string.Empty;
        Touch();
    }

    public void BeginPackageRequest(AccessPackage package)
    {
        RequestingPackage = package;
        Touch();
    }

    public void EndPackageRequest()
    {
        RequestingPackage = null;
        Touch();
    }

    /// <summary>A submitted request: back to the list, on the Requested tab where it now shows.</summary>
    public void FinishPackageRequest()
    {
        _accessPackagesTab = AccessPackageTab.Requested;
        EndPackageRequest();
    }

    public void CloseAccessPackages()
    {
        if (AccessPackagesTenant is null && RequestingPackage is null)
        {
            return;
        }

        AccessPackagesTenant = null;
        RequestingPackage = null;
        Touch();
    }

    /// <summary>Done and Escape: leaves select mode at once when nothing is checked, else asks first.</summary>
    public void LeaveSelectMode()
    {
        if (Selection.Count == 0)
        {
            SelectMode = false;
        }
        else
        {
            ConfirmingDiscardSelection = true;
        }
    }

    public PanelContent PanelContent => _showingSettings ? new PanelContent.Settings() : RolesContent;

    /// <summary>The view underneath Settings; the flyout leaves it as it was while Settings is open.</summary>
    public PanelContent RolesContent => ShownProfilesPage is { } page ? new PanelContent.Profiles(page)
        : SelectMode && ReviewingSelection ? new PanelContent.ReviewSelection()
        : AccessPackagesTenant is { } packages && RolesSelection is PanelSelection.Tenant tenant && tenant.Key == packages
        ? RequestingPackage is { } package ? new PanelContent.RequestPackage(packages, package) : new PanelContent.AccessPackages(packages)
        : RolesSelection switch
    {
        PanelSelection.Profile p => DeactivatingProfile == p.Id ? new PanelContent.DeactivateProfile(p.Id) : new PanelContent.Profile(p.Id),
        PanelSelection.Tenant t => KnownRolesDraft?.TenantKey == t.Key ? new PanelContent.KnownRoles(t.Key) : new PanelContent.Tenant(t.Key),
        PanelSelection.Settings => new PanelContent.Settings(),
        // A search stays where it was typed: Active access filters its own rows.
        _ => Browsing || SelectMode || (HomeIsEmpty && !_activeOverview) ? new PanelContent.RoleList()
            : AccessView == AccessView.Review && ReviewingRequest is { } request ? new PanelContent.ReviewRequest(request)
            : new PanelContent.Home(),
    };

    /// <summary>Roles matching the filter in every tracked tenant but the scoped one, so the list can offer to widen the search.</summary>
    public int OtherTenantMatchCount => ScopeTenant is { } scope && IsFiltering
        ? State.Tenants.Where(t => t.Key != scope).Sum(t => RolesFor(t.Key, PanelTab).Count)
        : 0;

    public void SearchAllTenants() => ScopeTenant = null;

    /// <summary>
    /// Steps back one level per press; false when there was nothing to step back from, so the flyout can
    /// close. Never changes the selected tenant. Port of <c>handleEscape</c>.
    /// </summary>
    public bool HandleEscape()
    {
        // Judged by what is on screen, so packages left behind by a vanished tenant cannot swallow a press.
        var content = PanelContent;
        if (content is PanelContent.Settings)
        {
            // Only account pages, the shared-app page, export and import, and the reset review are transient here; the views underneath keep their state.
            if (TransferPage is TransferPage.Export)
            {
                CloseExport();
            }
            else if (TransferPage is not TransferPage.None)
            {
                ImportBack();
            }
            else if (ResetPhase == ResetPhase.Review)
            {
                CancelResetReview();
            }
            else if (ReviewingSharedApp)
            {
                ReviewingSharedApp = false;
            }
            else if (AccountPage is not null)
            {
                CloseAccountPage();
            }
            else if (AddAccountDraft is not null && SettingsSection == SettingsSection.Accounts)
            {
                AddAccountBack();
            }
            else
            {
                return false;
            }
        }
        else if (content is PanelContent.RequestPackage)
        {
            EndPackageRequest();
        }
        else if (content is PanelContent.ReviewRequest review)
        {
            // Never while a decision is being sent: the page shows how it ended.
            if (DecisionInFlight.Contains(review.Key))
            {
                return true;
            }

            if (RequestDecision is not null)
            {
                RequestDecision = null;
                Touch();
            }
            else
            {
                CloseRequestReview();
            }
        }
        else if (content is PanelContent.ReviewSelection)
        {
            if (SelectionStep is not null)
            {
                CloseSelectionStep();
            }
            else
            {
                // Back to the list, selection as it was.
                ReviewingSelection = false;
            }
        }
        else if (content is PanelContent.AccessPackages)
        {
            // The query first, then the page.
            if (AccessPackagesQuery.Length > 0)
            {
                AccessPackagesQuery = string.Empty;
            }
            else
            {
                CloseAccessPackages();
            }
        }
        else if (content is PanelContent.Profiles)
        {
            ProfilesPageBack();
        }
        else if (content is PanelContent.KnownRoles)
        {
            // The search first, then the page; what was checked goes with it.
            if (KnownRolesDraft is { Search.Length: > 0 } draft)
            {
                draft.Search = string.Empty;
                Touch();
            }
            else
            {
                CloseKnownRoles();
            }
        }
        else if (content is PanelContent.DeactivateProfile)
        {
            // Never while roles are being ended: the rows show how each one went.
            if (!ProfileDeactivationBusy)
            {
                DeactivatingProfile = null;
                Touch();
            }
        }
        else if (PanelSelection is PanelSelection.Profile)
        {
            // Before the filter: its box is hidden on a profile, so a stored query is not what the user sees.
            SetSelectedProfile(null);
        }
        else if (ExpandedActivation is { } host && ActivationCardOnScreen == host)
        {
            CancelActivation(host.Key);
        }
        else if (SearchQuery.Length > 0)
        {
            SearchQuery = string.Empty;
        }
        else if (SelectMode)
        {
            LeaveSelectMode();
        }
        else if (Browsing && PanelSelection is PanelSelection.AllTenants)
        {
            Browsing = false;
        }
        else
        {
            return false;
        }

        return true;
    }
}
