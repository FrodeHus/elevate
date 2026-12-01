import SwiftUI
import AppKit
import ElevateCore

enum PanelMetrics {
    static let sidebarWidth: CGFloat = 136
    static let maxHeight: CGFloat = 720
    static let headerInset: CGFloat = 12      // account row, tenant header
    static let roleInset: CGFloat = 28        // role rows: status-dot column
    static let trailingInset: CGFloat = 12
    static let countdownWidth: CGFloat = 44
}

struct PanelView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    @State private var topHeight: CGFloat = 0
    @State private var bottomHeight: CGFloat = 0
    @FocusState private var searchFocused: Bool
    /// The width while the grip is being dragged; the setting is written once, when the drag ends.
    @State private var dragWidth: Double?
    /// Where the drag began: the pointer, and the window edge that must not move, both in screen coordinates.
    @State private var dragStart: (mouseX: CGFloat, fixedEdge: CGFloat)?

    private var panelWidth: CGFloat { CGFloat(dragWidth ?? model.settings.panelWidth) }

    var body: some View {
        HStack(spacing: 0) {
            PanelSidebar().frame(width: PanelMetrics.sidebarWidth)
            mainColumn.frame(width: panelWidth - PanelMetrics.sidebarWidth)
        }
        .frame(width: panelWidth)
        .overlay(alignment: .leading) { resizeGrip(leading: true) }
        .overlay(alignment: .trailing) { resizeGrip(leading: false) }
        // A key equivalent, not `.onExitCommand`: that one only fires while a view inside has keyboard focus,
        // so Escape did nothing after a click on a tab or a button.
        .background {
            // Nothing left to dismiss: close the panel (a MenuBarExtra window is an ordinary key window).
            Button("") { if !model.handleEscape() { NSApp.keyWindow?.close() } }
                .keyboardShortcut(.cancelAction)
                // An open confirmation card's own Cancel must be the only live Escape.
                .disabled(model.confirmationIsOpen)
                .opacity(0)
                .accessibilityHidden(true)
        }
        .onAppear { searchFocused = true }
    }

    /// Either side edge drags the panel wider or narrower, as a window's edges do: no visible
    /// handle, the pointer says so. The edge that is not being dragged stays where it is.
    private func resizeGrip(leading: Bool) -> some View {
        // The trailing grip is thinner: the role list's scroller lies along that edge and must stay draggable.
        Color.clear.frame(width: leading ? 6 : 3).contentShape(Rectangle())
            // The system's own resize pointer: a pushed NSCursor stayed on screen when the panel
            // closed under the pointer, since no hover-ended ever came to pop it.
            .pointerStyle(.frameResize(position: leading ? .leading : .trailing))
            // Screen coordinates from AppKit: the window moves under the pointer during the drag,
            // so the gesture's own translation would feed back into itself.
            .gesture(DragGesture(minimumDistance: 1).onChanged { _ in
                let mouseX = NSEvent.mouseLocation.x
                let frame = NSApp.keyWindow?.frame ?? .zero
                let start = dragStart ?? (mouseX, leading ? frame.maxX : frame.minX)
                dragStart = start
                let wanted = model.settings.panelWidth + Double(leading ? start.mouseX - mouseX : mouseX - start.mouseX)
                // Never past the screen: the fixed edge leaves only so much room on the dragged side.
                let screen = NSApp.keyWindow?.screen?.visibleFrame
                let room = screen.map { Double(leading ? start.fixedEdge - $0.minX : $0.maxX - start.fixedEdge) } ?? wanted
                // Whole points only: a sub-point change would lay the whole panel out again for nothing.
                let width = AppSettings.clampedPanelWidth(min(wanted, room)).rounded()
                guard width != dragWidth else { return }
                // The window takes its final frame first, in one step and unanimated. Left to itself
                // SwiftUI resizes it after the next layout and from its own corner, and the panel
                // visibly jumps between the two frames on every pointer move.
                if let window = NSApp.keyWindow {
                    let x = leading ? start.fixedEdge - width : start.fixedEdge
                    window.setFrame(NSRect(x: x, y: window.frame.minY, width: width, height: window.frame.height), display: true, animate: false)
                }
                withTransaction(Transaction(animation: nil)) { dragWidth = width }
                pin(start.fixedEdge, isRightEdge: leading)
            }.onEnded { _ in
                if let dragWidth { model.settings.panelWidth = dragWidth }
                let fixedEdge = dragStart?.fixedEdge
                dragWidth = nil
                dragStart = nil
                if let fixedEdge { pin(fixedEdge, isRightEdge: leading) }
            })
            .accessibilityElement()
            .accessibilityLabel("Panel width")
            .accessibilityValue("\(Int(panelWidth)) points")
            .accessibilityAdjustableAction { direction in
                model.settings.panelWidth += direction == .increment ? 40 : -40
            }
            // One adjustable element is enough for an assistive tool; the other edge is the same control.
            .accessibilityHidden(!leading)
    }

    /// SwiftUI resizes the panel's window on its own terms; once it has, the window is moved so
    /// the edge that is not being dragged is back where it was.
    private func pin(_ edge: CGFloat, isRightEdge: Bool) {
        DispatchQueue.main.async {
            guard let window = NSApp.keyWindow else { return }
            let x = isRightEdge ? edge - window.frame.width : edge
            if window.frame.origin.x != x { window.setFrameOrigin(NSPoint(x: x, y: window.frame.origin.y)) }
        }
    }

    private var mainColumn: some View {
        @Bindable var model = model
        return VStack(spacing: 0) {
            VStack(spacing: 0) {
                PanelHeader()
                Divider()
                // The confirmation cards for the sidebar's menus render here: the sidebar is too narrow for them.
                Color.clear.frame(height: 0)
                    .rowLevelProfileDeleteConfirmation(pinned: model.pinnedProfiles + shownUnpinnedProfile, suppressedByPopover: model.allProfilesOpen)
                    .signOutConfirmation()
                // Always there while there is a list to filter, and focused when the panel opens.
                if !model.identities.isEmpty && model.panelContent.isRoleView {
                    HStack(spacing: 6) {
                        // The field is always shown, so no search button (as on Windows); ⌘F still jumps back to it.
                        Button("") { searchFocused = true }
                            .keyboardShortcut("f")
                            .frame(width: 0, height: 0)
                            .opacity(0)
                            .accessibilityHidden(true)
                        Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                        TextField(filterPlaceholder, text: Binding(get: { model.searchQuery }, set: { model.searchQuery = $0 }))
                            .textFieldStyle(.plain)
                            .focused($searchFocused)
                            // The keyboard stays in the field; the arrows move a highlight through the rows.
                            .onKeyPress(.downArrow) { model.moveHighlight(1); return .handled }
                            .onKeyPress(.upArrow) { model.moveHighlight(-1); return .handled }
                            .onSubmit {
                                guard let key = model.returnTarget else { return }
                                // The card opens under the highlighted row; the window is for bulk only.
                                if NSEvent.modifierFlags.contains(.option) {
                                    Task { if await !model.quickActivate(key) { model.expandActivation(key, in: .roleList) } }
                                } else { model.expandActivation(key, in: .roleList) }
                            }
                        if !model.searchQuery.isEmpty {
                            Button { model.searchQuery = "" } label: { Image(systemName: "xmark.circle.fill") }
                                .buttonStyle(.plain).foregroundStyle(.secondary).accessibilityLabel("Clear filter")
                        }
                    }
                    .padding(.horizontal, 12).padding(.vertical, 6)
                    Divider()
                }
                if let notice = model.notice {
                    HStack(alignment: .top, spacing: 8) {
                        Image(systemName: "exclamationmark.circle").foregroundStyle(.orange)
                        Text(notice).font(.caption).textSelection(.enabled)
                        Spacer()
                        Button { model.notice = nil } label: { Image(systemName: "xmark") }
                            .buttonStyle(.borderless).help("Dismiss").accessibilityLabel("Dismiss")
                    }
                    .padding(.horizontal, 12).padding(.vertical, 6)
                    .background(.orange.opacity(0.12))
                    Divider()
                }
                if let update = model.updateAvailable {
                    HStack(alignment: .top, spacing: 8) {
                        Image(systemName: "arrow.down.circle").foregroundStyle(.blue)
                        Text("Elevate \(update.version) is available").font(.caption)
                        Spacer()
                        Button("Open") { NSWorkspace.shared.open(update.url) }
                            .buttonStyle(.borderless)
                        Button("Dismiss") { model.dismissUpdate() }
                            .buttonStyle(.borderless)
                    }
                    .padding(.horizontal, 12).padding(.vertical, 6)
                    .background(.blue.opacity(0.12))
                    Divider()
                }
                // After an Azure or group activation: cached az / kubelogin tokens predate it. Dismiss hides it for that account.
                if let hint = model.tokenHint {
                    // The text wraps to as many lines as it needs: without fixedSize the HStack sizes the
                    // row for one line and the rest of the caption spills over the list below it.
                    HStack(alignment: .top, spacing: 8) {
                        Image(systemName: "key.horizontal").foregroundStyle(.blue)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(TokenCacheHint.message(account: hint.account))
                                .font(.caption).textSelection(.enabled)
                                .fixedSize(horizontal: false, vertical: true)
                            Text(TokenCacheHint.advice)
                                .font(.caption2).foregroundStyle(.secondary).textSelection(.enabled)
                                .fixedSize(horizontal: false, vertical: true)
                            HStack(spacing: 8) {
                                Button("Copy command") {
                                    NSPasteboard.general.clearContents()
                                    NSPasteboard.general.setString(TokenCacheHint.azureCliCommand, forType: .string)
                                }
                                .buttonStyle(.borderless).help("Copies '\(TokenCacheHint.azureCliCommand)'")
                                Button("Dismiss") { model.dismissTokenHint() }
                                    .buttonStyle(.borderless).help("Hide this for \(hint.account)")
                            }
                            .font(.caption)
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .padding(.horizontal, 12).padding(.vertical, 6)
                    .background(.blue.opacity(0.12))
                    Divider()
                }
            }
            .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { topHeight = $0 }
            if !model.isConfigured && model.identities.isEmpty {
                SetupView()
            } else if let fatal = model.startupError {
                ContentUnavailableView("Elevate cannot start", systemImage: "exclamationmark.triangle", description: Text(fatal))
                    .frame(height: 200)
            } else if model.identities.isEmpty {
                ContentUnavailableView {
                    Label("No accounts", systemImage: "person.crop.circle.badge.plus")
                } description: {
                    Text(model.usesSharedApp
                         ? "Configured with the shared Elevate app. Ask an administrator to grant consent once per tenant, then add an account."
                         : "Add an account to see your PIM roles.")
                } actions: {
                    if model.usesSharedApp {
                        Button {
                            openWindow(value: PanelRoute.addAccount)
                            NSApp.activate(ignoringOtherApps: true)
                        } label: { Text("Add account…") }
                            .buttonStyle(.borderedProminent)
                        if let consent = model.sharedAppAdminConsentURL() {
                            Button("Grant admin consent…") { NSWorkspace.shared.open(consent) }
                        }
                    }
                }
                .frame(height: model.usesSharedApp ? 220 : 160)
            } else if let key = packagesTenant {
                packages(key)
            } else {
                switch model.panelContent {
                case .tenant(let key): RoleListView(tenant: key, availableHeight: listHeight)
                case .home: HomeView(availableHeight: listHeight)
                case .profile(let id): ProfilePanelView(profileId: id).frame(maxHeight: listHeight)
                case .roleList: RoleListView(tenant: nil, availableHeight: listHeight)
                case .accessPackages, .requestPackage: EmptyView()   // drawn by `packages` above
                }
            }
            Spacer(minLength: 0)
            VStack(spacing: 0) {
                if model.selectMode && model.panelContent.isRoleView {
                    Divider()
                    VStack(alignment: .leading, spacing: 6) {
                        HStack(spacing: 8) {
                            Button("Save as profile…") { open(.saveProfile(Array(model.selection).sorted { "\($0)" < "\($1)" })) }
                                .disabled(model.selection.isEmpty)
                            // Already active (or scheduled, or pending) roles stay selectable for a profile; activation skips them.
                            let toActivate = model.selectionToActivate
                            Button {
                                open(.activate(toActivate))
                            } label: {
                                Text("Activate \(toActivate.count) \(model.selectionNoun)\(toActivate.count == 1 ? "" : "s")").frame(maxWidth: .infinity)
                            }
                            .buttonStyle(.borderedProminent)
                            .disabled(toActivate.isEmpty)
                            .help(toActivate.count < model.selectionCount ? "Roles that are already active are skipped" : "")
                        }
                        if let hint = selectionHint {
                            Text(hint).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                        }
                    }
                    .padding(10)
                }
                Divider()
                footer
            }
            .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { bottomHeight = $0 }
        }
    }

    /// One line under the bulk bar naming what is picked per tab, so a selection spanning tabs is
    /// visible from whichever tab is showing. Nil when nothing is selected.
    private var selectionHint: String? {
        let b = model.selectionBreakdown
        var parts: [String] = []
        if b.entra > 0 { parts.append("\(b.entra) Entra") }
        if b.azure > 0 { parts.append("\(b.azure) Azure") }
        if b.groups > 0 { parts.append("\(b.groups) group\(b.groups == 1 ? "" : "s")") }
        if b.apps > 0 { parts.append("\(b.apps) app role\(b.apps == 1 ? "" : "s")") }
        guard !parts.isEmpty else { return nil }
        return "\(model.selectionCount) selected · \(parts.joined(separator: ", ")) — switch tabs to add more"
    }

    private func open(_ route: PanelRoute) {
        openWindow(value: route)
        NSApp.activate(ignoringOtherApps: true)
    }

    /// The shown profile when it is not pinned: its header menu's Delete… has no sidebar button to host the card.
    private var shownUnpinnedProfile: [ActivationProfile] {
        guard case .profile(let id) = model.panelContent, let p = model.profile(id: id), !p.pinned else { return [] }
        return [p]
    }

    private var packagesTenant: TenantKey? {
        switch model.panelContent {
        case .accessPackages(let key), .requestPackage(let key, _): key
        default: nil
        }
    }

    /// The package list stays alive (collapsed) under the request form, so its search text and the
    /// packages it loaded are still there when the form closes.
    @ViewBuilder private func packages(_ key: TenantKey) -> some View {
        let requesting = model.requestingPackage
        AccessPackagesView(tenantKey: key, availableHeight: listHeight)
            .frame(height: requesting == nil ? nil : 0).clipped()
            .opacity(requesting == nil ? 1 : 0)
            .disabled(requesting != nil)
            .accessibilityHidden(requesting != nil)
        if let requesting {
            RequestPackageView(tenantKey: key, package: requesting, availableHeight: listHeight).id(requesting.id)
        }
    }

    private var listHeight: CGFloat { max(PanelMetrics.maxHeight - topHeight - bottomHeight, 44) }

    private var filterPlaceholder: LocalizedStringKey {
        if case .tenant(let key) = model.panelContent, let name = model.tenant(key)?.displayName { return "Filter roles in \(name)" }
        return "Filter roles"
    }

    private var footer: some View {
        HStack {
            SettingsLink { Text("Settings…") }.buttonStyle(.borderless).keyboardShortcut(",")
            Spacer()
            Button("Quit") { NSApp.terminate(nil) }.keyboardShortcut("q")
        }
        .buttonStyle(.borderless)
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }
}

/// A tenant's pinned header plus its role rows, as one `Section` so the header sticks while its rows scroll.
struct TenantBlock: View {
    @Environment(AppModel.self) private var model
    let identity: Identity
    let tenant: TenantContext

    var body: some View {
        Section {
            if !model.collapsedTenants.contains(tenant.id) { TenantRoles(tenant: tenant) }
        } header: {
            TenantHeader(tenant: tenant, identity: identity)
        }
    }
}
