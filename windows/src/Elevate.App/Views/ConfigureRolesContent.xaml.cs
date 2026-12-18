using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Elevate.App.ViewModels;
using Elevate.Core.Catalogue;
using Elevate.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Elevate.App.Views;

/// <summary>One catalogue role in the Entra checklist.</summary>
public sealed class CatalogueItem(CatalogueRole role, bool selected) : ObservableObject
{
    private bool _selected = selected;

    public CatalogueRole Role { get; } = role;

    public string DisplayName => Role.DisplayName;

    public string Description => Role.Description;

    public Visibility PrivilegedVisibility => Role.IsPrivileged ? Visibility.Visible : Visibility.Collapsed;

    public bool Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }
}

/// <summary>
/// When a tenant refuses discovery, the user tells Elevate which roles exist: Entra roles from the
/// built-in catalogue, Azure resource roles by scope and role name, and groups. A page over the
/// tenant in the flyout; what is typed lives in the model's <see cref="KnownRolesDraft"/>. Port of
/// the macOS <c>ConfigureRolesView</c>.
/// </summary>
public sealed partial class ConfigureRolesContent : UserControl
{
    private static readonly string[] AzureRoleNames =
    [
        "Owner", "Contributor", "Reader", "User Access Administrator", "Key Vault Administrator", "Storage Blob Data Contributor",
    ];

    private readonly AppModel _model;
    private readonly KnownRolesDraft _draft;
    private readonly List<CatalogueItem> _catalogue = [];
    private readonly ObservableCollection<CatalogueItem> _filtered = [];
    private bool _filling;

    public ConfigureRolesContent(AppModel model, KnownRolesDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        InitializeComponent();
        _model = model;
        _draft = draft;
        Catalogue.ItemsSource = _filtered;
        Load();
        _filling = true;
        Search.Text = draft.Search;
        Sections.SelectedItem = draft.Category switch
        {
            KnownRolesCategory.Azure => AzureSection,
            KnownRolesCategory.Groups => GroupsSection,
            _ => EntraSection,
        };
        _filling = false;
        Loaded += (_, _) => _model.Changed += OnModelChanged;
        Unloaded += (_, _) => _model.Changed -= OnModelChanged;
    }

    public KnownRolesDraft Draft => _draft;

    // Escape clears the search through the model: the box follows.
    private void OnModelChanged(object? sender, EventArgs e)
    {
        if (Search.Text != _draft.Search) Search.Text = _draft.Search;
    }

    private void Load()
    {
        try
        {
            foreach (var role in RoleCatalogue.EntraBuiltInRoles())
            {
                var item = new CatalogueItem(role, _draft.Entra.Contains(role.TemplateId));
                item.PropertyChanged += (_, _) =>
                {
                    if (item.Selected) _draft.Entra.Add(item.Role.TemplateId); else _draft.Entra.Remove(item.Role.TemplateId);
                    UpdateSummary();
                };
                _catalogue.Add(item);
            }
        }
        catch (PimException e)
        {
            Summary.Text = "Could not load the built-in role catalogue: " + e.UserMessage;
        }

        foreach (var row in _draft.Azure) AddAzureRow(row);
        foreach (var row in _draft.Groups) AddGroupRow(row);
        Search.PlaceholderText = $"Search {_catalogue.Count} built-in roles";
        ApplyFilter();
        UpdateSummary();
    }

    private void ApplyFilter()
    {
        var query = _draft.Search.Trim();
        _filtered.Clear();
        foreach (var item in _catalogue.Where(i => query.Length == 0 || i.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            _filtered.Add(item);
        }
    }

    private void UpdateSummary()
    {
        var n = _draft.Count;
        Summary.Text = $"{n} role{(n == 1 ? "" : "s")} listed";
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _draft.Search = Search.Text;
        ApplyFilter();
    }

    private void OnSectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        EntraPane.Visibility = sender.SelectedItem == EntraSection ? Visibility.Visible : Visibility.Collapsed;
        AzurePane.Visibility = sender.SelectedItem == AzureSection ? Visibility.Visible : Visibility.Collapsed;
        GroupsPane.Visibility = sender.SelectedItem == GroupsSection ? Visibility.Visible : Visibility.Collapsed;
        if (!_filling)
        {
            _draft.Category = sender.SelectedItem == AzureSection ? KnownRolesCategory.Azure
                : sender.SelectedItem == GroupsSection ? KnownRolesCategory.Groups : KnownRolesCategory.Entra;
        }
    }

    // MARK: Azure rows

    private void OnAddAzureRow(object sender, RoutedEventArgs e)
    {
        var row = new KnownRolesDraft.AzureRow();
        _draft.Azure.Add(row);
        AddAzureRow(row);
        UpdateSummary();
    }

    /// <summary>Stacked: a resource ID is too long to share a line with the role.</summary>
    private void AddAzureRow(KnownRolesDraft.AzureRow row)
    {
        var stack = new StackPanel { Spacing = 6 };
        var scopeBox = new TextBox { Text = row.Scope, PlaceholderText = "Scope", FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(scopeBox, "Scope");
        scopeBox.TextChanged += (_, _) => { row.Scope = scopeBox.Text; UpdateSummary(); };
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var roleBox = new ComboBox { IsEditable = true, Text = row.RoleName, PlaceholderText = "Role name", HorizontalAlignment = HorizontalAlignment.Stretch };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(roleBox, "Role name");
        foreach (var name in AzureRoleNames)
        {
            roleBox.Items.Add(name);
        }

        roleBox.TextSubmitted += (_, a) => { row.RoleName = a.Text; UpdateSummary(); };
        roleBox.SelectionChanged += (_, _) =>
        {
            if (roleBox.SelectedItem is string chosen) { row.RoleName = chosen; UpdateSummary(); }
        };
        var remove = RemoveButton();
        Grid.SetColumn(remove, 1);
        line.Children.Add(roleBox);
        line.Children.Add(remove);
        stack.Children.Add(scopeBox);
        stack.Children.Add(line);
        remove.Click += (_, _) =>
        {
            _draft.Azure.Remove(row);
            AzureRows.Children.Remove(stack);
            UpdateSummary();
        };
        AzureRows.Children.Add(stack);
    }

    // MARK: Group rows

    private void OnAddGroupRow(object sender, RoutedEventArgs e)
    {
        var row = new KnownRolesDraft.GroupRow();
        _draft.Groups.Add(row);
        AddGroupRow(row);
        UpdateSummary();
    }

    private void AddGroupRow(KnownRolesDraft.GroupRow row)
    {
        var stack = new StackPanel { Spacing = 6 };
        var idBox = new TextBox { Text = row.GroupId, PlaceholderText = "Group ID", FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(idBox, "Group ID");
        idBox.TextChanged += (_, _) => { row.GroupId = idBox.Text; UpdateSummary(); };
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var nameBox = new TextBox { Text = row.DisplayName, PlaceholderText = "Display name" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(nameBox, "Display name");
        nameBox.TextChanged += (_, _) => row.DisplayName = nameBox.Text;
        var accessBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(accessBox, "Access");
        accessBox.Items.Add("Member");
        accessBox.Items.Add("Owner");
        accessBox.SelectedIndex = row.Access == GroupAccess.Owner ? 1 : 0;
        accessBox.SelectionChanged += (_, _) => row.Access = accessBox.SelectedIndex == 1 ? GroupAccess.Owner : GroupAccess.Member;
        var remove = RemoveButton();
        Grid.SetColumn(accessBox, 1);
        Grid.SetColumn(remove, 2);
        line.Children.Add(nameBox);
        line.Children.Add(accessBox);
        line.Children.Add(remove);
        stack.Children.Add(idBox);
        stack.Children.Add(line);
        remove.Click += (_, _) =>
        {
            _draft.Groups.Remove(row);
            GroupRows.Children.Remove(stack);
            UpdateSummary();
        };
        GroupRows.Children.Add(stack);
    }

    private static Button RemoveButton()
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = "\uE738", FontSize = 14 },
            Style = (Style)Shell.ThemeController.Resource("SubtleButtonStyle"),
            Width = 32,
            Height = 32,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(button, "Remove row");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "Remove row");
        return button;
    }

    // MARK: Save

    private void OnCancel(object sender, RoutedEventArgs e) => _model.CloseKnownRoles();

    private void OnSave(object sender, RoutedEventArgs e) =>
        _model.SaveKnownRoles(_catalogue.ToDictionary(i => i.Role.TemplateId, i => i.DisplayName, StringComparer.OrdinalIgnoreCase));
}
