using System.Text.Json;
using System.Xml.Linq;
using Elevate.Core.Support;
using FluentAssertions;
using Xunit;

namespace Elevate.Core.Tests;

/// <summary>App.xaml and DesignTokens.cs are copies of tokens.json: this is what keeps them one.</summary>
public class DesignTokensTests
{
    private static readonly string Root = FindRoot();
    private static readonly JsonElement Json = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(Root, "docs", "design", "Elevate-UI-Design-System-v1.0", "tokens.json"))).RootElement;

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "design"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static double[] Numbers(JsonElement e) => e.EnumerateArray().Select(v => v.GetDouble()).ToArray();

    [Fact]
    public void BrushesMatchBothThemesAndExistInHighContrast()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var xaml = XDocument.Load(Path.Combine(Root, "windows", "src", "Elevate.App", "App.xaml"));
        var themes = xaml.Descendants().Where(e => e.Name.LocalName == "ResourceDictionary" && e.Attribute(x + "Key") is not null)
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e.Elements().Where(b => b.Name.LocalName == "SolidColorBrush")
                .ToDictionary(b => b.Attribute(x + "Key")!.Value, b => b.Attribute("Color")!.Value));

        foreach (var (theme, key) in new[] { ("light", "Light"), ("dark", "Dark") })
        {
            var tokens = Json.GetProperty("themes").GetProperty(theme).EnumerateObject().ToList();
            tokens.Should().HaveCount(20);
            foreach (var token in tokens)
            {
                var brush = "Elevate" + char.ToUpperInvariant(token.Name[0]) + token.Name[1..] + "Brush";
                themes[key].Should().ContainKey(brush).WhoseValue.Should().Be(token.Value.GetString(), $"{theme} {token.Name}");
                themes["HighContrast"].Should().ContainKey(brush);
            }
        }
        themes["HighContrast"].Keys.Should().BeEquivalentTo(themes["Light"].Keys);
        themes["Dark"].Keys.Should().BeEquivalentTo(themes["Light"].Keys);
    }

    [Fact]
    public void NumbersMatch()
    {
        Json.GetProperty("version").GetString().Should().Be("1.0");
        Numbers(Json.GetProperty("spacing")).Should().Equal(DesignTokens.Spacing);

        Json.GetProperty("radius").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble()).Should().BeEquivalentTo(new Dictionary<string, double>
        {
            ["control"] = DesignTokens.Radius.Control, ["row"] = DesignTokens.Radius.Row, ["surface"] = DesignTokens.Radius.Surface,
        });
        Json.GetProperty("motionMs").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble()).Should().BeEquivalentTo(new Dictionary<string, double>
        {
            ["feedback"] = DesignTokens.MotionMs.Feedback, ["transition"] = DesignTokens.MotionMs.Transition, ["reduced"] = 0,
        });

        var metrics = Json.GetProperty("metrics");
        metrics.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number).ToDictionary(p => p.Name, p => p.Value.GetDouble()).Should().BeEquivalentTo(new Dictionary<string, double>
        {
            ["inset"] = DesignTokens.Metrics.Inset, ["roleInset"] = DesignTokens.Metrics.RoleInset, ["controlMin"] = DesignTokens.Metrics.ControlMin,
            ["rowMin"] = DesignTokens.Metrics.RowMin, ["detailRowMin"] = DesignTokens.Metrics.DetailRowMin, ["icon"] = DesignTokens.Metrics.Icon,
            ["focusWidth"] = DesignTokens.Metrics.FocusWidth,
        });
        Numbers(metrics.GetProperty("panelDefault")).Should().Equal(DesignTokens.Metrics.PanelDefaultWidth, DesignTokens.Metrics.PanelDefaultHeight);

        Json.GetProperty("type").EnumerateObject().ToDictionary(p => p.Name, p => Numbers(p.Value)).Should().BeEquivalentTo(
            DesignTokens.Type.ToDictionary(p => p.Key, p => new[] { p.Value.Size, p.Value.LineHeight, p.Value.Weight }));
    }
}
