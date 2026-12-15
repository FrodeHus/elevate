using Elevate.App.Services;
using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Elevate.App.Views;

/// <summary>
/// Signs a new account in. Leads with the registration configured in Settings; the permitted
/// alternatives sit behind "Other sign-in options" as further pages of the same window. Which
/// pages exist and where the dialog opens is <see cref="AddAccountRoutes"/>, read live from the
/// model. Port of the macOS <c>AddAccountView</c>.
/// </summary>
public sealed partial class AddAccountWindow : Window
{
    private readonly AppModel _model;
    private readonly Dictionary<AddAccountScreen, Button> _rows = [];
    private AddAccountScreen _screen;
    private bool _working;

    public AddAccountWindow(AppModel model, SignInMethod? preselected)
    {
        InitializeComponent();
        _model = model;
        // A fixed height: the window keeps one size across pages instead of following the content.
        DialogWindows.Configure(this, "Add account", 460, 540, Root);
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Elevate.ico");
        if (File.Exists(icon))
        {
            Logo.Source = new BitmapImage(new Uri(icon));
        }

        // Kept in separate boxes so an id typed for one kind of registration never reaches the other.
        CustomClientId.Text = model.RememberedCustomClientId;
        PinnedClientId.Text = model.RememberedPinnedClientId;
        _screen = model.AddAccountRoutes.Initial(preselected);
        if (_screen == AddAccountScreen.Pinned && preselected?.PinnedClientId is { } pin)
        {
            PinnedClientId.Text = pin;
        }

        // Enter signs in from a client id box; on a button (an options row included) Enter is
        // that button's own, so a row only navigates.
        Root.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && e.OriginalSource is TextBox)
            {
                e.Handled = true;
                Submit();
            }
        };
        SharedAppMessage.Text = SharedAppConsent.Message;
        SharedAppGuide.NavigateUri = DocsLinks.AppRegistration;
        UseSharedButton.Content = SharedAppConsent.ConfirmLabel;
        Update();
        Root.Loaded += (_, _) => FocusPage(null);
    }

    /// <summary>The method the current page signs in with, or null on a page that only navigates.</summary>
    private SignInMethod? Method => _screen switch
    {
        AddAccountScreen.DefaultSignIn => SignInMethod.OwnApp,
        AddAccountScreen.AzureCLI => SignInMethod.AzureCLI,
        AddAccountScreen.AzurePowerShell => SignInMethod.AzurePowerShell,
        // A placeholder id keeps the method's kind while the box is empty; it is never a valid GUID.
        AddAccountScreen.Pinned => SignInMethod.PinnedApp(Typed(PinnedClientId) is { Length: > 0 } id ? id : "-"),
        AddAccountScreen.Custom => SignInMethod.Custom(Typed(CustomClientId) is { Length: > 0 } id ? id : "-"),
        _ => null,
    };

    private static string Typed(TextBox box) => box.Text.Trim();

    private static Visibility Shown(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void Update()
    {
        var routes = _model.AddAccountRoutes;
        var method = Method;
        ScreenTitle.Text = AddAccountRoutes.Title(_screen);
        ScreenSubtitle.Text = AddAccountRoutes.Subtitle(_screen);
        ScreenSubtitle.Visibility = Shown(ScreenSubtitle.Text.Length > 0);

        DefaultPage.Visibility = Shown(_screen == AddAccountScreen.DefaultSignIn);
        // The real registration behind the default route; the shared-app wording only when it is one.
        RegistrationName.Text = _model.UsesSharedApp
            ? "Shared Elevate app"
            : _model.Settings.IsClientIdManaged
                ? "Your organization's Elevate app"
                : $"Elevate app registration ({_model.SettingsRegistrationLabel})";
        Recommended.Visibility = Shown(_model.UsesSharedApp);
        ConsentNote.Text = _model.UsesSharedApp
            ? "Signs in with Windows. Requires admin consent in each tenant. The shared app is a convenience with no SLA."
            : "Signs in with Windows. Requires admin consent in each tenant.";
        OptionsLink.Visibility = Shown(routes.ShowsOptionsLink);
        OptionsLink.IsEnabled = !_working;

        OptionsPage.Visibility = Shown(_screen == AddAccountScreen.Options);
        if (_screen == AddAccountScreen.Options)
        {
            BuildRows(routes);
        }

        var shared = _screen == AddAccountScreen.SharedApp;
        SharedAppPage.Visibility = Shown(shared);
        UseSharedButton.Visibility = Shown(shared);

        var tool = _screen is AddAccountScreen.AzureCLI or AddAccountScreen.AzurePowerShell;
        ToolPage.Visibility = Shown(tool);
        ToolLimit.Text = method?.LimitationSummary ?? string.Empty;

        var pinned = _screen == AddAccountScreen.Pinned;
        var custom = _screen == AddAccountScreen.Custom;
        ClientIdPage.Visibility = Shown(pinned || custom);
        PinnedClientId.Visibility = Shown(pinned);
        CustomClientId.Visibility = Shown(custom);
        PinnedClientId.IsEnabled = CustomClientId.IsEnabled = !_working;
        var typed = pinned ? Typed(PinnedClientId) : Typed(CustomClientId);
        var isGuid = AppSettings.IsValidClientId(typed);
        GuidHint.Visibility = Shown((pinned || custom) && typed.Length > 0 && !isGuid);
        KeepNote.Visibility = Shown(pinned);
        KeepNote.Text = pinned && isGuid && _model.MatchesSettingsClientId(typed)
            ? "Matches the registration in Settings; this account keeps this ID even if Settings changes."
            : "This account keeps its own client ID even if the default changes.";
        SetupText.Text = pinned
            ? "Needs the same setup as the Elevate app: ms-appx-web://microsoft.aad.brokerplugin/{client id} and http://localhost under Mobile and desktop applications, the Graph PIM scopes, and admin consent."
            : "The registration needs http://localhost as a redirect URI under the Mobile and desktop applications platform (no secret is used). Elevate reads the granted scopes after sign-in: if RoleAssignmentSchedule.ReadWrite.Directory is missing, the account is marked as supporting Azure resource roles only.";
        PinnedConsent.Visibility = Shown(pinned);

        var blocked = _screen == AddAccountScreen.Blocked;
        // Settings is offered only when changing it can help; otherwise the organization's notice.
        SettingsHint.Visibility = Shown(routes.SettingsCanHelp && (blocked || shared || _screen == AddAccountScreen.Options));
        BlockedNotice.Visibility = Shown(blocked && !routes.SettingsCanHelp);
        BlockedNotice.Text = AppModel.DisallowedMethodNotice;

        var canSubmit = !_working && method is { } m && _model.IsAvailable(m);
        MicrosoftButton.IsEnabled = canSubmit;
        SignInButton.IsEnabled = canSubmit;
        SignInButton.Visibility = Shown(method is not null && _screen != AddAccountScreen.DefaultSignIn);
        BackButton.Visibility = Shown(routes.Back(_screen) is not null);
        BackButton.IsEnabled = !_working;
        CancelButton.Content = blocked ? "Close" : "Cancel";
        CancelButton.IsEnabled = !_working || blocked;
        Working.IsActive = _working;
        Working.Visibility = Shown(_working);
    }

    private void BuildRows(AddAccountRoutes routes)
    {
        OptionRows.Children.Clear();
        _rows.Clear();
        foreach (var option in routes.Alternatives)
        {
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = AddAccountRoutes.Title(option), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            text.Children.Add(new TextBlock
            {
                Text = AddAccountRoutes.Subtitle(option),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            var icon = new FontIcon
            {
                Glyph = Glyph(option),
                FontSize = 22,
                Foreground = (Brush)Application.Current.Resources["ElevateAccentBrush"],
                VerticalAlignment = VerticalAlignment.Center,
            };
            var chevron = new FontIcon { Glyph = "", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            var content = new Grid { ColumnSpacing = 12 };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(text, 1);
            Grid.SetColumn(chevron, 2);
            content.Children.Add(icon);
            content.Children.Add(text);
            content.Children.Add(chevron);
            // The whole row is the button: Enter or Space on it navigates and nothing else.
            var row = new Button
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12),
                MinHeight = 48,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                IsEnabled = !_working,
            };
            AutomationProperties.SetName(row, $"{AddAccountRoutes.Title(option)}. {AddAccountRoutes.Subtitle(option)}");
            row.Click += (_, _) => Go(option, null);
            OptionRows.Children.Add(row);
            _rows[option] = row;
        }
    }

    private static string Glyph(AddAccountScreen screen) => screen switch
    {
        AddAccountScreen.AzureCLI => "",
        AddAccountScreen.AzurePowerShell => "",
        AddAccountScreen.Pinned => "",
        AddAccountScreen.SharedApp => "\uE716",
        _ => "",
    };

    /// <summary>Moves to <paramref name="next"/>; drafts stay as typed and nothing is saved.</summary>
    private void Go(AddAccountScreen next, AddAccountScreen? cameFrom)
    {
        Error.IsOpen = false;
        ConsentNeeded.IsOpen = false;
        Setup.IsExpanded = false;
        _screen = next;
        Update();
        FocusPage(cameFrom);
    }

    /// <summary>Focus follows the page; going back, it returns to the row that was left.</summary>
    private void FocusPage(AddAccountScreen? cameFrom)
    {
        Control? target = _screen switch
        {
            AddAccountScreen.DefaultSignIn => cameFrom is null ? MicrosoftButton : OptionsLink,
            AddAccountScreen.Options => cameFrom is { } left && _rows.TryGetValue(left, out var row) ? row : _rows.Values.FirstOrDefault(),
            AddAccountScreen.Pinned => PinnedClientId,
            AddAccountScreen.Custom => CustomClientId,
            AddAccountScreen.Blocked => CancelButton,
            AddAccountScreen.SharedApp => UseSharedButton,
            _ => SignInButton,
        };
        DispatcherQueue.TryEnqueue(() => target?.Focus(FocusState.Programmatic));
    }

    private void OnClientIdChanged(object sender, TextChangedEventArgs e) => Update();

    private void OnOptions(object sender, RoutedEventArgs e) => Go(AddAccountScreen.Options, null);

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_model.AddAccountRoutes.Back(_screen) is { } back)
        {
            Go(back, _screen);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        App.Current.OpenSettings(SettingsSection.Registration);
        Close();
    }

    private void OnSignIn(object sender, RoutedEventArgs e) => Submit();

    /// <summary>
    /// Through the ordinary client-id change, then on to its sign-in page; nothing opens a browser
    /// yet. Cancelling the sign-in afterwards keeps the registration that was explicitly chosen.
    /// </summary>
    private void OnUseShared(object sender, RoutedEventArgs e)
    {
        try
        {
            _model.ApplyClientId(AppSettings.SharedClientId);
            Go(AddAccountScreen.DefaultSignIn, null);
        }
        catch (Exception ex) when (ex is PimException or InvalidOperationException)
        {
            Error.Message = ex is PimException pim ? pim.UserMessage : ex.Message;
            Error.IsOpen = true;
        }
    }

    private async void Submit()
    {
        // One sign-in at a time: a repeated Enter while the picker or browser is open does nothing.
        if (_working || Method is not { } chosen || !_model.IsAvailable(chosen))
        {
            return;
        }

        _working = true;
        Error.IsOpen = false;
        ConsentNeeded.IsOpen = false;
        Update();
        var previousNotice = _model.Notice;
        bool added;
        try
        {
            // The model rechecks policy and availability itself and never substitutes a method.
            added = await _model.AddAccountAsync(chosen);
        }
        catch (Exception ex)
        {
            added = false;
            _model.Notice = ex.Message;
        }

        _working = false;
        if (added)
        {
            Close();
            return;
        }

        // The failure belongs to this window, not to the flyout's notice bar.
        if (_model.Notice == new PimException(PimErrorKind.ConsentRequired).UserMessage)
        {
            // Opening the page does not prove consent; the user signs in again once they hear back.
            ConsentNeeded.Message = $"An administrator in your organization must approve this app ({chosen.DetailedName}) before you can sign in. After they confirm, try again.";
            ConsentLink.NavigateUri = _model.SignInConsentUrl(chosen);
            ConsentLink.Visibility = ConsentLink.NavigateUri is null ? Visibility.Collapsed : Visibility.Visible;
            ConsentNeeded.IsOpen = true;
        }
        else
        {
            Error.Message = _model.Notice ?? "Sign-in did not complete";
            Error.IsOpen = true;
        }

        _model.Notice = previousNotice;
        Update();
    }
}
