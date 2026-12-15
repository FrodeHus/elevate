import Foundation
import ElevateCore

/// The profile library and editor, as pages in the panel.
enum ProfilesPage: Hashable {
    /// Every profile, the user's and the organization's.
    case library
    /// A profile that does not exist yet: a name, and nothing stored until Create succeeds.
    case new
    /// One profile's name, pin, shortcut and roles.
    case edit(UUID)
}

@MainActor
extension AppModel {
    /// Opens the library, or a profile's editor straight away. The view underneath stays as it
    /// was: closing the pages returns to it.
    func openProfiles(editing id: UUID? = nil) {
        allProfilesOpen = false
        closeSettings()
        profilesSearch = ""
        addingProfileRoles = false
        if let id {
            beginEditing(id)
            profilesPageReturnsToCaller = true
        } else {
            profilesPage = .library
            profilesPageReturnsToCaller = false
        }
    }

    /// From the library: the editor, whose Back returns to the library.
    func editProfileFromLibrary(_ id: UUID) {
        beginEditing(id)
        profilesPageReturnsToCaller = false
    }

    func startNewProfile() {
        profileNameDraft = ""
        profileNameRefusal = nil
        profilesPage = .new
        profilesPageReturnsToCaller = false
    }

    private func beginEditing(_ id: UUID) {
        profileNameDraft = profile(id: id)?.name ?? ""
        profileNameRefusal = nil
        addingProfileRoles = false
        profilesPage = .edit(id)
    }

    /// Stores the editor's name; false when it was refused, with the draft and the reason left in place.
    @discardableResult
    func commitProfileName() -> Bool {
        guard case .edit(let id) = profilesPage, let profile = profile(id: id), profile.source != .managed else { return true }
        let trimmed = profileNameDraft.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty {
            profileNameDraft = profile.name
            profileNameRefusal = nil
        } else if trimmed != profile.name {
            profileNameRefusal = renameProfile(id: id, name: trimmed)
        }
        return profileNameRefusal == nil
    }

    /// Creates the profile named on the New profile page and opens its editor.
    @discardableResult
    func createProfileFromDraft() -> Bool {
        profileNameRefusal = profileNameRefusal(profileNameDraft)
        guard profileNameRefusal == nil, let created = saveProfile(name: profileNameDraft, keys: []) else { return false }
        profilesSearch = ""
        beginEditing(created.id)
        return true
    }

    /// One Back step through the pages: Add roles, then the editor or New profile (to the library,
    /// or out when it was opened straight away), then the library's search, then the library.
    func profilesPageBack() {
        if addingProfileRoles { addingProfileRoles = false; return }
        switch profilesPage {
        case .edit:
            guard commitProfileName() else { return }   // a refused name keeps the editor and its reason
            if profilesPageReturnsToCaller { closeProfilesPages() } else { profilesPage = .library }
        case .new:
            if profilesPageReturnsToCaller { closeProfilesPages() } else { profilesPage = .library }
        case .library:
            if profilesSearch.isEmpty { closeProfilesPages() } else { profilesSearch = "" }
        case nil:
            break
        }
    }

    func closeProfilesPages() {
        profilesPage = nil
        addingProfileRoles = false
        profileNameRefusal = nil
    }

    /// The page on screen: an editor whose profile was deleted falls back to the library.
    var shownProfilesPage: ProfilesPage? {
        if case .edit(let id) = profilesPage, profile(id: id) == nil { return .library }
        return profilesPage
    }
}
