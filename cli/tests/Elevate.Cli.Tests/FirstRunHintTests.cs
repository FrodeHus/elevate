using Elevate.Cli.Commands;
using Elevate.Cli.Tests.Support;
using Elevate.Core.Managed;
using FluentAssertions;
using Xunit;

namespace Elevate.Cli.Tests;

/// <summary>What 'elevate login' offers when the own-app method has no client ID: only permitted choices.</summary>
public class FirstRunHintTests
{
    private static ManagedConfiguration Managed(params (string Key, object? Value)[] pairs) =>
        ManagedConfiguration.Load(new DictionaryManagedSource(pairs.ToDictionary(p => p.Key, p => p.Value), "unit"));

    [Fact]
    public void UnmanagedOffersTheOrganizationAppTheSharedAppAndTheAzureCli()
    {
        using var test = new TestSession();
        var hint = AccountCommands.FirstRunHint(test.Session);
        hint.Should().Contain("client-id <application id>").And.Contain("client-id shared").And.Contain("--method cli");
    }

    [Fact]
    public void ManagedClientIdAndNoOtherMethodPointsAtItOnly()
    {
        using var test = new TestSession(Managed(("ClientId", "11111111-2222-3333-4444-555555555555"),
            ("AllowedSignInMethods", new[] { "ownApp" })));
        var hint = AccountCommands.FirstRunHint(test.Session);
        hint.Should().Contain("Contact your IT team").And.NotContain("client-id").And.NotContain("--method cli");
    }
}
