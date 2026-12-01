import SwiftUI
import ElevateCore

// Activating one role happens under its row, inside the panel's own window, for the reason
// `InlineConfirm` exists: anything that opens its own key window makes the panel dismiss itself.
extension View {
    /// Renders `content` unchanged, then, while this row hosts the open activation card, the form
    /// directly below it. `place` tells apart the rows a role can have on screen at once.
    func activationCard(for key: RoleKey, place: ActivationCardPlace) -> some View {
        modifier(ActivationCardModifier(host: ActivationCardHost(key: key, place: place)))
    }
}

private struct ActivationCardModifier: ViewModifier {
    let host: ActivationCardHost
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func body(content: Content) -> some View {
        let open = model.expandedActivation == host
        VStack(alignment: .leading, spacing: 0) {
            content
            if open {
                ActivationForm(key: host.key, compact: true)
                    .padding(10)
                    // Opaque for the same reason as the confirmation card: rows scroll under pinned headers.
                    .background {
                        ZStack {
                            RoundedRectangle(cornerRadius: 8).fill(Color(nsColor: .windowBackgroundColor))
                            RoundedRectangle(cornerRadius: 8).fill(.quaternary)
                        }
                    }
                    .padding(.leading, PanelMetrics.roleInset)
                    .padding(.trailing, PanelMetrics.trailingInset)
                    .padding(.bottom, 8)
                    .accessibilityElement(children: .contain)
                    .accessibilityLabel("Activate \(model.summaryName(for: host.key))")
                    .id(host) // the list scrolls the card into view
                    .transition(.opacity.combined(with: .move(edge: .top)))
            }
        }
        .animation(reduceMotion ? nil : .snappy, value: open)
    }
}
