using System.Text;
using System.Text.Json.Nodes;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using Elevate.Core.Transfer;
using FluentAssertions;

namespace Elevate.Core.Tests;

/// <summary>Package 12 file contract: the shared fixtures in shared/configuration-v1, plus native round trips.</summary>
public class ConfigurationTransferTests
{
    public const string Password = "Demo only – blå fjord";
    private const string Account = "8de719f0-415c-5906-8322-6c1a7abaf847.c9be0051-eae4-587f-9396-77467d8fac5e";
    private const string Tenant = "c9be0051-eae4-587f-9396-77467d8fac5e";
    private const string Contributor = "b24988ac-6180-42a0-ab88-20f7382dd24c";
    private const string Sub1 = "/subscriptions/725ae7d5-bd42-5d86-a5e6-f3aabe3fe00d";
    private const string Sub2 = "/subscriptions/e66971d1-1290-5c27-9a7e-72929dd0360c";

    /// <summary>The committed fixtures, copied next to the test assembly; never duplicated in this project.</summary>
    public static byte[] Shared(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "configuration-v1", name));

    private static ImportPolicy Open(AppState? state = null, bool hide = false, string defaultClientId = "", IReadOnlyCollection<string>? managed = null,
        Func<string, bool>? tenantAllowed = null, Func<SignInMethod, bool>? methodAllowed = null, string stamp = "") =>
        new(managed ?? [], methodAllowed ?? (_ => true), tenantAllowed ?? (_ => true), ClientIdManaged: false, CanPin: true, defaultClientId, hide, stamp);

    private static ConfigurationException Rejects(byte[] bytes) =>
        FluentActions.Invoking(() => ConfigurationReader.Read(bytes)).Should().Throw<ConfigurationException>().Which;

    private static byte[] Edit(string fixture, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(Shared(fixture))!.AsObject();
        change(node);
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    // MARK: Fixtures

    [Fact]
    public void SampleJsonReadsAsTheTestMatrixDescribes()
    {
        var config = ConfigurationReader.Read(Shared("sample.json"));

        config.Platform.Should().Be("Windows");
        config.Accounts.Should().ContainSingle().Which.Method.Should().Be(new WireMethod(WireMethodKind.Custom, "ba65140f-39b7-4dce-8c6d-e57cd32bac13"));
        config.Tenants.Should().ContainSingle().Which.DiscoveryMode.Should().Be(DiscoveryMode.ManualRoles);
        config.ManualRoles.Select(m => m.DisplayName).Should().Equal("Contributor", "Contributor");
        config.ManualRoles.Select(m => ((AzureResourceScope)m.Key.Scope).Scope).Should().Equal(Sub1, Sub2);
        config.Profiles.Count(p => !p.IsFavorite).Should().Be(1);
        config.Profiles.Count(p => p.IsFavorite).Should().Be(1);
        var incident = config.Profiles.Single(p => p.Name == "Incident response");
        incident.Entries.Should().HaveCount(5);
        incident.Entries.Select(e => e.Scope.Kind).Distinct().Should().HaveCount(4);
        config.Preferences.Should().Be(new WirePreferences(true, null));
    }

    [Fact]
    public void SampleImportsAsOneDisconnectedAccountWithACustomClientReview()
    {
        var plan = ImportPlan.Build(new AppState(), ConfigurationReader.Read(Shared("sample.json")), Open());

        plan.AccountCounts.Should().Be(new StatusCounts(1, 0, 0));
        plan.TenantCounts.Should().Be(new StatusCounts(1, 0, 0));
        plan.ManualRoleCounts.Should().Be(new StatusCounts(2, 0, 0));
        plan.ProfileCounts.Should().Be(new StatusCounts(1, 0, 0));
        plan.FavoriteCounts.Should().Be(new StatusCounts(1, 0, 0));
        plan.Registrations.Should().ContainSingle().Which.ClientId.Should().Be("ba65140f-39b7-4dce-8c6d-e57cd32bac13");
        plan.NeedsReview.Should().BeTrue();
        plan.CanCommit.Should().BeFalse();

        plan.Registrations[0].Reviewed = true;
        var outcome = plan.Apply(new AppState());

        var identity = outcome.State.Identities.Should().ContainSingle().Which;
        identity.State.Should().Be(AccountState.SetupRequired);
        identity.SignInMethod.Should().Be(SignInMethod.OwnApp, "the client id is kept only on an explicit choice");
        outcome.Connect.Should().Equal(new ConnectItem(Account, NeedsSetup: true));
        outcome.State.Profiles.Single(p => p.Name == "Incident response").Entries.Should().HaveCount(5);
        outcome.State.Profiles.Single(p => p.Name == "Production").Pinned.Should().BeTrue();
        // Stored in this app's form: the ARM definition id the provider matches eligibilities on.
        outcome.State.ManualRoles.Select(m => ((AzureResourceScope)m.Scope).RoleDefinitionId).Should().Equal(
            $"{Sub1}/providers/Microsoft.Authorization/roleDefinitions/{Contributor}",
            $"{Sub2}/providers/Microsoft.Authorization/roleDefinitions/{Contributor}");
        outcome.HideNotificationDetails.Should().BeNull("the device's privacy is kept unless the user opts in");
    }

    [Theory]
    [InlineData(NormalizationForm.FormC)]
    [InlineData(NormalizationForm.FormD)]
    public void SampleElevateDecryptsToTheExactSampleJsonBytes(NormalizationForm form)
    {
        var password = Password.Normalize(form);
        if (form == NormalizationForm.FormD)
        {
            password.Should().NotBe(Password, "the decomposed å must really differ");
        }

        ConfigurationEnvelope.IsEncrypted(Shared("sample.elevate")).Should().BeTrue();
        ConfigurationEnvelope.Decrypt(Shared("sample.elevate"), password).Should().Equal(Shared("sample.json"));
    }

    [Fact]
    public void EncryptingWithTheFixtureSaltAndNonceReproducesTheVector()
    {
        var fixture = JsonNode.Parse(Shared("sample.elevate"))!;
        var salt = Convert.FromBase64String(fixture["salt"]!.GetValue<string>());
        var nonce = Convert.FromBase64String(fixture["nonce"]!.GetValue<string>());

        var mine = JsonNode.Parse(ConfigurationEnvelope.Encrypt(Shared("sample.json"), Password, salt, nonce))!;

        mine["ciphertext"]!.GetValue<string>().Should().Be(fixture["ciphertext"]!.GetValue<string>());
        mine["tag"]!.GetValue<string>().Should().Be(fixture["tag"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("tag")]
    [InlineData("nonce")]
    [InlineData("ciphertext")]
    [InlineData("salt")]
    public void AnotherPasswordOrAnyChangedPartFailsTheSameWay(string? field)
    {
        var file = field is null ? Shared("sample.elevate") : Edit("sample.elevate", node =>
        {
            var bytes = Convert.FromBase64String(node[field]!.GetValue<string>());
            bytes[0] ^= 1;
            node[field] = Convert.ToBase64String(bytes);
        });

        FluentActions.Invoking(() => ConfigurationEnvelope.Decrypt(file, field is null ? "Demo only - blå fjord" : Password))
            .Should().Throw<ConfigurationException>().Which.Error.Should().Be(TransferError.Locked);
    }

    [Theory]
    [InlineData("reject-token.json", TransferError.Invalid)]
    [InlineData("reject-history.json", TransferError.Invalid)]
    [InlineData("reject-broken-reference.json", TransferError.BrokenReference)]
    public void RejectFixturesFail(string name, TransferError error) => Rejects(Shared(name)).Error.Should().Be(error);

    // MARK: Invalid input

    [Fact]
    public void UnsupportedVersionSaysSo() =>
        Rejects(Edit("sample.json", n => n["version"] = 2)).Error.Should().Be(TransferError.UnsupportedVersion);

    [Fact]
    public void EncryptedUnsupportedVersionSaysSo() =>
        FluentActions.Invoking(() => ConfigurationEnvelope.Decrypt(Edit("sample.elevate", n => n["version"] = 2), Password))
            .Should().Throw<ConfigurationException>().Which.Error.Should().Be(TransferError.UnsupportedVersion);

    public static TheoryData<string> InvalidEdits => new()
    {
        "duplicate", "extraNested", "url", "traversal", "unknownMethod", "upperGuid", "badDate", "emptyProfile", "missing", "bom", "deep", "pinnedWithoutId", "duplicateEntry",
    };

    [Theory]
    [MemberData(nameof(InvalidEdits))]
    public void InvalidFilesAreRefusedBeforeAnythingIsBuilt(string edit)
    {
        var text = Encoding.UTF8.GetString(Shared("sample.json"));
        byte[] bytes = edit switch
        {
            "duplicate" => Encoding.UTF8.GetBytes(text.Replace("\"platform\": \"Windows\",", "\"platform\": \"Windows\", \"platform\": \"macOS\",")),
            "extraNested" => Edit("sample.json", n => n["profiles"]![0]!["entries"]![0]!["scope"]!["note"] = "x"),
            "url" => Edit("sample.json", n => n["manualRoles"]![0]!["key"]!["scope"]!["scope"] = "https://management.azure.com/subscriptions/x"),
            "traversal" => Edit("sample.json", n => n["manualRoles"]![0]!["key"]!["scope"]!["scope"] = "/subscriptions/../x"),
            "unknownMethod" => Edit("sample.json", n => n["accounts"]![0]!["method"] = new JsonObject { ["kind"] = "deviceCode" }),
            "upperGuid" => Edit("sample.json", n => n["tenants"]![0]!["tenantId"] = Tenant.ToUpperInvariant()),
            "badDate" => Edit("sample.json", n => n["exportedAt"] = "yesterday"),
            "emptyProfile" => Edit("sample.json", n => n["profiles"]![0]!["entries"] = new JsonArray()),
            "missing" => Edit("sample.json", n => n.Remove("preferences")),
            "bom" => [0xEF, 0xBB, 0xBF, .. Shared("sample.json")],
            "deep" => Encoding.UTF8.GetBytes(text.Replace("\"platform\": \"Windows\",", "\"platform\": \"Windows\", \"x\": " + new string('[', 30) + new string(']', 30) + ",")),
            "pinnedWithoutId" => Edit("sample.json", n => n["accounts"]![0]!["method"] = new JsonObject { ["kind"] = "pinnedApp" }),
            _ => Edit("sample.json", n => n["profiles"]![1]!["entries"]!.AsArray().Add(n["profiles"]![1]!["entries"]![0]!.DeepClone())),
        };

        Rejects(bytes).Error.Should().Be(edit is "bom" or "deep" ? TransferError.NotConfiguration : TransferError.Invalid);
    }

    [Fact]
    public void OversizeIsRefusedUnread() =>
        Rejects(new byte[ConfigurationV1.MaxPlaintextBytes + 1]).Error.Should().Be(TransferError.TooLarge);

    [Theory]
    [InlineData("salt", "AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("nonce", "EBESExQVFhcYGRo")]
    [InlineData("tag", "not base64!")]
    public void MalformedBase64IsInvalidNotLocked(string field, string value) =>
        FluentActions.Invoking(() => ConfigurationEnvelope.Decrypt(Edit("sample.elevate", n => n[field] = value), Password))
            .Should().Throw<ConfigurationException>().Which.Error.Should().Be(TransferError.Invalid);

    [Fact]
    public void APlaintextFileIsNotTakenForAnEncryptedOne()
    {
        ConfigurationEnvelope.IsEncrypted(Shared("sample.json")).Should().BeFalse();
        FluentActions.Invoking(() => ConfigurationEnvelope.Decrypt(Shared("sample.json"), Password))
            .Should().Throw<ConfigurationException>().Which.Error.Should().Be(TransferError.NotConfiguration);
    }

    // MARK: Export

    /// <summary>A state seeded with everything an export must leave out.</summary>
    public static AppState Seeded()
    {
        var sub = $"{Sub1}/providers/Microsoft.Authorization/roleDefinitions/{Contributor}";
        var azure = new RoleKey(Account, Tenant, new AzureResourceScope(Sub1 + "/resourceGroups/rg-Prod/providers/Microsoft.Web/sites/app", sub));
        var group = new RoleKey(Account, Tenant, new GroupScope("7b800ada-ccb4-5161-b448-4eb7ed14fb08", GroupAccess.Owner));
        var state = new AppState
        {
            Identities = [new Identity(Account, "sam@contoso.example", "Sam", Tenant, SignInMethod.Custom("ba65140f-39b7-4dce-8c6d-e57cd32bac13"))],
            Tenants = [new TenantContext(Account, Tenant, "Contoso", TenantSource.Home, DiscoveryMode.ManualRoles,
                PrincipalObjectId: "SENTINEL-principal", LastDiscoveryError: "SENTINEL-error", AzureUnavailableReason: "SENTINEL-azure")],
            ManualRoles = [new ManualRole(new TenantKey(Account, Tenant), azure.Scope, "Website Contributor"),
                // Saved by role name: v1 cannot express it, so it is left out, not guessed.
                new ManualRole(new TenantKey(Account, Tenant), new AzureResourceScope(Sub2, "Reader"), "Reader")],
            Profiles =
            [
                new ActivationProfile(Guid.NewGuid(), "Prod", [new(azure, TimeSpan.FromMinutes(77)), new(group)], "SENTINEL-justification", pinned: false),
                new ActivationProfile(Guid.NewGuid(), "Owner", [new(group)], "SENTINEL-justification-2", pinned: true),
                new ActivationProfile(Guid.NewGuid(), "SENTINEL-managed", [new(group)]) { Source = ProfileSource.Managed },
            ],
            Memory = [new RoleMemory(azure, "SENTINEL-memory", TimeSpan.FromMinutes(55))],
        };
        state.RoleUsage = state.RoleUsage.MarkUsed(azure, direct: true, DateTimeOffset.UtcNow);
        return state;
    }

    [Fact]
    public void ExportCarriesTheAllowlistOnly()
    {
        var (config, summary) = ConfigurationExport.Build(Seeded(), hideNotificationDetails: false, personalClientId: null, DateTimeOffset.UtcNow);
        var plain = ConfigurationWriter.Write(config);
        var text = Encoding.UTF8.GetString(plain);
        var decrypted = Encoding.UTF8.GetString(ConfigurationEnvelope.Decrypt(ConfigurationEnvelope.Encrypt(plain, "pw"), "pw"));

        foreach (var output in new[] { text, decrypted })
        {
            output.Should().NotContain("SENTINEL").And.NotContain("4620").And.NotContain("3300").And.NotContain("lastDuration").And.NotContain("justification").And.NotContain("usage");
        }

        summary.Should().Be(new ExportSummary(1, 1, 1, 1, Skipped: 1));
        config.Profiles.Select(p => p.Name).Should().Equal("Prod", "Owner");
        config.Accounts[0].Method.Should().Be(new WireMethod(WireMethodKind.Custom, "ba65140f-39b7-4dce-8c6d-e57cd32bac13"));
        // The full ARM path, resource group and suffix included, spelled as stored.
        ((AzureResourceScope)config.ManualRoles.Single().Key.Scope).Should().Be(
            new AzureResourceScope(Sub1 + "/resourceGroups/rg-Prod/providers/Microsoft.Web/sites/app", Contributor));
    }

    [Fact]
    public void ManagedDefaultIsExportedAsOwnAppWithoutItsId()
    {
        var state = new AppState { Identities = [new Identity(Account, "sam@contoso.example", "Sam", Tenant, SignInMethod.OwnApp)] };

        var (config, _) = ConfigurationExport.Build(state, true, personalClientId: null, DateTimeOffset.UtcNow);

        config.Accounts[0].Method.Should().Be(new WireMethod(WireMethodKind.OwnApp));
        config.Preferences.PersonalClientId.Should().BeNull();
    }

    [Fact]
    public void NativeRoundTripPreservesValuesAndExactScopes()
    {
        var (config, _) = ConfigurationExport.Build(Seeded(), true, "AAAAAAAA-1111-2222-3333-444444444444", DateTimeOffset.UtcNow);

        var read = ConfigurationReader.Read(ConfigurationWriter.Write(config));

        read.Accounts.Should().Equal(config.Accounts);
        read.Tenants.Should().Equal(config.Tenants);
        read.ManualRoles.Should().Equal(config.ManualRoles);
        read.Profiles.Select(p => (p.Id, p.Name, p.Pinned)).Should().Equal(config.Profiles.Select(p => (p.Id, p.Name, p.Pinned)));
        read.Profiles.Zip(config.Profiles).Should().OnlyContain(z => z.First.Entries.SequenceEqual(z.Second.Entries));
        read.Preferences.Should().Be(new WirePreferences(true, "aaaaaaaa-1111-2222-3333-444444444444"));
    }

    [Fact]
    public void TwoEncryptedExportsDifferInSaltNonceAndCiphertext()
    {
        var plain = Shared("sample.json");
        var a = JsonNode.Parse(ConfigurationEnvelope.Encrypt(plain, Password))!;
        var b = JsonNode.Parse(ConfigurationEnvelope.Encrypt(plain, Password))!;

        foreach (var field in new[] { "salt", "nonce", "ciphertext" })
        {
            a[field]!.GetValue<string>().Should().NotBe(b[field]!.GetValue<string>());
        }
    }

    [Fact]
    public void SuggestedNamesUseTheLocalDateOnly() =>
        ConfigurationExport.SuggestedFileName(new DateTime(2026, 12, 16), encrypted: true).Should().Be("Elevate-Configuration-2026-12-16.elevate");

    // MARK: Merge

    private static AppState Imported(byte[] file, AppState? state = null)
    {
        var plan = ImportPlan.Build(state ?? new AppState(), ConfigurationReader.Read(file), Open());
        foreach (var r in plan.Registrations)
        {
            r.Reviewed = true;
        }

        return plan.Apply(state ?? new AppState()).State;
    }

    [Fact]
    public void ReimportingIsIdempotent()
    {
        var once = Imported(Shared("sample.json"));

        var again = ImportPlan.Build(once, ConfigurationReader.Read(Shared("sample.json")), Open());

        again.HasChanges.Should().BeFalse();
        again.NeedsReview.Should().BeFalse();
        again.AccountCounts.Should().Be(new StatusCounts(0, 1, 0));
        again.ProfileCounts.Should().Be(new StatusCounts(0, 1, 0));
        again.Apply(once).State.Should().Be(once);
    }

    [Fact]
    public void ExportThenImportOnAnEmptyDeviceReproducesTheConfiguration()
    {
        var (config, _) = ConfigurationExport.Build(Seeded(), false, null, DateTimeOffset.UtcNow);
        var state = Imported(ConfigurationWriter.Write(config));

        var (back, _) = ConfigurationExport.Build(state, false, null, DateTimeOffset.UtcNow);

        back.ManualRoles.Should().Equal(config.ManualRoles);
        back.Profiles.Select(p => p.Entries).Should().BeEquivalentTo(config.Profiles.Select(p => p.Entries), o => o.WithStrictOrdering());
    }

    private static (AppState State, ActivationProfile Existing) DeviceWithIncidentProfile(string scope = "/subscriptions/00000000-0000-0000-0000-000000000001")
    {
        var state = Imported(Shared("sample.json"));
        var existing = state.Profiles.Single(p => p.Name == "Incident response");
        state.RemoveProfile(existing.Id);
        var mine = new ActivationProfile(Guid.NewGuid(), "incident response ", [new(WireRoles.ToDevice(new RoleKey(Account, Tenant, new AzureResourceScope(scope, Contributor))))], "SENTINEL", pinned: false);
        state.Profiles.Add(mine);
        return (state, mine);
    }

    [Fact]
    public void SameNameDifferentSubscriptionNeedsReviewAndDefaultsToKeep()
    {
        var (state, mine) = DeviceWithIncidentProfile();
        var plan = ImportPlan.Build(state, ConfigurationReader.Read(Shared("sample.json")), Open());

        var conflict = plan.Conflicts.Should().ContainSingle().Which;
        conflict.Target.Should().BeSameAs(mine);
        conflict.Choice.Should().Be(ProfileChoice.Keep);
        conflict.Reason.Should().Be("Same name, different number of roles.");
        conflict.CanReplace.Should().BeTrue();
        plan.CanCommit.Should().BeFalse();

        conflict.Reviewed = true;
        var kept = plan.Apply(state).State;
        kept.Profile(mine.Id).Should().Be(mine);
        kept.Profiles.Count(p => p.Name.Trim().Equals("incident response", StringComparison.OrdinalIgnoreCase)).Should().Be(1);
    }

    [Fact]
    public void ReplaceKeepsTheTargetIdAndDropsItsHistory()
    {
        var (state, mine) = DeviceWithIncidentProfile();
        var plan = ImportPlan.Build(state, ConfigurationReader.Read(Shared("sample.json")), Open());
        var conflict = plan.Conflicts.Single();
        conflict.Choice = ProfileChoice.Replace;
        conflict.Reviewed = true;

        var replaced = plan.Apply(state);

        var profile = replaced.State.Profile(mine.Id)!;
        profile.Entries.Should().HaveCount(5);
        profile.LastJustification.Should().BeNull();
        replaced.Result.Replaced.Should().Be(1);
        state.Profile(mine.Id)!.Entries.Should().HaveCount(1, "the plan applies to a copy");
    }

    [Fact]
    public void SaveAsAddsAFreshIdUnderAUniqueName()
    {
        var (state, mine) = DeviceWithIncidentProfile();
        var plan = ImportPlan.Build(state, ConfigurationReader.Read(Shared("sample.json")), Open());
        var conflict = plan.Conflicts.Single();
        conflict.Choice = ProfileChoice.SaveAs;
        conflict.SaveAsName.Should().Be("Incident response (imported)");
        conflict.Reviewed = true;
        conflict.SaveAsName = "Production";
        plan.CanCommit.Should().BeFalse("the name is taken");
        conflict.SaveAsName = "Incident response (imported)";

        var outcome = plan.Apply(state);

        var copy = outcome.State.Profiles.Single(p => p.Name == "Incident response (imported)");
        copy.Id.Should().NotBe(mine.Id).And.NotBe(Guid.Parse("94eb438f-8d53-5a13-84ad-886335fc0d30"));
        outcome.Result.Renamed.Should().Be(1);
        // Importing the same file again finds the copy and does not multiply it.
        ImportPlan.Build(outcome.State, ConfigurationReader.Read(Shared("sample.json")), Open()).Conflicts.Should().BeEmpty();
    }

    [Fact]
    public void IdAndNameAtDifferentTargetsAllowOnlyKeepOrSaveAs()
    {
        var (state, _) = DeviceWithIncidentProfile();
        state.Profiles.Add(new ActivationProfile(Guid.Parse("94eb438f-8d53-5a13-84ad-886335fc0d30"), "Other", [new(new RoleKey(Account, Tenant, new GroupScope("7b800ada-ccb4-5161-b448-4eb7ed14fb08", GroupAccess.Owner)))]));

        var plan = ImportPlan.Build(state, ConfigurationReader.Read(Shared("sample.json")), Open());

        plan.Conflicts.Should().ContainSingle().Which.CanReplace.Should().BeFalse();
    }

    [Fact]
    public void ManagedNamesAreReserved()
    {
        var plan = ImportPlan.Build(new AppState(), ConfigurationReader.Read(Shared("sample.json")), Open(managed: ["PRODUCTION"]));

        var conflict = plan.Conflicts.Should().ContainSingle().Which;
        conflict.Wire.Name.Should().Be("Production");
        conflict.CanReplace.Should().BeFalse();
        conflict.Reason.Should().Be(ImportPlan.ManagedName);
    }

    [Fact]
    public void ManagedIdsAreReserved()
    {
        var file = ConfigurationReader.Read(Shared("sample.json"));
        var production = file.Profiles.Single(p => p.Name == "Production");
        var plan = ImportPlan.Build(new AppState(), file, Open() with { ManagedProfileIds = [production.Id] });

        var conflict = plan.Conflicts.Should().ContainSingle().Which;
        conflict.Wire.Id.Should().Be(production.Id);
        conflict.CanReplace.Should().BeFalse();
        conflict.Reason.Should().Be(ImportPlan.ManagedName);
    }

    [Fact]
    public void PinOverflowMustBeResolvedAndExistingPinsStay()
    {
        var state = new AppState
        {
            Profiles = [.. Enumerable.Range(0, ProfilePins.Limit).Select(i =>
                new ActivationProfile(Guid.NewGuid(), $"Pin {i}", [new(new RoleKey("x", Tenant, new GroupScope($"00000000-0000-0000-0000-00000000000{i}", GroupAccess.Member)))], pinned: true))],
        };
        var plan = ImportPlan.Build(state, ConfigurationReader.Read(Shared("sample.json")), Open());
        plan.Registrations[0].Reviewed = true;

        plan.PinOverflow.Should().BeTrue();
        plan.CanCommit.Should().BeFalse();
        plan.Profiles.Single(p => p.Wire.Pinned).Pin = false;

        var outcome = plan.Apply(state).State;
        outcome.PinnedProfiles.Should().HaveCount(ProfilePins.Limit);
        outcome.Profiles.Single(p => p.Name == "Production").Pinned.Should().BeFalse();
    }

    [Fact]
    public void ABlockedTenantBlocksItsProfilesWhole()
    {
        var plan = ImportPlan.Build(new AppState(), ConfigurationReader.Read(Shared("sample.json")), Open(tenantAllowed: _ => false));

        plan.Tenants.Single().Status.Should().Be(ImportStatus.Blocked);
        plan.Profiles.Should().OnlyContain(p => p.Status == ImportStatus.Blocked);
        plan.ManualRoles.Should().OnlyContain(m => m.Status == ImportStatus.Blocked);
    }

    [Fact]
    public void AnAccountWithAnotherHomeTenantIsNotClaimed()
    {
        var state = new AppState { Identities = [new Identity(Account, "sam@contoso.example", "Sam", "11111111-1111-1111-1111-111111111111")] };

        var plan = ImportPlan.Build(state, ConfigurationReader.Read(Shared("sample.json")), Open());

        plan.Accounts.Single().Status.Should().Be(ImportStatus.Blocked);
        plan.Profiles.Should().OnlyContain(p => p.Status == ImportStatus.Blocked);
    }

    [Fact]
    public void ADisallowedCustomMethodCannotBeRetained()
    {
        var plan = ImportPlan.Build(new AppState(), ConfigurationReader.Read(Shared("sample.json")), Open(methodAllowed: m => m.Kind != SignInMethodKind.Custom));
        var registration = plan.Registrations.Single();
        registration.RetainBlocked.Should().Be(ImportPlan.MethodNotPermitted);
        registration.Choice = RegistrationChoice.Retain;
        registration.Reviewed = true;

        plan.Apply(new AppState()).State.Identities.Single().SignInMethod.Should().Be(SignInMethod.OwnApp);
    }

    [Fact]
    public void PrivacyIsReducedOnlyOnRequest()
    {
        var plan = ImportPlan.Build(new AppState(), ConfigurationReader.Read(Shared("sample.json")), Open(hide: false));
        plan.Registrations[0].Reviewed = true;
        plan.Privacy.Should().NotBeNull();

        plan.Apply(new AppState()).HideNotificationDetails.Should().BeNull();
        plan.Privacy!.Adopt = true;
        plan.Apply(new AppState()).HideNotificationDetails.Should().BeTrue();
    }

    [Fact]
    public void APlanGoesStaleWhenStateOrPolicyChanges()
    {
        var state = new AppState();
        var plan = ImportPlan.Build(state, ConfigurationReader.Read(Shared("sample.json")), Open(stamp: "a"));

        plan.IsCurrent(state, Open(stamp: "a")).Should().BeTrue();
        plan.IsCurrent(state, Open(stamp: "b")).Should().BeFalse();
        state.Identities.Add(new Identity("x", "x", "x", Tenant));
        plan.IsCurrent(state, Open(stamp: "a")).Should().BeFalse();
    }

    // MARK: Journal

    [Fact]
    public void AnUnfinishedImportIsRolledBack()
    {
        var directory = Directory.CreateTempSubdirectory("elevate-journal-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "state.json"), "original");
            ImportJournal.Begin(directory, hideNotificationDetails: true);
            File.WriteAllText(Path.Combine(directory, "state.json"), "imported");

            ImportJournal.Recover(directory).Should().BeTrue();

            File.ReadAllText(Path.Combine(directory, "state.json")).Should().Be("original");
            File.Exists(Path.Combine(directory, ImportJournal.FileName)).Should().BeFalse();
            OwnedFiles.Data.Should().Contain(ImportJournal.FileName);
            ImportJournal.Recover(directory).Should().BeNull();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void TheDisconnectedFlagIsWrittenOnlyWhenSetAndOldFilesDecode()
    {
        var state = new AppState { Identities = [new Identity(Account, "u", "u", Tenant), new Identity("b", "u", "u", Tenant, State: AccountState.SetupRequired)] };

        var text = Encoding.UTF8.GetString(AppStateStore.Encode(state));

        System.Text.RegularExpressions.Regex.Matches(text, "\"state\"").Should().HaveCount(1);
        text.Should().Contain("\"setupRequired\"");
        System.Text.Json.JsonSerializer.Deserialize<AppState>(text, Json.Options).Should().Be(state);
    }
}
