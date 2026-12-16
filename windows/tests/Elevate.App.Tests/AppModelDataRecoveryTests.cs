using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Auth;
using Elevate.Core.Catalogue;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Networking;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>Package 11: Clear cache and Reset Elevate, against fakes and a temp directory only.</summary>
public class AppModelDataRecoveryTests
{
    private static AppState TwoAccounts() => new()
    {
        Identities = [Sample.Identity(), Sample.Identity("id-2")],
        Tenants = [Sample.Tenant(), Sample.Tenant("id-2")],
        Profiles = [new ActivationProfile(Guid.NewGuid(), "Reader", [new(Sample.EntraKey)], pinned: true)],
        ManualRoles = [new ManualRole(Sample.TenantKey, new EntraDirectoryScope("manual-def", "/"), "Manual role")],
    };

    private static FakeTokenProvider SignedIn(AppState state)
    {
        var tokens = new FakeTokenProvider();
        foreach (var identity in state.Identities)
        {
            tokens.AddIdentity(identity);
        }

        return tokens;
    }

    private static string In(TestModel test, string name) => Path.Combine(test.Directory, name);

    /// <summary>Every owned file plus things that are not Elevate's: an unrelated file, a link out, the CLI's folder.</summary>
    private static (string Sentinel, string Outside, string Cli) Seed(TestModel test)
    {
        foreach (var name in OwnedFiles.Data.Concat(OwnedFiles.Preferences).Where(n => !File.Exists(In(test, n))))
        {
            File.WriteAllText(In(test, name), "old");
        }

        var sentinel = In(test, "notes.txt");
        File.WriteAllText(sentinel, "keep");
        var outside = Path.Combine(Path.GetTempPath(), "elevate-outside-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(outside, "keep");
        File.CreateSymbolicLink(In(test, "linked.json"), outside);
        var cli = Path.Combine(test.Directory, "..", "elevate-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cli);
        File.WriteAllText(Path.Combine(cli, "state.json"), "cli");
        return (sentinel, outside, Path.Combine(cli, "state.json"));
    }

    private static async Task<bool> ResetAsync(AppModel model)
    {
        model.OpenSettings(SettingsSection.General);
        model.OpenResetReview();
        return await model.ConfirmResetAsync(model.ResetInventory);
    }

    // MARK: Review

    [Fact]
    public async Task ReviewCountsComeFromTheSavedState()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts(), tokens: SignedIn(TwoAccounts()));

        test.Model.ResetInventory.Groups.Should().StartWith(["2 accounts and 2 tracked tenants", "1 favorite"]);
    }

    [Fact]
    public async Task CancelBackEscapeAndLeavingChangeNothing()
    {
        var state = TwoAccounts();
        using var test = await TestModel.BootstrappedAsync(state, tokens: SignedIn(state));
        var model = test.Model;
        await test.Model.SavesSettledAsync();
        Seed(test);

        model.OpenSettings(SettingsSection.General);
        model.OpenResetReview();
        model.ResetPhase.Should().Be(ResetPhase.Review);
        model.CancelResetReview();
        model.OpenResetReview();
        model.HandleEscape().Should().BeTrue();
        model.ResetPhase.Should().Be(ResetPhase.None);
        model.OpenResetReview();
        model.OpenSettings(SettingsSection.Accounts);
        model.OpenSettings(SettingsSection.General);
        model.ResetPhase.Should().Be(ResetPhase.None);
        model.OpenResetReview();
        model.PanelClosed();

        (await model.ConfirmResetAsync(model.ResetInventory)).Should().BeFalse("nothing is under review any more");
        OwnedFiles.Data.Should().OnlyContain(n => File.Exists(In(test, n)));
        ResetMarker.Exists(test.Directory).Should().BeFalse();
        model.Identities.Should().HaveCount(2);
    }

    [Fact]
    public async Task AChangedInventoryNeedsANewPressAndADoublePressRunsOnce()
    {
        var state = TwoAccounts();
        using var test = await TestModel.BootstrappedAsync(state, tokens: SignedIn(state));
        var model = test.Model;
        model.OpenSettings(SettingsSection.General);
        model.OpenResetReview();
        var shown = model.ResetInventory;
        model.State.UpsertTenant(Sample.Tenant(tenantId: "tenant-3", name: "Added meanwhile"));

        (await model.ConfirmResetAsync(shown)).Should().BeFalse();
        model.ResetPhase.Should().Be(ResetPhase.Review);
        model.ResetError.Should().Be(AppModel.ResetSummaryChanged);
        File.Exists(test.Store.FilePath).Should().BeTrue();

        var completed = 0;
        model.ResetCompleted += (_, _) => completed += 1;
        var first = model.ConfirmResetAsync(model.ResetInventory);
        var second = model.ConfirmResetAsync(model.ResetInventory);

        (await second).Should().BeFalse();
        (await first).Should().BeTrue();
        completed.Should().Be(1);
    }

    [Fact]
    public async Task ARequestInFlightIsWaitedForThenLeftAloneWhenItDoesNotFinish()
    {
        var state = TwoAccounts();
        using var test = await TestModel.BootstrappedAsync(state, tokens: SignedIn(state));
        var model = test.Model;
        await model.SavesSettledAsync();
        model.InFlight.Add(Sample.EntraKey);
        model.ResetWaitLimit = TimeSpan.FromMilliseconds(300);

        (await ResetAsync(model)).Should().BeFalse();

        model.ResetPhase.Should().Be(ResetPhase.Review);
        model.ResetError.Should().Be(AppModel.RequestInFlightNotice);
        File.Exists(test.Store.FilePath).Should().BeTrue();
        ResetMarker.Exists(test.Directory).Should().BeFalse();
    }

    // MARK: Reset

    [Fact]
    public async Task ResetRemovesOwnedDataOnlyAndLeavesOthersUntouched()
    {
        var state = TwoAccounts();
        var tokens = SignedIn(state);
        using var test = await TestModel.BootstrappedAsync(state, tokens: tokens);
        var model = test.Model;
        await model.SavesSettledAsync();
        var (sentinel, outside, cli) = Seed(test);
        test.Startup.Set(true);
        test.HotKeys.Register(new HotKeyBinding(HotKeyBinding.ModControl, 0x45, "Ctrl+E"));
        var completed = false;
        model.ResetCompleted += (_, _) => completed = true;

        (await ResetAsync(model)).Should().BeTrue();

        completed.Should().BeTrue();
        model.ResetPhase.Should().Be(ResetPhase.None);
        OwnedFiles.Data.Concat(OwnedFiles.Preferences).Should().OnlyContain(n => !File.Exists(In(test, n)));
        ResetMarker.Exists(test.Directory).Should().BeFalse();
        tokens.StoredIdentities.Should().BeEmpty();
        tokens.InteractiveCalls.Should().BeEmpty();
        test.TokenCacheReleases.Should().Be(1);
        test.Notifier.Cleared.Should().Be(1);
        test.Startup.IsEnabled.Should().BeFalse();
        test.HotKeys.Registered.Should().BeNull();
        File.ReadAllText(sentinel).Should().Be("keep");
        File.ReadAllText(outside).Should().Be("keep");
        File.ReadAllText(cli).Should().Be("cli");
        new FileInfo(In(test, "linked.json")).LinkTarget.Should().Be(outside);
        Directory.Exists(test.Directory).Should().BeTrue("the folder itself is never removed");
    }

    [Fact]
    public async Task LateWritesAfterAResetDoNotBringFilesBack()
    {
        var state = TwoAccounts();
        using var test = await TestModel.BootstrappedAsync(state, tokens: SignedIn(state));
        var model = test.Model;
        await ResetAsync(model);

        model.State.UpsertTenant(Sample.Tenant(tenantId: "late"));
        model.Persist();
        model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Late")];
        model.SaveRolesCache();
        model.Settings.PanelWidth = 700;
        test.Store.Save(new AppState());
        await model.RefreshAllAsync();
        await model.CheckForUpdatesAsync(force: true);
        await model.SavesSettledAsync();

        OwnedFiles.Data.Concat(OwnedFiles.Preferences).Should().OnlyContain(n => !File.Exists(In(test, n)));
        test.Http.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task AnUnwritableMarkerStopsBeforeAnythingIsDeleted()
    {
        var state = TwoAccounts();
        var tokens = SignedIn(state);
        using var test = await TestModel.BootstrappedAsync(state, tokens: tokens);
        await test.Model.SavesSettledAsync();
        Seed(test);
        // A folder where the marker's temp file goes: the write fails.
        Directory.CreateDirectory(In(test, ResetMarker.FileName + ".tmp"));

        (await ResetAsync(test.Model)).Should().BeFalse();

        test.Model.ResetError.Should().Be(AppModel.ResetNotStarted);
        OwnedFiles.Data.Concat(OwnedFiles.Preferences).Should().OnlyContain(n => File.Exists(In(test, n)));
        tokens.StoredIdentities.Should().HaveCount(2);
        test.Notifier.Cleared.Should().Be(0);
    }

    [Fact]
    public async Task AFailedStepIsReportedTruthfullyAndRetryRunsOnlyWhatIsLeft()
    {
        var state = TwoAccounts();
        var tokens = new StickyTokens(SignedIn(state));
        using var test = await TestModel.BootstrappedAsync(state, tokens: tokens);
        var model = test.Model;
        await model.SavesSettledAsync();
        Seed(test);

        await ResetAsync(model);

        model.ResetPhase.Should().Be(ResetPhase.Incomplete);
        model.IsResetting.Should().BeTrue();
        model.ResetReport!.Cleared.Should().Equal("Expiry alerts", "Shortcut and start at sign-in");
        model.ResetReport.Remaining.Should().Equal("Saved sign-ins", "Accounts, profiles, history and cached data", "Preferences and app registration settings");
        // Credentials failed, so the metadata they need stays for the retry.
        File.Exists(test.Store.FilePath).Should().BeTrue();
        File.Exists(In(test, "settings.json")).Should().BeTrue();
        ResetMarker.Read(test.Directory)![ResetStep.Notifications].Should().Be(ResetStepStatus.Done);

        tokens.Fail = false;
        await model.RetryResetAsync();

        model.ResetPhase.Should().Be(ResetPhase.None);
        test.Notifier.Cleared.Should().Be(1, "a done step is not run again");
        OwnedFiles.Data.Should().OnlyContain(n => !File.Exists(In(test, n)));
        ResetMarker.Exists(test.Directory).Should().BeFalse();
    }

    [Fact]
    public async Task SomethingNotOwnedInPlaceOfAFileIsLeftAndExplained()
    {
        var state = TwoAccounts();
        using var test = await TestModel.BootstrappedAsync(state, tokens: SignedIn(state));
        await test.Model.SavesSettledAsync();
        var outside = Path.Combine(Path.GetTempPath(), "elevate-outside-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(outside, "keep");
        File.CreateSymbolicLink(In(test, "state.json.bak"), outside);

        await ResetAsync(test.Model);

        test.Model.ResetPhase.Should().Be(ResetPhase.Incomplete);
        test.Model.ResetReport!.Remedy.Should().Be(AppModel.OwnershipRemedy);
        test.Model.ResetReport.Remaining.Should().Equal("Accounts, profiles, history and cached data");
        File.ReadAllText(outside).Should().Be("keep");
        File.Exists(test.Store.FilePath).Should().BeFalse("the other files went");
        ResetMarker.Exists(test.Directory).Should().BeTrue();
    }

    [Theory]
    [InlineData(ResetStep.StopWork)]
    [InlineData(ResetStep.Credentials)]
    [InlineData(ResetStep.Notifications)]
    [InlineData(ResetStep.Integrations)]
    [InlineData(ResetStep.Files)]
    [InlineData(ResetStep.Preferences)]
    public async Task AKillAfterAnyStepResumesBeforeNormalStartupAndNoDataReturns(ResetStep last)
    {
        var state = TwoAccounts();
        var directory = Path.Combine(Path.GetTempPath(), "elevate-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var tokens = SignedIn(state);
        // What the killed process got through, as its marker records it, and the files it left.
        var steps = ResetMarker.Fresh();
        foreach (var step in Enum.GetValues<ResetStep>().Where(s => s <= last))
        {
            steps[step] = ResetStepStatus.Done;
        }

        if (last < ResetStep.Files)
        {
            new AppStateStore(directory).Save(state);
            foreach (var name in OwnedFiles.Data.Where(n => n != "state.json"))
            {
                File.WriteAllText(Path.Combine(directory, name), "old");
            }
        }

        if (last < ResetStep.Preferences)
        {
            File.WriteAllText(Path.Combine(directory, "settings.json"), "{\"panelWidth\":700}");
        }

        ResetMarker.Write(directory, steps);
        using var relaunched = new TestModel(tokens: tokens, directory: directory, online: true);
        var completed = false;
        relaunched.Model.ResetCompleted += (_, _) => completed = true;

        await relaunched.Model.BootstrapAsync();

        completed.Should().BeTrue();
        relaunched.Model.IsStateLoaded.Should().BeFalse("the state is never loaded while a reset is unfinished");
        relaunched.Http.Requests.Should().BeEmpty("no refresh or managed fetch before recovery");
        ResetMarker.Exists(directory).Should().BeFalse();
        OwnedFiles.Data.Concat(OwnedFiles.Preferences).Should().OnlyContain(n => !File.Exists(Path.Combine(directory, n)));
        if (last < ResetStep.Credentials)
        {
            tokens.StoredIdentities.Should().BeEmpty();
        }

        // Second launch: a normal, empty start.
        using var second = await TestModel.BootstrappedAsync(directory: directory);
        second.Model.Identities.Should().BeEmpty();
        second.Model.Settings.PanelWidth.Should().Be(AppSettings.DefaultPanelWidth);
    }

    [Fact]
    public async Task OrganizationPolicyStillAppliesAfterAReset()
    {
        var managed = ManagedConfiguration.Load(new DictionaryManagedSource(
            new Dictionary<string, object?> { [ManagedKey.ClientId.Name()] = "11111111-1111-1111-1111-111111111111" }, "test policy"));
        var state = TwoAccounts();
        using var test = await TestModel.BootstrappedAsync(state, tokens: SignedIn(state), managed: managed);
        test.Model.ResetInventory.Warnings.Should().Contain(ResetInventory.PolicyNote);
        await ResetAsync(test.Model);

        // The app rebuilds from defaults and the current policy, offline here.
        using var rebuilt = await TestModel.BootstrappedAsync(directory: test.Directory, managed: managed);

        rebuilt.Settings.ClientId.Should().Be(managed.ClientId);
        rebuilt.Settings.IsClientIdManaged.Should().BeTrue();
        rebuilt.Model.Identities.Should().BeEmpty();
    }

    [Fact]
    public async Task UnreadableStateShowsTheSameReviewWithoutCounts()
    {
        using var test = new TestModel();
        File.WriteAllText(test.Store.FilePath, "{broken");
        await test.Model.BootstrapAsync();

        test.Model.StateUnreadable.Should().BeTrue();
        test.Model.ResetInventory.Readable.Should().BeFalse();
        (await ResetAsync(test.Model)).Should().BeTrue();
        File.Exists(test.Store.FilePath + ".bak").Should().BeFalse("the recovery copy goes too");
    }

    // MARK: Clear cache

    private static StubHttpClient EmptyReads(TaskCompletionSource? gate = null)
    {
        var http = new StubHttpClient();
        http.On("GET", "https://", async (_, ct) =>
        {
            if (gate is not null)
            {
                await gate.Task.WaitAsync(ct);
            }

            return new HttpResponseData(200, new Dictionary<string, string>(), "{\"value\":[]}"u8.ToArray());
        });
        return http;
    }

    [Fact]
    public async Task ClearCacheOfflineKeepsEverythingButTheDiscoveredRows()
    {
        var state = TwoAccounts();
        var tokens = SignedIn(state);
        using var test = await TestModel.BootstrappedAsync(state, tokens: tokens, http: EmptyReads());
        var model = test.Model;
        model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Discovered")];
        model.SaveRolesCache();
        await model.SavesSettledAsync();

        await model.ClearCacheAsync();

        model.CacheOutcome.Should().Be(CacheClearOutcome.Offline);
        AppModel.Message(CacheClearOutcome.Offline).Should().Be("Cache cleared. Reconnect to reload roles and policies.");
        File.Exists(In(test, AppModel.RolesCacheFile)).Should().BeFalse();
        model.RolesFor(Sample.TenantKey).Select(r => r.DisplayName).Should().Equal("Manual role");
        model.Identities.Should().HaveCount(2);
        model.State.Profiles.Should().HaveCount(1);
        File.Exists(test.Store.FilePath).Should().BeTrue();
        tokens.StoredIdentities.Should().HaveCount(2);
        test.Http.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ClearCacheOnlineRefreshesSilentlyOnce()
    {
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        var tokens = SignedIn(state);
        using var test = await TestModel.BootstrappedAsync(state, tokens: tokens, http: EmptyReads(), online: true);
        var before = test.Http.Requests.Count;

        await test.Model.ClearCacheAsync();

        tokens.InteractiveCalls.Should().BeEmpty();
        test.Http.Requests.Count.Should().BeGreaterThan(before);
        test.Model.CacheOutcome.Should().BeOneOf(CacheClearOutcome.Refreshed, CacheClearOutcome.Cleared);
        test.Model.RolesReadAt.Should().ContainKey(Sample.TenantKey);
        test.Model.ClearingCache.Should().BeFalse();
    }

    [Fact]
    public async Task ADiskFailureOffersRetry()
    {
        using var test = await TestModel.BootstrappedAsync(TwoAccounts(), tokens: SignedIn(TwoAccounts()));
        // Not a file Elevate owns: it is left, and the outcome says so.
        Directory.CreateDirectory(In(test, AppModel.RolesCacheFile));

        await test.Model.ClearCacheAsync();

        test.Model.CacheOutcome.Should().Be(CacheClearOutcome.Failed);
        AppModel.Message(CacheClearOutcome.Failed).Should().Be("Couldn't clear all cached data.");
        Directory.Delete(In(test, AppModel.RolesCacheFile));
        await test.Model.ClearCacheAsync();
        test.Model.CacheOutcome.Should().Be(CacheClearOutcome.Offline);
    }

    [Fact]
    public async Task ALateRefreshFromBeforeTheClearCannotPutOldRowsBack()
    {
        var gate = new TaskCompletionSource();
        var state = new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };
        using var test = await TestModel.BootstrappedAsync(state, tokens: SignedIn(state), http: EmptyReads(gate));
        var model = test.Model;
        model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Old")];
        model.SaveRolesCache();

        var late = model.RefreshAsync(Sample.TenantKey, interactive: false);
        for (var i = 0; i < 100 && test.Http.Requests.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        await model.ClearCacheAsync();
        gate.SetResult();
        await late;

        model.Roles.Should().NotContainKey(Sample.TenantKey);
        File.Exists(In(test, AppModel.RolesCacheFile)).Should().BeFalse();
    }

    /// <summary>A token cache whose local removal fails until the test lets it succeed.</summary>
    private sealed class StickyTokens(FakeTokenProvider inner) : ITokenProvider
    {
        public bool Fail { get; set; } = true;

        public Task<Identity> SignInAsync(SignInMethod method, CancellationToken ct) => inner.SignInAsync(method, ct);

        public Task SignOutAsync(Identity identity, CancellationToken ct) =>
            Fail ? Task.FromException(new InvalidOperationException("cache unavailable")) : inner.SignOutAsync(identity, ct);

        public Task<IReadOnlyList<Identity>> IdentitiesAsync(CancellationToken ct) => inner.IdentitiesAsync(ct);

        public Task<string> AccessTokenAsync(Identity identity, string tenantId, IReadOnlyList<string> scopes, CancellationToken ct) =>
            inner.AccessTokenAsync(identity, tenantId, scopes, ct);

        public Task<string> AccessTokenAsync(Identity identity, string tenantId, IReadOnlyList<string> scopes, bool forceRefresh, CancellationToken ct) =>
            inner.AccessTokenAsync(identity, tenantId, scopes, forceRefresh, ct);

        public Task<string> AcquireInteractivelyAsync(Identity identity, string tenantId, IReadOnlyList<string> scopes, string? claims, CancellationToken ct) =>
            inner.AcquireInteractivelyAsync(identity, tenantId, scopes, claims, ct);

        public IReadOnlyCollection<string>? GrantedScopes(Identity identity, string tenantId, IReadOnlyList<string> scopes) =>
            inner.GrantedScopes(identity, tenantId, scopes);
    }
}
