import SwiftUI
import ElevateCore

/// One role's activation form in a window of its own: the fallback for a notification click, where
/// the panel cannot be relied on to present. In the panel the same form is the row's card.
struct ActivationView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    let keys: [RoleKey]

    var body: some View {
        // One role: the form the panel's card shows, over the same session.
        if let key = keys.first {
            // A stack, not the bare form: the form draws nothing until its session exists, and a view
            // that draws nothing never appears, so the session would never be made.
            VStack(spacing: 0) { ActivationForm(key: key, onDone: { dismiss() }) }
                .padding(16)
                .frame(width: 380)
                .navigationTitle(model.role(for: key)?.displayName ?? "Activate role")
                .onAppear { model.activationWindowOpened(key) }
                .onDisappear { model.activationWindowClosed(key) }
        }
    }
}

/// 30-minute steps from 30 minutes up to `maximum`.
struct DurationPicker: View {
    @Binding var duration: Duration
    let maximum: Duration
    /// A small borderless menu showing just the value (`5 h ⌄`), for rows with little room.
    var compact = false

    private var options: [Duration] {
        let maxMinutes = max(30, Int(maximum.components.seconds / 60))
        return stride(from: 30, through: maxMinutes, by: 30).map { .seconds($0 * 60) }
    }

    var body: some View {
        Group {
            if compact {
                Menu {
                    Picker("Duration", selection: $duration) {
                        ForEach(options, id: \.self) { d in Text(label(d)).tag(d) }
                    }
                    .pickerStyle(.inline)
                } label: { Text(label(duration)).font(.caption) }
                .menuStyle(.borderlessButton).fixedSize()
                .accessibilityLabel("Duration")
                .accessibilityValue(label(duration))
            } else {
                Picker("Duration", selection: $duration) {
                    ForEach(options, id: \.self) { d in Text(label(d)).tag(d) }
                }
            }
        }
        .onAppear { if !options.contains(duration) { duration = nearestOption(to: duration) } }
    }

    /// Snaps to the closest 30-minute step, never past the policy maximum.
    private func nearestOption(to d: Duration) -> Duration {
        let options = options
        guard let first = options.first, let last = options.last else { return .seconds(1800) }
        let minutes = Double(d.components.seconds) / 60
        let snapped = Int((minutes / 30).rounded()) * 30
        return .seconds(min(max(snapped * 60, Int(first.components.seconds)), Int(last.components.seconds)))
    }

    private func label(_ d: Duration) -> String {
        let m = Int(d.components.seconds / 60)
        return m % 60 == 0 ? "\(m / 60) h" : "\(m / 60) h \(m % 60) min"
    }
}
