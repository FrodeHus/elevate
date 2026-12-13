using Elevate.Core.Managed;
using Elevate.Core.Models;
using FluentAssertions;

namespace Elevate.Core.Tests.Managed;

public class ManagedConfigurationTests
{
    [Fact]
    public void EmptySourceIsEmpty()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>()));

        config.IsEmpty.Should().BeTrue();
        config.ClientId.Should().BeNull();
        config.DisableUpdateCheck.Should().BeFalse();
        config.AllowedSignInMethods.Should().BeNull();
        config.AllowedTenants.Should().BeNull();
        config.PinnedTenants.Should().BeEmpty();
    }

    [Fact]
    public void ClientIdIsValidatedAndLowercased()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ClientId"] = " 11111111-2222-3333-4444-555555555555 ",
        }));
        config.ClientId.Should().Be("11111111-2222-3333-4444-555555555555");
        config.KeysInEffect.Should().Equal(ManagedKey.ClientId);

        var bad = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ClientId"] = "not-a-guid",
        }));
        bad.ClientId.Should().BeNull();
        bad.KeysInEffect.Should().BeEmpty();
        bad.Warnings.Should().ContainSingle(w => w.StartsWith("ClientId:", StringComparison.Ordinal));

        var zero = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ClientId"] = "00000000-0000-0000-0000-000000000000",
        }));
        zero.ClientId.Should().BeNull();
    }

    [Fact]
    public void DisableUpdateCheckAcceptsBoolAndStrings()
    {
        ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?> { ["DisableUpdateCheck"] = true })).DisableUpdateCheck.Should().BeTrue();
        ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?> { ["DisableUpdateCheck"] = "true" })).DisableUpdateCheck.Should().BeTrue();
        ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?> { ["DisableUpdateCheck"] = 1 })).DisableUpdateCheck.Should().BeTrue();

        var off = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?> { ["DisableUpdateCheck"] = false }));
        off.DisableUpdateCheck.Should().BeFalse();
        off.KeysInEffect.Should().Equal(ManagedKey.DisableUpdateCheck);
    }

    [Fact]
    public void AllowedMethodsParseCaseInsensitivelyAndDropUnknown()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["AllowedSignInMethods"] = new[] { "OwnApp", "azurecli", "saml" },
        }));
        config.AllowedSignInMethods.Should().BeEquivalentTo(new[] { SignInMethodKind.OwnApp, SignInMethodKind.AzureCLI });
        config.Warnings.Should().Equal("AllowedSignInMethods: unknown method 'saml' ignored");

        var csv = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["AllowedSignInMethods"] = "ownApp, custom",
        }));
        csv.AllowedSignInMethods.Should().BeEquivalentTo(new[] { SignInMethodKind.OwnApp, SignInMethodKind.Custom });

        var empty = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["AllowedSignInMethods"] = Array.Empty<string>(),
        }));
        empty.AllowedSignInMethods.Should().BeNull();
        empty.KeysInEffect.Should().NotContain(ManagedKey.AllowedSignInMethods);

        var allUnknown = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["AllowedSignInMethods"] = new[] { "saml" },
        }));
        allUnknown.AllowedSignInMethods.Should().BeNull();
    }

    [Fact]
    public void AllowedMethodsRejectNumericStringsAsUnknown()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["AllowedSignInMethods"] = new[] { "0", "ownApp" },
        }));
        config.AllowedSignInMethods.Should().BeEquivalentTo(new[] { SignInMethodKind.OwnApp });
        config.Warnings.Should().Equal("AllowedSignInMethods: unknown method '0' ignored");
    }

    [Fact]
    public void TenantListsKeepEntriesTrimmedAndDeduplicated()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["AllowedTenants"] = new[] { " contoso.com ", "contoso.com", "" },
            ["PinnedTenants"] = new[] { "Fabrikam.com" },
        }));
        config.AllowedTenants.Should().Equal("contoso.com");
        config.PinnedTenants.Should().Equal("fabrikam.com");
        config.KeysInEffect.Should().Equal(ManagedKey.AllowedTenants, ManagedKey.PinnedTenants);
    }

    [Fact]
    public void ProfilesUrlMustBeHttps()
    {
        var ok = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ManagedProfilesUrl"] = "https://example.com/p.json",
        }));
        ok.ManagedProfilesUrl!.AbsoluteUri.Should().Be("https://example.com/p.json");

        var http = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ManagedProfilesUrl"] = "http://example.com/p.json",
        }));
        http.ManagedProfilesUrl.Should().BeNull();
        http.Warnings.Should().Equal("ManagedProfilesUrl: only https URLs are accepted");
    }

    [Fact]
    public void ProfilesDocumentIsKeptRaw()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ManagedProfiles"] = "{\"version\":1,\"profiles\":[]}",
        }));
        config.ManagedProfilesDocument.Should().Be("{\"version\":1,\"profiles\":[]}");
        config.KeysInEffect.Should().Equal(ManagedKey.ManagedProfiles);

        var blank = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ManagedProfiles"] = "  ",
        }));
        blank.ManagedProfilesDocument.Should().BeNull();
    }

    [Fact]
    public void OriginIsRecorded()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ClientId"] = "11111111-2222-3333-4444-555555555555",
        }, origin: "unit"));
        config.Origin.Should().Be("unit");

        ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>(), origin: "unit")).Origin.Should().BeNull();
    }

    // Organization co-branding (design 2026-09-18). Ports the Swift ManagedConfigurationTests.

    [Fact]
    public void BrandingKeysLoad()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = "Contoso",
            ["OrganizationTitleStyle"] = "managedBy",
            ["OrganizationSupportUrl"] = "https://help.contoso.com",
            ["OrganizationSupportEmail"] = "it@contoso.com",
        }));

        config.OrganizationName.Should().Be("Contoso");
        config.OrganizationTitleStyle.Should().Be(OrganizationTitleStyle.ManagedBy);
        config.OrganizationSupportUrl!.ToString().Should().Be("https://help.contoso.com/");
        config.OrganizationSupportEmail.Should().Be("it@contoso.com");
        config.Warnings.Should().BeEmpty();
        config.KeysInEffect.Should().Contain(ManagedKey.OrganizationName);
    }

    [Fact]
    public void OrganizationNameDefaultsToNoStyle()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = "Contoso",
        }));

        config.OrganizationName.Should().Be("Contoso");
        config.OrganizationTitleStyle.Should().BeNull();
    }

    [Fact]
    public void OrganizationNameIsTrimmedAndBoundedAt32()
    {
        ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = "  Contoso  ",
        })).OrganizationName.Should().Be("Contoso");

        ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = new string('a', 32),
        })).OrganizationName.Should().NotBeNull();

        var over = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = new string('a', 33),
        }));
        over.OrganizationName.Should().BeNull();
        over.Warnings.Should().Contain(w => w.Contains("33 characters"));
    }

    [Fact]
    public void BlankOrganizationNameIsRejected()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = "   ",
        }));

        config.OrganizationName.Should().BeNull();
        config.Warnings.Should().ContainSingle();
    }

    [Fact]
    public void TitleStyleIsCaseInsensitiveAndValidated()
    {
        var ok = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = "Contoso",
            ["OrganizationTitleStyle"] = "MANAGEDBY",
        }));
        ok.OrganizationTitleStyle.Should().Be(OrganizationTitleStyle.ManagedBy);

        var bad = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = "Contoso",
            ["OrganizationTitleStyle"] = "sponsoredBy",
        }));
        bad.OrganizationTitleStyle.Should().BeNull();
        bad.Warnings.Should().Contain(w => w.Contains("by, managedBy, none"));
    }

    [Fact]
    public void SupportUrlRejectsNonHttps()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = "Contoso",
            ["OrganizationSupportUrl"] = "http://help.contoso.com",
        }));

        config.OrganizationSupportUrl.Should().BeNull();
        config.Warnings.Should().Contain(w => w.Contains("only https URLs are accepted"));
    }

    [Fact]
    public void SupportEmailIsValidated()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationName"] = "Contoso",
            ["OrganizationSupportEmail"] = "not an email",
        }));

        config.OrganizationSupportEmail.Should().BeNull();
        config.Warnings.Should().ContainSingle();
    }

    [Fact]
    public void BrandingKeysAreIgnoredWithoutAnOrganizationName()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["OrganizationTitleStyle"] = "by",
            ["OrganizationSupportUrl"] = "https://help.contoso.com",
            ["OrganizationSupportEmail"] = "it@contoso.com",
        }));

        config.OrganizationTitleStyle.Should().BeNull();
        config.OrganizationSupportUrl.Should().BeNull();
        config.OrganizationSupportEmail.Should().BeNull();
        config.Warnings.Should().HaveCount(3);
        config.KeysInEffect.Should().BeEmpty();
    }

    [Fact]
    public void UnbrandedConfigurationIsUnchanged()
    {
        var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?>
        {
            ["ClientId"] = "11111111-2222-3333-4444-555555555555",
        }));

        config.OrganizationName.Should().BeNull();
        config.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void MinimumJustificationLengthAcceptsNumbersInRange()
    {
        var fromNumber = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?> { ["MinimumJustificationLength"] = 80 }));
        fromNumber.MinimumJustificationLength.Should().Be(80);
        fromNumber.KeysInEffect.Should().Equal(ManagedKey.MinimumJustificationLength);
        ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?> { ["MinimumJustificationLength"] = "80" }))
            .MinimumJustificationLength.Should().Be(80);

        foreach (var bad in new object[] { 0, 501, "many", -3 })
        {
            var config = ManagedConfiguration.Load(new DictionaryManagedSource(new Dictionary<string, object?> { ["MinimumJustificationLength"] = bad }));
            config.MinimumJustificationLength.Should().Be(0);
            config.IsEmpty.Should().BeTrue();
            config.Warnings.Should().HaveCount(1);
        }
    }

    [Fact]
    public void JustificationFloorAppliesEvenWhenThePolicyAsksForNone()
    {
        ManagedPolicy.JustificationAccepted("", required: false, minimum: 0).Should().BeTrue();
        ManagedPolicy.JustificationAccepted("  ", required: true, minimum: 0).Should().BeFalse();
        ManagedPolicy.JustificationAccepted("short", required: false, minimum: 10).Should().BeFalse();
        ManagedPolicy.JustificationAccepted("  123456789  ", required: true, minimum: 10).Should().BeFalse();
        ManagedPolicy.JustificationAccepted("1234567890", required: false, minimum: 10).Should().BeTrue();
    }
}
