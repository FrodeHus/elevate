using Elevate.App.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>
/// Covers the whole panel while Reset Elevate runs or stopped part-way, so nothing else can be
/// started, navigated to or opened from an old alert. "Resetting Elevate…" has no Cancel; "Reset
/// incomplete" lists only what was verified gone and offers Retry cleanup and Quit.
/// </summary>
public sealed partial class ResetProgressView : UserControl
{
    private readonly AppModel _model;
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _report = new() { Spacing = 12 };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Button _retry = new() { Content = "Retry cleanup", Style = (Style)Shell.ThemeController.Resource("AccentButtonStyle") };
    private readonly Button _quit = new() { Content = "Quit", MinWidth = 80 };
    private ResetPhase _shown;
    private ResetReport? _shownReport;

    public ResetProgressView(AppModel model)
    {
        _model = model;
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level1);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _status.Foreground = Brush("ElevateMutedBrush");
        _actions.Children.Add(_retry);
        _actions.Children.Add(_quit);
        _retry.Click += async (_, _) => await _model.RetryResetAsync();
        _quit.Click += (_, _) => App.Current.Quit();
        // Opaque: the panel underneath must not show through.
        Content = new Grid
        {
            Background = Brush("ElevateSurfaceBrush"),
            Children =
            {
                new ScrollViewer
                {
                    Content = new StackPanel
                    {
                        Padding = new Thickness(24, 32, 24, 24),
                        Spacing = 16,
                        MaxWidth = 520,
                        Children = { _title, _progress, _status, _report, _actions },
                    },
                },
            },
        };
    }

    private static Brush Brush(string key) => (Brush)Shell.ThemeController.Resource(key);

    public void Update()
    {
        var phase = _model.ResetPhase;
        var resetting = phase == ResetPhase.Resetting;
        _title.Text = resetting ? "Resetting Elevate…" : "Reset incomplete";
        _progress.Visibility = Vis(resetting);
        _status.Text = resetting ? _model.ResetStatus ?? string.Empty : string.Empty;
        _status.Visibility = Vis(_status.Text.Length > 0);
        _actions.Visibility = Vis(!resetting);
        if (_model.ResetReport != _shownReport)
        {
            _shownReport = _model.ResetReport;
            DrawReport(_shownReport);
        }

        _report.Visibility = Vis(!resetting && _shownReport is not null);
        if (phase != _shown)
        {
            _shown = phase;
            // Once per transition, not on every redraw.
            FrameworkElementAutomationPeer.FromElement(_title)?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, _title.Text, "elevate-reset");
            if (!resetting)
            {
                DispatcherQueue.TryEnqueue(() => _retry.Focus(FocusState.Programmatic));
            }
        }
    }

    private static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void DrawReport(ResetReport? report)
    {
        _report.Children.Clear();
        if (report is null)
        {
            return;
        }

        AddList("Removed", report.Cleared, "", "ElevateActiveBrush");
        AddList("Still on this device", report.Remaining, "", "ElevateAttentionBrush");
        if (report.Remedy is { } remedy)
        {
            _report.Children.Add(new TextBlock { Text = remedy, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        }
    }

    /// <summary>A heading and one line per category, each with a glyph so the meaning does not rest on color.</summary>
    private void AddList(string heading, IReadOnlyList<string> items, string glyph, string brush)
    {
        if (items.Count == 0)
        {
            return;
        }

        var list = new StackPanel { Spacing = 4 };
        var title = new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, FontSize = 13 };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        list.Children.Add(title);
        foreach (var item in items)
        {
            // A Grid, not a horizontal StackPanel: the text gets the row's width and wraps.
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 12, Foreground = Brush(brush), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) });
            var text = new TextBlock { Text = item, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            list.Children.Add(row);
        }

        _report.Children.Add(list);
    }
}
