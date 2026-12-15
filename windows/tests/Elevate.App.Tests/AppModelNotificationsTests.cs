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
