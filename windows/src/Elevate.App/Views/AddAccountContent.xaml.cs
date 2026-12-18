using Elevate.App.Services;
using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>
/// Signs a new account in, as Settings → Accounts → Add account in the flyout. Leads with the
/// registration configured in Settings; the permitted alternatives sit behind "Other sign-in
/// options" as further pages. Which pages exist is <see cref="AddAccountRoutes"/>; what is typed is
/// the model's <see cref="AddAccountDraft"/>, so it survives the flyout hiding while the sign-in
/// picker or browser has focus. Port of the macOS <c>AddAccountView</c>.
/// </summary>
public sealed partial class AddAccountContent : UserControl
{
    private readonly AppModel _model;
    private readonly AddAccountDraft _draft;
    private readonly Dictionary<AddAccountScreen, Button> _rows = [];
    private AddAccountScreen? _drawn;
    private bool _filling;

    public AddAccountContent(AppModel model, AddAccountDraft draft)
    {
        InitializeComponent();
        _model = model;
        _draft = draft;
        // Kept in separate boxes so an id typed for one kind of registration never reaches the other.
        _filling = true;
        CustomClientId.Text = draft.CustomClientId;
        PinnedClientId.Text = draft.PinnedClientId;
        _filling = false;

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
        Loaded += (_, _) =>
        {
            _model.Changed += OnModelChanged;
            FocusPage(null);
        };
        Unloaded += (_, _) => _model.Changed -= OnModelChanged;
    }

    public AddAccountDraft Draft => _draft;

    private void OnModelChanged(object? sender, EventArgs e)
    {
        var moved = _drawn != _draft.Screen;
        Update();
        if (moved)
        {
            FocusPage(null);
        }
    }

    /// <summary>The method the current page signs in with, or null on a page that only navigates.</summary>
    private SignInMethod? Method => _draft.Screen switch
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
        if (_drawn != _draft.Screen)
        {
            _drawn = _draft.Screen;
            Setup.IsExpanded = false;
        }

        ShowOutcome();
        var routes = _model.AddAccountRoutes;
        var method = Method;
        ScreenTitle.Text = AddAccountRoutes.Title(_draft.Screen);
        ScreenSubtitle.Text = AddAccountRoutes.Subtitle(_draft.Screen);
        ScreenSubtitle.Visibility = Shown(ScreenSubtitle.Text.Length > 0);

        DefaultPage.Visibility = Shown(_draft.Screen == AddAccountScreen.DefaultSignIn);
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
        OptionsLink.IsEnabled = !_draft.Working;

        var list = _draft.Screen is AddAccountScreen.Options or AddAccountScreen.Setup;
        OptionsPage.Visibility = Shown(list);
        if (list)
        {
            BuildRows(routes);
        }

        var shared = _draft.Screen == AddAccountScreen.SharedApp;
        SharedAppPage.Visibility = Shown(shared);
        UseSharedButton.Visibility = Shown(shared);

        var tool = _draft.Screen is AddAccountScreen.AzureCLI or AddAccountScreen.AzurePowerShell;
        ToolPage.Visibility = Shown(tool);
        ToolLimit.Text = method?.LimitationSummary ?? string.Empty;

        var pinned = _draft.Screen == AddAccountScreen.Pinned;
        var custom = _draft.Screen == AddAccountScreen.Custom;
        ClientIdPage.Visibility = Shown(pinned || custom);
        PinnedClientId.Visibility = Shown(pinned);
        CustomClientId.Visibility = Shown(custom);
        PinnedClientId.IsEnabled = CustomClientId.IsEnabled = !_draft.Working;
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

        var blocked = _draft.Screen == AddAccountScreen.Blocked;
        // Settings is offered only when changing it can help; otherwise the organization's notice.
        SettingsHint.Visibility = Shown(routes.SettingsCanHelp && (blocked || shared));
        BlockedNotice.Visibility = Shown(blocked && !routes.SettingsCanHelp);
        BlockedNotice.Text = AppModel.DisallowedMethodNotice;

        var canSubmit = !_draft.Working && method is { } m && _model.IsAvailable(m);
        MicrosoftButton.IsEnabled = canSubmit;
        SignInButton.IsEnabled = canSubmit;
        SignInButton.Visibility = Shown(method is not null && _draft.Screen != AddAccountScreen.DefaultSignIn);
        BackButton.Visibility = Shown(routes.Back(_draft.Screen) is not null);
        BackButton.IsEnabled = !_draft.Working;
        CancelButton.Content = blocked ? "Close" : "Cancel";
        CancelButton.IsEnabled = !_draft.Working || blocked;
        Working.IsActive = _draft.Working;
        Working.Visibility = Shown(_draft.Working);
    }

    private void BuildRows(AddAccountRoutes routes)
    {
        OptionRows.Children.Clear();
        _rows.Clear();
        if (_draft.Screen == AddAccountScreen.Setup)
        {
            // As the onboarding design leads: the organization's app (set in Settings), the shared app, then the rest.
            AddRow(null, "Use your organization's app", "Configure an application ID supplied by your IT team.", "\uE821",
                () => _model.OpenSettings(SettingsSection.Registration));
            if (routes.OffersSharedApp)
            {
                AddRow(AddAccountScreen.SharedApp, AddAccountRoutes.Title(AddAccountScreen.SharedApp), AddAccountRoutes.Subtitle(AddAccountScreen.SharedApp),
                    Glyph(AddAccountScreen.SharedApp), () => Go(AddAccountScreen.SharedApp, null));
            }

            if (routes.Alternatives.Count > 0)
            {
                AddRow(AddAccountScreen.Options, AddAccountRoutes.Title(AddAccountScreen.Options), "Azure CLI, Azure PowerShell or another application.",
                    "\uE712", () => Go(AddAccountScreen.Options, null));
            }

            return;
        }

        foreach (var option in routes.Alternatives)
        {
            AddRow(option, AddAccountRoutes.Title(option), AddAccountRoutes.Subtitle(option), Glyph(option), () => Go(option, null));
        }
    }

    private void AddRow(AddAccountScreen? key, string title, string subtitle, string glyph, Action click)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        text.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Shell.ThemeController.Resource("TextFillColorSecondaryBrush"),
        });
        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 22,
            Foreground = (Brush)Shell.ThemeController.Resource("ElevateAccentBrush"),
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
            IsEnabled = !_draft.Working,
        };
        AutomationProperties.SetName(row, $"{title}. {subtitle}");
        row.Click += (_, _) => click();
        OptionRows.Children.Add(row);
        if (key is { } screen)
        {
            _rows[screen] = row;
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
        _model.GoAddAccount(next);
        _drawn = next;
        Setup.IsExpanded = false;
        Update();
        FocusPage(cameFrom);
    }

    /// <summary>How the last sign-in ended, from the draft: consent told apart from other failures.</summary>
    private void ShowOutcome()
    {
        if (_draft.ConsentNeeded is { } method)
        {
            // Opening the page does not prove consent; the user signs in again once they hear back.
            ConsentNeeded.Message = $"An administrator in your organization must approve this app ({method.DetailedName}) before you can sign in. After they confirm, try again.";
            ConsentLink.NavigateUri = _model.SignInConsentUrl(method);
            ConsentLink.Visibility = ConsentLink.NavigateUri is null ? Visibility.Collapsed : Visibility.Visible;
        }

        ConsentNeeded.IsOpen = _draft.ConsentNeeded is not null;
        Error.Message = _draft.Error ?? string.Empty;
        Error.IsOpen = _draft.Error is not null;
    }

    /// <summary>Focus follows the page; going back, it returns to the row that was left.</summary>
    private void FocusPage(AddAccountScreen? cameFrom)
    {
        Control? target = _draft.Screen switch
        {
            AddAccountScreen.DefaultSignIn => cameFrom is null ? MicrosoftButton : OptionsLink,
            AddAccountScreen.Options or AddAccountScreen.Setup => cameFrom is { } left && _rows.TryGetValue(left, out var row) ? row : OptionRows.Children.OfType<Control>().FirstOrDefault(),
            AddAccountScreen.Pinned => PinnedClientId,
            AddAccountScreen.Custom => CustomClientId,
            AddAccountScreen.Blocked => CancelButton,
            AddAccountScreen.SharedApp => UseSharedButton,
            _ => SignInButton,
        };
        DispatcherQueue.TryEnqueue(() => target?.Focus(FocusState.Programmatic));
    }

    private void OnClientIdChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox box && AppSettings.PastedClientId(box.Text) is var id && id != box.Text)
        {
            // Setting the text raises this again with the clean id.
            box.Text = id;
            box.SelectionStart = id.Length;
            return;
        }

        if (_filling)
        {
            return;
        }

        _draft.CustomClientId = CustomClientId.Text;
        _draft.PinnedClientId = PinnedClientId.Text;
        Update();
    }

    private void OnOptions(object sender, RoutedEventArgs e) => Go(AddAccountScreen.Options, null);

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_model.AddAccountRoutes.Back(_draft.Screen) is { } back)
        {
            Go(back, _draft.Screen);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _model.CloseAddAccount();

    private void OnOpenSettings(object sender, RoutedEventArgs e) => _model.OpenSettings(SettingsSection.Registration);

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
            _draft.Error = ex is PimException pim ? pim.UserMessage : ex.Message;
            Update();
        }
    }

    private void Submit()
    {
        // One sign-in at a time: a repeated Enter while the picker or browser is open does nothing.
        if (_draft.Working || Method is not { } chosen || !_model.IsAvailable(chosen))
        {
            return;
        }

        _ = _model.SubmitAddAccountAsync(chosen);
    }
}
