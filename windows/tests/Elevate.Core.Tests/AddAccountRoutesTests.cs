using Elevate.Core.Models;
using FluentAssertions;
using Xunit;

namespace Elevate.Core.Tests;

public class AddAccountRoutesTests
{
    private static readonly SignInMethod Pin = SignInMethod.PinnedApp("11111111-2222-3333-4444-555555555555");

    private static AddAccountRoutes Routes(bool defaultUsable = false, bool canPin = false, bool cli = false,
        bool powerShell = false, bool custom = false, bool settingsCanHelp = false, bool shared = false) =>
        new(defaultUsable, canPin, cli, powerShell, custom, settingsCanHelp, shared);

    [Fact]
    public void UsableDefaultLeadsAndListsOnlyPermittedAlternatives()
    {
        var all = Routes(defaultUsable: true, canPin: true, cli: true, powerShell: true, custom: true);
        all.Initial().Should().Be(AddAccountScreen.DefaultSignIn);
        all.ShowsOptionsLink.Should().BeTrue();
        all.Alternatives.Should().Equal(AddAccountScreen.AzureCLI, AddAccountScreen.AzurePowerShell, AddAccountScreen.Pinned, AddAccountScreen.Custom);
        Routes(defaultUsable: true, cli: true).Alternatives.Should().Equal(AddAccountScreen.AzureCLI);
    }

    [Fact]
    public void ManagedRegistrationAloneHasNoOptionsLink()
    {
        var managed = Routes(defaultUsable: true);
        managed.Initial().Should().Be(AddAccountScreen.DefaultSignIn);
        managed.ShowsOptionsLink.Should().BeFalse();
        managed.ScreenFor(Pin).Should().BeNull();
    }

    [Fact]
    public void SingleRouteOpensItsOwnScreenWithoutBack()
    {
        Routes(canPin: true).Initial().Should().Be(AddAccountScreen.Pinned);
        Routes(custom: true).Initial().Should().Be(AddAccountScreen.Custom);
        Routes(cli: true).Initial().Should().Be(AddAccountScreen.AzureCLI);
        Routes(powerShell: true).Initial().Should().Be(AddAccountScreen.AzurePowerShell);
        Routes(cli: true).Back(AddAccountScreen.AzureCLI).Should().BeNull();
        Routes(cli: true).ShowsOptionsLink.Should().BeFalse();
    }

    [Fact]
    public void MissingDefaultOpensTheSetupChooserWithTheListBehindIt()
    {
        var routes = Routes(canPin: true, cli: true, settingsCanHelp: true);
        routes.Initial().Should().Be(AddAccountScreen.Setup);
        routes.Back(AddAccountScreen.Setup).Should().BeNull();
        routes.Back(AddAccountScreen.Options).Should().Be(AddAccountScreen.Setup);
        routes.Back(AddAccountScreen.AzureCLI).Should().Be(AddAccountScreen.Options);
        routes.SettingsCanHelp.Should().BeTrue();

        // When Settings cannot help (a managed registration), the list itself opens.
        var managed = Routes(canPin: true, cli: true);
        managed.Initial().Should().Be(AddAccountScreen.Options);
        managed.Back(AddAccountScreen.Options).Should().BeNull();
    }

    [Fact]
    public void NothingPermittedIsBlocked()
    {
        Routes().Initial().Should().Be(AddAccountScreen.Blocked);
        Routes().SettingsCanHelp.Should().BeFalse();
        Routes(settingsCanHelp: true).SettingsCanHelp.Should().BeTrue();
        Routes(defaultUsable: true, settingsCanHelp: true).SettingsCanHelp.Should().BeFalse();
    }

    [Fact]
    public void ValidPreselectionIsHonouredAndForbiddenOneIsNot()
    {
        var routes = Routes(defaultUsable: true, canPin: true, cli: true);
        routes.Initial(SignInMethod.AzureCLI).Should().Be(AddAccountScreen.AzureCLI);
        routes.Initial(Pin).Should().Be(AddAccountScreen.Pinned);
        routes.Initial(SignInMethod.OwnApp).Should().Be(AddAccountScreen.DefaultSignIn);
        routes.ScreenFor(SignInMethod.AzurePowerShell).Should().BeNull();
        routes.Initial(SignInMethod.AzurePowerShell).Should().Be(AddAccountScreen.DefaultSignIn);
        Routes(canPin: true, cli: true).Initial(SignInMethod.OwnApp).Should().Be(AddAccountScreen.Options);
    }

    [Fact]
    public void Backtracking()
    {
        var routes = Routes(defaultUsable: true, cli: true);
        routes.Back(AddAccountScreen.AzureCLI).Should().Be(AddAccountScreen.Options);
        routes.Back(AddAccountScreen.Options).Should().Be(AddAccountScreen.DefaultSignIn);
        routes.Back(AddAccountScreen.DefaultSignIn).Should().BeNull();
    }

    [Fact]
    public void AzureToolsStateTheirLimitBeforeSignIn()
    {
        const string limit = "With this sign-in method, Elevate currently supports Azure resource roles only. Entra roles and PIM for Groups are unavailable.";
        SignInMethod.AzureCLI.LimitationSummary.Should().Be(limit);
        SignInMethod.AzurePowerShell.LimitationSummary.Should().Be(limit);
        AddAccountRoutes.Title(AddAccountScreen.AzureCLI).Should().Be("Azure CLI");
        AddAccountRoutes.Title(AddAccountScreen.AzurePowerShell).Should().Be("Azure PowerShell");
    }

    [Fact]
    public void SharedAppIsASetupChoiceOnlyWhileNoDefaultIsUsable()
    {
        var firstRun = Routes(canPin: true, cli: true, settingsCanHelp: true, shared: true);
        firstRun.OffersSharedApp.Should().BeTrue();
        firstRun.Alternatives.Should().Equal(AddAccountScreen.AzureCLI, AddAccountScreen.Pinned);
        firstRun.Initial().Should().Be(AddAccountScreen.Setup);
        firstRun.Back(AddAccountScreen.SharedApp).Should().Be(AddAccountScreen.Setup);
        var only = Routes(settingsCanHelp: true, shared: true);
        only.Initial().Should().Be(AddAccountScreen.Setup);
        only.Back(AddAccountScreen.SharedApp).Should().Be(AddAccountScreen.Setup);
        Routes(defaultUsable: true, settingsCanHelp: true, shared: true).OffersSharedApp.Should().BeFalse();
        Routes(shared: true).OffersSharedApp.Should().BeFalse();
    }

    [Fact]
    public void EmptyPanelPrecedence()
    {
        var open = Routes(settingsCanHelp: true, shared: true);
        EmptyPanel.Make(false, null, false, open).Should().Be(EmptyPanelKind.Loading);
        EmptyPanel.Make(true, "x", false, open).Should().Be(EmptyPanelKind.StartupError);
        EmptyPanel.Make(true, "x", true, open).Should().Be(EmptyPanelKind.StartupError);
        EmptyPanel.Make(true, null, true, open).Should().BeNull();
        EmptyPanel.Make(true, null, false, open).Should().Be(EmptyPanelKind.Welcome);
        EmptyPanel.Make(true, null, false, Routes(defaultUsable: true)).Should().Be(EmptyPanelKind.Welcome);
        EmptyPanel.Make(true, null, false, Routes(settingsCanHelp: true)).Should().Be(EmptyPanelKind.NeedsSettings);
        EmptyPanel.Make(true, null, false, Routes()).Should().Be(EmptyPanelKind.Unavailable);
    }
}
