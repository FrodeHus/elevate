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

    func body(content: Content) -> some View {
        let open = model.expandedActivation == host
        VStack(alignment: .leading, spacing: 0) {
            content
            if open {
                ActivationForm(key: host.key, compact: true)
                    .padding(.leading, PanelMetrics.roleInset)
                    .padding(.trailing, PanelMetrics.trailingInset)
                    .padding(.top, 4)
                    .padding(.bottom, 10)
                    .accessibilityElement(children: .contain)
                    .accessibilityLabel("Activate \(model.summaryName(for: host.key))")
                    .id(host) // the list scrolls the card into view
                    // The model asks whether the card is drawn before deciding to notify.
                    .onAppear { model.activationCardOnScreen = host }
                    .onDisappear { if model.activationCardOnScreen == host { model.activationCardOnScreen = nil } }
            }
        }
        // One flat band behind the row and its form, square like the list around it: two rounded
        // shapes of different sizes stacked on each other read as disorder.
        .background(open ? Color.accentColor.opacity(0.1) : .clear)
        // The form never draws outside its own row while the list makes room for it.
        .clipped()
        // No animation: the panel sizes itself from this list's measured height, so an animated row
        // makes the whole window resize frame by frame, which reads as sluggish.
    }
}
