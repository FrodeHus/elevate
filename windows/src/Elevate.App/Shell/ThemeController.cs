using System.ComponentModel;
using Elevate.App.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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

    private sealed record Entry(Window Window, SystemBackdrop? Backdrop, Brush? Background);

    /// <summary>The theme Elevate's windows are drawn in now, for what is picked by hand (tenant logos).</summary>
    public static bool IsDark { get; private set; } = SystemIsDark;

    private static ResourceDictionary? _neumorphism;
    private static bool _neumorphismOn;

    /// <summary>
    /// A resource for code that builds rows by hand, in the theme Elevate's windows are drawn in now.
    /// <c>Application.Current.Resources[key]</c> answers in the theme the app launched with instead.
    /// High contrast, and keys no theme dictionary holds (styles), keep the application's answer.
    /// </summary>
    public static object Resource(string key)
    {
        if (!Accessibility.HighContrast)
        {
            var theme = IsDark ? "Dark" : "Light";
            if (_neumorphismOn && Find(_neumorphism ??= new ResourceDictionary { Source = NeumorphismSource }, theme, key) is { } neo)
            {
                return neo;
            }

            if (Find(Application.Current.Resources, theme, key) is { } found)
            {
                return found;
            }
        }

        return Application.Current.Resources[key];
    }

    /// <summary>Indexer form of <see cref="Resource"/>, for code that holds the dictionary in a local.</summary>
    public static ThemedResources Current => default;

    private static object? Find(ResourceDictionary dictionary, string theme, string key)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(theme, out var themed) && themed is ResourceDictionary t && t.TryGetValue(key, out var value))
        {
            return value;
        }

        // Later merged dictionaries win, as in XAML lookup.
        for (var i = dictionary.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            if (Find(dictionary.MergedDictionaries[i], theme, key) is { } merged)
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
            Ui.ColorValuesChanged += (_, _) => queue.TryEnqueue(ApplyAll);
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
