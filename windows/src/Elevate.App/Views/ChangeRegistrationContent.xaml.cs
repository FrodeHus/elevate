using Elevate.App.Services;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Elevate.App.Views;

/// <summary>
/// Moves an account onto an Entra app registration — the Settings one or one of its own. For an
/// account already on an Entra app registration this switches it between the two; for an Azure CLI,
/// Azure PowerShell or other-app account it upgrades it, so Elevate can also read and activate
/// Entra roles and PIM for Groups for it. The switch is saved only after the same account signs in
/// with the new registration. Port of the macOS <c>ChangeRegistrationView</c>.
/// </summary>
public sealed partial class ChangeRegistrationContent : UserControl
{
    private readonly AppModel _model;
    private readonly RegistrationDraft _draft;
    private readonly string _identityId;
    private bool _filling;

    public ChangeRegistrationContent(AppModel model, RegistrationDraft draft)
    {
        InitializeComponent();
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(draft);
        _model = model;
        _draft = draft;
        var identityId = draft.IdentityId;
        _identityId = identityId;
        var identity = model.Identity(identityId);
        var isUpgrade = identity is not null && !identity.SignInMethod.IsOwnApp;
        var title = identity is null
            ? "App registration"
            : isUpgrade
                ? $"Upgrade {identity.Upn} to an Entra app registration"
                : $"App registration for {identity.Upn}";
        Heading.Text = title;
        Account.Text = identity?.Upn ?? identityId;
        CurrentMethod.Text = identity?.SignInMethod.DetailedName ?? string.Empty;
        Intro.Text = identity is null
            ? string.Empty
            : isUpgrade
                ? $"{identity.Upn} signs in with the {identity.SignInMethod.DisplayName} today. With an Entra app registration Elevate also reads and activates Entra roles and PIM for Groups. Elevate signs the account in with the registration you choose and keeps its tenants, roles and profiles. Nothing changes if the sign-in is cancelled or a different account signs in."
                : $"Elevate signs {identity.Upn} in with the registration you choose and keeps its tenants, roles and profiles. Nothing changes if the sign-in is cancelled or a different account signs in.";

        SettingsRegistration.Content = $"Follow the registration in Settings ({model.SettingsRegistrationLabel})";
        SettingsRegistration.IsEnabled = model.IsAvailable(SignInMethod.OwnApp);
        PinnedRegistration.Visibility = model.CanPin ? Visibility.Visible : Visibility.Collapsed;
        _filling = true;
        PinnedClientId.Text = draft.ClientId;
        PinnedRegistration.IsChecked = draft.UsePinned;
        SettingsRegistration.IsChecked = !draft.UsePinned;
        _filling = false;
        Update();
        Loaded += (_, _) => _model.Changed += OnModelChanged;
        Unloaded += (_, _) => _model.Changed -= OnModelChanged;
    }

    public RegistrationDraft Draft => _draft;

    private void OnModelChanged(object? sender, EventArgs e) => Update();

    private SignInMethod Target
    {
        get
        {
            if (PinnedRegistration.IsChecked != true)
            {
                return SignInMethod.OwnApp;
            }

            var id = PinnedClientId.Text.Trim();
            return SignInMethod.PinnedApp(id.Length > 0 ? id : "-");
        }
    }

    private void Update()
    {
        var pinnedChosen = PinnedRegistration.IsChecked == true;
        PinnedRow.Visibility = pinnedChosen ? Visibility.Visible : Visibility.Collapsed;
        var typed = PinnedClientId.Text.Trim();
        var isGuid = AppSettings.IsValidClientId(typed);
        PinnedHint.Visibility = pinnedChosen && typed.Length > 0 && !isGuid ? Visibility.Visible : Visibility.Collapsed;
        PinnedMatchHint.Visibility = pinnedChosen && isGuid && _model.MatchesSettingsClientId(typed)
            ? Visibility.Visible
            : Visibility.Collapsed;

        var identity = _model.Identity(_identityId);
        var busy = _model.IsAccountBusy(_identityId);
        var working = _draft.Working;
        ApplyButton.IsEnabled = !working && identity is not null && Target != identity.SignInMethod
            && _model.IsAvailable(Target) && !busy;
        CancelButton.IsEnabled = !working;
        Working.IsActive = working;
        Working.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
        if (_draft.Error is { } error)
        {
            Error.Severity = InfoBarSeverity.Error;
            Error.Message = error;
            Error.IsOpen = true;
        }
        else if (busy && !working)
        {
            Error.Severity = InfoBarSeverity.Warning;
            Error.Message = "Wait for this account's requests to finish.";
            Error.IsOpen = true;
        }
        else
        {
            Error.IsOpen = false;
        }
    }

    private void OnChoiceChanged(object sender, RoutedEventArgs e)
    {
        if (!_filling)
        {
            _draft.UsePinned = PinnedRegistration.IsChecked == true;
            Update();
        }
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

        if (!_filling)
        {
            _draft.ClientId = PinnedClientId.Text;
            Update();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _model.CloseAccountPage();

    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (!_draft.Working)
        {
            _ = _model.SubmitRegistrationChangeAsync(Target);
        }
    }
}
