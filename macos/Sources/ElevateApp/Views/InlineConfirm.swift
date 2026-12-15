import SwiftUI

// A `confirmationDialog` presented from inside the menu bar panel opens its own key window; the
// `MenuBarExtra(.window)` panel loses key status and dismisses itself before a click reaches the
// dialog's buttons, so the action never runs and `isPresented` is left true for next time. This is
// the inline replacement: a card rendered below the content it modifies, entirely within the
// panel's own window, so nothing steals focus.
extension View {
    /// Renders `content` unchanged, then — while `isPresented` — a confirmation card directly below
    /// it. `confirm` runs and `isPresented` is cleared on the destructive button; Cancel and Escape
    /// only clear `isPresented`.
    func inlineConfirmation(
        _ title: String,
        message: String,
        confirmTitle: String,
        cancelTitle: String = "Cancel",
        isPresented: Binding<Bool>,
        linksActiveAccess: Bool = false,
        confirm: @escaping () -> Void
    ) -> some View {
        modifier(InlineConfirmationModifier(title: title, message: message, confirmTitle: confirmTitle, cancelTitle: cancelTitle,
                                             linksActiveAccess: linksActiveAccess,
                                             isPresented: isPresented, confirm: confirm))
    }
}

private struct InlineConfirmationModifier: ViewModifier {
    let title: String
    let message: String
    let confirmTitle: String
    let cancelTitle: String
    /// Removing local information ends no access: the card then offers the place that does.
    let linksActiveAccess: Bool
    @Binding var isPresented: Bool
    let confirm: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func body(content: Content) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            content
            if isPresented {
                InlineConfirmCard(title: title, message: message, confirmTitle: confirmTitle, cancelTitle: cancelTitle,
                                   linksActiveAccess: linksActiveAccess,
                                   cancel: { isPresented = false },
                                   confirm: { isPresented = false; confirm() })
                .transition(.opacity.combined(with: .move(edge: .top)))
            }
        }
        .animation(reduceMotion ? nil : .snappy, value: isPresented)
    }
}

private struct InlineConfirmCard: View {
    let title: String
    let message: String
    let confirmTitle: String
    let cancelTitle: String
    let linksActiveAccess: Bool
    let cancel: () -> Void
    let confirm: () -> Void
    @Environment(AppModel.self) private var model
    @FocusState private var cancelFocused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title).font(.subheadline.weight(.semibold))
            Text(message).font(.caption).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            HStack {
                if linksActiveAccess {
                    Button("Show active access") { cancel(); model.openActiveOverview() }
                        .buttonStyle(.link).font(.caption)
                }
                Spacer()
                // Cancel is the default (emphasized, focused) button, matching how the dialogs it
                // replaces read; Return activates it, never the destructive action beside it.
                Button(cancelTitle, action: cancel)
                    .keyboardShortcut(.cancelAction)
                    .buttonStyle(.borderedProminent)
                    .focused($cancelFocused)
                // `.destructive` alone does not tint a `.bordered` button on macOS; without an
                // explicit tint this read identically to Cancel, losing the "this is dangerous" cue
                // every `confirmationDialog` in the app already gives it.
                Button(confirmTitle, role: .destructive, action: confirm)
                    .buttonStyle(.bordered)
                    .tint(PanelTheme.critical)
            }
        }
        .padding(10)
        // Opaque, not just `.quaternary`: this card can be part of a pinned section header (the
        // tenant header, and the account header when it stands in for its sole tenant), and a
        // pinned header always overlays whatever has scrolled underneath it — normal for a sticky
        // header, but a translucent fill let that scrolled role text visibly bleed through the
        // card (found in the visual check). A solid backing under the same `.quaternary` tint keeps
        // the look but fully occludes it, matching how `PinnedHeaderChrome` already backs the row.
        .background {
            ZStack {
                RoundedRectangle(cornerRadius: 8).fill(Color(nsColor: .windowBackgroundColor))
                RoundedRectangle(cornerRadius: 8).fill(.quaternary)
            }
        }
        .padding(.horizontal, PanelMetrics.headerInset)
        .padding(.bottom, 8)
        .accessibilityElement(children: .contain)
        .onAppear { cancelFocused = true; model.confirmationOpened() }
        .onDisappear { model.confirmationClosed() }
    }
}
