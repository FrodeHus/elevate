import SwiftUI
import AppKit
import ElevateCore

enum PanelMetrics {
    static let headerInset = CGFloat(DesignTokens.Metrics.inset)      // account row, tenant header
    static let roleInset = CGFloat(DesignTokens.Metrics.roleInset)    // role rows: status-dot column
    static let trailingInset = CGFloat(DesignTokens.Metrics.inset)
    static let countdownWidth: CGFloat = 44
}

struct PanelView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    @FocusState private var searchFocused: Bool
    @State private var host = PanelWindowReference()
    @State private var visibleSize = NSScreen.main?.visibleFrame.size ?? CGSize(width: 900, height: 900)
    @State private var dragStart: (frame: CGRect, size: CGSize)?
    @State private var dragSize: CGSize?

    private var panelWidth: CGFloat { min(dragSize?.width ?? CGFloat(model.settings.panelWidth), visibleSize.width) }
    private var panelHeight: CGFloat {
        let requested = dragSize?.height ?? CGFloat(model.settings.panelHeight)
        return AppSettings.fittedPanelHeight(requested, visibleHeight: visibleSize.height)
    }

    private var sidebarWidth: CGFloat { min(202, max(144, panelWidth - 372), (panelWidth * 0.30).rounded()) }

    var body: some View {
        HStack(spacing: 0) {
            PanelSidebar().frame(width: sidebarWidth)
            mainColumn.frame(width: panelWidth - sidebarWidth)
        }
        .frame(width: panelWidth, height: panelHeight)
        .background(PanelTheme.surface)
        .background(PanelWindowReader(host: host))
        .overlay(alignment: .leading) { resizeGrip(.leading) }
        .overlay(alignment: .trailing) { resizeGrip(.trailing) }
        .overlay(alignment: .bottom) { resizeGrip(.bottom) }
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didChangeScreenNotification)) { note in
            if let window = note.object as? NSWindow, window === host.window { updateScreen() }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didChangeScreenParametersNotification)) { _ in
            updateScreen()
        }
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
        .onAppear {
            searchFocused = true
            updateScreen()
        }
        .onDisappear { dragStart = nil; dragSize = nil }
    }

    private func updateScreen() {
        if let screen = host.window?.screen ?? NSScreen.main {
            visibleSize = screen.visibleFrame.size
        }
    }

    private enum Grip { case leading, trailing, bottom }

    private func resizeGrip(_ edge: Grip) -> some View {
        let vertical = edge == .bottom
        let leading = edge == .leading
        // Leave the scrollbar draggable on the trailing edge.
        return Color.clear
            .frame(width: vertical ? nil : (leading ? 6 : 3), height: vertical ? 6 : nil)
            .contentShape(Rectangle())
            .pointerStyle(.frameResize(position: vertical ? .bottom : (leading ? .leading : .trailing)))
            .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .global).onChanged { value in
                guard let window = host.window, let screen = window.screen?.visibleFrame else { return }
                let start = dragStart ?? (frame: window.frame, size: CGSize(width: panelWidth, height: panelHeight))
                if dragStart == nil { dragStart = start }
                var frame = start.frame
                var size = start.size
                if vertical {
                    let requested = start.size.height + value.translation.height + start.frame.maxY - window.frame.maxY
                    let height = AppSettings.fittedPanelHeight(requested.rounded(), visibleHeight: screen.height)
                    size.height = min(height, start.size.height + start.frame.minY - screen.minY)
                    frame.size.height += size.height - start.size.height
                    frame.origin.y = start.frame.maxY - frame.height
                } else {
                    // SwiftUI measures translation relative to the moving window.
                    let delta = value.translation.width + window.frame.minX - start.frame.minX
                    let room = leading ? start.frame.maxX - screen.minX : screen.maxX - start.frame.minX
                    let width = AppSettings.clampedPanelWidth((start.size.width + (leading ? -delta : delta)).rounded())
                    size.width = min(room, width)
                    frame.size.width += size.width - start.size.width
                    if leading { frame.origin.x = start.frame.maxX - frame.width }
                }
                guard frame.size != window.frame.size else { return }
                window.setFrame(frame, display: true, animate: false)
                withTransaction(Transaction(animation: nil)) { dragSize = size }
                pin(frame.origin, in: window)
            }.onEnded { _ in
                if let dragSize {
                    if vertical { model.settings.panelHeight = dragSize.height }
                    else { model.settings.panelWidth = dragSize.width }
                }
                dragStart = nil
                dragSize = nil
            })
            .accessibilityElement()
            .accessibilityLabel(vertical ? "Panel height" : "Panel width")
            .accessibilityValue("\(Int(vertical ? panelHeight : panelWidth)) points")
            .accessibilityAdjustableAction { direction in
                let step: CGFloat = direction == .increment ? 40 : -40
                if vertical {
                    model.settings.panelHeight = AppSettings.fittedPanelHeight(panelHeight + step, visibleHeight: visibleSize.height)
                } else {
                    model.settings.panelWidth = panelWidth + step
                }
            }
            .accessibilityHidden(edge == .trailing)
    }

    /// SwiftUI can reposition a menu window after layout. Preserve its anchor during a drag.
    private func pin(_ origin: CGPoint, in window: NSWindow) {
        DispatchQueue.main.async { [weak window] in
            guard let window, window.isVisible, window.frame.origin != origin else { return }
            window.setFrameOrigin(origin)
        }
    }

    private var mainColumn: some View {
        @Bindable var model = model
        return VStack(spacing: 0) {
            VStack(spacing: 0) {
                PanelHeader()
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
                    .padding(.horizontal, 9).padding(.vertical, 6)
                    .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
                    .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(PanelTheme.border))
                    .padding(.horizontal, 12).padding(.bottom, 8)
                    if model.panelContent != .home { PanelFilterBar() }
                }
                if let notice = model.panelNotice {
                    HStack(alignment: .top, spacing: 8) {
                        Image(systemName: "exclamationmark.circle").foregroundStyle(PanelTheme.attention)
                        Text(notice).font(.caption).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                        Spacer()
                        Button { model.notice = nil } label: { Image(systemName: "xmark") }
                            .buttonStyle(.borderless).help("Dismiss").accessibilityLabel("Dismiss")
                    }
                    .padding(.horizontal, 12).padding(.vertical, 6)
                    .background(PanelTheme.attention.opacity(0.12))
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
            .fixedSize(horizontal: false, vertical: true)
            if model.panelContent == .settings {
                SettingsView()
            } else if !model.isConfigured && model.identities.isEmpty {
                ScrollView { SetupView() }
            } else if let fatal = model.startupError {
                ContentUnavailableView("Elevate cannot start", systemImage: "exclamationmark.triangle", description: Text(fatal))
                    .frame(maxHeight: .infinity)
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
                .frame(maxHeight: .infinity)
            } else if let key = packagesTenant {
                packages(key)
            } else {
                switch model.panelContent {
                case .tenant(let key): RoleListView(tenant: key)
                case .home: HomeView()
                case .profile(let id): ProfilePanelView(profileId: id)
                case .roleList: RoleListView(tenant: nil)
                case .accessPackages, .requestPackage, .settings: EmptyView()   // drawn above
                }
            }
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
                        if model.selectionCount > 0 {
                            // What is checked, how much of it the search or filters hide, and what Activate acts on.
                            Text(model.selectionSummary.text).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                                .help("Hidden roles stay selected. Roles that are already active are saved to a profile but not activated again.")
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
            .fixedSize(horizontal: false, vertical: true)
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
        guard parts.count > 1 else { return nil }
        return "\(parts.joined(separator: ", ")) — switch tabs to add more"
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
        AccessPackagesView(tenantKey: key)
            .frame(height: requesting == nil ? nil : 0).clipped()
            .opacity(requesting == nil ? 1 : 0)
            .disabled(requesting != nil)
            .accessibilityHidden(requesting != nil)
        if let requesting {
            RequestPackageView(tenantKey: key, package: requesting).id(requesting.id)
        }
    }

    private var filterPlaceholder: LocalizedStringKey {
        switch model.panelContent {
        case .home: "Search active access"
        case .tenant: "Search roles, subscriptions or resources"
        default: "Search roles, accounts or subscriptions"
        }
    }

    private var footer: some View {
        HStack {
            if !model.identities.isEmpty {
                // Re-read each half minute so "N min ago" keeps moving while the panel stays open.
                TimelineView(.periodic(from: .now, by: 30)) { context in
                    let status = model.syncStatus(now: context.date)
                    HStack(spacing: 7) {
                        Circle().fill(status.state == .synced ? PanelTheme.active : status.state == .syncing ? Color.secondary : PanelTheme.attention)
                            .frame(width: 7, height: 7).accessibilityHidden(true)
                        Text(status.text).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                    .help("↑↓ Navigate · ↩ Activate · ⌥ Click Quick activate · ⌘F Search")
                }
            }
            Spacer()
            Button("Quit") { NSApp.terminate(nil) }.keyboardShortcut("q")
        }
        .buttonStyle(.borderless)
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }
}

/// Resizing must target this panel even when another Elevate window has keyboard focus.
@MainActor
private final class PanelWindowReference {
    weak var window: NSWindow?
}

private struct PanelWindowReader: NSViewRepresentable {
    let host: PanelWindowReference

    func makeNSView(context: Context) -> Reader {
        let view = Reader()
        view.host = host
        return view
    }

    func updateNSView(_ view: Reader, context: Context) {}

    final class Reader: NSView {
        weak var host: PanelWindowReference?
        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            host?.window = window
            // A menu bar app is rarely the active one while its panel is open; AppKit otherwise shows no tooltips.
            window?.allowsToolTipsWhenApplicationIsInactive = true
        }
    }
}
