import SwiftUI
import ElevateCore

// The panel's run form, shared by a profile run and the selection's Activate step so the two
// read the same: rows grouped by tenant, then the start, the reason and any ticket, then an
// anchored footer with the count and the button.

/// The note under a run form's inputs.
enum RunFormText {
    static let skipNote = "Entries already active or unchecked are skipped. Approval-required entries are requested and shown as pending."

    /// "Already active" → "already active · skipped", as a profile's rows say it.
    static func skipped(_ reason: String) -> String { "\(reason.prefix(1).lowercased())\(reason.dropFirst()) · skipped" }
}

/// One target in a run form: the include checkbox, the name with the duration at the end of its
/// line, and the scope with the status at the trailing edge of the line below.
struct RunRow<DurationControl: View, Trailing: View>: View {
    let name: String
    let isPrivileged: Bool
    let caption: String?
    let tooltip: String?
    let dimmed: Bool
    /// Nil for a row with nothing to choose; it still reserves the checkbox width so names line up.
    let included: Binding<Bool>?
    var checkboxDisabled = false
    var showsCheckbox = true
    @ViewBuilder let duration: () -> DurationControl
    @ViewBuilder let trailing: () -> Trailing

    var body: some View {
        HStack(alignment: .top, spacing: 8) {
            if showsCheckbox {
                if let included {
                    Toggle("Include \(name)", isOn: included)
                        .toggleStyle(.checkbox).labelsHidden().disabled(checkboxDisabled)
                } else {
                    Toggle("", isOn: .constant(false)).toggleStyle(.checkbox).labelsHidden().hidden()
                }
            }
            VStack(alignment: .leading, spacing: 1) {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    RoleNameLabel(name, isPrivileged: isPrivileged).opacity(dimmed ? 0.6 : 1)
                    Spacer(minLength: 0)
                    duration()
                }
                HStack(spacing: 8) {
                    if let caption {
                        Text(caption).font(.caption2).foregroundStyle(.secondary).lineLimit(1).help(tooltip ?? caption)
                            .opacity(dimmed ? 0.6 : 1)
                    }
                    Spacer(minLength: 0)
                    trailing()
                }
            }
        }
    }
}

/// The start, the reason and the ticket of a run form, before it is sent.
struct RunInputs: View {
    @Binding var scheduleStart: Bool
    @Binding var startAt: Date
    /// Said under the picker where the form has no footer of its own to say it; nil otherwise.
    var startProblem: String? = nil
    @Binding var justification: String
    let needsTicket: Bool
    @Binding var ticketNumber: String
    @Binding var ticketSystem: String
    var reasonFocused: FocusState<Bool>.Binding
    let onSubmit: () -> Void

    var body: some View {
        // The picker's lower bound is "now", so it is recomputed on every render rather than captured once.
        let notBefore = Date.now
        HStack(spacing: 8) {
            Toggle("Start at", isOn: $scheduleStart)
            if scheduleStart {
                DatePicker("", selection: $startAt, in: notBefore..., displayedComponents: [.date, .hourAndMinute])
                    .labelsHidden()
            }
        }
        if let startProblem {
            Text(startProblem).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        Text("Justification").font(.headline)
        TextField("Reason", text: $justification, axis: .vertical).lineLimit(2...4)
            .focused(reasonFocused)
            .onSubmit(onSubmit)
        JustificationCounter(text: justification)
        if needsTicket {
            HStack { TextField("Ticket number", text: $ticketNumber); TextField("Ticket system", text: $ticketSystem) }
        }
    }
}

/// The panel's anchored footer for a run form: what it will do, and its buttons.
struct RunFooterBar<Buttons: View>: View {
    let text: String
    @ViewBuilder let buttons: () -> Buttons

    var body: some View {
        HStack {
            Text(text).font(.callout).foregroundStyle(.secondary).lineLimit(2).fixedSize(horizontal: false, vertical: true)
            Spacer()
            buttons()
        }
        .padding(.horizontal, 12).padding(.vertical, 8)
    }
}
