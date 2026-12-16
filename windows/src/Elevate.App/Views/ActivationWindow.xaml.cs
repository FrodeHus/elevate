using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Coordination;
using Elevate.Core.Managed;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Elevate.App.Views;

/// <summary>
/// One role's activation form in a window of its own: the fallback for a notification or a global
/// shortcut, where the flyout cannot be relied on to present. Several roles are a step on the
/// flyout's review page (<see cref="BulkActivationContent"/>). Port of the macOS <c>ActivationView</c>.
/// </summary>
public sealed partial class ActivationWindow : Window
{
    private readonly AppModel _model;
    private readonly IReadOnlyList<RoleKey> _keys;

    public ActivationWindow(AppModel model, IReadOnlyList<RoleKey> keys)
    {
        InitializeComponent();
        _model = model;
        _keys = keys;
        DialogWindows.Configure(this, "Activate role", 420, 440, Root, autoHeight: true);
        LoadSingle(keys[0]);
    }

    /// <summary>One role: the heading, then the shared form over the model's session. A role's form is in one place at a time.</summary>
    private void LoadSingle(RoleKey key)
    {
        var role = _model.Role(key);
        Heading.Text = role?.DisplayName ?? "Activate role";
        Scope.Text = role?.Detail ?? string.Empty;
        Scope.Visibility = role?.Detail is null ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(Scope, key.Scope is AzureResourceScope azure ? azure.Scope : role?.Detail);
        Subtitle.Text = $"{_model.Tenant(key.TenantKey)?.DisplayName ?? key.TenantId} · {_model.Identity(key.IdentityId)?.Upn ?? key.IdentityId}";
        _model.ActivationWindowOpened(key);
        SingleForm.Bind(_model, key, compact: false);
        // Return never ends access: an extension review is sent by its button only.
        DialogWindows.DefaultButton(Root, SingleForm.Submit, () => !SingleForm.Extending);
        SingleForm.Done += (_, _) => Close();
        Closed += (_, _) =>
        {
            SingleForm.Unbind();
            _model.ActivationWindowClosed(key);
        };
    }

    public IReadOnlyList<RoleKey> Keys => _keys;
}
