using Elevate.Core.Models;

namespace Elevate.App.ViewModels;

/// <summary>The profile library and editor, as pages in the flyout. Port of <c>AppModel+ProfilesPage.swift</c>.</summary>
public abstract record ProfilesPage
{
    private ProfilesPage()
    {
    }

    /// <summary>Every profile, the user's and the organization's.</summary>
    public sealed record Library : ProfilesPage;

    /// <summary>A profile that does not exist yet: a name, and nothing stored until Create succeeds.</summary>
    public sealed record New : ProfilesPage;

    /// <summary>One profile's name, pin, shortcut and roles.</summary>
    public sealed record Edit(Guid Id) : ProfilesPage;
}

public sealed partial class AppModel
{
    /// <summary>The profile library or editor, over the view it was opened from.</summary>
    public ProfilesPage? ProfilesPage { get; private set; }

    /// <summary>The editor was opened straight away (a profile's Edit…): Back leaves the pages instead of showing the library.</summary>
    public bool ProfilesPageReturnsToCaller { get; private set; }

    /// <summary>Add roles, over the editor.</summary>
    public bool AddingProfileRoles { get; private set; }

    public string ProfilesSearch { get; set; } = string.Empty;

    /// <summary>The name typed in the editor or on New profile.</summary>
    public string ProfileNameDraft { get; set; } = string.Empty;

    /// <summary>Why the name typed was refused.</summary>
    public string? ProfileNameRefusalText { get; set; }

    /// <summary>The page on screen: an editor whose profile was deleted falls back to the library.</summary>
    public ProfilesPage? ShownProfilesPage =>
        ProfilesPage is ProfilesPage.Edit edit && Profile(edit.Id) is null ? new ProfilesPage.Library() : ProfilesPage;

    /// <summary>Opens the library, or a profile's editor straight away. The view underneath stays as it was.</summary>
    public void OpenProfiles(Guid? editing = null)
    {
        CloseSettings();
        ProfilesSearch = string.Empty;
        AddingProfileRoles = false;
        if (editing is { } id)
        {
            BeginEditing(id);
            ProfilesPageReturnsToCaller = true;
        }
        else
        {
            ProfilesPage = new ProfilesPage.Library();
            ProfilesPageReturnsToCaller = false;
        }

        Touch();
    }

    /// <summary>From the library: the editor, whose Back returns to the library.</summary>
    public void EditProfileFromLibrary(Guid id)
    {
        BeginEditing(id);
        ProfilesPageReturnsToCaller = false;
        Touch();
    }

    public void StartNewProfile()
    {
        ProfileNameDraft = string.Empty;
        ProfileNameRefusalText = null;
        ProfilesPage = new ProfilesPage.New();
        ProfilesPageReturnsToCaller = false;
        Touch();
    }

    public void OpenAddProfileRoles()
    {
        if (CommitProfileName())
        {
            AddingProfileRoles = true;
            Touch();
        }
    }

    /// <summary>Leaves Add roles, adding what was picked (nothing on Cancel).</summary>
    public void CloseAddProfileRoles(IReadOnlyCollection<RoleKey> picked)
    {
        ArgumentNullException.ThrowIfNull(picked);
        if (ProfilesPage is ProfilesPage.Edit edit && picked.Count > 0)
        {
            AddProfileEntries(edit.Id, picked);
        }

        AddingProfileRoles = false;
        Touch();
    }

    private void BeginEditing(Guid id)
    {
        ProfileNameDraft = Profile(id)?.Name ?? string.Empty;
        ProfileNameRefusalText = null;
        AddingProfileRoles = false;
        ProfilesPage = new ProfilesPage.Edit(id);
    }

    /// <summary>Stores the editor's name; false when it was refused, with the draft and the reason left in place.</summary>
    public bool CommitProfileName()
    {
        if (ProfilesPage is not ProfilesPage.Edit edit || Profile(edit.Id) is not { } profile || profile.Source == ProfileSource.Managed)
        {
            return true;
        }

        var trimmed = ProfileNameDraft.Trim();
        if (trimmed.Length == 0)
        {
            ProfileNameDraft = profile.Name;
            ProfileNameRefusalText = null;
        }
        else if (!string.Equals(trimmed, profile.Name, StringComparison.Ordinal))
        {
            ProfileNameRefusalText = RenameProfile(edit.Id, trimmed);
            Touch();
        }

        return ProfileNameRefusalText is null;
    }

    /// <summary>Creates the profile named on the New profile page and opens its editor.</summary>
    public bool CreateProfileFromDraft()
    {
        // Checked first, so a refused name stores nothing.
        ProfileNameRefusalText = ProfileNameRefusal(ProfileNameDraft);
        var created = ProfileNameRefusalText is null ? SaveProfile(ProfileNameDraft, []) : null;
        if (created is null)
        {
            ProfileNameRefusalText ??= "The profile could not be created.";
            Touch();
            return false;
        }

        ProfilesSearch = string.Empty;
        BeginEditing(created.Id);
        Touch();
        return true;
    }

    /// <summary>
    /// One Back step through the pages: Add roles, then the editor or New profile (to the library,
    /// or out when it was opened straight away), then the library's search, then the library.
    /// </summary>
    public void ProfilesPageBack()
    {
        if (AddingProfileRoles)
        {
            AddingProfileRoles = false;
        }
        else
        {
            switch (ProfilesPage)
            {
                case ProfilesPage.Edit:
                    if (!CommitProfileName())
                    {
                        return;   // a refused name keeps the editor and its reason
                    }

                    LeaveEditorOrNew();
                    break;
                case ProfilesPage.New:
                    LeaveEditorOrNew();
                    break;
                case ProfilesPage.Library when ProfilesSearch.Length > 0:
                    ProfilesSearch = string.Empty;
                    break;
                case ProfilesPage.Library:
                    ClearProfilesPages();
                    break;
                default:
                    break;
            }
        }

        Touch();
    }

    private void LeaveEditorOrNew()
    {
        if (ProfilesPageReturnsToCaller)
        {
            ClearProfilesPages();
        }
        else
        {
            ProfilesPage = new ProfilesPage.Library();
            ProfileNameRefusalText = null;
        }
    }

    private void ClearProfilesPages()
    {
        ProfilesPage = null;
        AddingProfileRoles = false;
        ProfileNameRefusalText = null;
    }
}
