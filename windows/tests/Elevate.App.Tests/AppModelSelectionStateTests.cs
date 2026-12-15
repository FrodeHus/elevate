using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using FluentAssertions;

namespace Elevate.App.Tests;

public class AppModelSelectionStateTests
{
    private static readonly TenantKey One = new("id-1", "tenant-1");
    private static readonly TenantKey Two = new("id-2", "tenant-2");

    /// <summary>Two accounts with one tenant and one Entra role each.</summary>
    private static async Task<TestModel> TwoTenantsAsync()
    {
        var state = new AppState
        {
            Identities = [Sample.Identity("id-1"), Sample.Identity("id-2")],
            Tenants = [Sample.Tenant("id-1", "tenant-1"), Sample.Tenant("id-2", "tenant-2")],
        };
        var test = await TestModel.BootstrappedAsync(state);
        test.Model.Roles[One] = [Sample.Role(Sample.Key(new EntraDirectoryScope("a", "/"), "id-1", "tenant-1"), "Global Reader")];
        test.Model.Roles[Two] = [Sample.Role(Sample.Key(new EntraDirectoryScope("b", "/"), "id-2", "tenant-2"), "Billing Admin")];

        // Home shows only while something is active or awaiting approval.
        var active = test.Model.Roles[One].Single().Key;
        test.Model.Active[active] = Sample.Assignment(active);
        return test;
    }

    [Fact]
    public async Task DefaultsToAllTenantsAndHome()
    {
        using var test = await TwoTenantsAsync();
        test.Model.PanelSelection.Should().Be(new PanelSelection.AllTenants());
        test.Model.PanelContent.Should().Be(new PanelContent.Home());
        test.Model.ScopeTenant.Should().BeNull();
        test.Model.SelectedProfile.Should().BeNull();
    }

    [Fact]
    public async Task SettingsIsASidebarDestinationThatDoesNotSurviveAReopen()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(One));
        model.Select(new PanelSelection.Settings());
        model.PanelSelection.Should().Be(new PanelSelection.Settings());
        model.PanelContent.Should().Be(new PanelContent.Settings());
        test.Settings.PanelTenant.Should().Be(One);

        model.Select(new PanelSelection.Tenant(One));
        model.PanelContent.Should().Be(new PanelContent.Tenant(One));

        model.Select(new PanelSelection.Settings());
        model.PanelClosed();
        model.PanelContent.Should().Be(new PanelContent.Tenant(One));
    }

    [Fact]
    public async Task SelectingATenantPersistsAndScopesTheList()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(One));

        test.Settings.PanelTenant.Should().Be(One);
        model.VisibleTenants("id-2").Should().BeEmpty();
        model.VisibleTenants("id-1").Select(t => t.Key).Should().Equal(One);
        model.VisibleIdentities.Select(i => i.Id).Should().Equal("id-1");
        model.PanelContent.Should().Be(new PanelContent.Tenant(One));
    }

    [Fact]
    public async Task ARemovedTenantFallsBackToAllTenants()
    {
        using var test = await TwoTenantsAsync();
        test.Model.Select(new PanelSelection.Tenant(Two));
        test.Model.State.Tenants.RemoveAll(t => t.Key == Two);

        test.Model.ScopeTenant.Should().BeNull();
        test.Model.PanelSelection.Should().Be(new PanelSelection.AllTenants());
    }

    [Fact]
    public async Task AnAccountNeedingSignInFallsBackToAllTenants()
    {
        using var test = await TwoTenantsAsync();
        test.Model.Select(new PanelSelection.Tenant(Two));
        test.Model.SignInNeeded.Add("id-2");

        test.Model.ScopeTenant.Should().BeNull();
        test.Model.PanelSelection.Should().Be(new PanelSelection.AllTenants());
    }

    [Fact]
    public async Task BrowsingOrSelectModeShowTheRoleListAndTypingStaysInPlace()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        // A search filters Active access where it is; it no longer jumps to the role list.
        model.SearchQuery = "read";
        model.PanelContent.Should().Be(new PanelContent.Home());
        model.SearchQuery = string.Empty;
        model.Browsing = true;
        model.PanelContent.Should().Be(new PanelContent.RoleList());
        model.Browsing = false;
        model.SelectMode = true;
        model.PanelContent.Should().Be(new PanelContent.RoleList());
    }

    [Fact]
    public async Task SelectingATenantKeepsQueryAndSelection()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.SelectMode = true;
        model.SearchQuery = "read";
        var key = model.Roles[One].Single().Key;
        model.ToggleSelection(key);
        model.Selection.Should().ContainSingle();

        model.Select(new PanelSelection.Tenant(One));
        model.Select(new PanelSelection.AllTenants());

        model.SearchQuery.Should().Be("read");
        model.SelectMode.Should().BeTrue();
        model.Selection.Should().Contain(key);
    }

    [Fact]
    public async Task OtherTenantMatchesAreCountedOnlyWhenScopedAndFiltering()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.SearchQuery = "billing";
        model.OtherTenantMatchCount.Should().Be(0);

        model.Select(new PanelSelection.Tenant(One));
        model.RolesFor(One, model.PanelTab).Should().BeEmpty();
        model.OtherTenantMatchCount.Should().Be(1);
        model.SearchQuery = "zzz";
        model.OtherTenantMatchCount.Should().Be(0);
    }

    [Fact]
    public async Task SearchAllTenantsKeepsTheQuery()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(One));
        model.SearchQuery = "billing";

        model.SearchAllTenants();

        model.ScopeTenant.Should().BeNull();
        model.SearchQuery.Should().Be("billing");
    }

    [Fact]
    public async Task EscapeStepsBackOnePressAtATimeAndNeverClearsTheTenant()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [model.Roles[One].Single().Key])!;
        model.Select(new PanelSelection.Tenant(One));
        model.Select(new PanelSelection.Profile(profile.Id));
        model.SearchQuery = "read";

        // The filter box is hidden on a profile, so the profile goes first and the query stays stored.
        model.HandleEscape().Should().BeTrue();
        model.SelectedProfile.Should().BeNull();
        model.SearchQuery.Should().Be("read");
        model.PanelSelection.Should().Be(new PanelSelection.Tenant(One));

        model.HandleEscape().Should().BeTrue();
        model.SearchQuery.Should().BeEmpty();

        model.HandleEscape().Should().BeFalse();
        model.ScopeTenant.Should().Be(One);
    }

    [Fact]
    public async Task LeavingAProfileReturnsToAllTenantsWhenThatIsWhereItWasOpened()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [model.Roles[One].Single().Key])!;
        model.Select(new PanelSelection.Profile(profile.Id));

        model.HandleEscape().Should().BeTrue();

        model.PanelSelection.Should().Be(new PanelSelection.AllTenants());
    }

    // MARK: Acceptance fixture (handoff §5)

    private static readonly TenantKey Lab = new("sam", "reothor-lab");
    private static readonly TenantKey Lyse = new("ops", "lyse");

    private static RoleKey Azure(string sub, string role, string? rg = null) =>
        Sample.Key(new AzureResourceScope($"/subscriptions/{sub}" + (rg is null ? "" : $"/resourceGroups/{rg}"), role), "sam", "reothor-lab");

    private static readonly RoleKey ProdOwner = Azure("prod", "owner"), ProdContributor = Azure("prod", "contributor");
    private static readonly RoleKey ProdReader = Azure("prod", "reader", "RG-Networking");
    private static readonly RoleKey DevOwner = Azure("dev", "owner"), DevReader = Azure("dev", "reader");
    private static readonly RoleKey SecAdmin = Sample.Key(new EntraDirectoryScope("sec-admin", "/"), "ops", "lyse");

    private static async Task<TestModel> FixtureAsync()
    {
        var state = new AppState
        {
            Identities = [Sample.Identity("sam"), Sample.Identity("ops")],
            Tenants = [Sample.Tenant("sam", "reothor-lab", "Reothor Lab"), Sample.Tenant("ops", "lyse", "Lyse AS")],
        };
        var test = await TestModel.BootstrappedAsync(state);
        var model = test.Model;
        model.Roles[Lab] =
        [
            Sample.Role(ProdOwner, "Owner"), Sample.Role(ProdContributor, "Contributor"), Sample.Role(ProdReader, "Reader"),
            Sample.Role(DevOwner, "Owner"), Sample.Role(DevReader, "Reader"),
        ];
        model.Roles[Lyse] = [Sample.Role(SecAdmin, "Security Administrator")];
        model.Active.Upsert(Sample.Assignment(ProdOwner, DateTimeOffset.UtcNow.AddMinutes(135)));
        model.Active.Upsert(Sample.Assignment(DevOwner, DateTimeOffset.UtcNow.AddMinutes(200)));
        return test;
    }

    [Fact]
    public async Task FixtureCountsReviewAndActionSets()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(Lyse));
        model.SelectMode = true;
        model.ToggleSelection(SecAdmin);
        model.Select(new PanelSelection.Tenant(Lab));
        model.ToggleSelection(ProdOwner);
        model.ToggleSelection(ProdContributor);

        var summary = model.SelectionSummary;
        summary.Text.Should().Be("3 selected · 2 ready to activate · 1 already active");
        summary.OffscreenText.Should().Be("1 selected in another tenant");
        model.ActivationNeedsReview.Should().BeTrue();

        model.SearchQuery = "Contributor";
        summary = model.SelectionSummary;
        (summary.Selected - summary.Hidden).Should().Be(1);
        summary.Hidden.Should().Be(2);
        summary.OffscreenText.Should().Be("1 selected in other tenants · 1 hidden by search or filters");
        model.SearchQuery = string.Empty;

        model.ReviewingSelection = true;
        model.PanelContent.Should().Be(new PanelContent.ReviewSelection());
        model.ReviewGroups.Select(g => g.Tenant).Should().Equal(Lab, Lyse);
        model.ReviewGroups[0].Keys.Should().Equal(ProdOwner, ProdContributor);
        model.ReviewGroups[1].Keys.Should().Equal(SecAdmin);
        model.ReviewCaption.Should().Be("3 roles · 2 tenants · 2 accounts");
        model.ReviewNote.Should().Be("A profile includes all 3 roles. Activation skips 1 that is already active or on its way.");
        model.SelectionState(ProdOwner).Should().Be(SelectionState.Active);
        // From the review page Activate goes on to the confirmation window.
        model.ActivationNeedsReview.Should().BeFalse();

        // Save takes all three, the active Owner included; activation skips it.
        model.SelectionToSave.Should().BeEquivalentTo([ProdOwner, ProdContributor, SecAdmin]);
        model.SelectionToActivate.Should().BeEquivalentTo([ProdContributor, SecAdmin]);

        // Save as profile from the review page: Back returns to the review page, checks kept.
        model.OpenSelectionStep(SelectionStep.SaveProfile);
        model.PanelContent.Should().Be(new PanelContent.ReviewSelection());
        model.HandleEscape().Should().BeTrue();
        model.SelectionStep.Should().BeNull();
        model.PanelContent.Should().Be(new PanelContent.ReviewSelection());

        // Back restores the list with the selection as it was.
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.Tenant(Lab));
        model.Selection.Should().HaveCount(3);

        // From the list, Back returns to the list in one step.
        model.OpenSelectionStep(SelectionStep.SaveProfile);
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.Tenant(Lab));
        model.Selection.Should().HaveCount(3);

        // The sidebar leaves the review page too, and keeps the selection.
        model.ReviewingSelection = true;
        model.Select(new PanelSelection.Tenant(Lyse));
        model.PanelContent.Should().Be(new PanelContent.Tenant(Lyse));
        model.Selection.Should().HaveCount(3);

        model.SaveSelectedProfile("Fixture", model.SelectionToSave).Should().BeNull();
        var saved = model.State.Profiles.Single(p => p.Name == "Fixture");
        saved.Entries.Select(e => e.RoleKey).Should().BeEquivalentTo([ProdOwner, ProdContributor, SecAdmin]);
        model.InFlight.Should().BeEmpty();   // saving never starts an activation
        model.Assignment(ProdOwner)!.Status.Kind.Should().Be(AssignmentStatusKind.Active);
        model.SelectMode.Should().BeFalse();
        model.SelectionStep.Should().BeNull();
    }

    [Fact]
    public async Task TheActivationStepKeepsItsResultsUntilClosed()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(Lab));
        model.SelectMode = true;
        model.ToggleSelection(ProdOwner);
        model.ToggleSelection(ProdContributor);

        // Before a run, Back returns to the list with both checks.
        model.OpenSelectionStep(SelectionStep.Activate);
        model.PanelContent.Should().Be(new PanelContent.ReviewSelection());
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.Tenant(Lab));
        model.Selection.Should().HaveCount(2);

        // A run from the step leaves select mode only when the step is closed.
        model.OpenSelectionStep(SelectionStep.Activate);
        model.SelectionStepBusy = true;
        model.SelectionStepFinished = true;
        await model.ActivateAsync([new ActivationRequest(ProdContributor, TimeSpan.FromHours(1), "j")]);
        model.SelectMode.Should().BeTrue();
        model.SelectionStep.Should().Be(SelectionStep.Activate);
        // Back waits while the step is sending.
        model.HandleEscape().Should().BeTrue();
        model.SelectionStep.Should().Be(SelectionStep.Activate);
        // So do the sidebar and opening the step again: nothing is sent twice.
        model.Select(new PanelSelection.Tenant(Lab));
        model.PanelContent.Should().Be(new PanelContent.ReviewSelection());
        model.OpenSelectionStep(SelectionStep.Activate);
        model.SelectionStepBusy.Should().BeTrue();
        model.SelectionStepBusy = false;
        model.HandleEscape().Should().BeTrue();
        model.SelectMode.Should().BeFalse();
        model.Selection.Should().BeEmpty();
        model.PanelContent.Should().Be(new PanelContent.Tenant(Lab));

        // Without the step, a run ends select mode as before.
        model.SelectMode = true;
        model.ToggleSelection(ProdContributor);
        await model.ActivateAsync([new ActivationRequest(ProdContributor, TimeSpan.FromHours(1), "j")]);
        model.SelectMode.Should().BeFalse();
    }

    [Fact]
    public async Task ASelectionInOneTenantWithNothingHiddenActivatesWithoutReview()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(Lab));
        model.SelectMode = true;
        model.ToggleSelection(ProdContributor);
        model.ActivationNeedsReview.Should().BeFalse();
        model.SelectionSummary.OffscreenText.Should().BeNull();
        model.ReviewNote.Should().Be("A profile includes the 1 role.");
    }

    [Fact]
    public async Task OnlyActiveRolesCanBeSavedButNotActivated()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.SelectMode = true;
        model.ToggleSelection(ProdOwner);
        model.ToggleSelection(DevOwner);
        model.Selection.Should().BeEquivalentTo([ProdOwner, DevOwner]);   // two subscriptions, two keys
        model.SelectionToActivate.Should().BeEmpty();
        model.SelectionToSave.Should().HaveCount(2);
        model.SelectionSummary.Text.Should().Be("2 selected · 0 ready to activate · 2 already active");
    }

    [Fact]
    public async Task EachAssignmentStateSavesAndActivatesAsTheTableSays()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        void Put(RoleKey key, AssignmentStatus status) =>
            model.Active.Upsert(new ActiveAssignment(key, "x-" + key, DateTimeOffset.UtcNow, null, status));
        Put(ProdContributor, AssignmentStatus.Scheduled);
        Put(ProdReader, AssignmentStatus.PendingApproval);
        Put(DevReader, AssignmentStatus.Failed("nope"));
        // An assignment with no eligibility behind it: listed, never selectable.
        var activeOnly = Azure("prod", "permanent");
        Put(activeOnly, AssignmentStatus.Active);
        model.SelectMode = true;
        foreach (var key in new[] { ProdContributor, ProdReader, DevReader, activeOnly }) model.ToggleSelection(key);

        model.CanSelect(activeOnly).Should().BeFalse();
        model.Selection.Should().BeEquivalentTo([ProdContributor, ProdReader, DevReader]);
        model.SelectionToActivate.Should().Equal(DevReader);   // only the failed one is tried again
        model.SelectionSummary.Waiting.Should().Be(2);
        model.SelectionState(ProdContributor).Label().Should().Be("Scheduled");
        model.SelectionState(ProdReader).Label().Should().Be("Pending approval");
        model.SelectionState(DevReader).Label().Should().Be("Failed · will retry");
        model.SelectionSummary.Text.Should().Be("3 selected · 1 ready to activate · 2 scheduled or pending");
    }

    [Fact]
    public async Task AStaleRefreshKeepsTheEntryAndBlocksBothActionsUntilRemoved()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.SelectMode = true;
        model.ToggleSelection(ProdContributor);
        model.ToggleSelection(SecAdmin);
        model.Roles[Lab] = [.. model.Roles[Lab].Where(r => r.Key != ProdContributor)];   // the refresh no longer lists it

        model.Selection.Should().Contain(ProdContributor);
        model.SelectionState(ProdContributor).Should().Be(SelectionState.Unavailable);
        model.SelectionState(ProdContributor).Label().Should().Be("No longer available");
        model.SelectionBlocked.Should().BeTrue();
        model.SelectionToActivate.Should().BeEmpty();
        model.SelectionSummary.Text.Should().Be("2 selected · 1 ready to activate · 1 unavailable");
        model.ReviewGroups.SelectMany(g => g.Keys).Should().Contain(ProdContributor);

        model.ToggleSelection(ProdContributor);   // removal is always allowed
        model.SelectionBlocked.Should().BeFalse();
        model.SelectionToActivate.Should().Equal(SecAdmin);
    }

    [Fact]
    public async Task RemovingATenantOrAccountDropsItsSelection()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.SelectMode = true;
        model.ToggleSelection(ProdContributor);
        model.ToggleSelection(SecAdmin);
        model.ForgetTenant(Lab);
        model.Selection.Should().Equal(SecAdmin);
        model.ForgetIdentity("ops");
        model.Selection.Should().BeEmpty();
    }

    [Fact]
    public async Task DoneAndEscapeAskBeforeDiscardingASelection()
    {
        using var test = await FixtureAsync();
        var model = test.Model;
        model.SelectMode = true;
        model.LeaveSelectMode();
        model.SelectMode.Should().BeFalse();   // nothing checked: nothing to ask

        model.SelectMode = true;
        model.ToggleSelection(ProdContributor);
        model.HandleEscape().Should().BeTrue();
        model.SelectMode.Should().BeTrue();
        model.ConfirmingDiscardSelection.Should().BeTrue();
        model.Selection.Should().Equal(ProdContributor);

        // Clear unchecks everything and stays in select mode.
        model.ConfirmingDiscardSelection = false;
        model.ClearSelection();
        model.SelectMode.Should().BeTrue();
        model.Selection.Should().BeEmpty();
        model.SelectionSummary.Text.Should().Be("Nothing selected");
    }

    [Fact]
    public async Task EscapeClearsThePackageQueryBeforeLeavingThePage()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.OpenAccessPackages(One);
        model.AccessPackagesQuery = "finance";

        model.HandleEscape().Should().BeTrue();
        model.AccessPackagesQuery.Should().BeEmpty();
        model.PanelContent.Should().Be(new PanelContent.AccessPackages(One));
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.Tenant(One));

        // Opening the page again starts from Available with an empty search.
        model.OpenAccessPackages(One);
        model.AccessPackagesTab = AccessPackageTab.Declined;
        model.AccessPackagesQuery = "x";
        model.OpenAccessPackages(One);
        model.AccessPackagesTab.Should().Be(AccessPackageTab.Available);
        model.AccessPackagesQuery.Should().BeEmpty();
    }

    [Fact]
    public async Task PackageTabCountsComeFromTheRowsAndAnUnknownCountIsNeverZero()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        AccessPackage[] catalogue = [new("p1", "Finance Reporting"), new("p2", "Incident Response"), new("p3", "Lab Access")];
        string Title(AccessPackageTab tab, IReadOnlyList<AccessPackage>? packages) =>
            AppModel.AccessPackageTabTitle(tab, model.AccessPackageCount(One, tab, packages));

        // Nothing read yet, catalogue still loading or failed: the names alone.
        foreach (var tab in Enum.GetValues<AccessPackageTab>())
        {
            Title(tab, null).Should().Be(tab.ToString());
        }

        static AccessPackageRequest Request(string id, AccessPackageRequestState state) => new(id, "p-" + id, "Package " + id, "userAdd", state);
        var now = DateTimeOffset.UtcNow;
        model.State.SetAccessPackages(One, new AccessPackageSnapshot(
            [Request("r1", AccessPackageRequestState.PendingApproval), Request("r2", AccessPackageRequestState.Delivering)],
            [
                new AccessPackageAssignment("a1", "p1", "Finance Reporting", AccessPackageAssignmentState.Delivered),
                new AccessPackageAssignment("a2", "p2", "Incident Response", AccessPackageAssignmentState.Delivered, ExpiresAt: now.AddDays(2)),
                new AccessPackageAssignment("a3", "p3", "Lab Access", AccessPackageAssignmentState.Expired),
            ]), now);

        Title(AccessPackageTab.Available, catalogue).Should().Be("Available · 3");
        Title(AccessPackageTab.Requested, catalogue).Should().Be("Requested · 2");
        Title(AccessPackageTab.Assigned, catalogue).Should().Be("Assigned · 2");
        Title(AccessPackageTab.Declined, catalogue).Should().Be("Declined · 0");
        // The catalogue failing leaves the other three known.
        Title(AccessPackageTab.Available, null).Should().Be("Available");
        Title(AccessPackageTab.Requested, null).Should().Be("Requested · 2");
        // Another tenant has no snapshot of its own.
        model.AccessPackageCount(Two, AccessPackageTab.Requested, catalogue).Should().BeNull();

        model.State.SetAccessPackages(One, new AccessPackageSnapshot(
            [
                Request("r1", AccessPackageRequestState.PendingApproval), Request("d1", AccessPackageRequestState.Denied),
                Request("d2", AccessPackageRequestState.DeliveryFailed), Request("d3", AccessPackageRequestState.Canceled),
            ]), now);
        Title(AccessPackageTab.Declined, catalogue).Should().Be("Declined · 3");
        model.DeclinedPackageRequests(One).Select(r => r.State).Should().BeEquivalentTo(
            [AccessPackageRequestState.Denied, AccessPackageRequestState.DeliveryFailed, AccessPackageRequestState.Canceled]);
        model.OpenPackageRequests(One).Select(r => r.Id).Should().Equal("r1");
    }

    [Fact]
    public async Task SelectModeAndBrowsingEachTakeOnePress()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.Browsing = true;
        model.SelectMode = true;

        model.HandleEscape().Should().BeTrue();
        model.SelectMode.Should().BeFalse();
        model.Browsing.Should().BeTrue();

        model.HandleEscape().Should().BeTrue();
        model.Browsing.Should().BeFalse();
        model.PanelContent.Should().Be(new PanelContent.Home());

        model.HandleEscape().Should().BeFalse();
    }

    [Fact]
    public async Task BrowsingIsNotDismissedFromATenantView()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(One));
        model.Browsing = true;

        model.HandleEscape().Should().BeFalse();

        model.ScopeTenant.Should().Be(One);
        model.Browsing.Should().BeTrue();
    }

    [Fact]
    public async Task ATenantViewWithNothingToDismissReturnsFalseAndKeepsTheTenant()
    {
        using var test = await TwoTenantsAsync();
        test.Model.Select(new PanelSelection.Tenant(One));

        test.Model.HandleEscape().Should().BeFalse();

        test.Model.ScopeTenant.Should().Be(One);
    }

    private static readonly AccessPackage Package = new("pkg-1", "Finance Reporting Tools");

    [Fact]
    public async Task AccessPackagesAndTheRequestFormReplaceTheTenantView()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(One));
        model.OpenAccessPackages(One);
        model.PanelContent.Should().Be(new PanelContent.AccessPackages(One));
        model.BeginPackageRequest(Package);
        model.PanelContent.Should().Be(new PanelContent.RequestPackage(One, Package));
        model.EndPackageRequest();
        model.PanelContent.Should().Be(new PanelContent.AccessPackages(One));
    }

    [Fact]
    public async Task EscapeStepsBackFormThenPackagesThenTheRoleListThenReturnsFalse()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(One));
        model.OpenAccessPackages(One);
        model.BeginPackageRequest(Package);

        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.AccessPackages(One));
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.Tenant(One));
        model.HandleEscape().Should().BeFalse();
        model.PanelSelection.Should().Be(new PanelSelection.Tenant(One));
    }

    [Fact]
    public async Task SelectingAnythingInTheSidebarLeavesAccessPackages()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        var profile = model.SaveProfile("Ops", [model.Roles[One].Single().Key])!;
        foreach (PanelSelection target in new PanelSelection[]
            { new PanelSelection.AllTenants(), new PanelSelection.Tenant(Two), new PanelSelection.Tenant(One), new PanelSelection.Profile(profile.Id) })
        {
            model.Select(new PanelSelection.Tenant(One));
            model.OpenAccessPackages(One);
            model.BeginPackageRequest(Package);
            model.Select(target);
            model.AccessPackagesTenant.Should().BeNull();
            model.RequestingPackage.Should().BeNull();
        }
    }

    [Fact]
    public async Task ChangingTheTenantWithoutSelectDropsStaleAccessPackages()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.OpenAccessPackages(One);
        model.BeginPackageRequest(Package);
        model.SearchAllTenants();
        model.AccessPackagesTenant.Should().BeNull();
        model.RequestingPackage.Should().BeNull();

        model.OpenAccessPackages(One);
        model.ScopeTenant = null;
        model.AccessPackagesTenant.Should().BeNull();

        // The next Escape is not swallowed by packages that are no longer shown.
        model.OpenAccessPackages(One);
        model.SearchAllTenants();
        model.Browsing = true;
        model.HandleEscape();
        model.Browsing.Should().BeFalse();
    }

    [Fact]
    public async Task OpeningAccessPackagesFromTheAllTenantsListSelectsThatTenant()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.OpenAccessPackages(Two);
        model.PanelSelection.Should().Be(new PanelSelection.Tenant(Two));
        model.PanelContent.Should().Be(new PanelContent.AccessPackages(Two));
        model.HandleEscape();
        model.PanelContent.Should().Be(new PanelContent.Tenant(Two));
    }

    [Fact]
    public async Task ThePackageTabSurvivesTheFormAndSubmittingShowsRequested()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.OpenAccessPackages(One);
        model.AccessPackagesTab.Should().Be(AccessPackageTab.Available);
        model.AccessPackagesTab = AccessPackageTab.Assigned;
        model.BeginPackageRequest(Package);
        model.EndPackageRequest();
        model.AccessPackagesTab.Should().Be(AccessPackageTab.Assigned);

        model.BeginPackageRequest(Package);
        model.FinishPackageRequest();
        model.AccessPackagesTab.Should().Be(AccessPackageTab.Requested);
        model.PanelContent.Should().Be(new PanelContent.AccessPackages(One));

        model.OpenAccessPackages(One);
        model.AccessPackagesTab.Should().Be(AccessPackageTab.Available);
    }

    [Fact]
    public async Task AMissingProfileIsNotASelection()
    {
        using var test = await TwoTenantsAsync();
        test.Model.Select(new PanelSelection.Profile(Guid.NewGuid()));

        test.Model.PanelSelection.Should().Be(new PanelSelection.AllTenants());
        test.Model.PanelContent.Should().Be(new PanelContent.Home());
    }

    [Fact]
    public async Task PanelTenantRoundTripsThroughSettingsJson()
    {
        using var test = await TwoTenantsAsync();
        test.Model.Select(new PanelSelection.Tenant(Two));

        File.ReadAllText(test.Settings.FilePath).Should().Contain("\"panelTenant\"");
        new AppSettings(test.Directory, ManagedConfiguration.None).PanelTenant.Should().Be(Two);
    }

    [Fact]
    public async Task SidebarSectionsAreExpandedByDefaultAndRemembered()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.ProfilesCollapsed.Should().BeFalse();
        model.TenantsCollapsed.Should().BeFalse();

        model.ToggleProfilesSection();
        model.ToggleTenantsSection();

        var reloaded = new AppSettings(test.Directory, ManagedConfiguration.None);
        reloaded.CollapsedProfiles.Should().BeTrue();
        reloaded.CollapsedTenants.Should().BeTrue();
        model.ToggleTenantsSection();
        new AppSettings(test.Directory, ManagedConfiguration.None).CollapsedTenants.Should().BeFalse();
    }

    [Fact]
    public async Task ThePanelWidthIsRememberedAndClamped()
    {
        using var test = await TestModel.BootstrappedAsync();
        test.Model.Settings.PanelWidth.Should().Be(630);

        test.Model.Settings.PanelWidth = 700;
        new AppSettings(test.Directory, ManagedConfiguration.None).PanelWidth.Should().Be(700);

        test.Model.Settings.PanelWidth = 5000;
        test.Model.Settings.PanelWidth.Should().Be(AppSettings.MaxPanelWidth);
        test.Model.Settings.PanelWidth = 10;
        new AppSettings(test.Directory, ManagedConfiguration.None).PanelWidth.Should().Be(AppSettings.MinPanelWidth);
    }

    [Fact]
    public async Task TenantsNeedAttentionWhenAnAccountNeedsSignInOrATenantFailed()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.TenantsNeedAttention.Should().BeFalse();

        model.TenantErrors[One] = "boom";
        model.TenantsNeedAttention.Should().BeTrue();

        model.TenantErrors.Clear();
        model.SignInNeeded.Add("id-2");
        model.TenantsNeedAttention.Should().BeTrue();
    }

    [Fact]
    public async Task FlyoutRemembersBothDimensionsAndFitsSmallerDisplaysTemporarily()
    {
        using var test = await TwoTenantsAsync();
        var settings = test.Model.Settings;
        settings.PanelHeight.Should().Be(650);
        settings.PanelWidth = 516;
        settings.PanelHeight = 930;
        AppSettings.FitPanelHeight(settings.PanelHeight, 800).Should().Be(680);
        AppSettings.FitPanelHeight(settings.PanelHeight, 450).Should().Be(382);
        var restored = new AppSettings(test.Directory, ManagedConfiguration.None);
        restored.PanelHeight.Should().Be(930);
        restored.PanelWidth.Should().Be(516);
        restored.PanelHeight = 20;
        restored.PanelHeight.Should().Be(420);
    }

    [Fact]
    public async Task OverviewAndAllTenantsStayDistinctWithOrWithoutAssignments()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.BrowseAllTenants();
        model.PanelContent.Should().BeOfType<PanelContent.RoleList>();
        model.SelectMode = true;
        model.SearchQuery = "reader";
        model.OpenActiveOverview();
        model.SelectMode.Should().BeFalse();
        model.SearchQuery.Should().BeEmpty();
        model.Active.Clear();
        model.PanelContent.Should().BeOfType<PanelContent.Home>();
        model.PanelBlocks(DateTimeOffset.UtcNow).First().Kind.Should().Be(PanelBlockKind.AccessEmpty);
        model.BrowseAllTenants();
        model.PanelContent.Should().BeOfType<PanelContent.RoleList>();
    }

    [Fact]
    public async Task SearchRevealsFoldedCategoriesWithoutChangingTheTenantPreference()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        model.PanelTab = PanelTab.All;
        model.ToggleCategory(One, PanelTab.Roles);
        model.ListRows(One).Should().BeEmpty();
        model.ListRows(Two).Should().ContainSingle();
        model.SearchQuery = "Reader";
        model.ListRows(One).Should().ContainSingle();
        model.ToggleCategory(One, PanelTab.Roles);
        model.SearchQuery = "";
        model.ListRows(One).Should().BeEmpty();
        model.PanelTab = PanelTab.Roles;
        model.ListRows(One).Should().ContainSingle();
        new AppSettings(test.Directory, ManagedConfiguration.None).IsCategoryCollapsed(One, PanelTab.Roles).Should().BeTrue();
    }

    [Fact]
    public async Task FavoritesAppearOnceAndUnstarringRemovesOnlyTheStarsOwnProfile()
    {
        using var test = await TwoTenantsAsync();
        var model = test.Model;
        var key = model.Roles[One].Single().Key;
        model.SetFavorite(key, "Reader", true).Should().BeTrue();
        model.SidebarFavorites.Should().ContainSingle();
        model.SidebarProfiles.Should().BeEmpty();
        model.SetFavorite(key, "Reader", false).Should().BeTrue();
        model.SidebarFavorites.Should().BeEmpty();
        model.SidebarProfiles.Should().BeEmpty();

        // A profile the user named is theirs: un-starring only unpins it.
        model.SetFavorite(key, "Reader", true).Should().BeTrue();
        model.SetFavorite(key, "Another name", false).Should().BeTrue();
        model.SidebarProfiles.Should().ContainSingle();
    }
}
