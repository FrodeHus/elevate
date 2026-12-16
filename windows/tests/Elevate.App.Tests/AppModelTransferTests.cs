using System.Text;
using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Tests;
using Elevate.Core.Tests.Support;
using Elevate.Core.Transfer;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>Package 12 in the model: Export and Import configuration against temp directories and fake sign-ins only.</summary>
public sealed class AppModelTransferTests : IDisposable
{
    private const string Account = "8de719f0-415c-5906-8322-6c1a7abaf847.c9be0051-eae4-587f-9396-77467d8fac5e";
    private const string Home = "c9be0051-eae4-587f-9396-77467d8fac5e";
    private readonly string _outside = Directory.CreateTempSubdirectory("elevate-exports-").FullName;

    public void Dispose() => Directory.Delete(_outside, recursive: true);

    private string Fixture(string name)
    {
        var path = Path.Combine(_outside, name);
        File.WriteAllBytes(path, ConfigurationTransferTests.Shared(name));
        return path;
    }

    private static async Task Review(AppModel model, string path)
    {
        model.OpenSettings(SettingsSection.General);
        await model.OpenImportFileAsync(path);
    }

    /// <summary>Opens and confirms every open review item, keeping the defaults unless <paramref name="retain"/>.</summary>
    private static void ReviewAll(AppModel model, bool retain = false)
    {
        while (model.Import!.Plan!.NeedsReview)
        {
            model.ReviewNextImportItem();
            if (model.TransferPage == TransferPage.Registration && retain)
            {
                model.Import.Plan.Registrations[model.Import.Item].Choice = RegistrationChoice.Retain;
            }

            model.ContinueImportItem();
        }
    }

    // MARK: Export

    [Fact]
    public async Task ExportWritesBothKindsOutsideStorageAndLeavesSecretsOut()
    {
        using var test = await TestModel.BootstrappedAsync(ConfigurationTransferTests.Seeded());
        var model = test.Model;
        model.OpenSettings(SettingsSection.General);

        model.OpenExport();
        model.TransferPage.Should().Be(TransferPage.Export);
        model.Export!.Summary.Lines.Should().Equal("1 account and 1 tracked tenant", "1 personal profile and 1 favorite", ExportSummary.SettingsLine);
        var plain = Path.Combine(_outside, "Elevate-Configuration.json");
        (await model.SaveExportAsync(plain, null)).Should().BeTrue();
        model.ExportSaved.Should().BeTrue();
        model.ExportSavedEncrypted.Should().BeFalse();

        model.OpenExport();
        var sealedFile = Path.Combine(_outside, "Elevate-Configuration.elevate");
        (await model.SaveExportAsync(sealedFile, ConfigurationTransferTests.Password)).Should().BeTrue();

        var text = File.ReadAllText(plain);
        var decrypted = Encoding.UTF8.GetString(ConfigurationEnvelope.Decrypt(File.ReadAllBytes(sealedFile), ConfigurationTransferTests.Password));
        foreach (var output in new[] { text, decrypted, File.ReadAllText(sealedFile) })
        {
            output.Should().NotContain("SENTINEL");
        }

        ConfigurationReader.Read(File.ReadAllBytes(plain)).Profiles.Should().HaveCount(2);
        Directory.GetFiles(_outside).Should().HaveCount(2, "no temporary file is left behind");
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(plain).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public async Task ExportRefusesAppStorageAndKeepsThePageForRetry()
    {
        using var test = await TestModel.BootstrappedAsync(ConfigurationTransferTests.Seeded());
        var model = test.Model;
        model.OpenSettings(SettingsSection.General);
        model.OpenExport();

        (await model.SaveExportAsync(Path.Combine(test.Directory, "export.json"), null)).Should().BeFalse();

        model.Export!.Error.Should().Be(AppModel.ExportInsideStorage);
        File.Exists(Path.Combine(test.Directory, "export.json")).Should().BeFalse();
        (await model.SaveExportAsync(Path.Combine(_outside, "missing-folder", "export.json"), null)).Should().BeFalse();
        model.Export!.Error.Should().Be(AppModel.ExportFailed);
    }

    [Fact]
    public async Task ExportFromTheResetReviewReturnsToItAndResetLeavesTheFile()
    {
        using var test = await TestModel.BootstrappedAsync(ConfigurationTransferTests.Seeded());
        var model = test.Model;
        model.OpenSettings(SettingsSection.General);
        model.OpenResetReview();

        model.OpenExport();
        model.TransferPage.Should().Be(TransferPage.Export);
        var export = Path.Combine(_outside, "before-reset.elevate");
        (await model.SaveExportAsync(export, "pw")).Should().BeTrue();

        model.TransferPage.Should().Be(TransferPage.None);
        model.ResetPhase.Should().Be(ResetPhase.Review, "saving never chains into the reset");
        model.ResetExportSavedShown.Should().BeTrue();
        File.WriteAllText(Path.Combine(test.Directory, ImportJournal.FileName), "{}");

        (await model.ConfirmResetAsync(model.ResetInventory)).Should().BeTrue();

        model.ResetSucceeded.Should().BeTrue();
        File.Exists(export).Should().BeTrue("customer exports are never cleanup");
        File.Exists(Path.Combine(test.Directory, ImportJournal.FileName)).Should().BeFalse("journals are");
    }

    [Fact]
    public async Task UnreadableStateHasNoExport()
    {
        var directory = Directory.CreateTempSubdirectory("elevate-tests-").FullName;
        File.WriteAllText(Path.Combine(directory, "state.json"), "{ not json");
        using var test = await TestModel.BootstrappedAsync(directory: directory);

        test.Model.CanExport.Should().BeFalse();
        test.Model.OpenSettings(SettingsSection.General);
        test.Model.OpenExport();
        test.Model.Export.Should().BeNull();
    }

    // MARK: Import

    [Fact]
    public async Task SampleImportsDisconnectedAndStaysGatedAcrossRestart()
    {
        var tokens = new FakeTokenProvider();
        var directory = Directory.CreateTempSubdirectory("elevate-tests-").FullName;
        // Not disposed: that would delete the directory the second launch reads.
        var first = await TestModel.BootstrappedAsync(tokens: tokens, directory: directory, online: true);
        {
            var model = first.Model;
            await Review(model, Fixture("sample.json"));
            model.TransferPage.Should().Be(TransferPage.Review);
            model.Import!.Plan!.CanCommit.Should().BeFalse("the custom client needs review");
            (await model.CommitImportAsync()).Should().BeFalse();

            ReviewAll(model);
            (await model.CommitImportAsync()).Should().BeTrue();

            model.TransferPage.Should().Be(TransferPage.Result);
            model.Import!.Connect.Should().Equal(new ConnectItem(Account, NeedsSetup: true));
            model.Import.Result!.Lines.Should().Contain("1 account, 1 tracked tenant, 2 manual roles, 1 personal profile and 1 favorite added.");
            model.NeedsSignIn(Account).Should().BeTrue();
            File.Exists(Path.Combine(directory, ImportJournal.FileName)).Should().BeFalse();
            await model.RefreshAllAsync(userInitiated: false);
            tokens.SilentCalls.Should().BeEmpty();
            tokens.InteractiveCalls.Should().BeEmpty();
            await model.SavesSettledAsync();
            model.Dispose();
        }

        File.ReadAllText(Path.Combine(directory, "state.json")).Should().Contain("\"setupRequired\"");
        using var again = await TestModel.BootstrappedAsync(tokens: tokens, directory: directory, online: true);
        again.Model.NeedsSignIn(Account).Should().BeTrue();
        again.Model.Identities.Single().State.Should().Be(AccountState.SetupRequired);
        tokens.SilentCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task SignInClaimsAnImportedAccountOnlyAsItself()
    {
        var tokens = new FakeTokenProvider();
        using var test = await TestModel.BootstrappedAsync(tokens: tokens);
        var model = test.Model;
        await Review(model, Fixture("sample.json"));
        ReviewAll(model, retain: true);
        (await model.CommitImportAsync()).Should().BeTrue();
        var imported = model.Identities.Single();
        imported.State.Should().Be(AccountState.Disconnected);
        imported.SignInMethod.Should().Be(SignInMethod.Custom("ba65140f-39b7-4dce-8c6d-e57cd32bac13"));

        tokens.NextSignIn = imported with { HomeTenantId = "11111111-1111-1111-1111-111111111111", State = null };
        (await model.RetrySignInAsync(imported)).Should().BeFalse();
        model.Identities.Single().Disconnected.Should().BeTrue();

        tokens.NextSignIn = imported with { State = null };
        (await model.RetrySignInAsync(imported)).Should().BeTrue();
        model.Identities.Single().State.Should().BeNull();
        model.NeedsSignIn(Account).Should().BeFalse();
    }

    [Fact]
    public async Task AnImportedAccountsRolesSaySignInFirstUntilItIsConnected()
    {
        var tokens = new FakeTokenProvider();
        using var test = await TestModel.BootstrappedAsync(tokens: tokens);
        var model = test.Model;
        await Review(model, Fixture("sample.json"));
        ReviewAll(model, retain: true);
        (await model.CommitImportAsync()).Should().BeTrue();
        var key = model.State.Profiles.First().Entries[0].RoleKey;

        model.ActivationSkipReason(key).Should().Be("Sign in to this account first");

        tokens.NextSignIn = model.Identities.Single() with { State = null };
        (await model.RetrySignInAsync(model.Identities.Single())).Should().BeTrue();
        model.ActivationSkipReason(key).Should().NotBe("Sign in to this account first");
    }

    [Fact]
    public async Task EncryptedFileNeedsItsPasswordAndAWrongOneChangesNothing()
    {
        using var test = await TestModel.BootstrappedAsync();
        var model = test.Model;
        await Review(model, Fixture("sample.elevate"));
        model.TransferPage.Should().Be(TransferPage.Unlock);

        await model.UnlockImportAsync("wrong");
        model.TransferPage.Should().Be(TransferPage.Unlock);
        model.Import!.Error.Should().Be(AppModel.UnlockFailed);

        await model.UnlockImportAsync(ConfigurationTransferTests.Password.Normalize(NormalizationForm.FormD));
        model.TransferPage.Should().Be(TransferPage.Review);
        model.Import!.Encrypted.Should().BeTrue();
    }

    [Theory]
    [InlineData("reject-token.json", TransferError.Invalid)]
    [InlineData("reject-history.json", TransferError.Invalid)]
    [InlineData("reject-broken-reference.json", TransferError.BrokenReference)]
    public async Task RejectFixturesWriteNothing(string name, TransferError error)
    {
        using var test = await TestModel.BootstrappedAsync(ConfigurationTransferTests.Seeded());
        await test.Model.SavesSettledAsync();
        var before = File.ReadAllBytes(test.Store.FilePath);
        var settings = File.Exists(test.Settings.FilePath) ? File.ReadAllBytes(test.Settings.FilePath) : null;

        await Review(test.Model, Fixture(name));

        test.Model.TransferPage.Should().Be(TransferPage.Failed);
        test.Model.Import!.Failure.Should().Be(error);
        await test.Model.SavesSettledAsync();
        File.ReadAllBytes(test.Store.FilePath).Should().Equal(before);
        (File.Exists(test.Settings.FilePath) ? File.ReadAllBytes(test.Settings.FilePath) : null).Should().Equal(settings);
        File.Exists(Path.Combine(test.Directory, ImportJournal.FileName)).Should().BeFalse();
    }

    [Fact]
    public async Task AFailedWriteLeavesTheConfigurationIntact()
    {
        using var test = await TestModel.BootstrappedAsync(ConfigurationTransferTests.Seeded());
        var model = test.Model;
        await model.SavesSettledAsync();
        var before = File.ReadAllBytes(test.Store.FilePath);
        await Review(model, Fixture("sample.json"));
        ReviewAll(model);
        // Disk full, in effect: the state's temporary file cannot be created.
        Directory.CreateDirectory(test.Store.FilePath + ".tmp");

        (await model.CommitImportAsync()).Should().BeFalse();

        model.Import!.Error.Should().Be(AppModel.ImportFailed);
        model.TransferPage.Should().Be(TransferPage.Review);
        File.ReadAllBytes(test.Store.FilePath).Should().Equal(before);
        File.Exists(Path.Combine(test.Directory, ImportJournal.FileName)).Should().BeFalse();
        model.Identities.Should().ContainSingle().Which.Disconnected.Should().BeFalse();
    }

    [Fact]
    public async Task AnImportCutShortIsUndoneAtLaunch()
    {
        var directory = Directory.CreateTempSubdirectory("elevate-tests-").FullName;
        var store = new AppStateStore(directory);
        store.Save(ConfigurationTransferTests.Seeded());
        var original = File.ReadAllBytes(store.FilePath);
        ImportJournal.Begin(directory, hideNotificationDetails: false);
        File.WriteAllText(store.FilePath, "{\"identities\":[]}");

        var tokens = new FakeTokenProvider();
        tokens.AddIdentity(ConfigurationTransferTests.Seeded().Identities[0]);
        using var test = await TestModel.BootstrappedAsync(directory: directory, tokens: tokens);

        test.Model.Notice.Should().Be(AppModel.ImportRolledBack);
        test.Model.Identities.Should().ContainSingle();
        File.Exists(Path.Combine(directory, ImportJournal.FileName)).Should().BeFalse();
        await test.Model.SavesSettledAsync();
        File.ReadAllBytes(store.FilePath).Should().Equal(original);
    }

    [Fact]
    public async Task AChangeDuringReviewRebuildsThePreviewInsteadOfWriting()
    {
        using var test = await TestModel.BootstrappedAsync();
        var model = test.Model;
        await Review(model, Fixture("sample.json"));
        ReviewAll(model);
        model.State.Identities.Add(new Identity(Account, "sam@contoso.example", "Sam", Home));
        model.Persist();

        (await model.CommitImportAsync()).Should().BeFalse();

        model.Import!.Updated.Should().BeTrue();
        model.Import.Plan!.AccountCounts.Should().Be(new StatusCounts(0, 1, 0));
        model.TransferPage.Should().Be(TransferPage.Review);
    }

    [Fact]
    public async Task EscapeBacksOutOneLayerAndNeverCommits()
    {
        using var test = await TestModel.BootstrappedAsync();
        var model = test.Model;
        await Review(model, Fixture("sample.json"));
        model.ReviewNextImportItem();
        model.TransferPage.Should().Be(TransferPage.Registration);

        model.HandleEscape().Should().BeTrue();
        model.TransferPage.Should().Be(TransferPage.Review);
        model.Import!.Plan!.Registrations.Single().Reviewed.Should().BeFalse();
        model.HandleEscape().Should().BeTrue();
        model.TransferPage.Should().Be(TransferPage.None);
        model.SettingsSection.Should().Be(SettingsSection.General);
        model.Identities.Should().BeEmpty();
    }

    [Fact]
    public async Task ReimportOffersDoneOnly()
    {
        using var test = await TestModel.BootstrappedAsync();
        var model = test.Model;
        await Review(model, Fixture("sample.json"));
        ReviewAll(model);
        (await model.CommitImportAsync()).Should().BeTrue();
        model.CloseImport();

        await Review(model, Fixture("sample.json"));

        model.Import!.Plan!.HasChanges.Should().BeFalse();
        model.Import.Plan.NeedsReview.Should().BeFalse();
    }
}
