using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Elevate.App.Views;

/// <summary>"Add tenant" (a domain or id) for one account. Discovery is a page of Settings. Port of the macOS <c>AddTenantView</c>.</summary>
public sealed partial class TenantWindow : Window
{
    private readonly AppModel _model;
    private readonly string _identityId;
    private bool _working;

    public TenantWindow(AppModel model, string identityId)
    {
        InitializeComponent();
        _model = model;
        _identityId = identityId;
        DialogWindows.Configure(this, "Add tenant", 440, 260, Root, autoHeight: true);
        Account.Text = model.Identity(identityId)?.Upn ?? identityId;
        DialogWindows.DefaultButton(Root, PrimaryButton);
        Update();
    }

    public string IdentityId => _identityId;

    private void Update()
    {
        PrimaryButton.IsEnabled = !_working && Input.Text.Trim().Length > 0;
        CancelButton.IsEnabled = !_working;
        Working.IsActive = _working;
        Working.Visibility = _working ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) => Update();

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private async void OnPrimary(object sender, RoutedEventArgs e)
    {
        if (_working)
        {
            return;
        }

        _working = true;
        Error.IsOpen = false;
        Update();
        try
        {
            await _model.AddTenantAsync(_identityId, Input.Text.Trim());
            Close();
            return;
        }
        catch (Exception ex)
        {
            Error.Message = AppModel.Describe(ex);
            Error.IsOpen = true;
        }

        _working = false;
        Update();
    }
}
