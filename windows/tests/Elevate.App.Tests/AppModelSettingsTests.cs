using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Catalogue;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>Port of the macOS <c>AppModelSettingsTests</c>.</summary>
public class AppModelSettingsTests
{
    private const string SavedId = "11111111-2222-3333-4444-555555555555";
    private const string NewId = "22222222-2222-3333-4444-555555555555";
    private const string ArmTenants = """
        {"value":[{"tenantId":"tenant-1","displayName":"Contoso","defaultDomain":"contoso.com"},
                  {"tenantId":"t-north","displayName":"North Lab","defaultDomain":"north.example"}]}
        """;

    private static readonly TenantKey One = new("id-1", "tenant-1");

    private static AppState TwoAccounts() => new()
    {
        Identities = [Sample.Identity("id-1"), Sample.Identity("id-2")],
        Tenants = [Sample.Tenant("id-1", "tenant-1"), Sample.Tenant("id-2", "tenant-2", "Fabrikam")],
    };

    /// <summary>Both accounts have a saved sign-in, so bootstrap does not flag them.</summary>
    private static FakeTokenProvider SignedIn()
    {
        var tokens = new FakeTokenProvider();
        tokens.AddIdentity(Sample.Identity("id-1"));
        tokens.AddIdentity(Sample.Identity("id-2"));
        return tokens;
    }

    [Fact]
    public void PastedClientIdKeepsTheOneGuid()
    {
        const string Id = "11111111-2222-3333-4444-555555555555";
        AppSettings.PastedClientId($"\n:\n{Id}").Should().Be(Id);
        AppSettings.PastedClientId($"Application (client) ID : {Id} ").Should().Be(Id);

        // A GUID alone, a partial one, or two of them are left as typed.
        AppSettings.PastedClientId($" {Id} ").Should().Be($" {Id} ");
        AppSettings.PastedClientId("11111111-2222").Should().Be("11111111-2222");
        AppSettings.PastedClientId($"{Id} {Id}").Should().Be($"{Id} {Id}");
    }

    [Fact]
    public async Task SettingsLeavesTheViewUnderneathAlone()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts());
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(One));
        model.SearchQuery = "reader";
        model.SelectMode = true;

        model.OpenSettings(SettingsSection.Accounts);
        model.PanelContent.Should().Be(new PanelContent.Settings());
        model.RolesContent.Should().Be(new PanelContent.Tenant(One));
        // Escape has nothing transient to dismiss here, and must not eat the hidden search.
        model.HandleEscape().Should().BeFalse();
        model.AccountPage = new AccountPage.Discover("id-1");
        model.HandleEscape().Should().BeTrue();
        model.SettingsDiscover.Should().BeNull();
        model.PanelContent.Should().Be(new PanelContent.Settings());

        model.CloseSettings();
        model.PanelContent.Should().Be(new PanelContent.Tenant(One));
        model.SearchQuery.Should().Be("reader");
        model.SelectMode.Should().BeTrue();
    }

    [Fact]
    public async Task AccountPageFromOutsideSettingsBacksOutToTheCaller()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts());
        var model = test.Model;
        model.Select(new PanelSelection.Tenant(One));

        // Identity menu or "No roles" card: one Back step returns to the tenant.
        model.OpenAccountPage(new AccountPage.Discover("id-2"));
        model.PanelContent.Should().Be(new PanelContent.Settings());
        model.SettingsSection.Should().Be(SettingsSection.Accounts);
        model.SettingsDiscover.Should().Be("id-2");
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().Be(new PanelContent.Tenant(One));

        // From within Settings, Back returns to the account list.
        model.OpenSettings(SettingsSection.General);
        model.OpenAccountPage(new AccountPage.AddTenant("id-1"));
        model.SettingsTitle.Should().Be("Add tenant");
        model.CloseAccountPage();
        model.PanelContent.Should().Be(new PanelContent.Settings());
        model.SettingsSection.Should().Be(SettingsSection.Accounts);
        model.SettingsDiscover.Should().BeNull();
    }

    [Fact]
    public async Task SharedAppDisclosureIsOneBackStepInsideSettings()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts());
        var model = test.Model;
        model.OpenSettings(SettingsSection.Registration);
        model.ReviewingSharedApp = true;
        model.SettingsTitle.Should().Be(AppModel.SharedAppTitle);
        model.HandleEscape().Should().BeTrue();
        model.ReviewingSharedApp.Should().BeFalse();
        model.PanelContent.Should().Be(new PanelContent.Settings());
        model.SettingsTitle.Should().Be("App registration");

        // Leaving Settings never brings the page back on the next visit.
        model.ReviewingSharedApp = true;
        model.CloseSettings();
        model.OpenSettings(SettingsSection.Registration);
        model.ReviewingSharedApp.Should().BeFalse();
    }

    [Fact]
    public void OrganizationIsListedOnlyUnderPolicy()
    {
        using var plain = new TestModel();
        plain.Model.SettingsSections.Should().NotContain(SettingsSection.Organization);
        plain.Model.OpenSettings(SettingsSection.Organization);
        plain.Model.SettingsSection.Should().Be(SettingsSection.General);

        var policy = ManagedConfiguration.Load(new DictionaryManagedSource(
            new Dictionary<string, object?> { [ManagedKey.MinimumJustificationLength.Name()] = 12 }, "test policy"));
        using var managed = new TestModel(managed: policy);
        managed.Model.SettingsSections.Should().Contain(SettingsSection.Organization);
    }

    [Fact]
    public async Task AccountSearchKeepsTheParentAccountWithEachMatch()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts());
        var model = test.Model;
        model.SettingsAccounts("").Select(a => a.Identity.Id).Should().Equal("id-1", "id-2");
        var byTenant = model.SettingsAccounts(" fabri ");
        byTenant.Select(a => a.Identity.Id).Should().Equal("id-2");
        byTenant[0].Tenants.Select(t => t.DisplayName).Should().Equal("Fabrikam");
        model.SettingsAccounts("TENANT-1").Select(a => a.Identity.Id).Should().Equal("id-1");
        model.SettingsAccounts(model.Identity("id-2")!.Upn[..6]).Should().NotBeEmpty();
        model.SettingsAccounts("nothing").Should().BeEmpty();
    }

    [Fact]
    public async Task DefaultRegistrationChangeTouchesOnlyAccountsThatFollowIt()
    {
        var pinned = SignInMethod.PinnedApp(NewId);
        var state = new AppState
        {
            Identities = [Sample.Identity("own", SignInMethod.OwnApp), Sample.Identity("pin", pinned), Sample.Identity("cli", SignInMethod.AzureCLI)],
            Tenants = [Sample.Tenant("own"), Sample.Tenant("pin"), Sample.Tenant("cli")],
        };
        var tokens = new FakeTokenProvider();
        tokens.AddIdentity(Sample.Identity("own", SignInMethod.OwnApp));
        tokens.AddIdentity(Sample.Identity("pin", pinned));
        tokens.AddIdentity(Sample.Identity("cli", SignInMethod.AzureCLI));
        using var test = await TestModel.BootstrappedAsync(state, tokens: tokens, ownApp: new FakeOwnAppProvider(),
            ownAppFactory: _ => new FakeOwnAppProvider(), clientId: SavedId, pinning: true);
        var model = test.Model;
        model.DefaultRegistrationAccounts.Select(i => i.Id).Should().Equal("own");

        // Unchanged, malformed, or reviewed against a list that no longer holds: nothing is stored.
        FluentActions.Invoking(() => model.ChangeDefaultRegistration(SavedId.ToUpperInvariant(), ["own"])).Should().Throw<PimException>();
        FluentActions.Invoking(() => model.ChangeDefaultRegistration("not-a-guid", ["own"])).Should().Throw<PimException>();
        FluentActions.Invoking(() => model.ChangeDefaultRegistration($"{{{NewId}}}", ["own"])).Should().Throw<PimException>();
        model.ChangeDefaultRegistration(NewId, []).Should().BeFalse();
        model.Settings.ClientId.Should().Be(SavedId);
        model.NeedsSignIn("own").Should().BeFalse();

        model.ChangeDefaultRegistration($" {NewId} ", ["own"]).Should().BeTrue();
        model.Settings.ClientId.Should().Be(NewId);
        model.NeedsSignIn("own").Should().BeTrue();
        model.NeedsSignIn("pin").Should().BeFalse();
        model.NeedsSignIn("cli").Should().BeFalse();
        model.TenantsFor("own").Should().ContainSingle();
    }

    [Fact]
    public async Task DefaultRegistrationWaitsForRequestsInFlight()
    {
        var pinned = SignInMethod.PinnedApp(NewId);
        var state = new AppState
        {
            Identities = [Sample.Identity("own", SignInMethod.OwnApp), Sample.Identity("pin", pinned)],
            Tenants = [Sample.Tenant("own"), Sample.Tenant("pin")],
        };
        using var test = await TestModel.BootstrappedAsync(state, ownApp: new FakeOwnAppProvider(),
            ownAppFactory: _ => new FakeOwnAppProvider(), clientId: SavedId, pinning: true);
        var model = test.Model;

        // The change clears every account's in-flight state, so a request for an account it does
        // not affect (here the pinned one) would be thrown away: refused until it finishes.
        model.InFlight.Add(Sample.EntraKey);
        model.IsRequestInFlight.Should().BeTrue();
        FluentActions.Invoking(() => model.ChangeDefaultRegistration(NewId, ["own"]))
            .Should().Throw<InvalidOperationException>().WithMessage(AppModel.RequestInFlightNotice);
        model.InFlight.Should().Contain(Sample.EntraKey);
        model.InFlight.Clear();

        model.SignInInFlight.Add("pin");
        FluentActions.Invoking(() => model.ChangeDefaultRegistration(NewId, ["own"])).Should().Throw<InvalidOperationException>();
        model.SignInInFlight.Clear();

        model.DecisionInFlight.Add(new ApprovalKey(new TenantKey("pin", Sample.TenantId), RoleScopeKind.EntraDirectory, "req-1"));
        FluentActions.Invoking(() => model.ChangeDefaultRegistration(NewId, ["own"])).Should().Throw<InvalidOperationException>();
        model.DecisionInFlight.Clear();
        model.Settings.ClientId.Should().Be(SavedId);

        model.ChangeDefaultRegistration(NewId, ["own"]).Should().BeTrue();
        model.Settings.ClientId.Should().Be(NewId);
    }

    [Fact]
    public void ManagedDefaultRegistrationCannotBeChanged()
    {
        var policy = ManagedConfiguration.Load(new DictionaryManagedSource(
            new Dictionary<string, object?> { [ManagedKey.ClientId.Name()] = SavedId }, "test policy"));
        using var test = new TestModel(managed: policy);
        FluentActions.Invoking(() => test.Model.ChangeDefaultRegistration(NewId, [])).Should().Throw<InvalidOperationException>();
        test.Settings.ClientId.Should().Be(SavedId);
    }

    [Fact]
    public async Task TrackingRechecksMembershipAndFailsEachTenantOnItsOwn()
    {
        var http = new StubHttpClient();
        http.On("GET", "management.azure.com/tenants", ArmTenants);
        using var test = await TestModel.BootstrappedAsync(TwoAccounts(), http, online: true, tokens: SignedIn());
        var model = test.Model;

        var failures = await model.TrackDiscoveredAsync("id-1", ["t-north", "t-gone"]);
        failures.Keys.Should().Equal("t-gone");
        // Only the chosen account gains the tenant.
        model.TenantsFor("id-1").Select(t => t.TenantId).Should().BeEquivalentTo(["t-north", "tenant-1"]);
        model.TenantsFor("id-2").Select(t => t.TenantId).Should().Equal("tenant-2");
        // Retrying what failed leaves the tenant that went through as it is.
        (await model.TrackDiscoveredAsync("id-1", ["t-gone"])).Keys.Should().Equal("t-gone");
        model.TenantsFor("id-1").Should().HaveCount(2);
    }

    [Fact]
    public async Task TrackingOfflineFailsEveryTenantAndTracksNothing()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts());
        var failures = await test.Model.TrackDiscoveredAsync("id-1", ["t-north"]);
        failures.Should().Equal(new Dictionary<string, string> { ["t-north"] = AppModel.OfflineDiscoveryMessage });
        test.Model.TenantsFor("id-1").Should().ContainSingle();
    }

    [Fact]
    public async Task AddingATenantTheAccountAlreadyTracksIsRefused()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts(), online: true, tokens: SignedIn());
        var model = test.Model;
        await model.AddTenantAsync("id-1", "aaaaaaaa-0000-0000-0000-000000000001");
        await FluentActions.Invoking(() => model.AddTenantAsync("id-1", "AAAAAAAA-0000-0000-0000-000000000001"))
            .Should().ThrowAsync<PimException>();
        model.TenantsFor("id-1").Should().HaveCount(2);
    }

    [Fact]
    public async Task RemovalNamesWhatElevateHoldsLocally()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts());
        var model = test.Model;
        model.LocalEntries(k => k == One).Should().BeNull();
        var key = Sample.Key(new EntraDirectoryScope("a", "/"), "id-1", "tenant-1");
        model.State.Profiles.Add(new ActivationProfile(Guid.NewGuid(), "P", [new ActivationProfile.Entry(key)]));
        model.State.ManualRoles.Add(new ManualRole(One, key.Scope, "Reader"));
        model.LocalEntries(k => k == One).Should().Be("1 configured role and 1 profile entry");
        model.LocalEntries(k => k.IdentityId == "id-2").Should().BeNull();
    }
}
