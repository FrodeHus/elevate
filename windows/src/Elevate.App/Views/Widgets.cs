using Elevate.App.Services;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Elevate.App.Views;

/// <summary>
/// The 8 px status dot at the start of a row: filled by status, outlined when nothing is active.
/// Named for Narrator per state, so the state is read out rather than skipped.
/// </summary>
public sealed partial class StatusDot : ContentControl
{
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(RowStatus), typeof(StatusDot), new PropertyMetadata(RowStatus.None, (d, _) => ((StatusDot)d).Apply()));

    private readonly Ellipse _dot = new() { Width = 8, Height = 8, StrokeThickness = 1.5 };

    public StatusDot()
    {
        Content = _dot;
        Padding = new Thickness(0);
        IsTabStop = false;
        Apply();
    }

    public RowStatus Status
    {
        get => (RowStatus)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>What Narrator reads for a status.</summary>
    public static string Label(RowStatus status) => status switch
    {
        RowStatus.Active => "Active",
        RowStatus.Propagating => "Active, not in effect yet",
        RowStatus.Scheduled => "Scheduled",
        RowStatus.Pending => "Awaiting approval",
        RowStatus.Provisioning => "Provisioning",
        RowStatus.Failed => "Failed",
        _ => "Eligible",
    };

    private void Apply()
    {
        var resources = Shell.ThemeController.Current;
        var (fill, stroke) = Status switch
        {
            RowStatus.Active => ((Brush)resources["ElevateActiveBrush"], (Brush)resources["ElevateActiveBrush"]),
            // Hollow: the same green as active, because it is active, but open because the access
            // behind it is not there yet. Filling it would be the lie this whole feature removes.
            RowStatus.Propagating => (null, (Brush)resources["ElevateActiveBrush"]),
            RowStatus.Scheduled => ((Brush)resources["AccentFillColorDefaultBrush"], (Brush)resources["AccentFillColorDefaultBrush"]),
            RowStatus.Pending or RowStatus.Provisioning => ((Brush)resources["ElevateAttentionBrush"], (Brush)resources["ElevateAttentionBrush"]),
            RowStatus.Failed => ((Brush)resources["ElevateDangerBrush"], (Brush)resources["ElevateDangerBrush"]),
            _ => (null, (Brush)resources["TextFillColorTertiaryBrush"]),
        };
        _dot.Fill = fill;
        _dot.Stroke = stroke;
        AutomationProperties.SetName(this, Label(Status));
    }
}

/// <summary>A small tinted capsule for a status the user should notice but not read at length; the full text is the tooltip.</summary>
public sealed partial class Pill : ContentControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(Pill), new PropertyMetadata(string.Empty, (d, _) => ((Pill)d).Apply()));

    public static readonly DependencyProperty TooltipProperty = DependencyProperty.Register(
        nameof(Tooltip), typeof(string), typeof(Pill), new PropertyMetadata(null, (d, _) => ((Pill)d).Apply()));

    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
        nameof(Tint), typeof(string), typeof(Pill), new PropertyMetadata("Neutral", (d, _) => ((Pill)d).Apply()));

    private readonly Border _border = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 1), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _label = new() { FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

    public Pill()
    {
        _border.Child = _label;
        Content = _border;
        Padding = new Thickness(0);
        Margin = new Thickness(0);
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        Apply();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? Tooltip
    {
        get => (string?)GetValue(TooltipProperty);
        set => SetValue(TooltipProperty, value);
    }

    /// <summary>"Caution", "Critical", "Success", "Accent" or "Neutral".</summary>
    public string Tint
    {
        get => (string)GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }

    private void Apply()
    {
        _label.Text = Text;
        ToolTipService.SetToolTip(this, Tooltip);
        var resources = Shell.ThemeController.Current;
        switch (Tint)
        {
            case "Caution":
                _border.Background = new SolidColorBrush(WithAlpha(((SolidColorBrush)resources["ElevateAttentionBrush"]).Color, 0x24));
                _label.Foreground = (Brush)resources["ElevateAttentionBrush"];
                _border.BorderThickness = new Thickness(0);
                break;
            case "Critical":
                _border.Background = new SolidColorBrush(WithAlpha(((SolidColorBrush)resources["ElevateDangerBrush"]).Color, 0x1F));
                _label.Foreground = (Brush)resources["ElevateDangerBrush"];
                _border.BorderThickness = new Thickness(0);
                break;
            case "Success":
                _border.Background = new SolidColorBrush(WithAlpha(((SolidColorBrush)resources["ElevateActiveBrush"]).Color, 0x1F));
                _label.Foreground = (Brush)resources["ElevateActiveBrush"];
                _border.BorderThickness = new Thickness(0);
                break;
            case "Accent":
                // The "new" badge: the accent colour, the way the new-role rows are tinted.
                _border.Background = new SolidColorBrush(WithAlpha((Windows.UI.Color)resources["SystemAccentColor"], 0x2E));
                _label.Foreground = (Brush)resources["AccentTextFillColorPrimaryBrush"];
                _border.BorderThickness = new Thickness(0);
                break;
            default:
                _border.Background = (Brush)resources["ControlFillColorDefaultBrush"];
                _border.BorderBrush = (Brush)resources["ControlStrokeColorDefaultBrush"];
                _border.BorderThickness = new Thickness(1);
                _label.Foreground = (Brush)resources["TextFillColorSecondaryBrush"];
                break;
        }
    }

    private static Windows.UI.Color WithAlpha(Windows.UI.Color color, byte alpha) => Windows.UI.Color.FromArgb(alpha, color.R, color.G, color.B);
}

/// <summary>
/// The All / Entra / Azure / Groups / Apps picker, styled like the macOS segmented control: one capsule, the
/// selected segment filled with the accent. No counts in the labels: the Active now header and the
/// tenant rows already carry them, and a segment that changes width with its count moves the others.
/// </summary>
public sealed partial class SegmentedPivots : ContentControl
{
    private static readonly PanelTab[] Tabs = [PanelTab.All, PanelTab.Roles, PanelTab.Azure, PanelTab.Groups, PanelTab.Apps];

    private readonly ToggleButton[] _buttons = new ToggleButton[Tabs.Length];
    private PanelTab _selected = PanelTab.All;
    private bool _applying;

    public SegmentedPivots()
    {
        var grid = new Grid { ColumnSpacing = 2 };
        for (var i = 0; i < Tabs.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var button = new ToggleButton
            {
                Height = 30,
                MinHeight = 30,
                Padding = new Thickness(6, 0, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Content = AppModel.Title(Tabs[i]),
            };
            var tab = Tabs[i];
            button.Click += (_, _) =>
            {
                if (_applying)
                {
                    return;
                }

                // A segment stays selected when clicked again; the picker always has one.
                Selected = tab;
                SelectionChanged?.Invoke(this, tab);
            };
            Grid.SetColumn(button, i);
            grid.Children.Add(button);
            _buttons[i] = button;
        }

        var track = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(3),
            BorderThickness = new Thickness(1),
            Child = grid,
        };
        void Paint()
        {
            track.Background = (Brush)Shell.ThemeController.Resource("ControlFillColorDefaultBrush");
            track.BorderBrush = (Brush)Shell.ThemeController.Resource("ControlStrokeColorDefaultBrush");
        }

        Paint();
        ActualThemeChanged += (_, _) => Paint();
        Content = track;
        Padding = new Thickness(0);
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Apply();
    }

    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(bool), typeof(SegmentedPivots), new PropertyMetadata(false, (d, _) => ((SegmentedPivots)d).ApplySize()));

    /// <summary>The small variant that sits in the Eligible bar's header row.</summary>
    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    private void ApplySize()
    {
        foreach (var button in _buttons)
        {
            button.Height = button.MinHeight = Compact ? 22 : 30;
            button.FontSize = Compact ? 11 : 13;
            button.Padding = new Thickness(Compact ? 4 : 6, 0, Compact ? 4 : 6, 0);
        }
    }

    /// <summary>Raised when the user picks a segment; not when <see cref="Selected"/> is set from code.</summary>
    public event EventHandler<PanelTab>? SelectionChanged;

    public PanelTab Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            Apply();
        }
    }

    private void Apply()
    {
        _applying = true;
        try
        {
            for (var i = 0; i < Tabs.Length; i++)
            {
                _buttons[i].IsChecked = Tabs[i] == _selected;
            }
        }
        finally
        {
            _applying = false;
        }
    }
}

/// <summary>Use the native button states, with the accent reserved for pointer feedback.</summary>
public sealed partial class ActivationButton : Button
{
    public ActivationButton()
    {
        var theme = Shell.ThemeController.Current;
        Resources["ButtonBackgroundPointerOver"] = theme["AccentFillColorDefaultBrush"];
        Resources["ButtonForegroundPointerOver"] = theme["TextOnAccentFillColorPrimaryBrush"];
        Resources["ButtonBackgroundPressed"] = theme["AccentFillColorSecondaryBrush"];
        Resources["ButtonForegroundPressed"] = theme["TextOnAccentFillColorPrimaryBrush"];
    }
}

/// <summary>A small shield beside a privileged role, also named for screen readers.</summary>
public sealed partial class PrivilegedShield : ContentControl
{
    public const string Label = "Privileged role";

    public PrivilegedShield()
    {
        Content = new FontIcon
        {
            Glyph = "\uEA18",
            FontSize = 13,
            Foreground = (Brush)Shell.ThemeController.Resource("ElevateAttentionBrush"),
        };
        Padding = new Thickness(0);
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(this, Label);
        // Just the label: the role's name is read from the text beside it.
        AutomationProperties.SetName(this, Label);
    }
}

/// <summary>
/// A role name with fixed-size trailing items (the shield, a pill): the first child gets what is left
/// and trims, the rest keep their size, so a long name never pushes the shield out or past the action button.
/// </summary>
public sealed partial class NameLine : Panel
{
    public double Spacing { get; set; } = 6;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
        {
            return new Size(0, 0);
        }

        double tail = 0, height = 0;
        foreach (var child in Children.Skip(1).Where(c => c.Visibility == Visibility.Visible))
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            tail += child.DesiredSize.Width + Spacing;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        Children[0].Measure(new Size(Math.Max(0, availableSize.Width - tail), availableSize.Height));
        return new Size(Children[0].DesiredSize.Width + tail, Math.Max(height, Children[0].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        foreach (var child in Children.Where(c => c.Visibility == Visibility.Visible))
        {
            var size = child.DesiredSize;
            child.Arrange(new Rect(x, (finalSize.Height - size.Height) / 2, size.Width, size.Height));
            x += size.Width + Spacing;
        }

        return finalSize;
    }
}

/// <summary>
/// A boxed group of sheet rows that belong to one tenant: the tenant name leads in bold, the
/// account address is the caption, and a soft rounded fill ties the rows to their header so a
/// mixed-tenant window reads at a glance instead of by parsing "user · tenant" lines. Port of the
/// macOS <c>TenantGroup</c>; the activation and profile run windows both build their tables from it.
/// </summary>
/// <summary>A tenant's mark: two letters on a colour fixed by the tenant id, so the same tenant looks the same everywhere.</summary>
public static class TenantMonogram
{
    // Fluent shared colours dark enough for white text.
    private static readonly Windows.UI.Color[] Palette =
    [
        ColorHelper.FromArgb(255, 0x87, 0x64, 0xB8), ColorHelper.FromArgb(255, 0x00, 0x78, 0xD4),
        ColorHelper.FromArgb(255, 0x03, 0x83, 0x87), ColorHelper.FromArgb(255, 0x4F, 0x6B, 0xED),
        ColorHelper.FromArgb(255, 0xC2, 0x39, 0xB3), ColorHelper.FromArgb(255, 0xCA, 0x50, 0x10),
        ColorHelper.FromArgb(255, 0x10, 0x7C, 0x10), ColorHelper.FromArgb(255, 0x8E, 0x56, 0x2E),
    ];

    public static Brush Brush(string tenantId) =>
        new SolidColorBrush(Palette[Elevate.Core.Support.Monogram.ColorIndex(tenantId, Palette.Length)]);

    /// <summary>
    /// The tenant's company-branding logo when it has one, else its two letters on its own colour.
    /// The letters stay underneath until the logo has loaded, and when it cannot be.
    /// </summary>
    public static Border Create(string name, string tenantId, double size, Uri? logo = null, Uri? darkLogo = null)
    {
        logo = Pick(logo, darkLogo);
        var letters = new TextBlock
        {
            Text = Elevate.Core.Support.Monogram.Initials(name),
            FontSize = size * 0.42,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var mark = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.28),
            Background = Brush(tenantId),
            VerticalAlignment = VerticalAlignment.Center,
            Child = letters,
        };
        if (logo is not null)
        {
            var image = new Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(logo), Stretch = Stretch.Uniform };
            image.ImageOpened += (_, _) =>
            {
                mark.Background = new SolidColorBrush(Colors.Transparent);
                letters.Visibility = Visibility.Collapsed;
            };
            mark.Child = new Grid { Children = { letters, image } };
        }

        return mark;
    }

    /// <summary>
    /// Most tenants draw their logo for the white sign-in page, so dark mode needs the dark one. Reads
    /// the theme Elevate's windows are drawn in (Settings → Theme), not the system's.
    /// </summary>
    public static Uri? Pick(Uri? logo, Uri? darkLogo) =>
        Shell.ThemeController.IsDark ? darkLogo ?? logo : logo ?? darkLogo;
}

public static class TenantGroupBox
{
    /// <summary>The box for one tenant; add the rows to <paramref name="rows"/>.</summary>
    public static Border Create(AppModel model, TenantKey tenantKey, out StackPanel rows)
    {
        ArgumentNullException.ThrowIfNull(model);
        var resources = Shell.ThemeController.Current;
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(10, 6, 10, 4) };
        header.Children.Add(TenantMonogram.Create(model.Tenant(tenantKey)?.DisplayName ?? tenantKey.TenantId, tenantKey.TenantId, 18, model.Tenant(tenantKey)?.LogoUrl, model.Tenant(tenantKey)?.DarkLogoUrl));
        header.Children.Add(new TextBlock
        {
            Text = model.Tenant(tenantKey)?.DisplayName ?? tenantKey.TenantId,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(new TextBlock { Text = "·", Foreground = (Brush)resources["TextFillColorTertiaryBrush"], VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(new TextBlock
        {
            Text = model.Identity(tenantKey.IdentityId)?.Upn ?? tenantKey.IdentityId,
            FontSize = 12,
            Foreground = (Brush)resources["TextFillColorSecondaryBrush"],
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        });
        AutomationProperties.SetName(header, $"{model.Tenant(tenantKey)?.DisplayName ?? tenantKey.TenantId}, {model.Identity(tenantKey.IdentityId)?.Upn ?? tenantKey.IdentityId}");

        rows = new StackPanel();
        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(rows);
        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = (Brush)resources["SubtleFillColorSecondaryBrush"],
            Padding = new Thickness(0, 0, 0, 2),
            Child = content,
        };
    }

    /// <summary>The fixed columns every tenant row shares: name (fills), duration, status. Rows line up even when a cell is empty.</summary>
    public static Grid RowGrid(double durationWidth, double statusWidth)
    {
        var grid = new Grid { Padding = new Thickness(10, 6, 10, 6), ColumnSpacing = 10, MinHeight = 40 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(durationWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(statusWidth) });
        return grid;
    }

    /// <summary>A role name that trims, followed by the shield when the role is privileged.</summary>
    public static NameLine RoleName(string name, bool isPrivileged)
    {
        var line = new NameLine { VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
        if (isPrivileged)
        {
            line.Children.Add(new PrivilegedShield());
        }

        return line;
    }

    /// <summary>The role name with its scope caption underneath (an Azure role's "rg-prod · resource group"), the full ARM path as tooltip.</summary>
    public static StackPanel NameCell(string name, string? detail, RoleKey key, bool isPrivileged = false, double opacity = 1)
    {
        ArgumentNullException.ThrowIfNull(key);
        var cell = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1, Opacity = opacity };
        cell.Children.Add(RoleName(name, isPrivileged));
        if (detail is not null)
        {
            var caption = new TextBlock
            {
                Text = detail,
                FontSize = 12,
                Foreground = (Brush)Shell.ThemeController.Resource("TextFillColorSecondaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            ToolTipService.SetToolTip(caption, key.Scope is AzureResourceScope azure ? azure.Scope : detail);
            cell.Children.Add(caption);
        }

        return cell;
    }

    /// <summary>
    /// The status cell: an optional ring, then text that trims inside the fixed column. A Grid rather
    /// than a horizontal StackPanel, which would hand the text unbounded width and let it overflow.
    /// </summary>
    public static Grid StatusCell(FrameworkElement? ring, TextBlock text, HorizontalAlignment alignment)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cell = new Grid { ColumnSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (ring is not null)
        {
            ring.VerticalAlignment = VerticalAlignment.Center;
            cell.Children.Add(ring);
        }

        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.HorizontalAlignment = alignment;
        Grid.SetColumn(text, 1);
        cell.Children.Add(text);
        return cell;
    }
}

/// <summary>The app icon's double chevron, drawn as vector paths in the accent colour.</summary>
public sealed partial class ChevronGlyph : ContentControl
{
    public ChevronGlyph()
    {
        var accent = (Brush)Shell.ThemeController.Resource("AccentFillColorDefaultBrush");
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(Chevron(accent, 5, 12, 1.0));
        canvas.Children.Add(Chevron(accent, 5, 19, 0.5));
        var viewbox = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
        Content = viewbox;
        IsTabStop = false;
    }

    private static Polyline Chevron(Brush brush, double x, double y, double opacity) => new()
    {
        Points = [new Windows.Foundation.Point(x, y), new Windows.Foundation.Point(x + 7, y - 7), new Windows.Foundation.Point(x + 14, y)],
        Stroke = brush,
        StrokeThickness = 2.4,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
        Opacity = opacity,
    };
}
