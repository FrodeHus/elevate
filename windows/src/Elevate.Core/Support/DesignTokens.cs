namespace Elevate.Core.Support;

/// <summary>
/// Elevate UI Design System v1.0: the numbers of docs/design/Elevate-UI-Design-System-v1.0/tokens.json
/// under their names there, in effective pixels. The colours are the Elevate…Brush resources in
/// App.xaml. DesignTokensTests fails when either drifts; the macOS copy is DesignTokens.swift.
/// </summary>
public static class DesignTokens
{
    public static readonly IReadOnlyList<double> Spacing = [4, 8, 12, 16, 20, 24, 32];

    public static class Radius
    {
        public const double Control = 6, Row = 8, Surface = 12;
    }

    public static class Metrics
    {
        public const double Inset = 12, RoleInset = 28, ControlMin = 28, RowMin = 36, DetailRowMin = 48, Icon = 16, FocusWidth = 2;
        public const double PanelDefaultWidth = 630, PanelDefaultHeight = 650;
    }

    public readonly record struct TypeStyle(double Size, double LineHeight, double Weight);

    public static readonly IReadOnlyDictionary<string, TypeStyle> Type = new Dictionary<string, TypeStyle>
    {
        ["title"] = new(20, 26, 650),
        ["section"] = new(15, 20, 600),
        ["body"] = new(13, 18, 400),
        ["action"] = new(13, 18, 600),
        ["detail"] = new(12, 16, 400),
        ["caption"] = new(11, 15, 600),
    };

    /// <summary>Milliseconds; zero when the system asks for reduced motion.</summary>
    public static class MotionMs
    {
        public const double Feedback = 120, Transition = 160;
    }
}
