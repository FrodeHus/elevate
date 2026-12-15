using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>Names the current selection and saves it as a profile. Port of the macOS <c>SaveProfileView</c>.</summary>
public sealed partial class SaveProfileWindow : Window
{
    private readonly AppModel _model;
    private readonly IReadOnlyList<RoleKey> _keys;
    /// <summary>Durations changed in this form only; untouched rows keep the default resolution.</summary>
    private readonly Dictionary<RoleKey, TimeSpan> _durations = [];

    public SaveProfileWindow(AppModel model, IReadOnlyList<RoleKey> keys)
    {
        InitializeComponent();
        _model = model;
        _keys = keys;
        DialogWindows.Configure(this, "Save as profile", 520, 440, Root, autoHeight: true);
        DialogWindows.DefaultButton(Root, SaveButton);
        Summary.Text = string.Join(" · ", Plural(keys.Count, "role"), Plural(keys.Select(k => k.TenantKey).Distinct().Count(), "tenant"),
            Plural(keys.Select(k => k.IdentityId).Distinct().Count(), "account"));
        Info.Text = $"Saving includes all {Plural(keys.Count, "role")} and does not change current access.";
        // A full Quick access is said next to the box, and Save still works without the pin.
        PinCheck.IsEnabled = model.CanPinAnotherProfile;
        if (!model.CanPinAnotherProfile)
        {
            PinFull.Text = $"Quick access already holds {ProfilePins.Limit} pinned profiles. Save without pinning, or unpin one first.";
            PinFull.Visibility = Visibility.Visible;
        }

        Fill();
        SaveButton.IsEnabled = false;
        NameBox.Focus(FocusState.Programmatic);
    }

    public IReadOnlyList<RoleKey> Keys => _keys;

    /// <summary>"3 roles", "1 role": the counts the profile forms spell out.</summary>
    internal static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? string.Empty : "s")}";

    /// <summary>What a role is doing right now, in words, for forms that only inform about it.</summary>
    internal static (string Text, string Brush)? Status(ActiveAssignment? assignment) =>
        assignment is null || assignment.HasLapsed(DateTimeOffset.UtcNow) ? null : assignment.Status.Kind switch
        {
            AssignmentStatusKind.Active => ("Active now", "ElevateActiveBrush"),
            AssignmentStatusKind.PendingApproval => ("Pending approval", "ElevateAttentionBrush"),
            AssignmentStatusKind.PendingProvisioning => ("Activating", "ElevateAccentBrush"),
            AssignmentStatusKind.Scheduled => ("Scheduled", "ElevateAccentBrush"),
            _ => null,
        };

    /// <summary>
    /// What running the profile would ask for today: the remembered duration, else the policy
    /// default, never above the maximum. Never the time an active assignment has left.
    /// </summary>
    private TimeSpan ResolvedDuration(RoleKey key)
    {
        var policy = _model.Role(key)?.Policy ?? RolePolicy.ManualDefault;
        var wanted = _model.Remembered(key)?.LastDuration ?? policy.DefaultDuration;
        return wanted < policy.MaximumDuration ? wanted : policy.MaximumDuration;
    }

    private void Fill()
    {
        var resources = Application.Current.Resources;
        foreach (var group in _keys.GroupBy(k => k.TenantKey))
        {
            var box = TenantGroupBox.Create(_model, group.Key, out var rows);
            foreach (var key in group)
            {
                var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(10, 4, 10, 4), MinHeight = 40 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                var role = _model.Role(key);
                // Each target with its typed scope; the account and tenant are the heading above.
                row.Children.Add(TenantGroupBox.NameCell(_model.SummaryName(key),
                    role is null ? "Scope not loaded" : RoleCaption.Text(role, null, _model.SubscriptionName(key)), key, _model.IsPrivileged(key)));
                if (Status(_model.Active.GetValueOrDefault(key)) is { } status)
                {
                    var now = new TextBlock
                    {
                        Text = status.Text,
                        FontSize = 12,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = (Brush)resources[status.Brush],
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    Grid.SetColumn(now, 1);
                    row.Children.Add(now);
                }

                var picker = new DurationPicker
                {
                    Maximum = (role?.Policy ?? RolePolicy.ManualDefault).MaximumDuration,
                    Duration = ResolvedDuration(key),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(picker, $"Next run duration for {_model.SummaryName(key)}");
                // Attached after the initial value, so only a change made here is stored.
                picker.SelectionChanged += (_, _) => _durations[key] = picker.Duration;
                Grid.SetColumn(picker, 2);
                row.Children.Add(picker);
                rows.Children.Add(row);
            }

            Entries.Children.Add(box);
        }
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        SaveButton.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
        Refusal.Visibility = Visibility.Collapsed;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            return;
        }

        // Closes, and leaves select mode, only once the profile exists.
        // A refusal keeps the window, the name, the durations and the pin choice for another try.
        if (_model.SaveSelectedProfile(NameBox.Text, _keys, _durations, PinCheck.IsChecked == true && _model.CanPinAnotherProfile) is { } refusal)
        {
            Refusal.Text = refusal;
            Refusal.Visibility = Visibility.Visible;
            NameBox.Focus(FocusState.Programmatic);
            NameBox.SelectAll();
            return;
        }

        Close();
    }
}
