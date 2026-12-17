using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Networking;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

public class AppModelRefreshTests
{
    private static AppState ManualState() => new()
    {
        Identities = [Sample.Identity()],
        Tenants = [Sample.Tenant() with { DiscoveryMode = DiscoveryMode.ManualRoles }],
        ManualRoles =
        [
            new ManualRole(Sample.TenantKey, new EntraDirectoryScope("role-def", "/"), "Global Reader"),
            new ManualRole(Sample.TenantKey, new AzureResourceScope("/subscriptions/s1", "Contributor"), "Contributor"),
        ],
    };

    [Fact]
    public async Task ManualRolesAreListedEvenWhenEveryProviderFails()
    {
        // No own-app provider: every token acquisition fails with "configure a client id".
        using var test = await TestModel.BootstrappedAsync(ManualState(), online: true, tokens: new FailingTokenProvider());
        var model = test.Model;

        model.RolesFor(Sample.TenantKey, PanelTab.Roles).Select(r => r.DisplayName).Should().Equal("Global Reader");
        model.RolesFor(Sample.TenantKey, PanelTab.Azure).Select(r => r.DisplayName).Should().Equal("Contributor");
        model.TenantErrors.Should().ContainKey(Sample.TenantKey);
        model.Busy.Should().BeEmpty();
    }

    [Fact]
    public async Task ARefreshThatNeverAnswersEndsWithAnErrorInsteadOfSpinning()
    {
        var http = new StubHttpClient();
        http.On("GET", "https://", async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseData(599, new Dictionary<string, string>(), []);
        });
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(state, http: http);
        test.Model.RefreshDeadline = TimeSpan.FromMilliseconds(100);

        await test.Model.RefreshAsync(Sample.TenantKey, interactive: false);

        test.Model.Busy.Should().BeEmpty();
        test.Model.TenantErrors[Sample.TenantKey].Should().Contain("timed out");
    }

    [Fact]
    public async Task ASlowRefreshThatKeepsReadingIsNotTimedOut()
    {
        var http = new StubHttpClient();
        http.On("GET", "https://", async (_, ct) =>
        {
            await Task.Delay(20, ct);
            return new HttpResponseData(200, new Dictionary<string, string>(), "{\"value\":[]}"u8.ToArray());
        });
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(state, http: http);
        test.Model.RefreshDeadline = TimeSpan.FromMilliseconds(200);

        var started = System.Diagnostics.Stopwatch.StartNew();
        await test.Model.RefreshAsync(Sample.TenantKey, interactive: false);

        // Longer than the deadline in all, yet never a whole deadline without something read.
        started.Elapsed.Should().BeGreaterThan(test.Model.RefreshDeadline);
        test.Model.TenantErrors.GetValueOrDefault(Sample.TenantKey, string.Empty).Should().NotContain("timed out");
        test.Model.Roles.Should().ContainKey(Sample.TenantKey);
    }

    [Fact]
    public async Task ManualRolesAreListedOffline()
    {
        using var test = await TestModel.BootstrappedAsync(ManualState());
        await test.Model.RefreshAsync(Sample.TenantKey);
        test.Model.RolesFor(Sample.TenantKey, PanelTab.Roles).Should().ContainSingle(r => r.Source == RoleSource.Manual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheRefreshButtonAsksARefusedTenantForGroupsAgain(bool userInitiated)
    {
        var http = new StubHttpClient();
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant() with { GroupsUnavailableReason = "no consent" }] };
        var tokens = new FakeTokenProvider();
        tokens.AddIdentity(Sample.Identity());
        using var test = await TestModel.BootstrappedAsync(state, http: http, online: true, tokens: tokens);

        await test.Model.RefreshAllAsync(userInitiated);

        http.RequestsMatching("privilegedAccess/group").Any().Should().Be(userInitiated);
    }

    [Fact]
    public async Task RefreshOnATenantViewReadsOnlyThatTenant()
    {
        var other = Sample.Tenant(tenantId: "other-tenant", name: "Fabrikam");
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant(), other] };
        using var test = await TestModel.BootstrappedAsync(state);
        var before = test.Model.LastRefresh;

        await test.Model.RefreshAllAsync(userInitiated: true, only: other.Key);

        test.Model.Roles.Should().ContainKey(other.Key);
        test.Model.Roles.Should().NotContainKey(Sample.TenantKey);
        // The timer still owes the other tenants their refresh.
        test.Model.LastRefresh.Should().Be(before);
    }

    [Fact]
    public void TheGroupsOffNoteBlamesConsentOnlyWhenGraphDid()
    {
        var consent = Elevate.App.ViewModels.AppModel.GroupsOffReason(new PimException(PimErrorKind.ConsentRequired), ownApp: true);
        consent.Should().Contain("until an admin consents");
        Elevate.App.ViewModels.AppModel.GroupsOffReason(new PimException(PimErrorKind.Forbidden, "Licence missing."), ownApp: true)
            .Should().Be("PIM for Groups is off in this tenant: Licence missing.");
        // A first-party sign-in keeps the note it had.
        Elevate.App.ViewModels.AppModel.GroupsOffReason(new PimException(PimErrorKind.Forbidden, "x"), ownApp: false).Should().Be(consent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppRolesAreReadUnlessTheTenantRefusedTheGroupPermissions(bool refused)
    {
        var http = new StubHttpClient();
        var tenant = refused ? Sample.Tenant() with { GroupsUnavailableReason = "no consent" } : Sample.Tenant();
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [tenant] };
        var tokens = new FakeTokenProvider();
        tokens.AddIdentity(Sample.Identity());
        using var test = await TestModel.BootstrappedAsync(state, http: http, online: true, tokens: tokens);

        await test.Model.RefreshAsync(Sample.TenantKey);

        http.RequestsMatching("privilegedAccess/appRole").Any().Should().Be(!refused);
    }

    [Fact]
    public async Task DiscoveredRolesWinOverManualOnesAndGetTheirPolicies()
    {
        var http = new StubHttpClient();
        http.On("GET", "/me", """{"id":"principal-1"}""");
        http.On("GET", "roleEligibilitySchedules/filterByCurrentUser", Fixtures.Text("entra-eligible"));
        http.On("GET", "roleAssignmentScheduleInstances", """{"value":[]}""");
        http.On("GET", "roleAssignmentScheduleRequests", """{"value":[]}""");
        http.On("GET", "roleManagementPolicyAssignments", Fixtures.Text("entra-policy"));
        http.On("GET", "management.azure.com", """{"value":[]}""");
        http.On("GET", "privilegedAccess/group", """{"value":[]}""");
        http.On("GET", "privilegedAccess/appRole", """{"value":[]}""");
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        var tokens = new FakeTokenProvider();
        tokens.AddIdentity(Sample.Identity());
        using var test = await TestModel.BootstrappedAsync(state, http: http, online: true, tokens: tokens);
        var model = test.Model;

        var roles = model.RolesFor(Sample.TenantKey, PanelTab.Roles);
        roles.Should().NotBeEmpty();
        roles.Should().OnlyContain(r => r.Source == RoleSource.Discovered);
        roles.Should().BeInAscendingOrder(r => r.DisplayName, StringComparer.Ordinal);
        model.TenantErrors.Should().NotContainKey(Sample.TenantKey);
    }

    /// <summary>What the composite does for an own-app identity when no client id is configured.</summary>
    private sealed class FailingTokenProvider : Elevate.Core.Auth.ITokenProvider
    {
        public Task<Identity> SignInAsync(SignInMethod method, CancellationToken ct) => throw new PimException(PimErrorKind.Unexpected, "Configure a client id in Settings");

        public Task SignOutAsync(Identity identity, CancellationToken ct) => Task.CompletedTask;

        public Task<IReadOnlyList<Identity>> IdentitiesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Identity>>([]);

        public Task<string> AccessTokenAsync(Identity identity, string tenantId, IReadOnlyList<string> scopes, CancellationToken ct) =>
            throw new PimException(PimErrorKind.Unexpected, "Configure a client id in Settings");

        public Task<string> AcquireInteractivelyAsync(Identity identity, string tenantId, IReadOnlyList<string> scopes, string? claims, CancellationToken ct) =>
            throw new PimException(PimErrorKind.Unexpected, "Configure a client id in Settings");
    }
}
