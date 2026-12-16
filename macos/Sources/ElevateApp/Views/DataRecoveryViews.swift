import SwiftUI
import AppKit
import ElevateCore

/// Settings → General → Data & recovery: Clear cache, and the way into Reset Elevate.
struct DataRecoverySection: View {
    @Environment(AppModel.self) private var model
    @FocusState private var resetLinkFocused: Bool

    var body: some View {
        let clearing = model.cacheClear == .clearing
        Section("Data & recovery") {
            LabeledContent {
                Button(clearing ? "Clearing…" : "Clear cache") { Task { await model.clearCache() } }
                    .disabled(clearing)
            } label: {
                Text("Cached data")
                Text("Reload roles and policies. Keep accounts, profiles and preferences.")
            }
            if let outcome = model.cacheClear, let message = outcome.message {
                let failed = outcome == .failed
                HStack(spacing: 8) {
                    Label(message, systemImage: failed ? "exclamationmark.triangle" : "checkmark.circle")
                        .font(.callout)
                        .foregroundStyle(failed ? PanelTheme.danger : .secondary)
                        .fixedSize(horizontal: false, vertical: true)
                    Spacer(minLength: 8)
                    if failed {
                        Button("Retry") { Task { await model.clearCache() } }
                        Button("Dismiss") { model.cacheClear = nil }
                    }
                }
            }
            LabeledContent {
                Button { model.openResetReview() } label: {
                    HStack(spacing: 8) {
                        Text("Reset Elevate")
                        Image(systemName: "chevron.right").font(.caption.weight(.semibold)).accessibilityHidden(true)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .foregroundStyle(PanelTheme.danger)
                .disabled(clearing)
                .focused($resetLinkFocused)
                .accessibilityLabel("Reset Elevate")
            } label: {
                Text("Start fresh")
                Text("Remove accounts, saved sign-ins and all personal data from this app.")
            }
        }
        .onAppear {
            if model.focusResetLink { resetLinkFocused = true; model.focusResetLink = false }
        }
        .onChange(of: model.cacheClear) { _, outcome in
            if let text = outcome == .clearing ? "Clearing…" : outcome?.message {
                AccessibilityNotification.Announcement(text).post()
            }
        }
        // A success is news once; a failure stays until it is retried or dismissed.
        .onDisappear {
            if let outcome = model.cacheClear, outcome != .failed, outcome != .clearing { model.cacheClear = nil }
        }
    }
}

/// Reset Elevate?, in place of General. Cancel has focus, and Return there cancels: only an
/// explicit press of the red button resets.
struct ResetReviewView: View {
    @Environment(AppModel.self) private var model
    @FocusState private var focus: Field?
    private enum Field { case cancel, reset }

    var body: some View {
        let review = model.resetReview ?? ResetReview(inventory: model.resetInventory)
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("Reset Elevate?").font(.title2.bold()).accessibilityAddTraits(.isHeader)
                        Text("This permanently removes your personal data from Elevate on this device. You'll need to sign in again.")
                            .foregroundStyle(.secondary)
                    }
                    VStack(alignment: .leading, spacing: 8) {
                        Text("What will be removed").font(.headline).accessibilityAddTraits(.isHeader)
                        VStack(alignment: .leading, spacing: 0) {
                            ForEach(Array(review.inventory.lines.enumerated()), id: \.offset) { index, line in
                                if index > 0 { Divider().padding(.leading, 28) }
                                HStack(spacing: 8) {
                                    Image(systemName: line.symbol).frame(width: 20).foregroundStyle(.secondary).accessibilityHidden(true)
                                    Text(line.text).fixedSize(horizontal: false, vertical: true)
                                }
                                .frame(minHeight: 36)
                            }
                        }
                        .padding(.horizontal, 12)
                        .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
                        if review.updated {
                            Text("The summary changed. Check it, then choose Reset Elevate again.")
                                .font(.callout).foregroundStyle(PanelTheme.attention)
                        }
                    }
                    HStack(alignment: .top, spacing: 8) {
                        Image(systemName: "clock").foregroundStyle(PanelTheme.attention).accessibilityHidden(true)
                        VStack(alignment: .leading, spacing: 4) {
                            Text("Active access will continue").font(.headline)
                            Text("Resetting won't end active roles or cancel pending requests. Local expiry alerts will stop.")
                                .foregroundStyle(.secondary)
                        }
                    }
                    .accessibilityElement(children: .combine)
                    if review.inventory.unreadable {
                        Text(ResetInventory.unreadableNote).foregroundStyle(PanelTheme.attention)
                    }
                    Text(model.managed.isEmpty ? Self.otherApps : "Settings your organization manages will still apply. " + Self.otherApps)
                        .foregroundStyle(.secondary)
                }
                .fixedSize(horizontal: false, vertical: true)
                .padding(16)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            Divider()
            // The note gives way before the buttons do.
            ViewThatFits(in: .horizontal) {
                HStack(spacing: 8) { note; Spacer(minLength: 8); buttons(review) }
                VStack(alignment: .trailing, spacing: 8) { note.frame(maxWidth: .infinity, alignment: .leading); buttons(review) }
            }
            .padding(12)
        }
        .defaultFocus($focus, .cancel)
        .onAppear { focus = .cancel }
        .onKeyPress(.return) {
            guard focus != .reset else { return .ignored }
            model.cancelResetReview()
            return .handled
        }
        .onChange(of: model.resetInventory) { model.refreshResetReview() }
    }

    private static let otherApps = "The command-line tool and other apps keep their own data."

    private var note: some View {
        Text("This can't be undone.").foregroundStyle(.secondary)
    }

    private func buttons(_ review: ResetReview) -> some View {
        HStack(spacing: 8) {
            Button("Cancel") { model.cancelResetReview() }
                .focused($focus, equals: .cancel)
            Button("Reset Elevate") { model.confirmReset(shown: review.inventory) }
                .buttonStyle(.borderedProminent)
                .tint(PanelTheme.critical)
                .focused($focus, equals: .reset)
        }
        .controlSize(.large)
    }
}

/// The whole panel while a reset runs or is unfinished: nothing else can be reached until it is done.
struct ResetStatusView: View {
    @Environment(AppModel.self) private var model
    let phase: ResetPhase

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            SidebarBrand().padding(.horizontal, 12)
            Divider()
            ScrollView {
                Group {
                    if case .incomplete(let report) = phase { incomplete(report) } else { resetting }
                }
                .padding(24)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
        .background(PanelTheme.surface)
    }

    private var waiting: Bool { phase == .resetting(waiting: true) }

    private var resetting: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                ProgressView().controlSize(.small)
                Text("Resetting Elevate…").font(.title2.bold())
            }
            if waiting {
                Text("Waiting for a request in progress to finish…").foregroundStyle(.secondary)
            }
        }
        .accessibilityElement(children: .combine)
        .onAppear { AccessibilityNotification.Announcement("Resetting Elevate…").post() }
    }

    private func incomplete(_ report: ResetReport) -> some View {
        let items = ResetStep.allCases.filter { $0.item != nil }
        let removed = items.filter { report.marker.status($0) == .done }.compactMap(\.item)
        let remaining = items.filter { report.marker.status($0) != .done }.compactMap(\.item)
        var failures: [(title: String, remedy: String?)] = items.compactMap { step in
            report.problems[step].map { ("Couldn't remove \(step.item!.lowercased())", $0.remedy) }
        }
        if let problem = report.markerProblem { failures.append(("Couldn't record reset progress", problem.remedy)) }
        return VStack(alignment: .leading, spacing: 16) {
            Label { Text("Reset incomplete").font(.title2.bold()) } icon: {
                Image(systemName: "exclamationmark.circle").foregroundStyle(PanelTheme.danger)
            }
            .accessibilityAddTraits(.isHeader)
            if !removed.isEmpty { list("Removed", removed) }
            list("Still on this device", remaining)
            ForEach(failures, id: \.title) { failure in
                VStack(alignment: .leading, spacing: 4) {
                    Text(failure.title).font(.headline).foregroundStyle(PanelTheme.danger)
                    Text([failure.remedy, "Only the unfinished cleanup will run again."].compactMap { $0 }.joined(separator: " "))
                        .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                .padding(12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(PanelTheme.raised, in: RoundedRectangle(cornerRadius: 8))
                .accessibilityElement(children: .combine)
            }
            Text("Elevate is paused. If you quit, you can finish the reset the next time you open the app.")
                .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 8) {
                Button("Retry cleanup") { model.retryReset() }.buttonStyle(.borderedProminent)
                Button("Quit") { NSApp.terminate(nil) }
            }
            .controlSize(.large)
        }
        .onAppear { AccessibilityNotification.Announcement("Reset incomplete").post() }
    }

    private func list(_ title: String, _ items: [String]) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.headline)
            ForEach(items, id: \.self) { Text("• \($0)").foregroundStyle(.secondary) }
        }
        .accessibilityElement(children: .combine)
    }
}
