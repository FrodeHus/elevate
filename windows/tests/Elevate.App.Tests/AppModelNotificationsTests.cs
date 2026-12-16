using Elevate.App.Services;
using Elevate.App.Tests.Support;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Storage;
using FluentAssertions;

namespace Elevate.App.Tests;

public class AppModelNotificationsTests
{
    private static async Task<TestModel> ModelAsync()
    {
        var test = await TestModel.BootstrappedAsync(new AppState { Identities = [Sample.Identity()], Tenants = [Sample.Tenant()] });
        test.Model.Roles[Sample.TenantKey] = [Sample.Role(Sample.EntraKey, "Global Reader")];
        // Read this session: an alert is answered from what is live.
        test.Model.RolesReadAt[Sample.TenantKey] = DateTimeOffset.Now;
        return test;
    }

    [Fact]
    public async Task CurrentExpiryToastOpensTheExactRole()
    {
        using var test = await ModelAsync();
        var ends = DateTimeOffset.UtcNow.AddMinutes(4);
        test.Model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey, ends);
        test.Model.OpenRoleAlert(Sample.EntraKey, ends).Should().BeTrue();
        test.Model.PendingExtend.Should().Be(Sample.EntraKey);
    }

    /// <summary>The assignment the toast announced has ended: say so, never open a form for the role.</summary>
    [Fact]
    public async Task OutdatedExpiryToastExplainsInsteadOfOpening()
    {
        using var test = await ModelAsync();
        test.Model.OpenRoleAlert(Sample.EntraKey, DateTimeOffset.UtcNow.AddMinutes(-1)).Should().BeFalse();
        test.Model.PendingExtend.Should().BeNull();
        test.Model.Notice.Should().Contain("out of date");
    }

    /// <summary>Another instance of the same role is live, but the one the alert announced has ended.</summary>
    [Fact]
    public async Task ASiblingInstanceDoesNotAnswerForTheAnnouncedOne()
    {
        using var test = await ModelAsync();
        var ends = DateTimeOffset.UtcNow.AddMinutes(4);
        test.Model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey, DateTimeOffset.UtcNow.AddHours(2)) with { AssignmentId = "other" };
        test.Model.OpenRoleAlert(Sample.EntraKey, ends, "announced").Should().BeFalse();
        test.Model.PendingExtend.Should().BeNull();
        test.Model.Notice.Should().Contain("out of date");

        test.Model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey, ends) with { AssignmentId = "announced" };
        test.Model.OpenRoleAlert(Sample.EntraKey, ends, "announced").Should().BeTrue();
        test.Model.PendingExtend.Should().Be(Sample.EntraKey);
    }

    /// <summary>Before the tenant's first read nothing is known to have ended: the alert waits for that read.</summary>
    [Fact]
    public async Task AnAlertOpenedBeforeTheFirstReadWaitsForIt()
    {
        using var test = await ModelAsync();
        test.Model.RolesReadAt.Clear();
        var ends = DateTimeOffset.UtcNow.AddMinutes(4);
        test.Model.OpenRoleAlert(Sample.EntraKey, ends, "a").Should().BeFalse();
        (test.Model.Notice ?? string.Empty).Should().NotContain("ended");
        test.Model.PendingExtend.Should().BeNull();
        test.Model.PendingRoleAlert.Should().NotBeNull();

        test.Model.Active[Sample.EntraKey] = Sample.Assignment(Sample.EntraKey, ends);
        test.Model.RolesReadAt[Sample.TenantKey] = DateTimeOffset.Now;
        test.Model.ResolvePendingRoleAlert(Sample.TenantKey);
        test.Model.PendingRoleAlert.Should().BeNull();
        test.Model.PendingExtend.Should().Be(Sample.EntraKey);
    }

    /// <summary>"Activate again" after expiry carries no expected end and opens the normal form.</summary>
    [Fact]
    public async Task ExpiredToastOpensTheNormalForm()
    {
        using var test = await ModelAsync();
        test.Model.OpenRoleAlert(Sample.EntraKey, null).Should().BeTrue();
        test.Model.PendingExtend.Should().Be(Sample.EntraKey);
    }

    [Fact]
    public void FreshInstallHidesDetailsAndAnUpgradeKeepsThem()
    {
        var fresh = Path.Combine(Path.GetTempPath(), "elevate-tests-" + Guid.NewGuid().ToString("N"));
        var upgraded = Path.Combine(Path.GetTempPath(), "elevate-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            new AppSettings(fresh, ManagedConfiguration.None).HideNotificationDetails.Should().BeTrue();
            System.IO.Directory.CreateDirectory(upgraded);
            File.WriteAllText(Path.Combine(upgraded, "settings.json"), "{\"panelTab\":\"all\"}");
            var settings = new AppSettings(upgraded, ManagedConfiguration.None);
            settings.HideNotificationDetails.Should().BeFalse();
            settings.HideNotificationDetails = true;
            new AppSettings(upgraded, ManagedConfiguration.None).HideNotificationDetails.Should().BeTrue();
        }
        finally
        {
            foreach (var dir in new[] { fresh, upgraded })
            {
                if (System.IO.Directory.Exists(dir))
                {
                    System.IO.Directory.Delete(dir, true);
                }
            }
        }
    }
}
