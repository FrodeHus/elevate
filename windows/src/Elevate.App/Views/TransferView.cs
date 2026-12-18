using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Elevate.Core.Transfer;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Elevate.App.Views;

/// <summary>
/// Export and Import configuration over Settings → General: one scrolling page and a footer with
/// its actions, like the reset review. Rebuilt when the page or its item changes; the password
/// fields live only here and are cleared whenever the page is left.
/// </summary>
public sealed partial class TransferView : UserControl
{
    private readonly AppModel _model;
    private readonly StackPanel _body = new() { Padding = new Thickness(12, 10, 12, 14), Spacing = 12 };
    private readonly StackPanel _footer = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly PasswordBox _password = new() { Header = "Password", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly PasswordBox _confirm = new() { Header = "Confirm password", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ToggleSwitch _protect = new() { OnContent = "", OffContent = "", MinWidth = 0, IsOn = true };
    private readonly TextBlock _hint = Caption(string.Empty);
    private readonly TextBlock _error = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly InfoBar _plainWarning = new()
    {
        Severity = InfoBarSeverity.Warning,
        IsClosable = false,
        Title = "Anyone with this file can read it.",
        Message = "Account names, tenant IDs and privileged role assignments may reveal customer relationships. Choose a private location.",
    };
    private readonly Button _primary = new() { Style = (Style)Shell.ThemeController.Resource("AccentButtonStyle"), MinWidth = 120 };
    private readonly Button _cancel = new() { Content = "Cancel", MinWidth = 80 };
    private readonly Button _retry = new() { Content = "Retry", MinWidth = 80, Visibility = Visibility.Collapsed };
    private object? _shownKey;
    private string? _lastPath;
    private bool _lastEncrypted;

    public TransferView(AppModel model)
    {
        _model = model;
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Assertive);
        _error.Foreground = Res("ElevateDangerBrush");
        AutomationProperties.SetName(_protect, "Protect with a password");
        _password.PasswordChanged += (_, _) => Refresh();
        _confirm.PasswordChanged += (_, _) => Refresh();
        _protect.Toggled += (_, _) =>
        {
            // Off clears both fields, so turning it back on starts empty.
            if (!_protect.IsOn)
            {
                _password.Password = _confirm.Password = string.Empty;
            }

            Refresh();
        };
        _primary.Click += async (_, _) => await OnPrimary();
        _cancel.Click += (_, _) => OnCancel();
        // Retry writes to the same place again; the primary button picks another location.
        _retry.Click += async (_, _) => await SaveExport(samePath: true);
        var grid = new Grid { Background = Res("ElevateSurfaceBrush") };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _scroll.Content = _body;
        grid.Children.Add(_scroll);
        var footer = new Border
        {
            Padding = new Thickness(12, 8, 12, 8),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = Res("ElevateDividerBrush"),
            Child = _footer,
        };
        Grid.SetRow(footer, 1);
        grid.Children.Add(footer);
        Content = grid;
        Unloaded += (_, _) => ClearPasswords();
    }

    private static Brush Res(string key) => (Brush)Shell.ThemeController.Resource(key);

    private static TextBlock Text(string text, double size = 13, bool semibold = false) => new()
    {
        Text = text,
        FontSize = size,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal,
    };

    private static TextBlock Caption(string text) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Res("ElevateMutedBrush") };

    private static TextBlock Title(string text)
    {
        var title = Text(text, 20, semibold: true);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        return title;
    }

    private static TextBlock Heading(string text)
    {
        var heading = Text(text, 14, semibold: true);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level3);
        return heading;
    }

    private static StackPanel Card(params UIElement[] children)
    {
        var card = new StackPanel
        {
            Padding = new Thickness(14, 12, 14, 12),
            Spacing = 8,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = Res("ElevateRaisedBrush"),
            BorderBrush = Res("ElevateBorderBrush"),
        };
        foreach (var child in children)
        {
            card.Children.Add(child);
        }

        return card;
    }

    /// <summary>An icon and wrapped text in one row; the icon is decoration, the text carries it.</summary>
    private static Grid IconLine(string glyph, string text, string brush = "ElevateMutedBrush", bool semibold = false)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new FontIcon { Glyph = glyph, FontSize = 14, Foreground = Res(brush), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        row.Children.Add(icon);
        var line = Text(text, 13, semibold);
        Grid.SetColumn(line, 1);
        row.Children.Add(line);
        return row;
    }

    private void ClearPasswords()
    {
        _password.Password = _confirm.Password = string.Empty;
    }

    /// <summary>Called by Settings on every model change.</summary>
    public void Sync()
    {
        var page = _model.TransferPage;
        object? key = page switch
        {
            TransferPage.Export => _model.Export,
            TransferPage.Conflict or TransferPage.Registration => (page, _model.Import?.Item, _model.Import?.Plan),
            TransferPage.Review => (page, _model.Import?.Plan),
            _ => (page, _model.Import),
        };
        if (!Equals(key, _shownKey))
        {
            var leftPasswordPage = _shownKey is ExportDraft || (_shownKey is ValueTuple<TransferPage, ImportDraft?> t && t.Item1 == TransferPage.Unlock);
            _shownKey = key;
            if (leftPasswordPage)
            {
                ClearPasswords();
            }

            Build(page);
            _scroll.ChangeView(null, 0, null, disableAnimation: true);
        }

        Refresh();
    }

    private void Build(TransferPage page)
    {
        _body.Children.Clear();
        _footer.Children.Clear();
        _error.Visibility = Visibility.Collapsed;
        switch (page)
        {
            case TransferPage.Export when _model.Export is { } export:
                BuildExport(export);
                break;
            case TransferPage.Unlock when _model.Import is { } import:
                BuildUnlock(import);
                break;
            case TransferPage.Failed when _model.Import is { Failure: { } failure }:
                BuildFailed(failure);
                break;
            case TransferPage.Review when _model.Import is { Plan: { } plan } import:
                BuildReview(import, plan);
                break;
            case TransferPage.Conflict when _model.Import is { Plan: { } plan } import:
                BuildConflict(plan, plan.Conflicts[import.Item]);
                break;
            case TransferPage.Registration when _model.Import is { Plan: { } plan } import:
                BuildRegistration(plan.Registrations[import.Item]);
                break;
            case TransferPage.Result when _model.Import is { Result: { } result } import:
                BuildResult(import, result);
                break;
        }
    }

    /// <summary>What changes without a rebuild: validation, errors and busy states.</summary>
    private void Refresh()
    {
        switch (_model.TransferPage)
        {
            case TransferPage.Export when _model.Export is { } export:
                var protect = _protect.IsOn;
                _password.Visibility = _confirm.Visibility = _hint.Visibility = protect ? Visibility.Visible : Visibility.Collapsed;
                _plainWarning.IsOpen = !protect;
                var problem = !protect ? null
                    : _password.Password.Length > 0 && _confirm.Password.Length > 0 && _password.Password != _confirm.Password ? "The passwords don't match."
                    : _password.Password.Length is > 0 and < 14 ? "Use at least 14 characters for a strong passphrase."
                    : null;
                _hint.Text = "Use a unique passphrase. Elevate can’t recover it. The file contains account, tenant and role details." + (problem is null ? string.Empty : "\n" + problem);
                _primary.Content = export.Saving ? "Saving…" : protect ? "Save encrypted file" : "Save unencrypted";
                _primary.IsEnabled = !export.Saving && (!protect || (_password.Password.Length > 0 && _password.Password == _confirm.Password));
                _cancel.IsEnabled = !export.Saving;
                _retry.Visibility = export.Error is not null && _lastPath is not null && _lastEncrypted == protect ? Visibility.Visible : Visibility.Collapsed;
                _retry.IsEnabled = !export.Saving;
                ShowError(export.Error);
                break;
            case TransferPage.Unlock when _model.Import is { } import:
                _primary.Content = import.Working ? "Unlocking…" : "Review import";
                _primary.IsEnabled = !import.Working && _password.Password.Length > 0;
                ShowError(import.Error);
                break;
            case TransferPage.Review when _model.Import is { Plan: { } plan } import:
                _primary.Content = !plan.HasChanges && !plan.NeedsReview ? "Done" : plan.NeedsReview ? "Review changes" : import.Working ? "Importing…" : "Import configuration";
                _primary.IsEnabled = !import.Working && (plan.NeedsReview || plan.CanCommit || !plan.HasChanges);
                _cancel.IsEnabled = !import.Working;
                ShowError(import.Error);
                break;
            case TransferPage.Conflict when _model.Import is { Plan: { } plan } import:
                var conflict = plan.Conflicts[import.Item];
                var nameProblem = conflict.Choice == ProfileChoice.SaveAs ? plan.SaveAsProblem(conflict) : null;
                _primary.IsEnabled = nameProblem is null;
                ShowError(nameProblem);
                break;
        }
    }

    private void ShowError(string? error)
    {
        var text = error ?? string.Empty;
        if (_error.Text != text && text.Length > 0)
        {
            // Announced once per new failure.
            FrameworkElementAutomationPeer.FromElement(_error)?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionAborted, AutomationNotificationProcessing.ImportantMostRecent, text, "elevate-transfer-error");
        }

        _error.Text = text;
        _error.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // MARK: Export

    private void BuildExport(ExportDraft export)
    {
        _protect.IsOn = true;
        _body.Children.Add(Title("Export configuration"));
        _body.Children.Add(Caption("Move your setup between Macs and Windows PCs. You’ll sign in again on the new device."));
        var card = Card();
        foreach (var line in export.Summary.Lines)
        {
            // Empty pairs are left out of the summary, so the icon follows the line, not its position.
            var glyph = line == ExportSummary.SettingsLine ? "\uE713" : line.Contains("account", StringComparison.Ordinal) || line.Contains("tenant", StringComparison.Ordinal) ? "\uE77B" : "\uE734";
            card.Children.Add(IconLine(glyph, line, "ElevateTextBrush"));
        }

        _body.Children.Add(card);
        _body.Children.Add(IconLine("", "Excludes credentials, past justifications, activity, cached data and organization-managed settings.", "ElevateAccentBrush"));
        if (export.Summary.SkippedNote is { } skipped)
        {
            _body.Children.Add(IconLine("", skipped, "ElevateAttentionBrush"));
        }

        _body.Children.Add(new Border { Height = 1, Background = Res("ElevateDividerBrush") });
        var protect = new Grid { ColumnSpacing = 14 };
        protect.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        protect.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        protect.Children.Add(Text("Protect with a password", 14, semibold: true));
        Grid.SetColumn(_protect, 1);
        protect.Children.Add(_protect);
        _body.Children.Add(protect);
        _body.Children.Add(_password);
        _body.Children.Add(_confirm);
        _body.Children.Add(_hint);
        _body.Children.Add(_plainWarning);
        _body.Children.Add(_error);
        _footer.Children.Add(_cancel);
        _footer.Children.Add(_retry);
        _footer.Children.Add(_primary);
    }

    private async Task SaveExport(bool samePath)
    {
        var encrypted = _protect.IsOn;
        var path = samePath && _lastPath is not null && _lastEncrypted == encrypted
            ? _lastPath
            : await App.Current.PickSaveFileAsync(ConfigurationExport.SuggestedFileName(DateTime.Now, encrypted), encrypted);
        if (path is null)
        {
            return;
        }

        _lastPath = path;
        _lastEncrypted = encrypted;
        if (await _model.SaveExportAsync(path, encrypted ? _password.Password : null))
        {
            ClearPasswords();
        }
    }

    // MARK: Import

    private void BuildUnlock(ImportDraft import)
    {
        _body.Children.Add(Title("Unlock configuration"));
        _body.Children.Add(Text(import.FileName, 13, semibold: true));
        _body.Children.Add(Caption("Enter the password used when this file was exported. You can review the contents before importing."));
        _password.Header = "File password";
        _body.Children.Add(_password);
        _body.Children.Add(_error);
        var another = new HyperlinkButton { Content = "Choose another file", Padding = new Thickness(0) };
        another.Click += async (_, _) => await ChooseImportFile();
        _body.Children.Add(another);
        _footer.Children.Add(_cancel);
        _footer.Children.Add(_primary);
        DispatcherQueue.TryEnqueue(() => _password.Focus(FocusState.Programmatic));
    }

    private void BuildFailed(TransferError failure)
    {
        var (title, text) = AppModel.FailurePage(failure);
        _body.Children.Add(Title("Can't import this file"));
        _body.Children.Add(IconLine("", title, "ElevateDangerBrush", semibold: true));
        _body.Children.Add(Text(text));
        var another = new Button { Content = "Choose another file" };
        another.Click += async (_, _) => await ChooseImportFile();
        _footer.Children.Add(_cancel);
        _footer.Children.Add(another);
    }

    private async Task ChooseImportFile()
    {
        ClearPasswords();
        if (await App.Current.PickOpenFileAsync() is { } path)
        {
            await _model.OpenImportFileAsync(path);
        }
    }

    private void BuildReview(ImportDraft import, ImportPlan plan)
    {
        _password.Header = "Password";
        _body.Children.Add(Title("Review import"));
        _body.Children.Add(Text(import.FileName, 13, semibold: true));
        _body.Children.Add(Caption(string.Join(" · ", plan.File.ExportedAt.ToLocalTime().ToString("d MMM yyyy"), plan.File.Platform, import.Encrypted ? "Encrypted" : "Not encrypted")));
        if (import.Updated)
        {
            _body.Children.Add(new InfoBar
            {
                IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational,
                Message = "Something changed on this device since you reviewed this file. Check the changes, then import again.",
            });
        }

        _body.Children.Add(Card(CountTable(plan)));
        foreach (var (title, items) in Details(plan))
        {
            var list = new StackPanel { Spacing = 6 };
            foreach (var item in items)
            {
                list.Children.Add(item);
            }

            _body.Children.Add(new Expander
            {
                Header = title,
                Content = list,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            });
        }

        if (plan.Conflicts.Count > 0)
        {
            _body.Children.Add(ReviewRow(ExportSummary.Count(plan.Conflicts.Count, "profile name conflict")!,
                plan.Conflicts.All(c => c.Reviewed), () => _model.OpenImportItem(TransferPage.Conflict)));
        }

        if (plan.Registrations.Count > 0)
        {
            _body.Children.Add(ReviewRow(ExportSummary.Count(plan.Registrations.Count, "custom app registration")!,
                plan.Registrations.All(r => r.Reviewed), () => _model.OpenImportItem(TransferPage.Registration)));
        }

        if (plan.RequestedPins > plan.FreePins || plan.Profiles.Any(p => p.Adds && p.Wire.Pinned && !p.Pin))
        {
            _body.Children.Add(PinChoices(plan));
        }

        _body.Children.Add(new Border { Height = 1, Background = Res("ElevateDividerBrush") });
        var added = plan.AccountCounts.New;
        _body.Children.Add(Caption(added > 0
            ? $"Existing sign-ins stay connected. Sign in to verify the {ExportSummary.Count(added, "new account")} and check access. No roles will activate."
            : "Existing sign-ins stay connected. No roles will activate."));
        if (plan.Privacy is { } privacy)
        {
            var adopt = new CheckBox { Content = "Use the file's notification setting", IsChecked = privacy.Adopt };
            adopt.Checked += (_, _) => { privacy.Adopt = true; Refresh(); };
            adopt.Unchecked += (_, _) => { privacy.Adopt = false; Refresh(); };
            _body.Children.Add(adopt);
            _body.Children.Add(Caption(privacy.FileValue
                ? "Alerts will hide role, tenant and account names."
                : "Alerts will show role, tenant and account names. This device currently hides them."));
        }
        else
        {
            _body.Children.Add(Caption("Notification privacy is unchanged."));
        }

        _body.Children.Add(_error);
        _footer.Children.Add(_cancel);
        _footer.Children.Add(_primary);
    }

    /// <summary>Configuration / New / Same / Review, a dash for zero so no count relies on color.</summary>
    private static Grid CountTable(ImportPlan plan)
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var c = 0; c < 3; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        }

        (string, StatusCounts?)[] rows =
        [
            ("Configuration", null),
            ("Accounts", plan.AccountCounts),
            ("Tracked tenants", plan.TenantCounts),
            ("Manual roles", plan.ManualRoleCounts),
            ("Personal profiles", plan.ProfileCounts),
            ("Favorites", plan.FavoriteCounts),
        ];
        for (var r = 0; r < rows.Length; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var (label, counts) = rows[r];
            string[] cells = counts is { } n ? [Dash(n.New), Dash(n.Same), Dash(n.Review)] : ["New", "Same", "Review"];
            var name = counts is null ? Caption(label) : Text(label);
            Grid.SetRow(name, r);
            grid.Children.Add(name);
            for (var c = 0; c < 3; c++)
            {
                var cell = counts is null ? Caption(cells[c]) : Text(cells[c]);
                cell.HorizontalAlignment = HorizontalAlignment.Right;
                if (counts is { Review: > 0 } && c == 2)
                {
                    cell.Foreground = Res("ElevateAttentionBrush");
                }

                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c + 1);
                grid.Children.Add(cell);
            }
        }

        return grid;

        static string Dash(int n) => n == 0 ? "–" : n.ToString(System.Globalization.CultureInfo.CurrentCulture);
    }

    private static string Outcome(ImportStatus status, string? reason) => status switch
    {
        ImportStatus.New => "New" + (reason is null ? string.Empty : ". " + reason),
        ImportStatus.Same => "Same",
        ImportStatus.Review => "Review",
        _ => "Not imported" + (reason is null ? string.Empty : ": " + reason),
    };

    /// <summary>Every category, each line with its outcome; account, tenant, role and full scope together.</summary>
    private IEnumerable<(string Title, List<UIElement> Items)> Details(ImportPlan plan)
    {
        yield return ("Accounts", [.. plan.Accounts.Select(a => Detail(a.Wire.Upn, $"{MethodName(a.Wire.Method)} · {a.Wire.HomeAccountId}", Outcome(a.Status, a.Reason)))]);
        yield return ("Tracked tenants", [.. plan.Tenants.Select(t => Detail(t.Wire.DisplayName, $"{t.Wire.TenantId} · {Upn(plan, t.Wire.Account)}", Outcome(t.Status, t.Reason)))]);
        if (plan.ManualRoles.Count > 0)
        {
            yield return ("Manual roles", [.. plan.ManualRoles.Select(m => Detail(m.Wire.DisplayName, Where(plan, m.Device), Outcome(m.Status, m.Reason)))]);
        }

        yield return ("Profiles and favorites", [.. plan.Profiles.Select(p => Detail(
            p.Wire.Name + (p.Wire.IsFavorite ? " ★" : string.Empty),
            string.Join("\n", p.Entries.Select(e => $"{RoleName(plan, e)} — {Where(plan, e)}")),
            p.Status == ImportStatus.Review ? ConflictOutcome(p) : Outcome(p.Status, p.Reason)))]);
        var prefs = plan.File.Preferences;
        yield return ("Preferences",
        [
            Detail("Notification privacy", prefs.HideNotificationDetails switch { true => "Hide details", false => "Show details", null => "Not in file" }, plan.Privacy is { Adopt: true } ? "New" : "Same"),
            Detail("Personal default registration", prefs.PersonalClientId ?? "Not in file", prefs.PersonalClientId is null ? "Same" : "Proposed only, this device's default stays"),
        ]);
    }

    private static string ConflictOutcome(ProfileItem item) => item.Choice switch
    {
        ProfileChoice.Replace => $"Replaces \"{item.Target?.Name}\"",
        ProfileChoice.SaveAs => $"Saved as \"{item.SaveAsName}\"",
        _ => "Existing profile kept",
    };

    private static StackPanel Detail(string title, string detail, string outcome)
    {
        var row = new StackPanel { Spacing = 2 };
        var head = new Grid { ColumnSpacing = 8 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Text(title, 13, semibold: true));
        var status = Caption(outcome);
        status.MaxWidth = 220;
        status.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(status, 1);
        head.Children.Add(status);
        row.Children.Add(head);
        var text = Caption(detail);
        // Full IDs stay selectable for checking against the portal.
        text.IsTextSelectionEnabled = true;
        row.Children.Add(text);
        return row;
    }

    private static string MethodName(WireMethod method) => method.Kind switch
    {
        WireMethodKind.OwnApp => "Default registration",
        WireMethodKind.PinnedApp => "Entra app registration",
        WireMethodKind.AzureCLI => "Azure CLI",
        WireMethodKind.AzurePowerShell => "Azure PowerShell",
        _ => "Other app · Browser sign-in",
    };

    private string Upn(ImportPlan plan, string accountId) =>
        plan.File.Accounts.FirstOrDefault(a => a.HomeAccountId == accountId)?.Upn
        ?? _model.Identities.FirstOrDefault(i => i.Id == accountId)?.Upn ?? accountId;

    private string RoleName(ImportPlan plan, RoleKey key) =>
        plan.ManualRoles.FirstOrDefault(m => m.Device == key)?.Wire.DisplayName
        // Roles aren't loaded for an account that isn't signed in; a saved manual role still has its name.
        ?? _model.ManualRoles(key.TenantKey).FirstOrDefault(m => m.Scope == key.Scope)?.DisplayName
        ?? _model.SummaryName(key);

    /// <summary>The exact scope, then tenant and account: full resource IDs, never shortened.</summary>
    private string Where(ImportPlan plan, RoleKey key)
    {
        var scope = key.Scope switch
        {
            AzureResourceScope a => a.Scope,
            EntraDirectoryScope e => e.DirectoryScopeId == "/" ? "Directory" : e.DirectoryScopeId,
            GroupScope g => $"Group {g.GroupId} ({(g.AccessId == GroupAccess.Owner ? "owner" : "member")})",
            AppRoleScope a => $"App role {a.AppRoleId} @ {a.ServicePrincipalId}",
            _ => string.Empty,
        };
        var tenant = plan.File.Tenants.FirstOrDefault(t => t.Account == key.IdentityId && string.Equals(t.TenantId, key.TenantId, StringComparison.OrdinalIgnoreCase))?.DisplayName
            ?? _model.Tenant(key.TenantKey)?.DisplayName ?? key.TenantId;
        return $"{scope} · {tenant} / {Upn(plan, key.IdentityId)}";
    }

    private static Grid ReviewRow(string text, bool reviewed, Action open)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new FontIcon
        {
            Glyph = reviewed ? "" : "",
            FontSize = 14,
            Foreground = Res(reviewed ? "ElevateActiveBrush" : "ElevateAttentionBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        row.Children.Add(icon);
        var label = Text(text);
        label.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        var button = new HyperlinkButton { Content = reviewed ? "Reviewed" : "Review" };
        AutomationProperties.SetName(button, $"{(reviewed ? "Reviewed" : "Review")}, {text}");
        button.Click += (_, _) => open();
        Grid.SetColumn(button, 2);
        row.Children.Add(button);
        return row;
    }

    /// <summary>More pins than Quick access holds: the user picks which imported profiles keep theirs.</summary>
    private StackPanel PinChoices(ImportPlan plan)
    {
        var panel = Card(Heading("Choose pinned profiles"),
            Caption($"Quick access holds {ProfilePins.Limit} pinned profiles and has room for {plan.FreePins} more. Choose which imported profiles to pin; the rest are imported without a pin. Your existing pins stay."),
            Caption("A favorite imported without a pin becomes a personal profile."));
        foreach (var item in plan.Profiles.Where(p => p.Adds && p.Wire.Pinned))
        {
            var box = new CheckBox { Content = item.Choice == ProfileChoice.SaveAs ? item.SaveAsName : item.Wire.Name, IsChecked = item.Pin };
            box.Checked += (_, _) => { item.Pin = true; Refresh(); };
            box.Unchecked += (_, _) => { item.Pin = false; Refresh(); };
            panel.Children.Add(box);
        }

        if (plan.PinOverflow)
        {
            panel.Children.Add(IconLine("", "More pinned profiles than Quick access holds", "ElevateAttentionBrush"));
        }

        return panel;
    }

    private void BuildConflict(ImportPlan plan, ProfileItem item)
    {
        _body.Children.Add(Title("Resolve profile conflict"));
        _body.Children.Add(Heading(item.Wire.Name));
        if (item.Reason is { } reason)
        {
            _body.Children.Add(Caption(reason));
        }

        _body.Children.Add(Side("On this device", item.Target?.Entries.Select(e => e.RoleKey) ?? [], plan));
        _body.Children.Add(Side("From file", item.Entries, plan));
        var keep = new RadioButton { Content = "Keep existing profile", GroupName = "conflict", IsChecked = item.Choice == ProfileChoice.Keep };
        var saveAs = new RadioButton { Content = $"Save as “{item.SaveAsName}”", GroupName = "conflict", IsChecked = item.Choice == ProfileChoice.SaveAs };
        var name = new TextBox { Header = "Profile name", Text = item.SaveAsName, Visibility = item.Choice == ProfileChoice.SaveAs ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(28, 0, 0, 0) };
        var replace = new RadioButton { Content = "Replace existing profile", GroupName = "conflict", IsChecked = item.Choice == ProfileChoice.Replace, IsEnabled = item.CanReplace };
        void Choose(ProfileChoice choice)
        {
            item.Choice = choice;
            name.Visibility = choice == ProfileChoice.SaveAs ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        }

        keep.Checked += (_, _) => Choose(ProfileChoice.Keep);
        saveAs.Checked += (_, _) => Choose(ProfileChoice.SaveAs);
        replace.Checked += (_, _) => Choose(ProfileChoice.Replace);
        name.TextChanged += (_, _) =>
        {
            item.SaveAsName = name.Text;
            saveAs.Content = $"Save as “{item.SaveAsName}”";
            Refresh();
        };
        _body.Children.Add(new StackPanel { Spacing = 4, Children = { keep, saveAs, name, replace } });
        if (!item.CanReplace)
        {
            _body.Children.Add(Caption(item.Reason == ImportPlan.ManagedName
                ? "Published profiles can't be replaced."
                : "Replace is unavailable because the ID and the name match different profiles."));
        }

        _body.Children.Add(_error);
        _primary.Content = "Continue";
        _footer.Children.Add(_cancel);
        _footer.Children.Add(_primary);
    }

    private StackPanel Side(string label, IEnumerable<RoleKey> entries, ImportPlan plan)
    {
        var heading = Text(label, 12, semibold: true);
        heading.Foreground = Res("ElevateAccentBrush");
        var card = Card(heading);
        foreach (var entry in entries)
        {
            card.Children.Add(Text(RoleName(plan, entry), 13, semibold: true));
            var where = Caption(Where(plan, entry));
            where.IsTextSelectionEnabled = true;
            card.Children.Add(where);
        }

        return card;
    }

    private void BuildRegistration(RegistrationItem item)
    {
        _body.Children.Add(Title("Review app registration"));
        _body.Children.Add(Heading(item.Account.Upn));
        _body.Children.Add(Caption(MethodName(item.Account.Method)));
        _body.Children.Add(Text(item.Account.Method.Kind switch
        {
            WireMethodKind.Custom => "This account uses a custom application. Verify the client ID with your organization before using it.",
            WireMethodKind.PinnedApp => "This account uses its own Entra app registration. Verify the client ID with your organization before using it.",
            _ => "The file proposes a personal default registration. This device's default stays as it is; you can use the proposed ID for this account only.",
        }));
        var id = new TextBox { Header = "Application (client) ID", Text = item.ClientId, IsReadOnly = true };
        _body.Children.Add(id);
        var later = new RadioButton { Content = "Choose a method later", GroupName = "registration", IsChecked = item.Choice == RegistrationChoice.Later };
        var retain = new RadioButton { Content = "Use this client ID after import", GroupName = "registration", IsChecked = item.Choice == RegistrationChoice.Retain, IsEnabled = item.RetainBlocked is null };
        later.Checked += (_, _) => item.Choice = RegistrationChoice.Later;
        retain.Checked += (_, _) => item.Choice = RegistrationChoice.Retain;
        _body.Children.Add(new StackPanel { Spacing = 4, Children = { later, retain } });
        if (item.RetainBlocked is { } blocked)
        {
            _body.Children.Add(IconLine("", blocked, "ElevateAttentionBrush"));
        }

        _body.Children.Add(Caption("Keep this account disconnected until you choose a sign-in method. You can do this after import."));
        _primary.Content = "Return to review";
        _primary.IsEnabled = true;
        _footer.Children.Add(_cancel);
        _footer.Children.Add(_primary);
    }

    private void BuildResult(ImportDraft import, ImportResult result)
    {
        _body.Children.Add(Title("Configuration imported"));
        _body.Children.Add(IconLine("", "Your existing sessions are still connected.", "ElevateActiveBrush"));
        foreach (var line in result.Lines)
        {
            _body.Children.Add(Caption(line));
        }

        if (import.Connect.Count > 0)
        {
            _body.Children.Add(Heading("Connect your accounts"));
            foreach (var connect in import.Connect)
            {
                if (_model.Identities.FirstOrDefault(i => i.Id == connect.IdentityId) is not { } identity)
                {
                    continue;
                }

                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var tenant = _model.TenantsFor(identity.Id).FirstOrDefault()?.DisplayName;
                var state = !identity.Disconnected ? "Connected" : connect.NeedsSetup && identity.State == AccountState.SetupRequired ? "Choose a sign-in method" : identity.SignInMethod.DisplayName;
                row.Children.Add(new StackPanel { Spacing = 2, Children = { Text(identity.Upn, 13, semibold: true), Caption(tenant is null ? state : $"{tenant} · {state}") } });
                if (identity.Disconnected)
                {
                    var setup = identity.State == AccountState.SetupRequired;
                    var button = new Button { Content = setup ? "Set up" : "Sign in", VerticalAlignment = VerticalAlignment.Center };
                    AutomationProperties.SetName(button, $"{(setup ? "Set up" : "Sign in")}, {identity.Upn}");
                    button.Click += (_, _) =>
                    {
                        if (setup)
                        {
                            _model.OpenSettings(SettingsSection.Accounts);
                            _model.OpenRegistrationChange(identity.Id);
                        }
                        else
                        {
                            PanelMenus.RetrySignIn(_model, identity.Id);
                        }
                    };
                    Grid.SetColumn(button, 1);
                    row.Children.Add(button);
                }

                _body.Children.Add(row);
            }
        }

        _body.Children.Add(IconLine("", "Imported roles stay unavailable until the account, tenant and exact role scope are verified.", "ElevateAccentBrush"));
        _primary.Content = "Done";
        _primary.IsEnabled = true;
        _footer.Children.Add(_primary);
        FrameworkElementAutomationPeer.FromElement(_primary)?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, "Configuration imported", "elevate-import-done");
    }

    // MARK: Actions

    private async Task OnPrimary()
    {
        switch (_model.TransferPage)
        {
            case TransferPage.Export:
                await SaveExport(samePath: false);
                break;
            case TransferPage.Unlock:
                var password = _password.Password;
                ClearPasswords();
                await _model.UnlockImportAsync(password);
                break;
            case TransferPage.Review when _model.Import?.Plan is { } plan:
                if (plan.NeedsReview)
                {
                    _model.ReviewNextImportItem();
                }
                else if (!plan.HasChanges)
                {
                    _model.CloseImport();
                }
                else
                {
                    await _model.CommitImportAsync();
                }

                break;
            case TransferPage.Conflict or TransferPage.Registration:
                _model.ContinueImportItem();
                break;
            case TransferPage.Result:
                _model.CloseImport();
                break;
        }
    }

    private void OnCancel()
    {
        ClearPasswords();
        switch (_model.TransferPage)
        {
            case TransferPage.Export:
                _model.CloseExport();
                break;
            case TransferPage.Conflict or TransferPage.Registration:
                _model.ImportBack();
                break;
            default:
                _model.CloseImport();
                break;
        }
    }
}
