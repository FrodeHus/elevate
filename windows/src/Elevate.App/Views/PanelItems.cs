using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Elevate.App.Services;
using Elevate.App.ViewModels;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Elevate.Core.Providers;
using Elevate.Core.Support;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>The dot at the start of a row, from the assignment's status.</summary>
public enum RowStatus
{
    None,
    Active,

    /// <summary>
    /// Active as far as PIM is concerned, but the access is not usable yet — or was still not
    /// usable when Elevate gave up asking. The countdown runs either way; the row says which.
    /// </summary>
    Propagating,
    Scheduled,
    Pending,
    Provisioning,
    Failed,
}

/// <summary>Base of everything the panel list shows.</summary>
public abstract class PanelItem : ObservableObject
{
    /// <summary>Stable identity for reconciliation.</summary>
    public abstract string Key { get; }
}

/// <summary>A caption row: an empty pivot, a groups-off reason.</summary>
public sealed class NoteRow(string key, string text) : PanelItem
{
    private string _text = text;
    private TenantKey? _configureTenant;

    public override string Key { get; } = key;

    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value);
    }

    /// <summary>
    /// Set on "No roles configured." for a manual-roles tenant: the row offers Configure… inline,
    /// so the fix is not two clicks away in the tenant menu.
    /// </summary>
    public TenantKey? ConfigureTenant
    {
        get => _configureTenant;
        set
        {
            if (SetProperty(ref _configureTenant, value))
            {
                OnPropertyChanged(nameof(ConfigureVisibility));
            }
        }
    }

    public Visibility ConfigureVisibility => ConfigureTenant is null ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>One eligible role (or one active assignment in the summary), with everything its row shows.</summary>
public sealed class RoleRow : PanelItem
{
    public RoleRow(RoleKey roleKey, bool isSummary, AssignmentId? instance = null)
    {
        RoleKey = roleKey;
        IsSummary = isSummary;
        Instance = instance;
        // One role can hold several assignments at once: each is a row of its own.
        Key = (isSummary ? "active:" : "role:") + roleKey + (instance is { Instance.Length: > 0 } i ? "#" + i.Instance : string.Empty);
        Place = isSummary ? ActivationCardPlace.ActiveNow : ActivationCardPlace.RoleList;
    }

    /// <summary>Which of the role's rows this is: the activation card opens under the one that was clicked.</summary>
    public ActivationCardPlace Place { get; set; }

    /// <summary>This row hosts the open activation card. Read from the model: rows are rebuilt on every change.</summary>
    public bool Expanded => App.Current.Model?.ExpandedActivation == new ActivationCardHost(RoleKey, Place);

    public Visibility CardVisibility => Expanded ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A collapsed card whose activation failed: the row says so; opening it shows why.</summary>
    public Visibility ActivationFailedVisibility =>
        !Expanded && App.Current.Model?.ActivationSessions.GetValueOrDefault(RoleKey)?.Failed == true ? Visibility.Visible : Visibility.Collapsed;

    public override string Key { get; }

    public RoleKey RoleKey { get; }

    /// <summary>The assignment this row stands for; null for an eligibility with nothing active or requested.</summary>
    public AssignmentId? Instance { get; }

    /// <summary>Rows in the pinned "Active now" group never offer Activate and carry a tenant · account caption.</summary>
    public bool IsSummary { get; }

    public bool Favorite { get; private set; }
    public bool FavoriteEnabled { get; private set; }
    /// <summary>A role that cannot be activated gets no star, unless it already is a favourite (so it can go).</summary>
    public bool FavoriteAllowed { get; private set; }
    private string FavoriteVerb => Favorite ? "Remove from favorites" : "Add to favorites";
    public string FavoriteTip => FavoriteEnabled ? $"{FavoriteVerb}: {Name}" : ProfileActions.PinRefusedHint;
    public string FavoriteGlyph => Favorite ? "\uE735" : "\uE734";
    /// <summary>Role, scope, tenant and account, so the label names the exact target; and why a full sidebar turns it off.</summary>
    public string FavoriteAction => $"{FavoriteVerb}, {FavoriteName}, {FavoriteContext}" + (FavoriteEnabled ? string.Empty : ". " + ProfileActions.PinRefusedHint);
    public Brush FavoriteBrush => (Brush)Shell.ThemeController.Resource(Favorite ? "ElevateFavoriteBrush" : "TextFillColorSecondaryBrush");
    public Visibility FavoriteVisibility => IsSummary || SelectMode || !FavoriteAllowed ? Visibility.Collapsed : Visibility.Visible;
    public string FavoriteName { get; private set; } = string.Empty;
    public string FavoriteContext { get; private set; } = string.Empty;

    public void LoadFavorite(AppModel model, EligibleRole role)
    {
        Favorite = model.IsFavorite(role.Key);
        FavoriteEnabled = Favorite || model.CanPinAnotherProfile;
        FavoriteAllowed = Favorite || model.CanSelect(role.Key);
        FavoriteName = string.IsNullOrEmpty(role.Detail) ? role.DisplayName : $"{role.DisplayName} · {role.Detail}";
        FavoriteContext = $"{model.Tenant(role.Key.TenantKey)?.DisplayName ?? role.Key.TenantId}, {model.Identity(role.Key.IdentityId)?.Upn ?? role.Key.IdentityId}";
    }

    private string _name = string.Empty;
    private string? _detail;
    private string? _detailTooltip;
    private RowStatus _status;
    private string _countdown = string.Empty;
    private bool _countdownSoon;
    private string? _statusText;
    private string? _statusTooltip;
    private string? _failedText;
    private bool _showActivate;
    private bool _showExtend;
    private bool _showDeactivate;
    private bool _deactivateEnabled;
    private string? _deactivateTooltip;
    private bool _showCancel;
    private bool _showCancelPending;
    private ActivationIconPhase _deactivationPhase;
    public ActivationIconPhase DeactivationPhase { get => _deactivationPhase; set => SetProperty(ref _deactivationPhase, value); }
    private bool _inFlight;
    private bool _selectMode;
    private bool _selected;
    private bool _selectEnabled;
    private string? _viewOnlyReason;
    private bool _online = true;
    private string? _policyNotes;
    private string? _policyTooltip;
    private bool _requiresApproval;
    private bool _isNew;
    private bool _isPrivileged;

    public string Name { get => _name; set => SetProperty(ref _name, value); }

    public string? Detail { get => _detail; set => SetProperty(ref _detail, value); }

    public string? DetailTooltip { get => _detailTooltip; set => SetProperty(ref _detailTooltip, value); }

    public RowStatus Status { get => _status; set => SetProperty(ref _status, value); }

    public string Countdown { get => _countdown; set => SetProperty(ref _countdown, value); }

    public bool CountdownSoon { get => _countdownSoon; set => SetProperty(ref _countdownSoon, value); }

    private double? _timeLeft;

    /// <summary>The share of an activation still ahead, for the bar in the Active now rows; null draws none.</summary>
    public double? TimeLeft { get => _timeLeft; set => SetProperty(ref _timeLeft, value); }

    public double TimeLeftValue => TimeLeft ?? 0;

    public Visibility TimeLeftVisibility => TimeLeft is null ? Visibility.Collapsed : Visibility.Visible;

    public Brush TimeLeftBrush => (Brush)Shell.ThemeController.Resource(CountdownSoon ? "ElevateAttentionBrush" : "ElevateActiveBrush");

    /// <summary>"awaiting approval", "provisioning", "starts in 2 h", "propagating (~3 min)".</summary>
    public string? StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }

    /// <summary>What <see cref="StatusText"/> means, when it is worth more than the two words on the row.</summary>
    public string? StatusTooltip { get => _statusTooltip; set => SetProperty(ref _statusTooltip, value); }

    public string? FailedText { get => _failedText; set => SetProperty(ref _failedText, value); }

    /// <summary>"Last read 10:25" while the list behind a request could not be read again; a note, not a failure.</summary>
    public string? StaleText { get => _staleText; set => SetProperty(ref _staleText, value); }

    private string? _staleText;

    public Visibility StaleVisibility => string.IsNullOrEmpty(StaleText) || !string.IsNullOrEmpty(FailedText) ? Visibility.Collapsed : Visibility.Visible;

    public bool ShowActivate { get => _showActivate; set => SetProperty(ref _showActivate, value); }

    public bool ShowExtend { get => _showExtend; set => SetProperty(ref _showExtend, value); }


    public bool ShowDeactivate { get => _showDeactivate; set => SetProperty(ref _showDeactivate, value); }

    public bool DeactivateEnabled { get => _deactivateEnabled; set => SetProperty(ref _deactivateEnabled, value); }

    public string? DeactivateTooltip { get => _deactivateTooltip; set => SetProperty(ref _deactivateTooltip, value); }

    /// <summary>Cancel for a scheduled activation.</summary>
    public bool ShowCancel { get => _showCancel; set => SetProperty(ref _showCancel, value); }

    /// <summary>Cancel for a request awaiting approval.</summary>
    public bool ShowCancelPending { get => _showCancelPending; set => SetProperty(ref _showCancelPending, value); }

    public bool InFlight { get => _inFlight; set => SetProperty(ref _inFlight, value); }

    public bool SelectMode { get => _selectMode; set => SetProperty(ref _selectMode, value); }

    public bool Selected { get => _selected; set => SetProperty(ref _selected, value); }

    public bool SelectEnabled { get => _selectEnabled; set => SetProperty(ref _selectEnabled, value); }

    public string? ViewOnlyReason { get => _viewOnlyReason; set => SetProperty(ref _viewOnlyReason, value); }

    public bool Online { get => _online; set => SetProperty(ref _online, value); }

    /// <summary>"approval · MFA · Conditional Access": what the policy will ask for, shown while nothing is active.</summary>
    public string? PolicyNotes { get => _policyNotes; set => SetProperty(ref _policyNotes, value); }

    public string? PolicyTooltip { get => _policyTooltip; set => SetProperty(ref _policyTooltip, value); }

    /// <summary>The primary action is a request, not an activation, when an approver must accept it.</summary>
    public bool RequiresApproval { get => _requiresApproval; set => SetProperty(ref _requiresApproval, value); }

    /// <summary>Added since the last discovery: a "new" badge and a faint accent tint until the second panel open.</summary>
    public bool IsNew { get => _isNew; set => SetProperty(ref _isNew, value); }

    public bool IsPrivileged { get => _isPrivileged; set => SetProperty(ref _isPrivileged, value); }

    public Visibility ShieldVisibility => IsPrivileged ? Visibility.Visible : Visibility.Collapsed;

    private int _depth;

    /// <summary>How deep under the Azure pivot's scope tree this row sits; 0 everywhere else.</summary>
    public int Depth
    {
        get => _depth;
        set
        {
            if (SetProperty(ref _depth, value))
            {
                OnPropertyChanged(nameof(Indent));
            }
        }
    }

    public Thickness Indent => PanelIndent.For(Depth);

    // Derived, for x:Bind (recomputed through the notifications of the properties above).
    public Visibility DetailVisibility => string.IsNullOrEmpty(Detail) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility PolicyVisibility => string.IsNullOrEmpty(PolicyNotes) ? Visibility.Collapsed : Visibility.Visible;

    public string ActivateText => RequiresApproval ? "Request" : "Activate";

    public string ActivateTooltip => RequiresApproval
        ? "Request activation; an approver must accept it first. Ctrl-click to request with the last reason and duration"
        : "Activate this role. Ctrl-click to activate with the last reason and duration";

    /// <summary>
    /// The countdown shows while the role is propagating too: the clock started when PIM recorded
    /// the activation, whatever the access is doing, and hiding it would understate how little is left.
    /// </summary>
    public Visibility CountdownVisibility =>
        Status is RowStatus.Active or RowStatus.Propagating ? Visibility.Visible : Visibility.Collapsed;

    public Visibility StatusTextVisibility => string.IsNullOrEmpty(StatusText) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility FailedVisibility => string.IsNullOrEmpty(FailedText) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ActivateVisibility => ShowActivate && !SelectMode && !InFlight && !Expanded ? Visibility.Visible : Visibility.Collapsed;

    // Select mode is for choosing: every per-row action steps aside, the status stays.
    public Visibility ExtendVisibility => ShowExtend && !SelectMode && !InFlight && !Expanded ? Visibility.Visible : Visibility.Collapsed;

    // Deactivate steps aside while the Extend card is open.
    public Visibility DeactivateVisibility => ShowDeactivate && !SelectMode && !InFlight && !Expanded ? Visibility.Visible : Visibility.Collapsed;

    public Visibility CancelVisibility => ShowCancel && !SelectMode && !InFlight ? Visibility.Visible : Visibility.Collapsed;

    public Visibility CancelPendingVisibility => ShowCancelPending && !SelectMode && !InFlight ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ProvisioningVisibility => Status == RowStatus.Provisioning && !InFlight ? Visibility.Visible : Visibility.Collapsed;

    public Visibility StatusDotVisibility => DeactivationPhase == ActivationIconPhase.Hidden && Status != RowStatus.None ? Visibility.Visible : Visibility.Collapsed;
    public Visibility StatusSlotVisibility => Status != RowStatus.None || DeactivationPhase != ActivationIconPhase.Hidden ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The row animates its own request, with the card open or collapsed.</summary>
    public ActivationIconPhase InFlightPhase => InFlight && DeactivationPhase == ActivationIconPhase.Hidden ? ActivationIconPhase.Working : ActivationIconPhase.Hidden;

    /// <summary>The only request a pending row can send is its withdrawal: the chevrons point down for it.</summary>
    public bool Withdrawing => Status == RowStatus.Pending;

    /// <summary>What the request in flight is doing. An active row can only extend: deactivation has its own label.</summary>
    public string InFlightCaption => Status switch
    {
        RowStatus.Pending => "withdrawing",
        RowStatus.Active or RowStatus.Propagating => "extending",
        _ => "activating",
    };

    public Visibility InFlightCaptionVisibility => InFlightPhase == ActivationIconPhase.Hidden ? Visibility.Collapsed : Visibility.Visible;

    public Visibility SelectVisibility => SelectMode ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>"Select Global Reader": the checkbox names its role, not a generic "Select role".</summary>
    public string SelectLabel => $"Select {Name}";

    public Visibility ViewOnlyVisibility => Status == RowStatus.None && ViewOnlyReason is not null && !SelectMode ? Visibility.Visible : Visibility.Collapsed;

    public Brush CountdownBrush => (Brush)Shell.ThemeController.Resource(CountdownSoon ? "ElevateAttentionBrush" : "TextFillColorSecondaryBrush");

    public Windows.UI.Text.FontWeight CountdownWeight => CountdownSoon ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;

    public Visibility NewVisibility => IsNew ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The accent at low opacity behind a new or checked role; transparent otherwise. Decoration only: the badge and the checkbox carry the meaning.</summary>
    public Brush RowBrush => IsNew || Expanded || (SelectMode && Selected)
        ? new SolidColorBrush(Windows.UI.Color.FromArgb(0x1A, AccentColor.R, AccentColor.G, AccentColor.B))
        : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    private static Windows.UI.Color AccentColor => (Windows.UI.Color)Shell.ThemeController.Resource("SystemAccentColor");

    public bool ActivateEnabled => Online;

    public bool ExtendEnabled => Online;

    /// <summary>False while the list behind a request could not be read again: it may be inspected, not changed.</summary>
    public bool Actionable { get; set; } = true;

    public bool CancelEnabled => Online && Actionable;

    /// <summary>Copies every displayed value from a freshly built row of the same key.</summary>
    public void CopyFrom(RoleRow other)
    {
        Favorite = other.Favorite;
        FavoriteEnabled = other.FavoriteEnabled;
        FavoriteName = other.FavoriteName;
        FavoriteAllowed = other.FavoriteAllowed;
        FavoriteContext = other.FavoriteContext;
        Name = other.Name;
        Detail = other.Detail;
        DetailTooltip = other.DetailTooltip;
        Status = other.Status;
        Countdown = other.Countdown;
        CountdownSoon = other.CountdownSoon;
        TimeLeft = other.TimeLeft;
        StatusText = other.StatusText;
        StatusTooltip = other.StatusTooltip;
        FailedText = other.FailedText;
        StaleText = other.StaleText;
        ShowActivate = other.ShowActivate;
        ShowExtend = other.ShowExtend;
        ShowDeactivate = other.ShowDeactivate;
        DeactivateEnabled = other.DeactivateEnabled;
        DeactivateTooltip = other.DeactivateTooltip;
        ShowCancel = other.ShowCancel;
        Actionable = other.Actionable;
        ShowCancelPending = other.ShowCancelPending;
        DeactivationPhase = other.DeactivationPhase;
        InFlight = other.InFlight;
        SelectMode = other.SelectMode;
        Selected = other.Selected;
        SelectEnabled = other.SelectEnabled;
        ViewOnlyReason = other.ViewOnlyReason;
        Online = other.Online;
        PolicyNotes = other.PolicyNotes;
        PolicyTooltip = other.PolicyTooltip;
        RequiresApproval = other.RequiresApproval;
        IsNew = other.IsNew;
        IsPrivileged = other.IsPrivileged;
        Depth = other.Depth;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Re-raises every derived property after a change, so x:Bind picks the new value up.</summary>
    public void RaiseAll() => OnPropertyChanged(string.Empty);
}

/// <summary>
/// How far a row of the Azure pivot's scope tree is pushed in. The panel is narrow and a
/// management group path is long, so a step is small and the tree stops indenting after a few
/// levels rather than squeezing the text off the row — the path on the header says where you are.
/// </summary>
public static class PanelIndent
{
    private const double Step = 12;
    private const int MaxSteps = 3;

    public static Thickness For(int depth) => new(Math.Min(Math.Max(depth, 0), MaxSteps) * Step, 0, 0, 0);
}

/// <summary>
/// One scope in the Azure pivot's tree: a management group, subscription, resource group or
/// resource that has roles beneath it. The chevron opens it and the checkbox, in select mode,
/// takes everything under it in one press.
/// </summary>
public sealed class ScopeRow : PanelItem
{
    public ScopeRow(TenantKey tenantKey, string scope, bool rare = false)
    {
        TenantKey = tenantKey;
        Scope = scope;
        Rare = rare;
        // A scope can head both the main tree and the Rarely used one; each row needs its own key.
        Key = "scope:" + tenantKey.IdentityId + ":" + tenantKey.TenantId + ":" + scope + (rare ? ":rare" : string.Empty);
    }

    public override string Key { get; }

    public TenantKey TenantKey { get; }

    /// <summary>True for a header inside the Rarely used group, whose node is built from those roles alone.</summary>
    public bool Rare { get; }

    /// <summary>The ARM path this node stands for; the tooltip shows it in full.</summary>
    public string Scope { get; }

    private string _title = string.Empty;
    private string? _ancestors;
    private string _kindLabel = string.Empty;
    private int _roleCount;
    private bool _expanded = true;
    private bool _selectMode;
    private bool _selectEnabled;
    private bool? _selected;
    private int _depth;

    public string Title { get => _title; set => SetProperty(ref _title, value); }

    /// <summary>"Alpha /" — scopes folded into this one because they only passed through.</summary>
    public string? Ancestors { get => _ancestors; set => SetProperty(ref _ancestors, value); }

    /// <summary>"subscription", "resource group": what kind of scope this is.</summary>
    public string KindLabel { get => _kindLabel; set => SetProperty(ref _kindLabel, value); }

    /// <summary>Every eligibility at or below this node, so the count says what the checkbox would take.</summary>
    public int RoleCount { get => _roleCount; set => SetProperty(ref _roleCount, value); }

    public bool Expanded { get => _expanded; set => SetProperty(ref _expanded, value); }

    public bool SelectMode { get => _selectMode; set => SetProperty(ref _selectMode, value); }

    /// <summary>False when nothing under the node can be activated — all active already, or view-only.</summary>
    public bool SelectEnabled { get => _selectEnabled; set => SetProperty(ref _selectEnabled, value); }

    /// <summary>Three-state: null when only part of the subtree is chosen.</summary>
    public bool? Selected { get => _selected; set => SetProperty(ref _selected, value); }

    public int Depth
    {
        get => _depth;
        set
        {
            if (SetProperty(ref _depth, value))
            {
                OnPropertyChanged(nameof(Indent));
            }
        }
    }

    // Derived, for x:Bind.
    public Thickness Indent => PanelIndent.For(Depth);

    public string ChevronGlyph => Expanded ? "\uE70D" : "\uE76C";

    public string ChevronLabel => Expanded ? $"Collapse {Title}" : $"Expand {Title}";

    public Visibility AncestorsVisibility => string.IsNullOrEmpty(Ancestors) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility SelectVisibility => SelectMode ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>"12 roles" beside the name: what a press of the checkbox would select.</summary>
    public string CountText => RoleCount == 1 ? "1 role" : string.Create(CultureInfo.InvariantCulture, $"{RoleCount} roles");

    public string SelectLabel => RoleCount == 1
        ? $"Select the role under {Title}"
        : string.Create(CultureInfo.InvariantCulture, $"Select all {RoleCount} roles under {Title}");

    public string Tooltip => string.IsNullOrEmpty(Ancestors) ? Scope : Ancestors + " " + Title + "\n" + Scope;

    public void CopyFrom(ScopeRow other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Title = other.Title;
        Ancestors = other.Ancestors;
        KindLabel = other.KindLabel;
        RoleCount = other.RoleCount;
        Expanded = other.Expanded;
        SelectMode = other.SelectMode;
        SelectEnabled = other.SelectEnabled;
        Selected = other.Selected;
        Depth = other.Depth;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>
/// One request from someone else that waits on this user, in To review. Nothing is decided from the
/// row: its one button opens the request in full.
/// </summary>
public sealed class ApprovalRow(ApprovalKey request) : PanelItem
{
    private string _requesterName = string.Empty;
    private string _summary = string.Empty;
    private string _scope = string.Empty;
    private string? _reference;
    private string _owner = string.Empty;
    private string _submitted = string.Empty;
    private string? _stale;
    private string? _error;
    private bool _inFlight;
    private bool _canDecide;

    public override string Key { get; } = $"approval:{request.TenantKey.IdentityId}:{request.TenantKey.TenantId}:{request.Kind}:{request.RequestId}";

    public ApprovalKey Request { get; } = request;

    public string RequesterName { get => _requesterName; set => SetProperty(ref _requesterName, value); }

    /// <summary>"Owner · 2 h · Activation".</summary>
    public string Summary { get => _summary; set => SetProperty(ref _summary, value); }

    /// <summary>"Azure · Production / rg-payments · Resource group".</summary>
    public string Scope { get => _scope; set => SetProperty(ref _scope, value); }

    /// <summary>The exact path or id, shown only when another request would read the same.</summary>
    public string? Reference { get => _reference; set => SetProperty(ref _reference, value); }

    /// <summary>"Contoso · alex@contoso.com".</summary>
    public string Owner { get => _owner; set => SetProperty(ref _owner, value); }

    /// <summary>"Submitted 09:12", or "Time unavailable".</summary>
    public string Submitted { get => _submitted; set => SetProperty(ref _submitted, value); }

    /// <summary>"Last read 10:25" while the list behind the row could not be read again.</summary>
    public string? Stale { get => _stale; set => SetProperty(ref _stale, value); }

    public string? Error { get => _error; set => SetProperty(ref _error, value); }

    public bool InFlight { get => _inFlight; set => SetProperty(ref _inFlight, value); }

    /// <summary>An activation Elevate can decide is reviewed here; anything else shows its details and the portal.</summary>
    public bool CanDecide { get => _canDecide; set => SetProperty(ref _canDecide, value); }

    public string ButtonText => CanDecide ? "Review" : "Details";

    public string AutomationName => $"{ButtonText}, {RequesterName}, {Summary}, {Scope}, {Owner}, {Submitted}";

    public Visibility InFlightVisibility => InFlight ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ButtonVisibility => InFlight ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ReferenceVisibility => string.IsNullOrEmpty(Reference) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility StaleVisibility => string.IsNullOrEmpty(Stale) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ErrorVisibility => string.IsNullOrEmpty(Error) ? Visibility.Collapsed : Visibility.Visible;

    public void CopyFrom(ApprovalRow other)
    {
        RequesterName = other.RequesterName;
        Summary = other.Summary;
        Scope = other.Scope;
        Reference = other.Reference;
        Owner = other.Owner;
        Submitted = other.Submitted;
        Stale = other.Stale;
        Error = other.Error;
        InFlight = other.InFlight;
        CanDecide = other.CanDecide;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>What an <see cref="ActionRow"/> does when pressed.</summary>
public enum PanelAction { BrowseAll, SearchAllTenants, SelectRoles, ResetFilters, ShowReview }

/// <summary>A row that is a button: Browse all roles on Home, "N more in other tenants", the Select roles hint.</summary>
public sealed class ActionRow(PanelAction action, string text, string? caption) : PanelItem
{
    private string _text = text;
    private string? _caption = caption;

    public override string Key { get; } = "action:" + action;

    public PanelAction Action { get; } = action;

    public string Text { get => _text; set => SetProperty(ref _text, value); }

    public string? Caption { get => _caption; set => SetProperty(ref _caption, value); }

    public Visibility CaptionVisibility => string.IsNullOrEmpty(Caption) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>What a screen reader says for the button: the text and its caption.</summary>
    public string AutomationName => string.IsNullOrEmpty(Caption) ? Text : $"{Text}, {Caption}";

    public Visibility BrowseVisibility => Action == PanelAction.BrowseAll ? Visibility.Visible : Visibility.Collapsed;

    public Visibility LinkVisibility => Action is PanelAction.SearchAllTenants or PanelAction.ResetFilters or PanelAction.ShowReview ? Visibility.Visible : Visibility.Collapsed;

    public Visibility HintVisibility => Action == PanelAction.SelectRoles ? Visibility.Visible : Visibility.Collapsed;

    public void CopyFrom(ActionRow other)
    {
        Text = other.Text;
        Caption = other.Caption;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>The "Nothing active" card above the role list.</summary>
public sealed class EmptyCardRow(string title, string body) : PanelItem
{
    // The text is bound once, so another text is another row.
    public override string Key => "empty-card:" + Title;

    public string Title { get; } = title;

    public string Body { get; } = body;
}

public enum GroupKind
{
    Approvals,
    ActiveNow,
    Identity,
    Tenant,

    /// <summary>"Eligible · N" with the All / Entra / Azure / Groups control at its right edge.</summary>
    Eligible,

    /// <summary>No header: a card or action row that stands on its own.</summary>
    Plain,
}

/// <summary>One thing that limits a tenant, or the failure that stopped its discovery or refresh: a short title and the full reason.</summary>
public sealed record TenantIssue(string Title, string Detail);

/// <summary>
/// One ListView group: the pinned "Active now" summary, an account row, or a tenant header. The
/// group is the collection of its rows, which is the shape a grouped CollectionViewSource tracks
/// for changes; the header binds to the properties.
/// </summary>
public sealed class PanelGroup : ObservableCollection<PanelItem>
{
    public PanelGroup(string key, GroupKind kind)
    {
        Key = key;
        Kind = kind;
    }

    public string Key { get; }

    public GroupKind Kind { get; }

    public string? IdentityId { get; set; }

    public TenantKey? TenantKey { get; set; }

    private string _title = string.Empty;
    private string? _caption;
    private string _initials = string.Empty;
    private int _activeCount;
    private bool _expanded = true;
    private bool _isHome;
    private bool _manual;
    private IReadOnlyList<TenantIssue> _issues = [];
    private bool _hasError;
    private bool _busy;
    private string? _signInHelp;
    private bool _needsSignIn;
    private bool _awaitingSignIn;
    private bool _signInEnabled;
    private string? _signInTooltip;

    public string Title { get => _title; set => Set(ref _title, value); }

    /// <summary>
    /// "ops@contoso.com, signed in with Azure CLI": the account row's sign-in method, as the
    /// person glyph's tooltip and the heading of its menu rather than a caption that crowds the row.
    /// </summary>
    public string? SignInHelp { get => _signInHelp; set => Set(ref _signInHelp, value); }

    public string? Caption { get => _caption; set => Set(ref _caption, value); }

    public string Initials { get => _initials; set => Set(ref _initials, value); }

    public int ActiveCount { get => _activeCount; set => Set(ref _activeCount, value); }

    public bool Expanded { get => _expanded; set => Set(ref _expanded, value); }

    public bool IsHome { get => _isHome; set => Set(ref _isHome, value); }

    /// <summary>"manual roles" is a mode rather than a problem, so it keeps its pill.</summary>
    public bool Manual { get => _manual; set => Set(ref _manual, value); }

    /// <summary>
    /// Everything that limits this tenant (Entra view-only, Azure off, Groups off) and a failed
    /// discovery or refresh, behind one status glyph: hover for the titles, click for the reasons.
    /// </summary>
    public IReadOnlyList<TenantIssue> Issues
    {
        get => _issues;
        set
        {
            if (!_issues.SequenceEqual(value))
            {
                _issues = value;
                OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Issues)));
            }
        }
    }

    /// <summary>A failed discovery or refresh turns the glyph red; limitations alone leave it grey.</summary>
    public bool HasError { get => _hasError; set => Set(ref _hasError, value); }

    /// <summary>
    /// A background refresh could not renew the tenant's sign-in silently, so the rows shown may be
    /// stale until the user presses Refresh. Not an error, but it must not read as a quiet limitation:
    /// the glyph turns to an orange warning, as on macOS.
    /// </summary>
    public bool AwaitingSignIn { get => _awaitingSignIn; set => Set(ref _awaitingSignIn, value); }

    public bool Busy { get => _busy; set => Set(ref _busy, value); }

    /// <summary>
    /// The account is kept without a usable saved sign-in: the row offers Sign in in place of the
    /// active count, and the status glyph explains. See <see cref="AppModel.NeedsSignIn"/>.
    /// </summary>
    public bool NeedsSignIn { get => _needsSignIn; set => Set(ref _needsSignIn, value); }

    /// <summary>False while the organization withholds the account's sign-in method, or a sign-in is already running.</summary>
    public bool SignInEnabled { get => _signInEnabled; set => Set(ref _signInEnabled, value); }

    public string? SignInTooltip { get => _signInTooltip; set => Set(ref _signInTooltip, value); }

    private bool _accessPackages;

    public Visibility StandardHeaderVisibility => Kind is GroupKind.Eligible or GroupKind.Plain ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The tenant's token carries the entitlement scope: the header shows the box glyph and the menu the item.</summary>
    public bool AccessPackages { get => _accessPackages; set => Set(ref _accessPackages, value); }

    // Derived, for x:Bind.
    public string ActiveText => ActiveCount > 0 ? $"{ActiveCount} active" : string.Empty;

    // The Sign in button takes the active count's place: the count is stale while the account cannot refresh.
    public Visibility ActiveVisibility => ActiveCount > 0 && !NeedsSignIn ? Visibility.Visible : Visibility.Collapsed;

    public Visibility SignInVisibility => NeedsSignIn ? Visibility.Visible : Visibility.Collapsed;

    private int _pendingCount;

    /// <summary>Requests in the pinned "Approvals" group.</summary>
    public int PendingCount { get => _pendingCount; set => Set(ref _pendingCount, value); }

    public string PendingText => PendingCount > 0 ? $"{PendingCount} pending" : string.Empty;

    public Visibility PendingVisibility => PendingCount > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility CaptionVisibility => string.IsNullOrEmpty(Caption) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility AvatarVisibility => Kind == GroupKind.Identity ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A tenant heading carries the tenant's mark, in the list and in Active access.</summary>
    public Visibility MonogramVisibility => Kind != GroupKind.Identity && TenantKey is not null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The tenant's company-branding logo, shown in place of its two letters.</summary>
    public Uri? Logo { get; set; }

    /// <summary>The same logo drawn for a dark background.</summary>
    public Uri? DarkLogo { get; set; }

    private Uri? Shown => TenantMonogram.Pick(Logo, DarkLogo);

    public string Monogram => Shown is null ? Elevate.Core.Support.Monogram.Initials(Title) : string.Empty;

    public Brush MonogramBrush => Shown is null ? TenantMonogram.Brush(TenantKey?.TenantId ?? string.Empty) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    public ImageSource? LogoSource => Shown is { } logo ? new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(logo) : null;

    public Visibility MenuVisibility => Kind is GroupKind.ActiveNow or GroupKind.Approvals ? Visibility.Collapsed : Visibility.Visible;

    public Visibility HomeVisibility => IsHome && Kind == GroupKind.Tenant ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ManualVisibility => Manual ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IssuesVisibility => Issues.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>A filled warning triangle for a failure or a pending sign-in, an info glyph for mere limitations.</summary>
    public string IssuesGlyph => HasError || AwaitingSignIn ? "" : "";

    public Brush IssuesBrush => (Brush)Shell.ThemeController.Resource(
        HasError ? "ElevateDangerBrush" : AwaitingSignIn ? "ElevateAttentionBrush" : "TextFillColorSecondaryBrush");

    public string IssuesTooltip => string.Join("\n", Issues.Select(i => i.Title));

    public string IssuesLabel => !HasError && AwaitingSignIn ? "Sign-in needed"
        : Issues.Count == 1 ? "1 limitation" : $"{Issues.Count} limitations";

    public Visibility BusyVisibility => Busy ? Visibility.Visible : Visibility.Collapsed;

    public Visibility AccessPackagesVisibility => AccessPackages ? Visibility.Visible : Visibility.Collapsed;

    public string ChevronGlyph => Expanded ? "" : "";

    public Brush HeaderBrush => (Brush)Shell.ThemeController.Resource(
        Kind == GroupKind.Identity ? "ElevateRaisedBrush" : "ElevateSurfaceBrush");

    public void CopyFrom(PanelGroup other)
    {
        IdentityId = other.IdentityId;
        TenantKey = other.TenantKey;
        Logo = other.Logo;
        DarkLogo = other.DarkLogo;
        Title = other.Title;
        SignInHelp = other.SignInHelp;
        Caption = other.Caption;
        Initials = other.Initials;
        ActiveCount = other.ActiveCount;
        PendingCount = other.PendingCount;
        Expanded = other.Expanded;
        IsHome = other.IsHome;
        Manual = other.Manual;
        Issues = other.Issues;
        HasError = other.HasError;
        AwaitingSignIn = other.AwaitingSignIn;
        Busy = other.Busy;
        NeedsSignIn = other.NeedsSignIn;
        SignInEnabled = other.SignInEnabled;
        SignInTooltip = other.SignInTooltip;
        AccessPackages = other.AccessPackages;
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(string.Empty));
    }

    private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(name));
        }
    }
}

/// <summary>One collapsible section in a tenant's All tab.</summary>
public sealed class CategoryRow(TenantKey tenant, PanelTab tab) : PanelItem
{
    public override string Key => $"category:{Tenant.IdentityId}:{Tenant.TenantId}:{Tab}";
    public TenantKey Tenant { get; } = tenant;
    public PanelTab Tab { get; } = tab;
    public int Count { get; set; }
    public int Active { get; set; }
    public bool Expanded { get; set; }
    public bool CanToggle { get; set; }
    public string Chevron => Expanded ? "\uE70D" : "\uE76C";
    public string Title => Tab switch
    {
        PanelTab.Roles => "Entra roles",
        PanelTab.Azure => "Azure resources",
        PanelTab.Groups => "Groups",
        _ => "Applications",
    };
    public string Caption => Active > 0 ? $"{Title}  ·  {Count}  ·  {Active} active" : $"{Title}  ·  {Count}";
    public string Label => !CanToggle ? Caption : (Expanded ? "Collapse " : "Expand ") + Caption;

    public void CopyFrom(CategoryRow other)
    {
        Count = other.Count;
        Active = other.Active;
        Expanded = other.Expanded;
        CanToggle = other.CanToggle;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>The collapsed group at the end of a kind's roles: those unused for 90 days.</summary>
public sealed class RarelyUsedRow(TenantKey tenant, PanelTab tab) : PanelItem
{
    public override string Key => $"rare:{Tenant.IdentityId}:{Tenant.TenantId}:{Tab}";
    public TenantKey Tenant { get; } = tenant;
    public PanelTab Tab { get; } = tab;
    public int Count { get; set; }
    public bool Expanded { get; set; }
    public string Chevron => Expanded ? "\uE70D" : "\uE76C";
    public string Caption => $"Rarely used  ·  {Count}";
    public string Label => (Expanded ? "Collapse " : "Expand ") + $"Rarely used, {Count}";

    public void CopyFrom(RarelyUsedRow other)
    {
        Count = other.Count;
        Expanded = other.Expanded;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>Picks the row template by item type.</summary>
public sealed partial class PanelItemTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Role { get; set; }

    public DataTemplate? Note { get; set; }

    public DataTemplate? Approval { get; set; }

    public DataTemplate? Category { get; set; }

    public DataTemplate? Scope { get; set; }

    public DataTemplate? RarelyUsed { get; set; }

    public DataTemplate? Action { get; set; }

    public DataTemplate? EmptyCard { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        RoleRow => Role,
        ActionRow => Action,
        EmptyCardRow => EmptyCard,
        ApprovalRow => Approval,
        CategoryRow => Category,
        RarelyUsedRow => RarelyUsed,
        ScopeRow => Scope,
        _ => Note,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

/// <summary>Builds the panel's groups and rows from the model, and merges them into the live collections.</summary>
public static class PanelListBuilder
{
    /// <summary>The five-minute lock PIM enforces after an activation before it can be deactivated.</summary>
    public static readonly TimeSpan DeactivationLock = AppModel.DeactivationLock;

    public static IReadOnlyList<PanelGroup> Build(AppModel model, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(model);
        var groups = new List<PanelGroup>();
        TenantKey? scope = model.PanelContent is PanelContent.Tenant t ? t.Key : null;
        if (model.PanelContent is PanelContent.Home)
        {
            AddAccessNotices(groups, model);
        }

        foreach (var block in model.PanelBlocks(now))
        {
            switch (block.Kind)
            {
                case PanelBlockKind.Approvals:
                    groups.Add(ApprovalsGroup(model));
                    break;
                case PanelBlockKind.ActiveNow:
                    AddActiveAccess(groups, model, now);
                    break;
                case PanelBlockKind.Requests:
                    groups.Add(RequestsGroup(model, now));
                    break;
                case PanelBlockKind.AccessEmpty:
                {
                    var (title, detail) = model.EmptyText(model.AccessView);
                    groups.Add(Plain("access-empty", new EmptyCardRow(title, detail ?? string.Empty)));
                    if (model.AccessView == AccessView.Active && !model.IsFiltering && model.AccessCount(AccessView.Review) is > 0 and var waiting)
                    {
                        groups.Add(Plain("access-review", new ActionRow(PanelAction.ShowReview, $"{waiting} to review", null)));
                    }

                    break;
                }

                case PanelBlockKind.ReviewSummary:
                    groups.Add(Plain("review-summary", new ActionRow(
                        PanelAction.ShowReview, $"{block.Count} request{(block.Count == 1 ? "" : "s")} to review", "Show them in Active access, To review")));
                    break;
                case PanelBlockKind.EmptyCard:
                    // A search filters Active access where it is; with nothing left it says so and offers the whole list.
                    groups.Add(Plain("empty-card", model.IsFiltering && !model.HomeIsEmpty
                        ? new EmptyCardRow("No matches in Active access", "Nothing you hold right now matches the search.")
                        : new EmptyCardRow("Nothing active", "You hold no elevated access right now.")));
                    break;
                case PanelBlockKind.Eligible:
                    AddEligible(groups, model, scope, block, now);
                    break;
                case PanelBlockKind.BrowseAll:
                    groups.Add(Plain("browse-all", new ActionRow(
                        PanelAction.BrowseAll, model.IsFiltering ? "Search all roles" : "Browse all roles", $"{block.Count} in {block.Other} {(block.Other == 1 ? "tenant" : "tenants")}")));
                    break;
                case PanelBlockKind.SelectRoles:
                    groups.Add(Plain("select-roles", new ActionRow(
                        PanelAction.SelectRoles, "Select roles", "Activate the same roles often? Select them and save a profile to run with one click.")));
                    break;
                case PanelBlockKind.SearchAllTenants:
                    groups.Add(Plain("search-all", new ActionRow(PanelAction.SearchAllTenants, $"{block.Count} more in other tenants", null)));
                    break;
                default:
                    break;
            }
        }

        return groups;
    }

    /// <summary>
    /// The review page: every checked role under its tenant, drawn as the list draws it, with the
    /// full scope caption, what the policy asks for and where the role stands.
    /// </summary>
    public static IReadOnlyList<PanelGroup> BuildReview(AppModel model, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(model);
        var groups = new List<PanelGroup>();
        foreach (var (tenantKey, keys) in model.ReviewGroups)
        {
            var group = new PanelGroup("review:" + tenantKey.IdentityId + ":" + tenantKey.TenantId, GroupKind.Plain)
            {
                TenantKey = tenantKey,
                Logo = model.Tenant(tenantKey)?.LogoUrl,
                DarkLogo = model.Tenant(tenantKey)?.DarkLogoUrl,
                Title = model.Tenant(tenantKey)?.DisplayName ?? tenantKey.TenantId,
                Caption = model.Identity(tenantKey.IdentityId)?.Upn ?? tenantKey.IdentityId,
            };
            foreach (var key in keys)
            {
                var assignment = model.Assignment(key);
                RoleRow row;
                if (model.Role(key) is { } role)
                {
                    row = RoleRowFor(model, role, assignment, model.SubscriptionName(key), now);
                    // A profile asks for these again later, whatever the role holds right now.
                    row.PolicyNotes = PolicyNotes.Caption(role.Policy);
                    row.PolicyTooltip = PolicyNotes.Explanation(role.Policy);
                }
                else
                {
                    // A refresh no longer lists it: kept, named as well as the key allows, until it is unchecked.
                    row = new RoleRow(key, isSummary: false) { Name = model.SummaryName(key), IsPrivileged = model.IsPrivileged(key) };
                    Fill(model, row, assignment, null, now, allowActivate: false);
                }

                // A running countdown already says active; every other state is spelled out.
                if (row.Countdown.Length == 0)
                {
                    row.StatusText = model.SelectionState(key).Label();
                }

                group.Add(row);
            }

            groups.Add(group);
        }

        return groups;
    }

    private static PanelGroup Plain(string key, PanelItem item)
    {
        var group = new PanelGroup(key, GroupKind.Plain);
        group.Add(item);
        return group;
    }

    /// <summary>What happened last, then what could not be read: above the rows, in the same list.</summary>
    private static void AddAccessNotices(List<PanelGroup> groups, AppModel model)
    {
        var group = new PanelGroup("access-notices", GroupKind.Plain);
        if (model.AccessOutcome is { } outcome)
        {
            group.Add(new NoteRow("access-outcome:" + outcome, outcome));
        }

        foreach (var notice in model.AccessNotices(model.AccessView))
        {
            group.Add(new NoteRow("access-notice:" + notice.Id, notice.Text));
        }

        if (group.Count > 0)
        {
            groups.Add(group);
        }
    }

    /// <summary>To review: one row per request, oldest first, with no header of its own.</summary>
    private static PanelGroup ApprovalsGroup(AppModel model)
    {
        var group = new PanelGroup("approvals", GroupKind.Plain);
        foreach (var request in model.ApprovalsIn(model.AccessScope))
        {
            group.Add(ApprovalRowFor(model, request));
        }

        return group;
    }

    /// <summary>My requests: this user's own requests that are not access yet, each naming its account and tenant.</summary>
    private static PanelGroup RequestsGroup(AppModel model, DateTimeOffset now)
    {
        var group = new PanelGroup("requests", GroupKind.Plain);
        foreach (var assignment in model.AccessRequestRows)
        {
            group.Add(SummaryRow(model, assignment, now, withTenant: true));
        }

        return group;
    }

    /// <summary>Active access: one group per account and tenant, soonest to end first.</summary>
    private static void AddActiveAccess(List<PanelGroup> groups, AppModel model, DateTimeOffset now)
    {
        foreach (var (tenantKey, rows) in model.ActiveAccessGroups.Where(g => model.AccessScope is not { } s || g.Tenant == s))
        {
            var group = new PanelGroup("active:" + tenantKey.IdentityId + ":" + tenantKey.TenantId, GroupKind.ActiveNow)
            {
                TenantKey = tenantKey,
                Logo = model.Tenant(tenantKey)?.LogoUrl,
                DarkLogo = model.Tenant(tenantKey)?.DarkLogoUrl,
                Title = model.Tenant(tenantKey)?.DisplayName ?? tenantKey.TenantId,
                Caption = model.Identity(tenantKey.IdentityId)?.Upn ?? tenantKey.IdentityId,
                ActiveCount = rows.Count,
                Expanded = !model.CollapsedActiveGroups.Contains(tenantKey),
            };
            if (group.Expanded)
            {
                foreach (var assignment in rows)
                {
                    group.Add(SummaryRow(model, assignment, now, withTenant: false));
                }
            }

            groups.Add(group);
        }
    }

    /// <summary>
    /// The Eligible bar and what sits under it. One tenant: its rows go straight under the bar. All
    /// tenants: the bar is a header on its own and the account and tenant groups follow.
    /// </summary>
    private static void AddEligible(List<PanelGroup> groups, AppModel model, TenantKey? scope, PanelBlock block, DateTimeOffset now)
    {
        var bar = new PanelGroup("eligible", GroupKind.Eligible) { Title = block.Count == 1 ? "1 role" : $"{block.Count} roles" };
        groups.Add(bar);
        if (scope is { } key)
        {
            if (block.NoMatches)
            {
                bar.Add(new NoteRow("no-matches", "No matches"));
                bar.Add(new ActionRow(PanelAction.ResetFilters, "Reset filters", null));
            }
            else if (model.Tenant(key) is { } tenant)
            {
                AddTenantRows(model, bar, tenant, now);
            }

            return;
        }

        if (block.NoMatches)
        {
            var none = Plain("no-matches", new NoteRow("no-matches", "No matches"));
            none.Add(new ActionRow(PanelAction.ResetFilters, "Reset filters", null));
            groups.Add(none);
            return;
        }

        foreach (var identity in model.VisibleIdentities)
        {
            var tenants = model.VisibleTenants(identity.Id);
            var expanded = !model.CollapsedIdentities.Contains(identity.Id);
            if (tenants.Count == 1)
            {
                // One tenant: fold it into the account row and skip the tenant header.
                var only = tenants[0];
                var group = IdentityGroup(model, identity, only);
                if (expanded)
                {
                    AddTenantRows(model, group, only, now);
                }

                groups.Add(group);
                continue;
            }

            groups.Add(IdentityGroup(model, identity, null));
            if (!expanded)
            {
                continue;
            }

            foreach (var tenant in tenants)
            {
                var group = TenantGroup(model, identity, tenant);
                if (group.Expanded)
                {
                    AddTenantRows(model, group, tenant, now);
                }

                groups.Add(group);
            }
        }
    }

    private static PanelGroup IdentityGroup(AppModel model, Identity identity, TenantContext? soleTenant)
    {
        // The person's name leads; the UPN is the caption. A name survives the row's width where a
        // UPN middle-truncates to "ops.....com" as soon as a pill or button joins the line.
        var name = identity.DisplayName.Trim();
        var group = new PanelGroup("identity:" + identity.Id, GroupKind.Identity)
        {
            IdentityId = identity.Id,
            TenantKey = soleTenant?.Key,
            Title = name.Length == 0 ? identity.Upn : name,
            // DetailedName so an account on a registration of its own says which one.
            SignInHelp = $"{identity.Upn}, signed in with {identity.SignInMethod.DetailedName}",
            Initials = Initials(identity),
            Expanded = !model.CollapsedIdentities.Contains(identity.Id),
        };
        // An account signed in with a method the organization has since withheld keeps its roles
        // but can never sign in again; the row says so where the tenant line would be.
        if (!model.IsMethodAllowed(identity.SignInMethod))
        {
            group.Caption = AppModel.DisallowedMethodCaption;
            if (soleTenant is not null)
            {
                ApplyStatus(model, group, soleTenant);
                group.ActiveCount = model.ActiveCount(soleTenant.Key);
                group.IsHome = soleTenant.Source == TenantSource.Home;
            }

            return MarkSignInNeeded(model, identity, group);
        }

        var caption = new List<string> { identity.Upn };
        if (soleTenant is not null)
        {
            caption.Add(soleTenant.DisplayName);
            if (soleTenant.Source == TenantSource.Home)
            {
                caption.Add("home");
            }
        }

        group.Caption = string.Join(" · ", caption);
        if (soleTenant is not null)
        {
            ApplyStatus(model, group, soleTenant);
            group.ActiveCount = model.ActiveCount(soleTenant.Key);
            group.IsHome = soleTenant.Source == TenantSource.Home;
        }
        else if (model.TenantsFor(identity.Id).Count == 0 && identity.SignInMethod.EntraViewOnlyReason is { } reason)
        {
            // Each tenant header carries its own status glyph; the account-level badge only covers
            // the moment before any tenant is known.
            group.Issues = (TenantIssue[])[new TenantIssue("Entra roles are view-only", reason)];
        }

        return MarkSignInNeeded(model, identity, group);
    }

    /// <summary>Shown by the account row's status glyph and read by its Sign in button's tooltip.</summary>
    public const string SignInNeededHelp =
        "The saved sign-in for this account is gone. Sign in again to keep its tenants and roles, or sign out to remove it.";

    /// <summary>
    /// An account kept without a saved sign-in: the retry lives on the row itself, because the
    /// flagged account is exactly the one the user must act on and a menu item alone is easy to
    /// miss. The status glyph turns red and carries the explanation.
    /// </summary>
    private static PanelGroup MarkSignInNeeded(AppModel model, Identity identity, PanelGroup group)
    {
        if (!model.NeedsSignIn(identity.Id))
        {
            return group;
        }

        var allowed = model.IsMethodAllowed(identity.SignInMethod);
        var signingIn = model.SignInInFlight.Contains(identity.Id);
        group.NeedsSignIn = true;
        group.SignInEnabled = allowed && !signingIn;
        group.SignInTooltip = allowed ? $"Sign in again as {identity.Upn}" : AppModel.DisallowedMethodCaption;
        group.Busy = group.Busy || signingIn;
        group.Issues = (TenantIssue[])[new TenantIssue("Sign-in needed", SignInNeededHelp), .. group.Issues];
        group.HasError = true;
        return group;
    }

    private static PanelGroup TenantGroup(AppModel model, Identity identity, TenantContext tenant)
    {
        var group = new PanelGroup("tenant:" + tenant.IdentityId + ":" + tenant.TenantId, GroupKind.Tenant)
        {
            IdentityId = identity.Id,
            TenantKey = tenant.Key,
            Logo = tenant.LogoUrl,
            DarkLogo = tenant.DarkLogoUrl,
            Title = tenant.DisplayName,
            Expanded = !model.CollapsedTenants.Contains(tenant.Key),
            IsHome = tenant.Source == TenantSource.Home,
            ActiveCount = model.ActiveCount(tenant.Key),
        };
        ApplyStatus(model, group, tenant);
        return group;
    }

    /// <summary>The tenant's status: the "manual roles" mode, the issues behind the one warning glyph, and the busy spinner.</summary>
    private static void ApplyStatus(AppModel model, PanelGroup group, TenantContext tenant)
    {
        group.Manual = tenant.DiscoveryMode == DiscoveryMode.ManualRoles;
        var issues = new List<TenantIssue>();
        if (model.EntraViewOnlyReason(tenant.Key) is { } viewOnly)
        {
            issues.Add(new TenantIssue("Entra roles are view-only", viewOnly));
        }

        if (tenant.AzureUnavailableReason is { } azure)
        {
            issues.Add(new TenantIssue("Azure resource roles are off", azure));
        }

        if (tenant.GroupsUnavailableReason is { } groups)
        {
            issues.Add(new TenantIssue("PIM for Groups is off", groups));
        }

        var error = model.TenantErrors.GetValueOrDefault(tenant.Key) ?? tenant.LastDiscoveryError;
        if (error is not null)
        {
            issues.Add(new TenantIssue("Discovery or refresh failed", error));
        }

        group.AwaitingSignIn = model.TenantsAwaitingSignIn.Contains(tenant.Key);
        if (group.AwaitingSignIn)
        {
            issues.Add(new TenantIssue(
                "Sign-in needed to refresh",
                "The background refresh could not renew this tenant's sign-in silently, so no browser was opened. Press Refresh to sign in; the roles shown are from the last successful read."));
        }

        group.Issues = issues;
        group.HasError = error is not null;
        group.Busy = model.Busy.Contains(tenant.Key);
        group.AccessPackages = tenant.AccessPackagesAvailable == true;
    }

    private static void AddTenantRows(AppModel model, PanelGroup group, TenantContext tenant, DateTimeOffset now)
    {
        var roles = model.RolesFor(tenant.Key, model.PanelTab);
        var prefix = group.Key + ":";
        var reason = model.PanelTab == PanelTab.Groups ? model.GroupsUnavailableReason(tenant.Key)
            : model.PanelTab == PanelTab.Apps && model.AppRolesRefused.Contains(tenant.Key) ? AppRoleProvider.RefusedMessage : null;
        if (reason is not null)
        {
            group.Add(new NoteRow(prefix + "note", reason));
        }
        else if (roles.Count == 0)
        {
            var manual = tenant.DiscoveryMode == DiscoveryMode.ManualRoles && model.PanelTab is not (PanelTab.Groups or PanelTab.Apps);
            group.Add(new NoteRow(prefix + "note", model.EmptyRolesText(tenant)) { ConfigureTenant = manual ? tenant.Key : null });
        }

        if (model.PanelTab == PanelTab.Azure)
        {
            // The Azure pivot reads its scope strings as the hierarchy they are; the tree is
            // flattened back into rows so it still lives in the panel's one list.
            AddKindRows(model, group, tenant, PanelTab.Azure, now);
            return;
        }

        if (model.PanelTab == PanelTab.All)
        {
            foreach (var tab in AppModel.Categories)
            {
                var items = model.RolesFor(tenant.Key, tab);
                if (items.Count == 0) continue;
                var collapsed = model.IsCategoryCollapsed(tenant.Key, tab);
                // Lines, counted before anything is collapsed: an assignment instance is a line of its own.
                var (lines, active) = model.RowCounts(items);
                group.Add(new CategoryRow(tenant.Key, tab)
                {
                    Count = lines, Active = active, Expanded = !collapsed, CanToggle = !model.IsFiltering,
                });
                if (collapsed) continue;
                AddKindRows(model, group, tenant, tab, now);
            }

            return;
        }

        AddKindRows(model, group, tenant, model.PanelTab, now);
    }

    /// <summary>One kind's rows: the main list, then its Rarely used row and, when open, those roles drawn as the main ones are.</summary>
    private static void AddKindRows(AppModel model, PanelGroup group, TenantContext tenant, PanelTab tab, DateTimeOffset now)
    {
        var (main, rare) = model.FoldedRoles(tenant.Key, tab);
        AddRoleRows(model, group, tenant, tab, main, rare: false, now);
        if (rare.Count == 0) return;
        var expanded = model.IsRarelyUsedExpanded(tenant.Key, tab);
        group.Add(new RarelyUsedRow(tenant.Key, tab) { Count = rare.Count, Expanded = expanded });
        if (expanded) AddRoleRows(model, group, tenant, tab, rare, rare: true, now);
    }

    private static void AddRoleRows(AppModel model, PanelGroup group, TenantContext tenant, PanelTab tab, IReadOnlyList<EligibleRole> roles, bool rare, DateTimeOffset now)
    {
        if (tab == PanelTab.Azure)
        {
            AddScopeTreeRows(model, group, tenant, roles, rare, now);
            return;
        }

        foreach (var line in roles.SelectMany(model.Rows))
        {
            // Outside the tree no heading names the subscription, so the caption does.
            group.Add(RoleRowFor(model, line.Role, line.Assignment, model.SubscriptionName(line.Role.Key), now));
        }
    }

    /// <summary>The Azure pivot's rows: a header for each scope that branches, its roles beneath it.</summary>
    private static void AddScopeTreeRows(AppModel model, PanelGroup group, TenantContext tenant, IReadOnlyList<EligibleRole> roles, bool rare, DateTimeOffset now)
    {
        foreach (var (entry, caption) in model.AzureRows(tenant.Key, roles))
        {
            if (entry.Role is { } role)
            {
                foreach (var line in model.Rows(role))
                {
                    var row = RoleRowFor(model, role, line.Assignment, parent: null, now);
                    row.Depth = entry.Depth;
                    group.Add(row);
                }
            }
            else if (entry.Node is { } node)
            {
                var header = ScopeRowFor(model, tenant, node, entry.Depth, rare);
                header.Title = caption ?? node.Title;
                group.Add(header);
            }
        }
    }

    private static ScopeRow ScopeRowFor(AppModel model, TenantContext tenant, ScopeNode node, int depth, bool rare)
    {
        var selectable = model.SubtreeKeys(node);
        return new ScopeRow(tenant.Key, node.Scope, rare)
        {
            Title = node.Title,
            Ancestors = node.Ancestors.Count == 0 ? null : string.Join(" / ", node.Ancestors) + " /",
            KindLabel = ArmScope.Label(node.Kind),
            RoleCount = node.RoleCount,
            Depth = depth,
            Expanded = !model.IsScopeCollapsed(tenant.Key, node),
            SelectMode = model.SelectMode,
            SelectEnabled = selectable.Count > 0,
            Selected = model.SubtreeState(node) switch
            {
                AppModel.SubtreeSelection.All => true,
                AppModel.SubtreeSelection.Some => null,
                _ => false,
            },
        };
    }

    private static RoleRow RoleRowFor(AppModel model, EligibleRole role, ActiveAssignment? assignment, string? parent, DateTimeOffset now)
    {
        var row = new RoleRow(role.Key, isSummary: false, assignment?.Id)
        {
            Name = role.DisplayName,
            IsNew = model.IsRoleNew(role.Key),
            IsPrivileged = PrivilegedRoles.IsPrivileged(role),
        };
        row.LoadFavorite(model, role);
        // Scope, type and how it is held: "Production · Subscription · via Ops".
        row.Detail = RoleCaption.Text(role, assignment, parent);
        row.DetailTooltip = role.Key.Scope is AzureResourceScope azure ? azure.Scope : role.Detail;
        // The policy notes matter before pressing anything; once something is active or pending the row's status says it.
        row.PolicyNotes = assignment is null ? PolicyNotes.Caption(role.Policy) : null;
        row.PolicyTooltip = assignment is null ? PolicyNotes.Explanation(role.Policy) : null;
        row.RequiresApproval = role.Policy.RequiresApproval;
        var viewOnly = role.Key.Scope.Kind == RoleScopeKind.EntraDirectory ? model.EntraViewOnlyReason(role.Key.TenantKey) : null;
        Fill(model, row, assignment, viewOnly, now, allowActivate: true);
        return row;
    }

    private static ApprovalRow ApprovalRowFor(AppModel model, ApprovalRequest request)
    {
        var summary = new List<string> { request.TargetName };
        if (request.RequestedDuration is { } d)
        {
            summary.Add(Countdown.Label(d));
        }

        summary.Add(request.ActionTitle);
        return new ApprovalRow(request.Key)
        {
            RequesterName = request.RequesterName,
            Summary = string.Join(" · ", summary),
            Scope = model.ApprovalScopeText(request),
            Reference = model.HasTwin(request) ? request.ExactReference : null,
            Owner = model.AccessScopeLabel(request.TenantKey),
            Submitted = request.CreatedAt is { } created ? $"Submitted {AppModel.Time(created)}" : "Time unavailable",
            Stale = model.StaleCaption(AppModel.SourceOf(request.Key)),
            Error = model.ApprovalErrors.GetValueOrDefault(request.Key),
            InFlight = model.DecisionInFlight.Contains(request.Key),
            CanDecide = request.CanDecide,
        };
    }

    /// <summary>"just now", "5 minutes ago", "2 hours ago", "3 days ago".</summary>
    public static string Relative(DateTimeOffset date, DateTimeOffset now)
    {
        var elapsed = now - date;
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            var m = (int)elapsed.TotalMinutes;
            return m == 1 ? "1 minute ago" : $"{m} minutes ago";
        }

        if (elapsed < TimeSpan.FromDays(1))
        {
            var h = (int)elapsed.TotalHours;
            return h == 1 ? "1 hour ago" : $"{h} hours ago";
        }

        var days = (int)elapsed.TotalDays;
        return days == 1 ? "yesterday" : $"{days} days ago";
    }

    private static RoleRow SummaryRow(AppModel model, ActiveAssignment assignment, DateTimeOffset now, bool withTenant)
    {
        var key = assignment.RoleKey;
        var caption = RoleCaption.Text(model.Role(key) ?? model.StandIn(assignment), assignment, model.SubscriptionName(key));
        var row = new RoleRow(key, isSummary: true, assignment.Id)
        {
            Name = model.SummaryName(key),
            IsPrivileged = model.IsPrivileged(key),
            // Under a tenant heading the caption is the scope; a request has no such heading.
            Detail = withTenant ? $"{caption} · {model.Tenant(key.TenantKey)?.DisplayName ?? key.TenantId}" : caption,
            DetailTooltip = key.Scope is AzureResourceScope azure ? azure.Scope : null,
        };
        Fill(model, row, assignment, null, now, allowActivate: false);
        return row;
    }

    /// <summary>The time- and status-dependent part of a row; also what the countdown timer recomputes.</summary>
    public static void Fill(AppModel model, RoleRow row, ActiveAssignment? assignment, string? viewOnlyReason, DateTimeOffset now, bool allowActivate)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(row);
        var key = row.RoleKey;
        row.InFlight = model.InFlight.Contains(key);
        row.DeactivationPhase = model.DeactivationPhases.GetValueOrDefault(key);
        row.Online = model.IsOnline;
        row.SelectMode = model.SelectMode && !row.IsSummary;
        row.Selected = model.Selection.Contains(key);
        row.ViewOnlyReason = viewOnlyReason;
        row.ShowActivate = false;
        row.ShowExtend = false;
        row.ShowDeactivate = false;
        row.ShowCancel = false;
        row.ShowCancelPending = false;
        row.StatusText = null;
        row.StatusTooltip = null;
        row.FailedText = null;
        row.Countdown = string.Empty;
        row.CountdownSoon = false;
        row.TimeLeft = null;
        row.DeactivateTooltip = null;

        switch (assignment?.Status.Kind)
        {
            case AssignmentStatusKind.Active:
            {
                row.Status = RowStatus.Active;
                var remaining = assignment.EndDateTime is { } end ? Countdown.Remaining(end, now) : null;
                row.Countdown = remaining is { } r ? Countdown.Label(r) : string.Empty;
                row.CountdownSoon = remaining is { } left && left <= TimeSpan.FromMinutes(10);
                row.TimeLeft = row.IsSummary && remaining is { } ahead && assignment.EndDateTime is { } until && until > assignment.StartDateTime
                    ? Math.Clamp(ahead / (until - assignment.StartDateTime), 0, 1)
                    : null;
                var lockedFor = DeactivationLock - (now - assignment.StartDateTime);
                row.ShowDeactivate = true;
                row.DeactivateEnabled = lockedFor <= TimeSpan.Zero && model.IsOnline;
                row.DeactivateTooltip = lockedFor > TimeSpan.Zero
                    ? $"Can be deactivated in {Math.Ceiling(lockedFor.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s (Entra enforces 5 minutes)"
                    : "Deactivate this assignment now";
                // Two assignments the service does not tell apart: ending one could end the other.
                if (model.DeactivationUnavailableReason(assignment) is { } withheld)
                {
                    row.DeactivateEnabled = false;
                    row.DeactivateTooltip = withheld;
                }

                // Extend re-activates the role; it is offered once, on the assignment that speaks for it.
                row.ShowExtend = model.Assignment(key)?.Id == assignment.Id && model.CanExtendNow(key, now);

                // PIM calls it active; only a probe can call it usable. Until one does, the row says
                // so rather than showing the plain green that means "go ahead".
                if (model.PropagationNote(key) is { } note)
                {
                    row.Status = RowStatus.Propagating;
                    row.StatusText = note;
                    row.StatusTooltip = model.PropagationTooltip(key);
                }

                break;
            }

            case AssignmentStatusKind.Scheduled:
                row.Status = RowStatus.Scheduled;
                row.StatusText = $"starts in {Countdown.Until(assignment.StartDateTime, now)}";
                // Once it has started the same call would end access: the row offers nothing then.
                row.ShowCancel = assignment.StartDateTime > now;
                break;
            case AssignmentStatusKind.PendingApproval:
                row.Status = RowStatus.Pending;
                row.StatusText = "awaiting approval";
                row.ShowCancelPending = true;
                break;
            case AssignmentStatusKind.PendingProvisioning:
                row.Status = RowStatus.Provisioning;
                row.StatusText = "provisioning";
                break;
            case AssignmentStatusKind.Failed:
                row.Status = RowStatus.Failed;
                row.FailedText = assignment.Status.FailureReason;
                break;
            default:
                row.Status = RowStatus.None;
                row.ShowActivate = allowActivate && viewOnlyReason is null;
                break;
        }

        // Only a real eligibility can be checked; one already checked can always be let go.
        row.SelectEnabled = row.Selected || model.CanSelect(key);
        row.FailedText = model.DeactivationErrors.GetValueOrDefault(key) ?? row.FailedText;
        if (assignment is not null && assignment.Status.Kind != AssignmentStatusKind.Active)
        {
            var source = AppModel.SourceOf(assignment);
            row.Actionable = model.CanAct(source);
            row.FailedText = model.RequestErrors.GetValueOrDefault(assignment.Id) ?? row.FailedText;
            row.StaleText = model.StaleCaption(source);
        }
        else
        {
            row.Actionable = true;
            row.StaleText = null;
        }
        row.RaiseAll();
    }

    private static string Initials(Identity identity)
    {
        var source = string.IsNullOrWhiteSpace(identity.DisplayName) || identity.DisplayName == identity.Upn
            ? identity.Upn.Split('@')[0].Replace('.', ' ')
            : identity.DisplayName;
        var parts = source.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
        return initials.Length == 0 ? "?" : initials;
    }

    /// <summary>Merges <paramref name="desired"/> into <paramref name="target"/> by key, keeping existing objects (and the list's scroll position).</summary>
    public static void Reconcile(ObservableCollection<PanelGroup> target, IReadOnlyList<PanelGroup> desired)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(desired);
        ReconcileList(target, desired, g => g.Key, (existing, fresh) =>
        {
            existing.CopyFrom(fresh);
            ReconcileList(existing, fresh, i => i.Key, (e, f) =>
            {
                switch (e)
                {
                    case RoleRow row when f is RoleRow freshRow:
                        row.CopyFrom(freshRow);
                        break;
                    case NoteRow note when f is NoteRow freshNote:
                        note.Text = freshNote.Text;
                        note.ConfigureTenant = freshNote.ConfigureTenant;
                        break;
                    case ApprovalRow approval when f is ApprovalRow freshApproval:
                        approval.CopyFrom(freshApproval);
                        break;
                    case CategoryRow category when f is CategoryRow freshCategory:
                        category.CopyFrom(freshCategory);
                        break;
                    case RarelyUsedRow rare when f is RarelyUsedRow freshRare:
                        rare.CopyFrom(freshRare);
                        break;
                    case ScopeRow scope when f is ScopeRow freshScope:
                        scope.CopyFrom(freshScope);
                        break;
                    case ActionRow action when f is ActionRow freshAction:
                        action.CopyFrom(freshAction);
                        break;
                    default:
                        break;
                }
            });
        });
    }

    private static void ReconcileList<T>(ObservableCollection<T> target, IReadOnlyList<T> desired, Func<T, string> key, Action<T, T> update)
        where T : class
    {
        // Drop what is gone.
        var wanted = desired.Select(key).ToHashSet(StringComparer.Ordinal);
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(key(target[i])))
            {
                target.RemoveAt(i);
            }
        }

        // Walk the desired order, inserting or moving into place.
        for (var i = 0; i < desired.Count; i++)
        {
            var k = key(desired[i]);
            var at = -1;
            for (var j = i; j < target.Count; j++)
            {
                if (key(target[j]) == k)
                {
                    at = j;
                    break;
                }
            }

            if (at < 0)
            {
                target.Insert(i, desired[i]);
            }
            else
            {
                if (at != i)
                {
                    target.Move(at, i);
                }

                update(target[i], desired[i]);
            }
        }
    }
}
