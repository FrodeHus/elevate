using System.Text;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using FluentAssertions;

namespace Elevate.Core.Tests;

/// <summary>Package 11: the reset marker, the owned-file guard and the review's counts.</summary>
public sealed class DataRecoveryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "elevate-recovery-" + Guid.NewGuid().ToString("N"));

    public DataRecoveryTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // MARK: Marker

    [Fact]
    public void MarkerHoldsStepIdsAndStatusOnly()
    {
        var steps = ResetMarker.Fresh();
        steps[ResetStep.StopWork] = ResetStepStatus.Done;
        steps[ResetStep.Credentials] = ResetStepStatus.Failed;

        var text = Encoding.UTF8.GetString(ResetMarker.Encode(steps));

        text.Should().Be("{\"version\":1,\"steps\":{\"stopWork\":\"done\",\"credentials\":\"failed\",\"notifications\":\"pending\",\"integrations\":\"pending\",\"files\":\"pending\",\"preferences\":\"pending\",\"verify\":\"pending\"}}");
        ResetMarker.Decode(ResetMarker.Encode(steps))[ResetStep.StopWork].Should().Be(ResetStepStatus.Done);
        // A failed step is redone, like a pending one.
        ResetMarker.Decode(ResetMarker.Encode(steps))[ResetStep.Credentials].Should().Be(ResetStepStatus.Pending);
    }

    [Fact]
    public void ADamagedMarkerResumesTheWholeReset()
    {
        File.WriteAllText(Path.Combine(_dir, ResetMarker.FileName), "{not json");

        ResetMarker.Read(_dir).Should().NotBeNull().And.OnlyContain(s => s.Value == ResetStepStatus.Pending);
        ResetMarker.Read(Path.Combine(_dir, "missing")).Should().BeNull();
    }

    // MARK: Owned files

    [Fact]
    public void DeletesOnlyTheNamedPlainFileAndAbsentIsSuccess()
    {
        File.WriteAllText(Path.Combine(_dir, "state.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "state.json.old"), "sentinel");

        OwnedFiles.Delete(_dir, "state.json");
        OwnedFiles.Delete(_dir, "roles-cache.json");

        File.Exists(Path.Combine(_dir, "state.json")).Should().BeFalse();
        File.Exists(Path.Combine(_dir, "state.json.old")).Should().BeTrue();
        OwnedFiles.IsGone(_dir, "state.json").Should().BeTrue();
    }

    [Fact]
    public void RefusesALinkOrAFolderInPlaceOfAnOwnedFile()
    {
        var outside = Path.Combine(_dir, "outside.txt");
        File.WriteAllText(outside, "not Elevate's");
        File.CreateSymbolicLink(Path.Combine(_dir, "state.json"), outside);
        Directory.CreateDirectory(Path.Combine(_dir, "msal.cache"));

        var link = () => OwnedFiles.Delete(_dir, "state.json");
        var folder = () => OwnedFiles.Delete(_dir, "msal.cache");

        link.Should().Throw<OwnershipException>();
        folder.Should().Throw<OwnershipException>();
        File.ReadAllText(outside).Should().Be("not Elevate's");
        new FileInfo(Path.Combine(_dir, "state.json")).LinkTarget.Should().NotBeNull();
        OwnedFiles.IsGone(_dir, "state.json").Should().BeFalse();
    }

    [Fact]
    public void RefusesAStorageDirectoryThatIsItselfALink()
    {
        var real = Path.Combine(_dir, "real");
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "state.json"), "{}");
        var linked = Path.Combine(_dir, "linked");
        Directory.CreateSymbolicLink(linked, real);

        var delete = () => OwnedFiles.Delete(linked, "state.json");

        delete.Should().Throw<OwnershipException>();
        File.Exists(Path.Combine(real, "state.json")).Should().BeTrue();
    }

    // MARK: Inventory

    private static bool Favorite(ActivationProfile p) => p is { Source: ProfileSource.User, Pinned: true, Entries.Count: 1 };

    private static RoleKey Key(string role, string identity = "a") => new(identity, "t1", new EntraDirectoryScope(role, "/"));

    private static ActivationProfile Profile(string name, bool pinned, params RoleKey[] keys) =>
        new(Guid.NewGuid(), name, [.. keys.Select(k => new ActivationProfile.Entry(k))], pinned: pinned);

    [Fact]
    public void CountsAccountTenantPairsAndFavoritesOnce()
    {
        var state = new AppState
        {
            Identities = [new Identity("a", "a@x", "A", "t1", SignInMethod.OwnApp), new Identity("b", "b@x", "B", "t1", SignInMethod.AzureCLI)],
            // t1 is tracked under both accounts: two pairs.
            Tenants = [new TenantContext("a", "t1", "One", TenantSource.Home), new TenantContext("b", "t1", "One", TenantSource.Home), new TenantContext("a", "t2", "Two", TenantSource.Home)],
            Profiles =
            [
                Profile("Daily", false, Key("r1"), Key("r2")),
                Profile("Pinned pair", true, Key("r1"), Key("r2")),
                Profile("r1", true, Key("r1")),
                Profile("r2", true, Key("r2")),
                Profile("r3", true, Key("r3")),
                // A second pin of r3 under another name: still one favorite.
                Profile("r3 again", true, Key("r3")),
                new ActivationProfile(Guid.NewGuid(), "Published", [new(Key("r4"))]) { Source = ProfileSource.Managed },
            ],
        };

        var inventory = ResetInventory.From(state, Favorite, hasPolicy: true);

        inventory.Should().Be(new ResetInventory(2, 3, 2, 3, Readable: true, HasPolicy: true));
        inventory.Groups.Should().Equal(
            "2 accounts and 3 tracked tenants",
            "2 personal profiles and 3 favorites",
            ResetInventory.SignInsGroup,
            ResetInventory.PreferencesGroup);
        inventory.Warnings.Should().Equal(ResetInventory.ActiveAccessBody, ResetInventory.PolicyNote, ResetInventory.OtherAppsNote);
    }

    [Fact]
    public void SingularsAndEmptyGroupsAreLeftOut()
    {
        var state = new AppState
        {
            Identities = [new Identity("a", "a@x", "A", "t1", SignInMethod.OwnApp)],
            Tenants = [new TenantContext("a", "t1", "One", TenantSource.Home)],
            Profiles = [Profile("r1", true, Key("r1"))],
        };

        ResetInventory.From(state, Favorite, false).Groups.Should().Equal(
            "1 account and 1 tracked tenant", "1 favorite", ResetInventory.SignInsGroup, ResetInventory.PreferencesGroup);
        ResetInventory.From(new AppState(), Favorite, false).Groups.Should().Equal(ResetInventory.SignInsGroup, ResetInventory.PreferencesGroup);
        ResetInventory.From(new AppState(), Favorite, false).Warnings.Should().Equal(ResetInventory.ActiveAccessBody, ResetInventory.OtherAppsNote);
    }

    [Fact]
    public void UnreadableStateNamesCategoriesWithoutCounts()
    {
        var inventory = ResetInventory.Unreadable(hasPolicy: false);

        inventory.Groups.Should().Equal("Accounts and tracked tenants", "Personal profiles and favorites", ResetInventory.SignInsGroup, ResetInventory.PreferencesGroup);
        inventory.Groups.Should().NotContain(g => g.Any(char.IsDigit));
        inventory.Readable.Should().BeFalse();
    }
}
