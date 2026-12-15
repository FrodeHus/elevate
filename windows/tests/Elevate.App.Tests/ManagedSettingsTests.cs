using Elevate.App.Services;
using Elevate.App.ViewModels;
using Elevate.App.Tests.Support;
using Elevate.Core.Discovery;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>
/// The managed configuration an organization pushes, applied to the app: the client id, the update
/// check, the sign-in methods, the tenants and the published profiles. Mirrors the macOS
/// <c>AppModelManagedTests</c> and the CLI's managed tests.
/// </summary>
public class ManagedSettingsTests
{
    private const string ManagedClientId = "22222222-2222-2222-2222-222222222222";
    private const string AllowedTenant = "11111111-1111-1111-1111-111111111111";
    private const string OtherTenant = "33333333-3333-3333-3333-333333333333";

    /// <summary>A managed configuration built the way the real one is, through the key names.</summary>
    private static ManagedConfiguration Managed(params (ManagedKey Key, object? Value)[] values) =>
        ManagedConfiguration.Load(new DictionaryManagedSource(
            values.ToDictionary(v => v.Key.Name(), v => v.Value), "test policy"));

    // MARK: Client id

    [Fact]
    public void AManagedClientIdWinsOverTheStoredOneAndIgnoresWrites()
    {
        var directory = Path.Combine(Path.GetTempPath(), "elevate-managed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var stored = new AppSettings(directory, ManagedConfiguration.None)
            {
                ClientId = "44444444-4444-4444-4444-444444444444",
            };
            stored.ClientId.Should().Be("44444444-4444-4444-4444-444444444444");

            var settings = new AppSettings(directory, Managed((ManagedKey.ClientId, ManagedClientId)));
            settings.IsClientIdManaged.Should().BeTrue();
            settings.ClientId.Should().Be(ManagedClientId);
            settings.IsConfigured.Should().BeTrue();

            // A write is ignored while it is managed, and the user's own id is left untouched.
            settings.ClientId = "55555555-5555-5555-5555-555555555555";
            settings.ClientId.Should().Be(ManagedClientId);
            new AppSettings(directory, ManagedConfiguration.None).ClientId
                .Should().Be("44444444-4444-4444-4444-444444444444");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ApplyClientIdRefusesWhileTheClientIdIsManaged()
    {
        using var test = new TestModel(managed: Managed((ManagedKey.ClientId, ManagedClientId)));

        var act = () => test.Model.ApplyClientId("55555555-5555-5555-5555-555555555555");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("The client ID is managed by your organization");
        test.Settings.ClientId.Should().Be(ManagedClientId);
    }

    // MARK: Update check

    [Fact]
    public async Task TheUpdateCheckNeverRunsWhenTheOrganizationDisablesIt()
    {
        var http = new StubHttpClient();
        using var test = new TestModel(http: http, online: true, managed: Managed((ManagedKey.DisableUpdateCheck, true)));
        test.Settings.UpdateCheckDisabled.Should().BeTrue();

        await test.Model.CheckForUpdatesAsync(force: true);

        http.RequestsMatching("releases").Should().BeEmpty();
        test.Model.UpdateCheckMessage.Should().BeNull();
        test.Model.UpdateAvailable.Should().BeNull();
    }

    // MARK: Sign-in methods

    [Fact]
    public async Task ASignInMethodTheOrganizationWithholdsIsNeitherOfferedNorUsed()
    {
        using var test = new TestModel(managed: Managed((ManagedKey.AllowedSignInMethods, new[] { "ownApp" })));
        var model = test.Model;

        model.AvailableMethods.Select(m => m.Kind).Should().Equal(SignInMethodKind.OwnApp);
        model.IsMethodAllowed(SignInMethod.AzureCLI).Should().BeFalse();
        model.IsAvailable(SignInMethod.AzureCLI).Should().BeFalse();
        model.IsCustomMethodAllowed.Should().BeFalse();

        (await model.AddAccountAsync(SignInMethod.AzureCLI)).Should().BeFalse();

        model.Notice.Should().Be("That sign-in method is not permitted by your organization");
        model.Identities.Should().BeEmpty();
    }

    // MARK: Tenants

    [Fact]
    public async Task OnlyAllowedTenantsAreTracked()
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(
            state, online: true, managed: Managed((ManagedKey.AllowedTenants, new[] { AllowedTenant })));
        var model = test.Model;

        model.AllowedTenantIds.Should().BeEquivalentTo([AllowedTenant]);
        model.IsTenantAllowed(AllowedTenant).Should().BeTrue();
        model.IsTenantAllowed(OtherTenant).Should().BeFalse();

        await model.TrackTenantsAsync(Sample.IdentityId,
        [
            new DiscoveredTenant(AllowedTenant, "Allowed", null),
            new DiscoveredTenant(OtherTenant, "Not allowed", null),
        ]);

        model.TenantsFor(Sample.IdentityId).Select(t => t.TenantId)
            .Should().Contain(AllowedTenant).And.NotContain(OtherTenant);
    }

    [Fact]
    public async Task APinnedTenantIsTrackedForEveryAccountAndCannotBeRemoved()
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(
            state, online: true, managed: Managed((ManagedKey.PinnedTenants, new[] { AllowedTenant })));
        var model = test.Model;

        model.PinnedTenantIds.Should().Equal(AllowedTenant);
        var key = new TenantKey(Sample.IdentityId, AllowedTenant);
        model.Tenant(key).Should().NotBeNull();
        model.Tenant(key)!.Source.Should().Be(TenantSource.Discovered);
        model.IsPinnedTenant(key).Should().BeTrue();

        model.RemoveTenant(key);

        model.Tenant(key).Should().NotBeNull();
        model.Notice.Should().Be("This tenant is pinned by your organization");
    }

    [Fact]
    public async Task AManualAddIsRefusedForATenantTheOrganizationDoesNotPermit()
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(
            state, online: true, managed: Managed((ManagedKey.AllowedTenants, new[] { AllowedTenant })));

        var act = () => test.Model.AddTenantAsync(Sample.IdentityId, OtherTenant);

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage($"Tenant {OtherTenant} is not permitted by your organization");
    }

    // MARK: Published profiles

    /// <summary>One published profile, pinned, naming a role of the tenant the accounts are in.</summary>
    private const string Document = """
        {"version":1,"profiles":[{"id":"ops","name":"Ops","pinned":true,
          "roles":[{"kind":"entraDirectory","tenant":"11111111-1111-1111-1111-111111111111",
                    "role":"Security Reader"}]}]}
        """;

    /// <summary>
    /// Three checked across two tenants, one of them already active; a search down to one match,
    /// then a name the organization publishes, then a free one.
    /// </summary>
    [Fact]
    public void ASelectionSurvivesSearchAndIsSavedOnceAfterARefusedName()
    {
        const string other = "22222222-2222-2222-2222-222222222222";
        var state = new AppState
        {
            Identities = [Sample.Identity()],
            Tenants = [Sample.Tenant(tenantId: AllowedTenant), Sample.Tenant(tenantId: other, name: "Fabrikam")],
        };
        using var test = new TestModel(state, managed: Managed((ManagedKey.ManagedProfiles, Document)));
        var model = test.Model;
        model.State = state;
        var reader = Sample.Key(new EntraDirectoryScope("role-def", "/"), tenantId: AllowedTenant);
        var owner = Sample.Key(new AzureResourceScope("/subscriptions/s1", "owner-def"), tenantId: AllowedTenant);
        var userAdmin = Sample.Key(new EntraDirectoryScope("user-admin", "/"), tenantId: other);
        model.Roles[new TenantKey(Sample.IdentityId, AllowedTenant)] = [Sample.Role(reader, "Global Reader"), Sample.Role(owner, "Owner")];
        model.Roles[new TenantKey(Sample.IdentityId, other)] = [Sample.Role(userAdmin, "User Administrator")];
        model.Active.Upsert(Sample.Assignment(owner));
        model.Browsing = true;
        model.SelectMode = true;
        foreach (var key in new[] { reader, owner, userAdmin }) model.ToggleSelection(key);

        model.SearchQuery = "global";
        model.Selection.Should().BeEquivalentTo([reader, owner, userAdmin]);
        model.SelectionSummary.Should().Be(new SelectionSummary(3, 2, 2, Active: 1));
        model.SelectionSummary.Text.Should().Be("3 selected · 2 ready to activate · 1 already active");
        model.SelectionSummary.OffscreenText.Should().Be("2 hidden by search or filters");
        model.SearchQuery = string.Empty;
        model.SelectionSummary.Should().Be(new SelectionSummary(3, 0, 2, Active: 1));
        model.SelectionToActivate.Should().BeEquivalentTo([reader, userAdmin]);

        RoleKey[] keys = [.. model.Selection];
        model.SaveSelectedProfile("ops", keys).Should().Be(AppModel.ManagedProfileRefusal("Ops"));
        model.SelectMode.Should().BeTrue();
        model.Selection.Should().HaveCount(3);
        model.Notice.Should().BeNull();
        model.State.Profiles.Should().BeEmpty();

        model.SaveSelectedProfile("My ops", keys).Should().BeNull();
        var saved = model.State.Profiles.Should().ContainSingle().Subject;
        saved.Name.Should().Be("My ops");
        saved.Entries.Select(e => e.RoleKey).Should().BeEquivalentTo([reader, owner, userAdmin]);
        model.SelectMode.Should().BeFalse();
    }

    [Fact]
    public async Task APublishedProfileIsListedButNeverChanged()
    {
        var identity = new Identity(Sample.IdentityId, "ops@example.com", "Ops", AllowedTenant, SignInMethod.OwnApp);
        var state = new AppState
        {
            Identities = [identity],
            Tenants = [new TenantContext(Sample.IdentityId, AllowedTenant, "Contoso", TenantSource.Home)],
        };
        using var test = new TestModel(state, online: true, managed: Managed((ManagedKey.ManagedProfiles, Document)));
        var model = test.Model;
        var tenantKey = new TenantKey(Sample.IdentityId, AllowedTenant);
        var roleKey = new RoleKey(Sample.IdentityId, AllowedTenant, new EntraDirectoryScope("role-def", "/"));
        model.State = state;
        model.Roles[tenantKey] = [new EligibleRole(roleKey, "Security Reader", RoleSource.Discovered, RolePolicy.ManualDefault)];
        await model.ResolveManagedTenantsAsync();

        var profile = model.Profiles.Should().ContainSingle().Subject;
        profile.Name.Should().Be("Ops");
        profile.Source.Should().Be(ProfileSource.Managed);
        profile.Entries.Select(e => e.RoleKey).Should().Equal(roleKey);
        model.IsManagedProfile(profile.Id).Should().BeTrue();
        model.ManagedProfileWarnings.Should().BeEmpty();

        // Pinned by the organization: shown as a chip, and it costs the user none of their own pins.
        model.PinnedProfiles.Select(p => p.Id).Should().Equal(profile.Id);
        model.CanPinAnotherProfile.Should().BeTrue();
        model.SetPinned(profile.Id, false).Should().BeFalse();

        model.DeleteProfile(profile.Id);
        model.RenameProfile(profile.Id, "Mine");
        model.RemoveProfileEntry(profile.Id, roleKey);

        model.Profile(profile.Id).Should().NotBeNull();
        model.Profile(profile.Id)!.Name.Should().Be("Ops");
        model.Profile(profile.Id)!.Entries.Should().ContainSingle();
        // Managed profiles are recomputed, never persisted.
        model.State.Profiles.Should().BeEmpty();
    }

    [Fact]
    public void AUserProfileCannotTakeAPublishedProfilesName()
    {
        using var test = new TestModel(managed: Managed((ManagedKey.ManagedProfiles, Document)));
        var model = test.Model;
        model.ManagedProfiles.Select(p => p.Name).Should().Equal("Ops");

        model.SaveProfile("  ops  ", [Sample.EntraKey]).Should().BeNull();
        model.Notice.Should().Be("'Ops' is published by your organization and cannot be changed.");
        model.State.Profiles.Should().BeEmpty();

        var mine = model.SaveProfile("Mine", [Sample.EntraKey])!;
        model.Notice = null;
        // A rename hands the reason to the editor, which shows it next to the name and stays open.
        model.RenameProfile(mine.Id, "OPS").Should().Be("'Ops' is published by your organization and cannot be changed.");

        model.Profile(mine.Id)!.Name.Should().Be("Mine");
        model.Notice.Should().BeNull();
        model.ProfileNameRefusal("oPs").Should().NotBeNull();
    }

    [Fact]
    public async Task AHangingFetchIsBoundedAndLeavesTheCachedDocumentStanding()
    {
        var http = new StubHttpClient();
        http.Hang("GET", "profiles.json");
        using var test = new TestModel(http: http, online: true,
            managed: Managed((ManagedKey.ManagedProfilesUrl, "https://example.com/profiles.json")));
        File.WriteAllText(
            Path.Combine(test.Directory, AppModel.ManagedProfilesCacheFile),
            Document.Replace("Ops", "Cached ops", StringComparison.Ordinal));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await test.Model.RefreshManagedProfilesAsync(force: true);
        stopwatch.Stop();

        // Well under the shared HTTP client's own default timeout, which this deadline pre-empts.
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
        test.Model.ManagedProfileSet.Profiles.Select(p => p.Name).Should().Equal("Cached ops");
        test.Model.ManagedProfileWarnings.Should()
            .Contain(w => w.Contains("ManagedProfilesUrl: timed out after 5 s", StringComparison.Ordinal));
        test.Model.ManagedProfilesFetchedAt.Should().BeNull();
    }

    // MARK: Organization co-branding (design 2026-09-18). Mirrors the macOS AppModelManagedTests.

    [Fact]
    public async Task BrandingIsExposedFromManagedConfiguration()
    {
        using var test = await TestModel.BootstrappedAsync(managed: Managed(
            (ManagedKey.OrganizationName, "Contoso"),
            (ManagedKey.OrganizationTitleStyle, "managedBy"),
            (ManagedKey.OrganizationSupportUrl, "https://help.contoso.com")));

        test.Model.HeaderCaption.Should().Be("Managed by Contoso");
        test.Model.HasHeaderCaption.Should().BeTrue();
        test.Model.FirstRunLine.Should().Be("Provided by Contoso.");
        test.Model.SupportLinkLabel.Should().Be("Get help from Contoso IT");
        test.Model.SupportDestination!.ToString().Should().Be("https://help.contoso.com/");
    }

    [Fact]
    public async Task UnbrandedModelHasNoBranding()
    {
        using var test = await TestModel.BootstrappedAsync();

        test.Model.Branding.Should().BeNull();
        test.Model.HeaderCaption.Should().BeNull();
        test.Model.HasHeaderCaption.Should().BeFalse();
        test.Model.HasFirstRunLine.Should().BeFalse();
        test.Model.HasSupportLink.Should().BeFalse();
    }

    [Fact]
    public async Task NoneStyleKeepsTheSupportLinkButDropsTheCaption()
    {
        using var test = await TestModel.BootstrappedAsync(managed: Managed(
            (ManagedKey.OrganizationName, "Contoso"),
            (ManagedKey.OrganizationTitleStyle, "none"),
            (ManagedKey.OrganizationSupportEmail, "it@contoso.com")));

        test.Model.HasHeaderCaption.Should().BeFalse();
        test.Model.HasFirstRunLine.Should().BeTrue();
        test.Model.SupportDestination!.ToString().Should().Be("mailto:it@contoso.com");
    }

    [Fact]
    public async Task DiagnosticsNamesTheOrganization()
    {
        using var test = await TestModel.BootstrappedAsync(managed: Managed(
            (ManagedKey.OrganizationName, "Contoso"),
            (ManagedKey.OrganizationSupportUrl, "https://help.contoso.com")));

        var text = test.Model.DiagnosticsText();

        text.Should().Contain("Organization: Contoso");
        text.Should().Contain("https://help.contoso.com/");
    }
}
