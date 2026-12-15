using Elevate.App.Tests.Support;
using Elevate.App.ViewModels;
using Elevate.Core.Storage;
using Elevate.Core.Tests.Support;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>Add account and an account's App registration as pages in Settings → Accounts.</summary>
public class AppModelAccountSetupTests
{
    private static AppState State() => new() { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] };

    [Fact]
    public async Task AddAccountReturnsToWhereItWasOpenedAndKeepsItsDraftOverAReopen()
    {
        using var test = await TestModel.BootstrappedAsync(State());
        var model = test.Model;
        var before = model.PanelContent;
        model.OpenAddAccount();
        model.PanelContent.Should().Be(new PanelContent.Settings());
        model.SettingsTitle.Should().Be("Add account");
        model.AddAccountDraft!.PinnedClientId = "typed";
        model.PanelClosed();
        model.PanelOpened();
        model.AddAccountDraft!.PinnedClientId.Should().Be("typed");
        model.AddAccountDraft.Working = true;
        model.CloseAddAccount();
        model.AddAccountDraft.Should().NotBeNull();
        model.AddAccountDraft!.Working = false;
        while (model.AddAccountDraft is not null)
        {
            model.HandleEscape().Should().BeTrue();
        }

        model.PanelContent.Should().Be(before);
        model.OpenSettings(SettingsSection.Accounts);
        model.OpenAddAccount();
        model.CloseAddAccount();
        model.SettingsTitle.Should().Be("Accounts");
    }

    [Fact]
    public async Task RegistrationPageStaysWhileSigningInAndLeavesOnBack()
    {
        using var test = await TestModel.BootstrappedAsync(State());
        var model = test.Model;
        var id = Sample.Identity().Id;
        model.OpenRegistrationChange(id);
        model.AccountPage.Should().Be(new AccountPage.Registration(id));
        model.RegistrationDraft!.Working = true;
        model.CloseAccountPage();
        model.AccountPage.Should().Be(new AccountPage.Registration(id));
        model.RegistrationDraft.Working = false;
        model.HandleEscape().Should().BeTrue();
        model.PanelContent.Should().NotBe(new PanelContent.Settings());
        model.RegistrationDraft.Should().BeNull();
    }
}
