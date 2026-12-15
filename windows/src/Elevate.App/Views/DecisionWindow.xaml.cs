using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>
/// One incoming request in full, then the decision on it. Port of the macOS <c>DecisionView</c>.
/// Nothing is sent by Enter: only the button with the verb on it decides.
/// </summary>
public sealed partial class DecisionWindow : Window
{
    private enum Step { Details, Decide, Done }

    private readonly AppModel _model;
    private readonly ApprovalKey _key;
    private Step _step = Step.Details;
    private bool _approve;

    /// <summary>What was on screen when the reviewer started to decide: the decision is sent for exactly this.</summary>
    private ApprovalRequest? _reviewed;

    // One draft per decision: what was typed for a denial never ends up on an approval.
    private string _approveReason = string.Empty;
    private string _denyReason = string.Empty;
    private bool _running;
    private bool _refreshing;
    private bool _filling;

    public DecisionWindow(AppModel model, ApprovalKey key)
    {
        InitializeComponent();
        _model = model;
        _key = key;
        DialogWindows.Configure(this, "Review request", 480, 520, Root, autoHeight: true);
        Fill();
        _model.Changed += OnModelChanged;
        Closed += (_, _) => _model.Changed -= OnModelChanged;
    }

    public ApprovalKey Key => _key;

    /// <summary>Looked up in the unfiltered set so an active panel search never hides the request shown here.</summary>
    private ApprovalRequest? Live => _model.Approval(_key);

    private string Draft
    {
        get => _approve ? _approveReason : _denyReason;
        set
        {
            if (_approve) _approveReason = value;
            else _denyReason = value;
        }
    }

    /// <summary>Why nothing may be sent now: offline, or the list behind the request could not be read again.</summary>
    private string? Blocked
    {
        get
        {
            var source = AppModel.SourceOf(_key);
            if (_running || _model.CanAct(source)) return null;
            if (!_model.IsOnline) return "Offline. Reconnect to make changes.";
            var read = _model.StaleCaption(source) is { } stale ? $" {stale}." : string.Empty;
            return _model.Problem(source)?.Kind == AccessProblemKind.SignIn
                ? $"Sign in again before making changes.{read}"
                : $"Refresh before making changes.{read}";
        }
    }

    private void Fill()
    {
        _filling = true;
        try
        {
            Draw();
        }
        finally
        {
            _filling = false;
        }
    }

    private void Draw()
    {
        Details.Children.Clear();
        Hide(Inputs, RefreshButton, PortalButton, DenyButton, ApproveButton, SubmitButton);
        ReasonBlock.Visibility = Visibility.Collapsed;
        Title = Heading.Text = _step == Step.Decide ? (_approve ? "Approve request" : "Deny request") : "Review request";
        if (_step == Step.Done)
        {
            return;
        }

        if (_model.Identity(_key.TenantKey.IdentityId) is null || _model.Tenant(_key.TenantKey) is null)
        {
            Closing("That account or tenant is no longer in Elevate. Nothing was sent.");
            return;
        }

        if ((_running ? _reviewed : Live) is not { } r)
        {
            Closing(AppModel.NoLongerPending);
            return;
        }

        Details.Children.Add(Line("Requester", r.RequesterName, bold: true));
        Details.Children.Add(Line(r.Kind == RoleScopeKind.Group ? "Group" : "Role", r.TargetName));
        Details.Children.Add(Line("Scope", _model.ApprovalScopeText(r)));
        if (r.ExactReference is { } reference)
        {
            Details.Children.Add(Line(r.Kind is RoleScopeKind.Group or RoleScopeKind.AppRole ? "ID" : "Path", reference, mono: true));
        }

        Details.Children.Add(Line("Deciding as", _model.Identity(_key.TenantKey.IdentityId)?.Upn ?? _key.TenantKey.IdentityId));
        Details.Children.Add(Line("Tenant", _model.ApprovalTenantName(r)));
        Details.Children.Add(Line("Request", r.ActionTitle));
        Details.Children.Add(Line("Duration", r.RequestedDuration is { } d ? Countdown.Label(d) : "Not stated"));
        Details.Children.Add(Line("Submitted", r.CreatedAt is { } created ? created.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) : "Time unavailable"));
        ReasonBlock.Visibility = Visibility.Visible;
        RequesterReason.Text = string.IsNullOrWhiteSpace(r.Justification) ? "No reason provided" : r.Justification;

        if (Blocked is { } blocked)
        {
            Details.Children.Add(new TextBlock
            {
                Text = blocked,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = (Brush)Application.Current.Resources["ElevateAttentionBrush"],
            });
            RefreshButton.Visibility = Visibility.Visible;
            RefreshButton.IsEnabled = !_refreshing && _model.IsOnline;
        }

        if (_step == Step.Decide)
        {
            Inputs.Visibility = Visibility.Visible;
            ReasonLabel.Text = _approve ? "Your reason (optional)" : "Your reason (required)";
            AutomationProperties.SetName(Justification, _approve ? "Your reason, optional" : "Your reason, required");
            if (Justification.Text != Draft) Justification.Text = Draft;
            Justification.IsEnabled = !_running;
            CloseButton.Content = "Back";
            SubmitButton.Visibility = Visibility.Visible;
            SubmitButton.Content = _approve ? "Approve" : "Deny";
            AutomationProperties.SetName(SubmitButton, $"{(_approve ? "Approve" : "Deny")} {r.TargetName} for {r.RequesterName}");
            SubmitButton.IsEnabled = !_running && Blocked is null && (_approve || !string.IsNullOrWhiteSpace(Draft));
            CloseButton.IsEnabled = !_running;
        }
        else if (r.PortalReason is { } reason)
        {
            Details.Children.Add(new TextBlock
            {
                Text = $"{reason} Open Privileged Identity Management, then Approve requests.",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
            });
            PortalButton.Content = $"Open {Portal.Title}";
            PortalButton.Visibility = Visibility.Visible;
            CloseButton.Content = "Close";
        }
        else
        {
            CloseButton.Content = "Close";
            DenyButton.Visibility = ApproveButton.Visibility = Visibility.Visible;
            DenyButton.IsEnabled = ApproveButton.IsEnabled = Blocked is null;
        }

        Running.IsActive = _running;
        Running.Visibility = Sending.Visibility = _running ? Visibility.Visible : Visibility.Collapsed;
        if (_model.ApprovalErrors.TryGetValue(_key, out var error))
        {
            Error.Message = error;
            Error.IsOpen = true;
        }
        else
        {
            Error.IsOpen = false;
        }
    }

    private AdminPortal Portal => _key.Kind == RoleScopeKind.AzureResource ? AdminPortal.Azure : AdminPortal.Entra;

    private void Closing(string message)
    {
        Details.Children.Add(new TextBlock { Text = message, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        CloseButton.Content = "Close";
        CloseButton.IsEnabled = true;
        Error.IsOpen = false;
        Running.Visibility = Sending.Visibility = Visibility.Collapsed;
    }

    private static void Hide(params UIElement[] elements)
    {
        foreach (var e in elements) e.Visibility = Visibility.Collapsed;
    }

    private static Grid Line(string label, string value, bool bold = false, bool mono = false)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] });
        var text = new TextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        if (bold) text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        if (mono) text.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private void OnModelChanged(object? sender, EventArgs e)
    {
        // A refresh that brings the same request leaves the draft alone; a changed one is read again first.
        if (_step == Step.Decide && !_running && Live is var now && now != _reviewed)
        {
            // Gone: the window says so and Close closes. Changed: it is read again before deciding.
            if (now is not null)
            {
                _model.ApprovalErrors[_key] = AppModel.RequestChanged;
            }

            _step = Step.Details;
        }

        if (_step != Step.Done) Fill();
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling) return;
        Draft = Justification.Text;
        Fill();
    }

    private void Begin(bool approve)
    {
        if (Live is not { } r || Blocked is not null) return;
        _reviewed = r;
        _approve = approve;
        _model.ApprovalErrors.Remove(_key);
        _step = Step.Decide;
        Fill();
        Justification.Focus(FocusState.Programmatic);
    }

    private void OnBeginApprove(object sender, RoutedEventArgs e) => Begin(true);

    private void OnBeginDeny(object sender, RoutedEventArgs e) => Begin(false);

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (_step == Step.Decide)
        {
            if (_running) return;
            _step = Step.Details;
            Fill();
            return;
        }

        Close();
    }

    private void OnPortal(object sender, RoutedEventArgs e) =>
        _ = Windows.System.Launcher.LaunchUriAsync(Portal.Uri(_key.TenantKey.TenantId));

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        _refreshing = true;
        Fill();
        try
        {
            await _model.RefreshAsync(_key.TenantKey, new HashSet<RoleScopeKind> { _key.Kind });
        }
        finally
        {
            _refreshing = false;
            if (_step != Step.Done) Fill();
        }
    }

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        if (_running || _reviewed is not { } reviewed) return;
        _running = true;
        Fill();
        var outcome = await _model.DecideAsync(reviewed, _approve, Draft);
        // A sign-in prompt may have taken the focus to the browser.
        DialogWindows.Front(this);
        _running = false;
        switch (outcome)
        {
            case DecisionOutcome.Submitted:
                Finish(_approve ? "Approval submitted" : "Denial submitted");
                break;
            case DecisionOutcome.NoLongerPending:
                Finish(AppModel.NoLongerPending);
                break;
            case DecisionOutcome.Changed:
                _step = Step.Details;
                Fill();
                break;
            default:
                Fill();
                break;
        }
    }

    private void Finish(string message)
    {
        _approveReason = _denyReason = string.Empty;
        _step = Step.Done;
        Fill();
        Heading.Text = message;
        if (message == "Approval submitted")
        {
            Details.Children.Add(new TextBlock
            {
                Text = "The requester has access only after every approval stage is complete and the service has provisioned it.",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
        }

        CloseButton.Content = "Close";
        CloseButton.IsEnabled = true;
        Error.IsOpen = false;
        Running.Visibility = Sending.Visibility = Visibility.Collapsed;
        CloseButton.Focus(FocusState.Programmatic);
    }
}
