import Foundation
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct AppModelProfileTests {
    private func loadedModel() async -> AppModel {
        var state = AppState()
        state.identities = [Sample.identity()]
        state.tenants = [Sample.tenant()]
        let model = await makeModel(state: state)
        model.roles[Sample.tenantKey] = [
            Sample.role(Sample.entraKey, name: "Global Reader"),
            Sample.role(Sample.azureKey, name: "Owner"),
            Sample.role(Sample.groupKey, name: "Platform Admins"),
        ]
        return model
    }

    @Test func favoriteIsAPinnedOneRoleProfileAndStopsAtThePinLimit() async {
        let model = await loadedModel()
        #expect(model.setFavorite(Sample.entraKey, name: "Reader", true))
        #expect(model.isFavorite(Sample.entraKey))
        #expect(model.pinnedProfiles.map(\.name) == ["Reader"])
        // Un-starring removes the profile the star made; favoriting again leaves one, not two.
        #expect(model.setFavorite(Sample.entraKey, name: "Reader", false))
        #expect(!model.isFavorite(Sample.entraKey))
        #expect(model.setFavorite(Sample.entraKey, name: "Reader", true))
        #expect(model.profiles.count == 1)

        for i in 1..<ProfilePins.limit {
            #expect(model.setPinned(id: model.saveProfile(name: "P\(i)", keys: [Sample.entraKey, Sample.azureKey])!.id, true))
        }
        #expect(!model.setFavorite(Sample.groupKey, name: "Group", true))
        #expect(model.notice?.contains("sidebar holds") == true)
        #expect(model.profiles.count == ProfilePins.limit)
        cleanup(model)
    }

    @Test func arrowKeysWalkTheVisibleRowsAndReturnTakesTheTopMatchOnlyWhenFiltering() async {
        let model = await loadedModel()
        model.panelTab = .roles
        #expect(model.navigableRoles == [Sample.entraKey])
        #expect(model.returnTarget == nil)
        model.moveHighlight(1)
        model.moveHighlight(1)
        #expect(model.highlightedRole == Sample.entraKey)
        #expect(model.returnTarget == Sample.entraKey)
        model.moveHighlight(-1)
        #expect(model.highlightedRole == nil)
        model.searchQuery = "Global"
        #expect(model.returnTarget == Sample.entraKey)
        model.active[Sample.entraKey] = Sample.assignment(Sample.entraKey)
        #expect(model.returnTarget == nil)
        cleanup(model)
    }

    @Test func pinningStopsAtTheLimit() async {
        let model = await loadedModel()
        let profiles = (0...ProfilePins.limit).compactMap { model.saveProfile(name: "P\($0)", keys: [Sample.entraKey]) }
        for p in profiles.prefix(ProfilePins.limit) { #expect(model.setPinned(id: p.id, true)) }
        #expect(!model.setPinned(id: profiles[ProfilePins.limit].id, true))
        #expect(model.pinnedProfiles.map(\.name) == ["P0", "P1", "P2", "P3"])
        #expect(model.setPinned(id: profiles[1].id, false))
        #expect(model.pinnedProfiles.map(\.name) == ["P0", "P2", "P3"])
        cleanup(model)
    }

    @Test func entriesAreAddedRemovedAndGivenDurationsInPlace() async {
        let model = await loadedModel()
        let p = model.saveProfile(name: "Ops", keys: [Sample.entraKey])!

        model.addProfileEntries(id: p.id, keys: [Sample.groupKey, Sample.entraKey])
        var entries = model.profile(id: p.id)?.entries ?? []
        // Same account and tenant: ordered by kind, and the existing key is not duplicated.
        #expect(entries.map(\.roleKey) == [Sample.entraKey, Sample.groupKey])

        model.setProfileEntryDuration(id: p.id, key: Sample.groupKey, duration: .seconds(7200))
        entries = model.profile(id: p.id)?.entries ?? []
        #expect(entries.first { $0.roleKey == Sample.groupKey }?.lastDuration == .seconds(7200))

        // Adding more goes after what is there: the existing order and the duration chosen stay.
        model.addProfileEntries(id: p.id, keys: [Sample.azureKey])
        entries = model.profile(id: p.id)?.entries ?? []
        #expect(entries.map(\.roleKey) == [Sample.entraKey, Sample.groupKey, Sample.azureKey])
        #expect(entries[1].lastDuration == .seconds(7200))

        model.removeProfileEntry(id: p.id, key: Sample.entraKey)
        #expect(model.profile(id: p.id)?.entries.map(\.roleKey) == [Sample.groupKey, Sample.azureKey])
        cleanup(model)
    }

    @Test func newProfileIsEmptyAndTheShortcutBindsToOneProfile() async {
        let model = await loadedModel()
        // A draft needs a name before anything is stored.
        #expect(model.profileNameRefusal("   ") != nil)
        #expect(model.profiles.isEmpty)
        #expect(model.profileNameRefusal("Fresh") == nil)
        let fresh = model.saveProfile(name: "Fresh", keys: [])!
        #expect(model.profile(id: fresh.id)?.entries.isEmpty == true)

        model.setHotKeyProfile(fresh.id)
        #expect(model.settings.hotKeyProfileId == fresh.id)
        model.setHotKeyProfile(nil)
        #expect(model.settings.hotKeyProfileId == nil)

        model.setHotKeyProfile(fresh.id)
        model.deleteProfile(id: fresh.id)
        #expect(model.settings.hotKeyProfileId == nil)
        #expect(model.profiles.isEmpty)
        cleanup(model)
    }

    /// The "All profiles" popover renders the delete confirmation inside the row it belongs to, so a
    /// query that filters that row away would hide the card while leaving the delete pending.
    @Test func savingKeepsEveryTargetTheChosenDurationsAndChangesNoAccess() async {
        let model = await loadedModel()
        let active = Sample.assignment(Sample.azureKey, ends: .now.addingTimeInterval(42 * 60))
        model.active[Sample.azureKey] = active
        model.selectMode = true
        let keys = [Sample.entraKey, Sample.azureKey, Sample.groupKey]

        // One duration is changed in the form, one asks for more than the policy allows.
        #expect(model.saveSelectedProfile(name: "Incident response", keys: keys,
                                          durations: [Sample.entraKey: .seconds(7200), Sample.groupKey: .seconds(24 * 3600)], pin: true) == nil)
        let saved = model.profiles[0]
        #expect(Set(saved.entries.map(\.roleKey)) == Set(keys))
        #expect(saved.pinned)
        #expect(saved.entries.first { $0.roleKey == Sample.entraKey }?.lastDuration == .seconds(7200))
        #expect(saved.entries.first { $0.roleKey == Sample.groupKey }?.lastDuration == RolePolicy.manualDefault.maximumDuration)
        // Untouched: nothing stored, so the run resolves memory, then the policy, never time remaining.
        #expect(saved.entries.first { $0.roleKey == Sample.azureKey }?.lastDuration == nil)
        #expect(model.active[Sample.azureKey] == active)
        #expect(model.state.profileRuns.isEmpty)
        #expect(model.inFlight.isEmpty)
        cleanup(model)
    }

    /// A checked role that can no longer be activated (gone, or view-only) keeps the profile unsaved.
    @Test func savingRefusesARoleThatCanNoLongerBeActivated() async {
        let model = await loadedModel()
        let gone = Sample.key(.group(groupId: "gone", accessId: .member))
        let refusal = model.saveSelectedProfile(name: "Stale", keys: [Sample.entraKey, gone])
        #expect(refusal?.contains("can no longer be activated") == true)
        #expect(model.profiles.isEmpty)
        cleanup(model)
    }

    /// A star and a pinned one-role profile under another name for the same role: Quick access lists it once.
    @Test func quickAccessListsARoleOnce() async {
        let model = await loadedModel()
        #expect(model.setFavorite(Sample.entraKey, name: "Reader", true))
        #expect(model.saveSelectedProfile(name: "Reader again", keys: [Sample.entraKey], pin: true) == nil)
        #expect(model.sidebarFavorites.map(\.name) == ["Reader"])
        #expect(model.profiles.map(\.name).contains("Reader again"))
        cleanup(model)
    }

    @Test func aPinThatDoesNotFitLeavesTheProfileSavedAndSaysSo() async {
        let model = await loadedModel()
        for i in 0..<ProfilePins.limit { #expect(model.setPinned(id: model.saveProfile(name: "P\(i)", keys: [Sample.entraKey, Sample.azureKey])!.id, true)) }
        #expect(model.saveSelectedProfile(name: "Extra", keys: [Sample.groupKey, Sample.entraKey], pin: true) == nil)
        let extra = model.profiles.first { $0.name == "Extra" }
        #expect(extra?.pinned == false)
        #expect(model.notice?.contains("saved but not pinned") == true)
        cleanup(model)
    }

    @Test func keyboardReorderMovesOneStepAndStopsAtTheEnds() async {
        let model = await loadedModel()
        let ids = ["A", "B", "C"].map { model.saveProfile(name: $0, keys: [Sample.entraKey])!.id }
        model.moveProfile(id: ids[0], up: true)
        #expect(model.state.profiles.map(\.name) == ["A", "B", "C"])
        model.moveProfile(id: ids[0], up: false)
        #expect(model.state.profiles.map(\.name) == ["B", "A", "C"])
        model.moveProfile(id: ids[2], up: true)
        #expect(model.state.profiles.map(\.name) == ["B", "C", "A"])
        model.moveProfile(id: ids[0], up: false)
        #expect(model.state.profiles.map(\.name) == ["B", "C", "A"])
        cleanup(model)
    }

    @Test func deletingSaysWhatGoesWithTheProfileAndThatAccessStays() async {
        let model = await loadedModel()
        let p = model.saveProfile(name: "Ops", keys: [Sample.entraKey, Sample.azureKey])!
        #expect(model.setPinned(id: p.id, true))
        model.setHotKeyProfile(p.id)
        let other = model.saveProfile(name: "Other", keys: [Sample.entraKey])!
        let message = model.profileDeleteMessage(model.profile(id: p.id)!)
        #expect(message.contains("Quick access") && message.contains("global shortcut") && message.hasSuffix("Current access is not changed."))
        model.active[Sample.entraKey] = Sample.assignment(Sample.entraKey)
        model.deleteProfile(id: p.id)
        // The shortcut is not handed to another profile, and nothing is deactivated.
        #expect(model.settings.hotKeyProfileId == nil)
        #expect(model.profile(id: other.id) != nil)
        #expect(model.active[Sample.entraKey] != nil)
        cleanup(model)
    }

    @Test func pendingDeleteIsCancelledWhenTheListStopsShowingItsProfile() async {
        let model = await loadedModel()
        let ops = model.saveProfile(name: "Ops", keys: [Sample.entraKey])!
        let audit = model.saveProfile(name: "Audit", keys: [Sample.azureKey])!

        func matching(_ query: String) -> [ActivationProfile] {
            model.profiles.filter { PanelFilter.matches(query: query, text: $0.name) }
        }

        // Still listed: the card is on screen, so the pending delete stands.
        model.profileToDelete = ops.id
        model.cancelProfileDeleteIfHidden(visible: matching(""))
        #expect(model.profileToDelete == ops.id)
        model.cancelProfileDeleteIfHidden(visible: matching("op"))
        #expect(model.profileToDelete == ops.id)

        // Filtered out: cancelled rather than left with nothing to confirm or cancel it.
        model.cancelProfileDeleteIfHidden(visible: matching("aud"))
        #expect(model.profileToDelete == nil)
        #expect(model.profiles.count == 2, "cancelling a pending delete must not delete anything")

        // A pending delete for another profile is untouched while its own row is showing.
        model.profileToDelete = audit.id
        model.cancelProfileDeleteIfHidden(visible: matching("aud"))
        #expect(model.profileToDelete == audit.id)

        // Nothing pending: nothing to do.
        model.profileToDelete = nil
        model.cancelProfileDeleteIfHidden(visible: [])
        #expect(model.profileToDelete == nil)
        cleanup(model)
    }
}
