using System.ComponentModel;
using System.Numerics;
using Elevate.App.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Elevate.App.Shell;

/// <summary>
/// Applies Settings → General → Theme to every Elevate window: an explicit RequestedTheme on each
/// window's root (Follow system resolves the Windows setting and follows its changes, because the
/// application's own theme is fixed at launch), and the Neumorphism resources while that theme is on.
/// Only Elevate's windows change; the resolved colour is never written back as a preference.
/// </summary>
internal static class ThemeController
{
    private static readonly Uri NeumorphismSource = new("ms-appx:///Themes/Neumorphism.xaml");
    private static readonly UISettings Ui = new();
    private static readonly AccessibilitySettings Accessibility = new();
    private static readonly List<Entry> Registered = [];
    private static AppSettings? _settings;
    private static bool _started;

    private sealed record Entry(Window Window, SystemBackdrop? Backdrop, Brush? Background)
    {
        public bool Pending { get; set; }

        public void OnLayout(object? sender, object e)
        {
            if (Pending || Window.Content is not UIElement root)
            {
                return;
            }

            Pending = true;
            Window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                Pending = false;
                Shadows(root, _neumorphismOn && !Accessibility.HighContrast);
            });
        }
    }

    // Neumorphism's dark lower shadow. ThemeShadow draws behind the element it is set on (Windows 11, SDK 22000+).
    private static readonly ThemeShadow Depth = new();
    private static readonly Vector3 Raised = new(0, 0, 10);

    /// <summary>The theme Elevate's windows are drawn in now, for what is picked by hand (tenant logos).</summary>
    public static bool IsDark { get; private set; } = SystemIsDark;

    private static ResourceDictionary? _neumorphism;
    private static ResourceDictionary? _controls;
    private static bool _neumorphismOn;
    private static readonly Dictionary<(bool Dark, bool Neumorphism, string Key), object> Resolved = [];

    /// <summary>
    /// A resource for code that builds rows by hand, in the theme Elevate's windows are drawn in now.
    /// <c>Application.Current.Resources[key]</c> answers in the theme the app launched with instead.
    /// High contrast, and keys no theme dictionary holds (styles), keep the application's answer.
    /// </summary>
    public static object Resource(string key)
    {
        if (Accessibility.HighContrast)
        {
            return Application.Current.Resources[key];
        }

        var slot = (IsDark, _neumorphismOn, key);
        if (!Resolved.TryGetValue(slot, out var value))
        {
            value = Themed(key) ?? Application.Current.Resources[key];
            Resolved[slot] = value;
        }

        return value;
    }

    /// <summary>Indexer form of <see cref="Resource"/>, for code that holds the dictionary in a local.</summary>
    public static ThemedResources Current => default;

    private static object? Themed(string key)
    {
        var themes = IsDark ? new[] { "Dark", "Default" } : ["Light"];
        if (_neumorphismOn && Find(_neumorphism ??= new ResourceDictionary { Source = NeumorphismSource }, themes, key) is { } neo)
        {
            return Copy(neo);
        }

        if (Find(Application.Current.Resources, themes, key) is { } own)
        {
            return Copy(own);
        }

        // WinUI's own brushes come from a private copy: the live ones are shared with XAML, which
        // recolours them for the application's theme.
        return Find(_controls ??= new XamlControlsResources(), themes, key) is { } control ? Copy(control) : null;
    }

    private static object Copy(object value) =>
        value is SolidColorBrush brush ? new SolidColorBrush(brush.Color) { Opacity = brush.Opacity } : value;

    private static object? Find(ResourceDictionary dictionary, string[] themes, string key)
    {
        if (dictionary is XamlControlsResources && !ReferenceEquals(dictionary, _controls))
        {
            return null;
        }

        foreach (var theme in themes)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(theme, out var themed) && themed is ResourceDictionary t && t.TryGetValue(key, out var value))
            {
                // A brush takes its colour by ThemeResource, which resolves in the application's theme:
                // the theme's own colour entry (TextFillColorPrimaryBrush → TextFillColorPrimary) is right.
                return value is SolidColorBrush brush && key.EndsWith("Brush", StringComparison.Ordinal) && t.TryGetValue(key[..^5], out var color) && color is Windows.UI.Color c
                    ? new SolidColorBrush(c) { Opacity = brush.Opacity }
                    : value;
            }
        }

        // Later merged dictionaries win, as in XAML lookup.
        for (var i = dictionary.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            if (Find(dictionary.MergedDictionaries[i], themes, key) is { } merged)
            {
                return merged;
            }
        }

        return null;
    }

    private static bool SystemIsDark => Ui.GetColorValue(UIColorType.Background) == Colors.Black;

    /// <summary>Follows <paramref name="settings"/>; a reset's fresh settings replace the old ones.</summary>
    public static void Bind(AppSettings settings, DispatcherQueue queue)
    {
        if (!_started)
        {
            _started = true;
            // Raised off the UI thread, for colour, accent and high-contrast changes alike.
            Ui.ColorValuesChanged += (_, _) => queue.TryEnqueue(() =>
            {
                Resolved.Clear();
                ApplyAll();
            });
        }

        if (_settings is not null)
        {
            _settings.PropertyChanged -= OnSettingChanged;
        }

        _settings = settings;
        settings.PropertyChanged += OnSettingChanged;
        ApplyAll();
    }

    public static void Register(Window window)
    {
        var root = window.Content as Panel;
        var entry = new Entry(window, window.SystemBackdrop, root?.Background);
        Registered.Add(entry);
        window.Closed += (_, _) => Registered.Remove(entry);
        Apply(entry);
    }

    /// <summary>Sets or clears the raised shadow on every button, dropdown and card under <paramref name="element"/>.</summary>
    private static void Shadows(DependencyObject element, bool on)
    {
        if (element is UIElement ui)
        {
            var raise = on && ShouldRaise(element);
            if (raise && ui.Shadow is null)
            {
                ui.Shadow = Depth;
                ui.Translation = Raised;
            }
            else if (!raise && ReferenceEquals(ui.Shadow, Depth))
            {
                ui.Shadow = null;
                ui.Translation = Vector3.Zero;
            }
        }

        for (var i = VisualTreeHelper.GetChildrenCount(element) - 1; i >= 0; i--)
        {
            Shadows(VisualTreeHelper.GetChild(element, i), on);
        }
    }

    // Filled controls and cards stand out; flat ones (links, icon and sidebar buttons, transparent fills) do not.
    private static bool ShouldRaise(DependencyObject element) => element switch
    {
        HyperlinkButton or RadioButton or CheckBox => false,
        // A segment (a toggle among toggles) is raised when selected, flat in its track otherwise, as on macOS.
        ToggleButton t => t.IsChecked == true
            || !(VisualTreeHelper.GetParent(t) is Panel row && row.Children.OfType<ToggleButton>().Skip(1).Any()),
        ButtonBase b => Opaque(b.Background),
        ComboBox c => Opaque(c.Background),
        StackPanel { CornerRadius.TopLeft: >= 6 } p => p.BorderThickness.Left > 0 && Opaque(p.Background),
        Grid { CornerRadius.TopLeft: >= 6 } g => g.BorderThickness.Left > 0 && Opaque(g.Background),
        _ => false,
    };

    private static bool Opaque(Brush? brush) => brush switch
    {
        null => false,
        SolidColorBrush solid => solid.Color.A > 0 && solid.Opacity > 0,
        _ => true,
    };

    private static void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettings.Theme) or nameof(AppSettings.NeumorphismAppearance))
        {
            ApplyAll();
        }
    }

    private static void ApplyAll()
    {
        var appearance = _settings?.EffectiveAppearance ?? ThemeAppearance.System;
        IsDark = appearance == ThemeAppearance.Dark || (appearance == ThemeAppearance.System && SystemIsDark);
        _neumorphismOn = _settings?.Theme == AppTheme.Neumorphism;
        foreach (var entry in Registered.ToList())
        {
            Apply(entry);
        }
    }

    private static void Apply(Entry entry)
    {
        if (entry.Window.Content is not FrameworkElement root)
        {
            return;
        }

        var neumorphism = _settings?.Theme == AppTheme.Neumorphism && !Accessibility.HighContrast;
        var merged = root.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d => d.Source == NeumorphismSource);
        var resourcesChanged = neumorphism != (existing is not null);
        if (neumorphism && existing is null)
        {
            merged.Add(new ResourceDictionary { Source = NeumorphismSource });
        }
        else if (!neumorphism && existing is not null)
        {
            merged.Remove(existing);
        }

        // Neumorphism is opaque: no Mica behind it.
        entry.Window.SystemBackdrop = neumorphism ? null : entry.Backdrop;
        // Rows are rebuilt all the time: raise what is there now, and again after each layout pass.
        root.LayoutUpdated -= entry.OnLayout;
        if (neumorphism)
        {
            root.LayoutUpdated += entry.OnLayout;
        }

        Shadows(root, neumorphism);
        if (root is Panel panel)
        {
            panel.Background = neumorphism
                ? new SolidColorBrush(IsDark ? ColorHelper.FromArgb(0xFF, 0x29, 0x30, 0x3D) : ColorHelper.FromArgb(0xFF, 0xE6, 0xEC, 0xF4))
                : entry.Background;
        }

        var target = IsDark ? ElementTheme.Dark : ElementTheme.Light;
        if (resourcesChanged)
        {
            // ThemeResource references resolve again only on a theme change: flip once so they find the new dictionary.
            root.RequestedTheme = target == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        }

        root.RequestedTheme = target;
        entry.Window.AppWindow.TitleBar.PreferredTheme = _settings?.EffectiveAppearance == ThemeAppearance.System
            ? TitleBarTheme.UseDefaultAppMode
            : IsDark ? TitleBarTheme.Dark : TitleBarTheme.Light;
    }
}

/// <summary>Looks up through <see cref="ThemeController.Resource"/>, like <c>Application.Current.Resources[key]</c>.</summary>
internal readonly struct ThemedResources
{
    public object this[string key] => ThemeController.Resource(key);
}
