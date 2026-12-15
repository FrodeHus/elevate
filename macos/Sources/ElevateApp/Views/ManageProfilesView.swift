import SwiftUI
import ElevateCore

/// The Profiles window: the user's profiles and the organization's on the left, the selected one
/// edited in place on the right. Edits apply as they are made; Done only closes. Nothing here
/// changes current access.
struct ManageProfilesView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var selected: UUID?
    @State private var search = ""
    /// A new profile exists only as this draft until Create succeeds; Cancel leaves nothing behind.
    @State private var drafting = false

    private func matching(_ profiles: [ActivationProfile]) -> [ActivationProfile] {
        profiles.filter { PanelFilter.matches(query: search, text: $0.name) }
    }
    private var mine: [ActivationProfile] { matching(model.state.profiles) }
    private var published: [ActivationProfile] { matching(model.managedProfiles) }
    private var selectedProfile: ActivationProfile? { selected.flatMap { model.profile(id: $0) } }

    var body: some View {
        HStack(spacing: 0) {
            sidebar.frame(width: 210)
            Divider()
            if drafting {
                NewProfileDraft(onCreated: { drafting = false; search = ""; selected = $0 },
                                onCancel: { drafting = false; selected = model.profiles.first?.id })
            } else if let p = selectedProfile {
                ProfileEditor(profile: p).id(p.id)
            } else {
                VStack(spacing: 8) {
                    Text(model.profiles.isEmpty ? "No profiles yet" : "Select a profile")
                        .font(.headline)
                    Text("Select roles in the panel and choose \"Save as profile…\", or choose New profile to start an empty one here.")
                        .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .padding(24).frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .frame(minWidth: 680, idealWidth: 720, minHeight: 440, idealHeight: 480)
        .navigationTitle("Profiles")
        .onAppear { select(model.profileToEdit ?? model.profiles.first?.id) }
        .onChange(of: model.profileToEdit) { _, id in if id != nil { select(id) } }
        .onChange(of: selected) { _, id in if id != nil { drafting = false } }
        .onChange(of: model.profiles.map(\.id)) { _, ids in
            if let s = selected, !ids.contains(s) { selected = ids.first }
        }
    }

    /// Reordering only makes sense over the whole list; while filtering the handles are off.
    private var moveAction: ((IndexSet, Int) -> Void)? {
        search.isEmpty ? { model.moveProfile(fromOffsets: $0, toOffset: $1) } : nil
    }

    private func select(_ id: UUID?) {
        selected = id
        if model.profileToEdit != nil { model.profileToEdit = nil }
    }

    private var sidebar: some View {
        VStack(spacing: 0) {
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Search profiles", text: $search).textFieldStyle(.plain)
            }
            .padding(.horizontal, 10).padding(.vertical, 8)
            Divider()
            if mine.isEmpty && published.isEmpty {
                Text(search.isEmpty ? "No profiles yet." : "No profile matches \"\(search)\".")
                    .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
                    .padding(12).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            } else {
                List(selection: $selected) {
                    if !mine.isEmpty {
                        // Its own ForEach, so a drag can never land among the published ones.
                        Section("My profiles") { ForEach(mine) { row($0) }.onMove(perform: moveAction) }
                    }
                    if !published.isEmpty {
                        Section("Organization") { ForEach(published) { row($0) } }
                    }
                }
                .listStyle(.sidebar)
            }
            Divider()
            HStack {
                Button { selected = nil; drafting = true } label: { Label("New profile", systemImage: "plus") }
                    .buttonStyle(.borderless)
                Spacer()
                if !search.isEmpty {
                    Text("\(mine.count + published.count) of \(model.profiles.count)").font(.caption2).foregroundStyle(.secondary)
                }
            }
            .padding(.horizontal, 10).padding(.vertical, 6)
        }
    }

    private func row(_ p: ActivationProfile) -> some View {
        HStack(spacing: 7) {
            Image(systemName: p.source == .managed ? "building.2" : "bolt")
                .font(.caption).foregroundStyle(p.source == .managed ? Color.secondary : PanelTheme.profile)
                .accessibilityLabel(p.source == .managed ? "Published by your organization" : "Profile")
            VStack(alignment: .leading, spacing: 1) {
                Text(p.name).lineLimit(1)
                Text(ProfileSummary.caption(entries: p.entries) + (p.pinned ? " · pinned" : ""))
                    .font(.caption2).foregroundStyle(.secondary)
            }
        }
        .tag(p.id)
    }
}

/// A profile that does not exist yet: a name, and nothing stored until Create succeeds.
private struct NewProfileDraft: View {
    @Environment(AppModel.self) private var model
    let onCreated: (UUID) -> Void
    let onCancel: () -> Void
    @State private var name = ""
    @State private var refusal: String?
    @FocusState private var nameFocused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("New profile").font(.title3.weight(.semibold))
            Text("Profile name").font(.subheadline.weight(.medium))
            TextField("Profile name", text: $name).textFieldStyle(.roundedBorder).labelsHidden()
                .focused($nameFocused).onSubmit(create).onChange(of: name) { refusal = nil }
            if let refusal {
                Label(refusal, systemImage: "exclamationmark.triangle.fill")
                    .font(.caption).foregroundStyle(PanelTheme.danger).fixedSize(horizontal: false, vertical: true)
            }
            Text("The profile starts empty; add roles once it exists. Creating a profile changes no access.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Spacer()
            HStack {
                Spacer()
                Button("Cancel", action: onCancel).keyboardShortcut(.cancelAction)
                Button("Create profile", action: create).buttonStyle(.borderedProminent)
                    .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
        .padding(14)
        .onAppear { nameFocused = true }
    }

    private func create() {
        refusal = model.profileNameRefusal(name)
        guard refusal == nil, let created = model.saveProfile(name: name, keys: []) else { nameFocused = true; return }
        onCreated(created.id)
    }
}

/// One profile's editor: name, pin, shortcut, and its roles with the durations the next run proposes.
private struct ProfileEditor: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @Environment(\.openWindow) private var openWindow
    let profile: ActivationProfile
    @State private var name: String
    @State private var nameRefusal: String?
    @State private var pinHint: String?
    @State private var showPicker = false
    /// The profile the shortcut runs today, while the user is asked whether to move it here.
    @State private var shortcutHolder: ActivationProfile?
    @FocusState private var nameFocused: Bool

    init(profile: ActivationProfile) {
        self.profile = profile
        _name = State(initialValue: profile.name)
    }

    /// A profile the organization published: read-only here, run like any other.
    private var isManaged: Bool { profile.source == .managed }

    /// What the organization's document names that could not be matched here, each said once.
    private var unresolved: [String] {
        guard isManaged else { return [] }
        var seen = Set<String>()
        return model.managedProfileWarnings.filter { $0.hasPrefix("\(profile.name): ") && seen.insert($0).inserted }
    }

    private var tenantKeys: [TenantKey] {
        var seen: [TenantKey] = []
        for e in profile.entries where !seen.contains(e.roleKey.tenantKey) { seen.append(e.roleKey.tenantKey) }
        return seen
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                if isManaged {
                    VStack(alignment: .leading, spacing: 1) {
                        Text(profile.name).font(.title3.weight(.semibold))
                        Label("Published by your organization", systemImage: "building.2").font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                } else {
                    TextField("Profile name", text: $name)
                        .textFieldStyle(.roundedBorder).font(.title3.weight(.semibold))
                        .focused($nameFocused)
                        .onSubmit { commitName() }
                        .onChange(of: name) { nameRefusal = nil }
                        .onChange(of: nameFocused) { _, focused in if !focused { commitName() } }
                }
                // Runs what is stored: a refused rename keeps the editor here instead of running the old name.
                Button("Run…") {
                    if commitName() { ProfileActions.run(profile.id, model: model, openWindow: openWindow, silentlyIfPossible: false, inPanel: false) }
                }
                    .buttonStyle(.borderedProminent).disabled(profile.entries.isEmpty)
                    .help(profile.entries.isEmpty ? "Add roles before running" : "Review and activate this profile's roles")
                more
            }
            if let nameRefusal {
                Label(nameRefusal, systemImage: "exclamationmark.triangle.fill")
                    .font(.caption).foregroundStyle(PanelTheme.danger).fixedSize(horizontal: false, vertical: true)
            }
            HStack(alignment: .firstTextBaseline, spacing: 18) {
                if !isManaged {
                    VStack(alignment: .leading, spacing: 2) {
                        Toggle("Pin to Quick access", isOn: pinnedBinding).toggleStyle(.switch).controlSize(.small)
                        if let pinHint { Text(pinHint).font(.caption2).foregroundStyle(PanelTheme.attention) }
                    }
                }
                VStack(alignment: .leading, spacing: 2) {
                    Toggle("Use global shortcut", isOn: hotKeyBinding).toggleStyle(.switch).controlSize(.small)
                    HStack(spacing: 4) {
                        if let key = model.settings.hotKey {
                            Text(key.display).font(.caption2).foregroundStyle(.secondary)
                        } else {
                            Text("No shortcut recorded.").font(.caption2).foregroundStyle(.secondary)
                        }
                        Button { model.openSettings(.shortcut); PanelOpener.open() } label: { Text("Settings…").font(.caption2) }.buttonStyle(.borderless)
                    }
                }
            }
            roles
            HStack {
                if isManaged {
                    Text("Managed by your organization. Read-only here.").font(.caption).foregroundStyle(.secondary)
                } else if name.trimmingCharacters(in: .whitespacesAndNewlines) != profile.name, nameRefusal == nil {
                    // A name still being typed is not stored yet; Return or leaving the field stores it.
                    Text("Press Return to save the name").font(.caption).foregroundStyle(.secondary)
                } else if nameRefusal == nil {
                    Label("Changes saved", systemImage: "checkmark").font(.caption).foregroundStyle(.secondary)
                } else {
                    Label("Name not saved", systemImage: "exclamationmark.triangle").font(.caption).foregroundStyle(PanelTheme.danger)
                }
                Spacer()
                // Neutral: Run is this pane's one emphasized action.
                Button("Done") { if commitName() { dismiss() } }.keyboardShortcut(.cancelAction)
            }
        }
        .padding(14)
        .profileDeleteConfirmation(profile)
        .confirmationDialog("Move the global shortcut?", isPresented: Binding(get: { shortcutHolder != nil }, set: { if !$0 { shortcutHolder = nil } }),
                            titleVisibility: .visible, presenting: shortcutHolder) { _ in
            Button("Use for \"\(profile.name)\"") { model.setHotKeyProfile(profile.id) }
            Button("Cancel", role: .cancel) {}
        } message: { holder in
            Text("\(model.settings.hotKey?.display ?? "The shortcut") currently runs \"\(holder.name)\". It can run one profile at a time.")
        }
    }

    /// Everything that is not the next step: reordering by keyboard, ending a run's roles, deleting.
    private var more: some View {
        Menu {
            if !isManaged {
                Button("Move up") { model.moveProfile(id: profile.id, up: true) }
                    .disabled(model.state.profiles.first?.id == profile.id)
                Button("Move down") { model.moveProfile(id: profile.id, up: false) }
                    .disabled(model.state.profiles.last?.id == profile.id)
                Divider()
            }
            Button("Deactivate roles from run…") { ProfileActions.open(.deactivateProfile(profile.id), openWindow: openWindow) }
                .disabled(model.profileRuns(for: profile.id).isEmpty)
            if !isManaged {
                Divider()
                Button("Delete profile…", role: .destructive) { model.profileToDelete = profile.id }
            }
        } label: { Image(systemName: "ellipsis") }
            .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
            .accessibilityLabel("More actions for \(profile.name)")
    }

    private var roles: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                Text("Roles").font(.headline)
                Spacer()
                if !isManaged {
                    Button { showPicker = true } label: { Label("Add roles", systemImage: "plus") }
                        .popover(isPresented: $showPicker, arrowEdge: .bottom) {
                            AddRolesPicker(profile: profile) { keys in
                                model.addProfileEntries(id: profile.id, keys: keys)
                                showPicker = false
                            }
                        }
                }
                if !profile.entries.isEmpty { Text("Next run").font(.caption).foregroundStyle(.secondary).frame(width: 110) }
            }
            .padding(8)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 8) {
                    if profile.entries.isEmpty {
                        Text(isManaged
                             ? "No roles resolved yet. They appear once the tenants they name have loaded and you are eligible there."
                             : "No roles yet. Add roles picks from every account and tenant. An empty profile cannot run.")
                            .font(.caption).foregroundStyle(.secondary).padding(10)
                    }
                    // Why a published entry is missing: never replaced by a similarly named role.
                    ForEach(unresolved, id: \.self) { warning in
                        Label(warning, systemImage: "exclamationmark.triangle")
                            .font(.caption).foregroundStyle(PanelTheme.attention).fixedSize(horizontal: false, vertical: true)
                    }
                    ForEach(tenantKeys, id: \.self) { tk in
                        TenantGroup(tenantKey: tk) {
                            ForEach(profile.entries.filter { $0.roleKey.tenantKey == tk }, id: \.roleKey) { entry in
                                row(entry)
                            }
                        }
                    }
                }
                .padding(8)
            }
            Divider()
            Text(isManaged
                 ? "Durations come from your organization; you can still change them on the run."
                 : "Durations are what the next run proposes; you can still change them then. Removing a role changes the profile only, never current access.")
                .font(.caption2).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                .padding(8)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(.background, in: RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(.quaternary))
    }

    private func row(_ entry: ActivationProfile.Entry) -> some View {
        let key = entry.roleKey
        let role = model.role(for: key)
        let policy = role?.policy ?? .manualDefault
        let scope = role.map { RoleCaption.text(role: $0, parent: model.subscriptionName(for: key)) } ?? "\(kindLabel(key.scope.kind)) · not loaded"
        return HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 1) {
                RoleNameLabel(model.summaryName(for: key), isPrivileged: model.isPrivileged(key))
                // The typed scope, with the parent subscription for anything nested under one.
                Text(([scope] + [PolicyNotes.caption(for: policy)].compactMap { $0 }).joined(separator: " · "))
                    .font(.caption).foregroundStyle(.secondary).lineLimit(2)
            }
            Spacer()
            DurationPicker(duration: durationBinding(entry, policy: policy), maximum: policy.maximumDuration)
                .labelsHidden().frame(width: 110).disabled(isManaged)
                .accessibilityLabel("Next run duration for \(model.summaryName(for: key)), \(scope)")
            if !isManaged {
                Button { model.removeProfileEntry(id: profile.id, key: key) } label: { Image(systemName: "minus.circle") }
                    .buttonStyle(.borderless).help("Remove from profile. Current access is not changed.")
                    .accessibilityLabel("Remove \(model.summaryName(for: key)), \(scope), from profile")
            }
        }
    }

    private func kindLabel(_ kind: RoleScopeKind) -> String {
        switch kind { case .entraDirectory: "Entra"; case .azureResource: "Azure"; case .group: "Group"; case .appRole: "App" }
    }

    /// What the next run would propose today: the entry's own duration, else memory, else the policy.
    private func durationBinding(_ entry: ActivationProfile.Entry, policy: RolePolicy) -> Binding<Duration> {
        Binding(
            get: { min(entry.lastDuration ?? model.remembered(for: entry.roleKey)?.lastDuration ?? policy.defaultDuration, policy.maximumDuration) },
            set: { model.setProfileEntryDuration(id: profile.id, key: entry.roleKey, duration: $0) })
    }

    private var pinnedBinding: Binding<Bool> {
        Binding(get: { profile.pinned }, set: { on in
            pinHint = model.setPinned(id: profile.id, on) ? nil : "Unpin another first: Quick access holds \(ProfilePins.limit) pinned profiles"
        })
    }

    private var hotKeyBinding: Binding<Bool> {
        Binding(get: { model.settings.hotKeyProfileId == profile.id },
                set: { on in
                    // Taking the shortcut from another profile is asked first, naming that profile.
                    if on, let holder = model.settings.hotKeyProfileId.flatMap({ model.profile(id: $0) }), holder.id != profile.id {
                        shortcutHolder = holder
                    } else {
                        model.setHotKeyProfile(on ? profile.id : nil)
                    }
                })
    }

    /// Stores the name; false when it was refused, with the draft and the reason left in place.
    @discardableResult
    private func commitName() -> Bool {
        guard !isManaged else { return true }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty { name = profile.name; nameRefusal = nil } else if trimmed != profile.name {
            nameRefusal = model.renameProfile(id: profile.id, name: trimmed)
        }
        return nameRefusal == nil
    }
}
