using Elevate.App.Services;
using Elevate.Core.Managed;
using FluentAssertions;

namespace Elevate.App.Tests;

/// <summary>Settings → General → Theme in settings.json. Mirrors the macOS <c>ThemeSettingsTests</c>.</summary>
public class ThemeSettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "elevate-theme-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private AppSettings Load() => new(_directory, ManagedConfiguration.None);

    private string FileText => File.ReadAllText(Path.Combine(_directory, "settings.json"));

    [Fact]
    public void AFreshInstallFollowsTheSystem()
    {
        var settings = Load();
        settings.Theme.Should().Be(AppTheme.System);
        settings.NeumorphismAppearance.Should().Be(ThemeAppearance.System);
        settings.EffectiveAppearance.Should().Be(ThemeAppearance.System);
    }

    [Theory]
    [InlineData("liquidGlass")]
    [InlineData("Neumorphism")]
    [InlineData("sepia")]
    public void AnUnsupportedThemeFallsBackWithoutLosingOtherSettings(string stored)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "settings.json"),
            $$"""{"clientId":"44444444-4444-4444-4444-444444444444","panelWidth":745,"theme":"{{stored}}","neumorphismAppearance":"bright"}""");

        var settings = Load();

        settings.Theme.Should().Be(AppTheme.System);
        settings.NeumorphismAppearance.Should().Be(ThemeAppearance.System);
        settings.ClientId.Should().Be("44444444-4444-4444-4444-444444444444");
        settings.PanelWidth.Should().Be(745);
    }

    [Fact]
    public void NeumorphismRemembersItsOwnAppearance()
    {
        var settings = Load();
        settings.Theme = AppTheme.Neumorphism;
        settings.NeumorphismAppearance = ThemeAppearance.Dark;
        settings.Theme = AppTheme.Light;
        settings.EffectiveAppearance.Should().Be(ThemeAppearance.Light);
        settings.Theme = AppTheme.Neumorphism;
        settings.EffectiveAppearance.Should().Be(ThemeAppearance.Dark);
        settings.Theme = AppTheme.System;
        settings.EffectiveAppearance.Should().Be(ThemeAppearance.System);

        settings.Theme = AppTheme.Neumorphism;
        var reread = Load();
        reread.Theme.Should().Be(AppTheme.Neumorphism);
        reread.NeumorphismAppearance.Should().Be(ThemeAppearance.Dark);
        FileText.Should().Contain("\"theme\": \"neumorphism\"").And.Contain("\"neumorphismAppearance\": \"dark\"");
    }

    [Fact]
    public void FollowSystemIsNotWrittenAsAColor()
    {
        var settings = Load();
        settings.Theme = AppTheme.Dark;
        settings.Theme = AppTheme.System;
        FileText.Should().NotContain("\"theme\"");
        Load().Theme.Should().Be(AppTheme.System);
    }
}
