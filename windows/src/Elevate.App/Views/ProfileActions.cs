using Elevate.App.Shell;
using Elevate.App.ViewModels;
using Elevate.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Elevate.App.Views;

/// <summary>
/// Shared entry points for running, pinning and deleting a profile, so the profile rows in the flyout,
/// the rows of the All list and their menus behave identically. Port of the macOS <c>ProfileActions</c>.
/// </summary>
internal static class ProfileActions
{
    /// <summary>
    /// Runs a profile: silently with the remembered reason and durations when asked and possible,
    /// otherwise in the flyout's main view (<paramref name="inPanel"/>) or the run window.
    /// </summary>
    public static async Task RunAsync(AppModel model, Guid id, bool silentlyIfPossible, bool inPanel)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (silentlyIfPossible && await model.QuickRunAsync(id))
        {
            return;
        }

        if (inPanel)
        {
            model.ShowProfile(id);
            return;
        }

        model.RequestRun(id);
        App.Current.OpenRunProfile(id);
    }

    /// <summary>The menu behind a sidebar profile row, an All-list row and its ⋯ button: run, edit, pin, manage, delete.</summary>
    /// <param name="beforeRun">Runs before either Run item acts; the All list closes itself with it.</param>
    public static MenuFlyout Menu(AppModel model, Guid id, XamlRoot root, bool inPanel, Action? beforeRun = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var menu = new MenuFlyout();
        var profile = model.Profile(id);
        if (profile is null)
        {
            return menu;
        }

        menu.Items.Add(Item("Run…", () => { beforeRun?.Invoke(); _ = RunAsync(model, id, silentlyIfPossible: false, inPanel); }));
        var last = Item("Run with last reason", () => { beforeRun?.Invoke(); _ = RunAsync(model, id, silentlyIfPossible: true, inPanel); });
        last.IsEnabled = profile.LastJustification is not null;
        menu.Items.Add(last);
        // One entry; the window picks the run. Ending a run's roles is not running or deleting the profile.
        if (model.ProfileRuns(id).Count > 0)
        {
            menu.Items.Add(Item("Deactivate roles from run…", () => OpenDeactivation(model, id)));
        }
        var managed = profile.Source == ProfileSource.Managed;
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item(managed ? "Show…" : "Edit…", () => App.Current.OpenManageProfiles(id)));
        // A published profile is the organization's: it cannot be pinned, unpinned or deleted here.
        if (!managed)
        {
            if (profile.Pinned)
            {
                menu.Items.Add(Item("Unpin from flyout", () => model.SetPinned(id, false)));
            }
            else
            {
                var pin = Item("Pin to flyout", () => model.SetPinned(id, true));
                pin.IsEnabled = model.CanPinAnotherProfile;
                menu.Items.Add(pin);
            }
        }

        menu.Items.Add(Item("Manage profiles…", () => App.Current.OpenManageProfiles()));
        if (!managed)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Item("Delete…", () => _ = ConfirmDeleteAsync(model, id, root)));
        }

        return menu;
    }

    /// <summary>The flyout on the profile, at its Deactivate roles page.</summary>
    public static void OpenDeactivation(AppModel model, Guid profileId) => App.Current.OpenProfileDeactivation(profileId);

    /// <summary>Deleting has no undo: the dialog names the profile and what it holds, and says the assignments stay.</summary>
    public static async Task ConfirmDeleteAsync(AppModel model, Guid id, XamlRoot root)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Profile(id) is not { } profile || profile.Source == ProfileSource.Managed)
        {
            return;
        }

        var ok = await DialogWindows.ConfirmAsync(
            root,
            $"Delete \"{profile.Name}\"?",
            model.ProfileDeleteMessage(profile),
            "Delete");
        if (ok && model.Profile(id) is not null)
        {
            model.DeleteProfile(id);
        }
    }

    /// <summary>"Unpin one first: 4 is the most the row holds", for a refused pin.</summary>
    public static string PinRefusedHint => $"The sidebar holds {ProfilePins.Limit} favorites and pinned profiles in total. Unpin one first.";

    private static MenuFlyoutItem Item(string text, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => action();
        return item;
    }
}
