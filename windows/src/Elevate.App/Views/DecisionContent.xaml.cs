using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>
/// One incoming request in full, then the decision on it, as a page over To review. Port of the
/// macOS <c>DecisionView</c>. Nothing is sent by Enter: only the button with the verb on it decides.
/// The step and the draft live in the model, so a flyout that closes and reopens comes back to them.
/// </summary>
public sealed partial class DecisionContent : UserControl
{
    private enum Step { Details, Decide, Done }

    private readonly AppModel _model;
    private readonly ApprovalKey _key;
    /// <summary>How the decision ended, for this page only.</summary>
    private string? _done;
    private bool _refreshing;
    private bool _filling;

    public DecisionContent(AppModel model, ApprovalKey key)
    {
        InitializeComponent();
        _model = model;
        _key = key;
        Loaded += (_, _) =>
        {
            _model.Changed -= OnModelChanged;
            _model.Changed += OnModelChanged;
            Fill();
        };
        Unloaded += (_, _) => _model.Changed -= OnModelChanged;
    }

    public ApprovalKey Key => _key;

    private Step CurrentStep => _done is not null ? Step.Done : _model.RequestDecision is null ? Step.Details : Step.Decide;

    private bool IsApprove => _model.RequestDecision == true;

    /// <summary>What was on screen when the reviewer started to decide: the decision is sent for exactly this.</summary>
    private ApprovalRequest? ReviewedRequest => _model.RequestDraft.Reviewed;

    private bool IsRunning => _model.DecisionInFlight.Contains(_key);

    /// <summary>Looked up in the unfiltered set so an active panel search never hides the request shown here.</summary>
    private ApprovalRequest? Live => _model.Approval(_key);

    // One draft per decision: what was typed for a denial never ends up on an approval.
    private string Draft
    {
        get => IsApprove ? _model.RequestDraft.ApproveReason : _model.RequestDraft.DenyReason;
        set
        {
            if (IsApprove) _model.RequestDraft.ApproveReason = value;
            else _model.RequestDraft.DenyReason = value;
        }
    }

    /// <summary>Why nothing may be sent now: offline, or the list behind the request could not be read again.</summary>
    private string? Blocked
    {
        get
        {
            var source = AppModel.SourceOf(_key);
            if (IsRunning || _model.CanAct(source)) return null;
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
        // The model's outcome stands in when the page was rebuilt while the decision was sent.
        if (_done is null && Live is null && !IsRunning && _model.AccessOutcome is { } outcome)
        {
            Finish(outcome);
            return;
        }

        if (CurrentStep == Step.Done)
        {
            return;
        }

        if (_model.Identity(_key.TenantKey.IdentityId) is null || _model.Tenant(_key.TenantKey) is null)
        {
            Closing("That account or tenant is no longer in Elevate. Nothing was sent.");
            return;
        }

        if ((IsRunning ? ReviewedRequest : Live) is not { } r)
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
                Foreground = (Brush)Shell.ThemeController.Resource("ElevateAttentionBrush"),
            });
            RefreshButton.Visibility = Visibility.Visible;
            RefreshButton.IsEnabled = !_refreshing && _model.IsOnline;
        }

        if (CurrentStep == Step.Decide)
        {
            Inputs.Visibility = Visibility.Visible;
            ReasonLabel.Text = IsApprove ? "Your reason (optional)" : "Your reason (required)";
            AutomationProperties.SetName(Justification, IsApprove ? "Your reason, optional" : "Your reason, required");
            if (Justification.Text != Draft) Justification.Text = Draft;
            Justification.IsEnabled = !IsRunning;
            CloseButton.Content = "Back";
            SubmitButton.Visibility = Visibility.Visible;
            SubmitButton.Content = IsApprove ? "Approve" : "Deny";
            AutomationProperties.SetName(SubmitButton, $"{(IsApprove ? "Approve" : "Deny")} {r.TargetName} for {r.RequesterName}");
            SubmitButton.IsEnabled = !IsRunning && Blocked is null && (IsApprove || !string.IsNullOrWhiteSpace(Draft));
            CloseButton.IsEnabled = !IsRunning;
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

        Running.IsActive = IsRunning;
        Running.Visibility = Sending.Visibility = IsRunning ? Visibility.Visible : Visibility.Collapsed;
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
        CloseButton.Content = "Back to To review";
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
        grid.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = (Brush)Shell.ThemeController.Resource("TextFillColorSecondaryBrush") });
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
        if (CurrentStep == Step.Decide && !IsRunning && Live is var now && now != ReviewedRequest)
        {
            // Gone: the page says so and Back returns to the list. Changed: it is read again before deciding.
            if (now is not null)
            {
                _model.ApprovalErrors[_key] = AppModel.RequestChanged;
            }

            _model.RequestDecision = null;
        }

        if (CurrentStep != Step.Done) Fill();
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
        _model.RequestDraft.Reviewed = r;
        _model.ApprovalErrors.Remove(_key);
        _model.RequestDecision = approve;
        Fill();
        Justification.Focus(FocusState.Programmatic);
    }

    private void OnBeginApprove(object sender, RoutedEventArgs e) => Begin(true);

    private void OnBeginDeny(object sender, RoutedEventArgs e) => Begin(false);

    private void OnClose(object sender, RoutedEventArgs e)
    {
        // The same one Back step as Escape and the header's arrow.
        if (CurrentStep == Step.Done) _model.CloseRequestReview();
        else _model.HandleEscape();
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
            if (CurrentStep != Step.Done) Fill();
        }
    }

    private async void OnSubmit(object sender, RoutedEventArgs e)
    {
        if (IsRunning || ReviewedRequest is not { } reviewed) return;
        var approve = IsApprove;
        var task = _model.DecideAsync(reviewed, approve, Draft);
        Fill();
        var outcome = await task;
        // The reviewer may have left and opened another request meanwhile: its draft is not this one's.
        if (_model.ReviewingRequest != _key)
        {
            return;
        }

        switch (outcome)
        {
            case DecisionOutcome.Submitted:
                Finish(approve ? "Approval submitted" : "Denial submitted");
                break;
            case DecisionOutcome.NoLongerPending:
                Finish(AppModel.NoLongerPending);
                break;
            case DecisionOutcome.Changed:
                _model.RequestDecision = null;
                Fill();
                break;
            default:
                Fill();
                break;
        }
    }

    private void Finish(string message)
    {
        _done = message;
        _model.RequestDecision = null;
        _model.RequestDraft.Reviewed = null;
        _model.RequestDraft.ApproveReason = _model.RequestDraft.DenyReason = string.Empty;
        Fill();
        Heading.Text = message;
        Heading.Visibility = Visibility.Visible;
        if (message == "Approval submitted")
        {
            Details.Children.Add(new TextBlock
            {
                Text = "The requester has access only after every approval stage is complete and the service has provisioned it.",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Shell.ThemeController.Resource("TextFillColorSecondaryBrush"),
            });
        }

        CloseButton.Content = "Back to To review";
        CloseButton.IsEnabled = true;
        Error.IsOpen = false;
        Running.Visibility = Sending.Visibility = Visibility.Collapsed;
        CloseButton.Focus(FocusState.Programmatic);
        // The outcome is an assertive live region; a TextBlock does not announce its own changes.
        FrameworkElementAutomationPeer.CreatePeerForElement(Heading)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
