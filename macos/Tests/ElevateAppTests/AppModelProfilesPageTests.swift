import Foundation
import Testing
import ElevateCore
@testable import Elevate

/// The profile library and editor as pages in the panel: where Back goes, and what a refused name keeps.
@MainActor
struct AppModelProfilesPageTests {
    private func model() async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity()]; state.tenants = [Sample.tenant()]
        return await makeModel(state: state)
    }

    @Test func backStepsFromAddRolesToTheEditorToTheLibraryAndOut() async {
        let model = await model()
        defer { cleanup(model) }
        let before = model.panelContent
        model.openProfiles()
        #expect(model.panelContent == .profiles(.library))
        model.startNewProfile()
        model.profileNameDraft = "Morning"
        #expect(model.createProfileFromDraft())
        let id = try! #require(model.profiles.first { $0.name == "Morning" }?.id)
        #expect(model.panelContent == .profiles(.edit(id)))
        model.addingProfileRoles = true
        #expect(model.handleEscape() && !model.addingProfileRoles && model.panelContent == .profiles(.edit(id)))
        #expect(model.handleEscape() && model.panelContent == .profiles(.library))
        model.profilesSearch = "x"
        #expect(model.handleEscape() && model.profilesSearch.isEmpty && model.panelContent == .profiles(.library))
        #expect(model.handleEscape() && model.panelContent == before)
    }

    @Test func editOpenedFromAMenuKeepsItsDraftAndReturnsThere() async {
        let model = await model()
        defer { cleanup(model) }
        let a = try! #require(model.saveProfile(name: "A", keys: []))
        let before = model.panelContent
        model.openProfiles(editing: a.id)
        model.profileNameDraft = "Renamed"
        // The panel closes when it loses focus; the page and its draft come back with it.
        model.panelClosed(); model.panelOpened()
        #expect(model.panelContent == .profiles(.edit(a.id)) && model.profileNameDraft == "Renamed")
        #expect(model.handleEscape() && model.panelContent == before)
        #expect(model.profile(id: a.id)?.name == "Renamed")
        // Choosing a place in the sidebar leaves the pages.
        model.openProfiles()
        model.select(.allTenants)
        #expect(model.profilesPage == nil)
    }

    @Test func leavingByTheSidebarStoresATypedName() async {
        let model = await model()
        defer { cleanup(model) }
        let a = try! #require(model.saveProfile(name: "A", keys: []))
        model.openProfiles(editing: a.id)
        model.profileNameDraft = "Typed"
        model.select(.allTenants)
        #expect(model.profile(id: a.id)?.name == "Typed")
    }
}
