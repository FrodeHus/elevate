import SwiftUI
import AppKit
import ElevateCore

/// The panel's surfaces. Every colour follows light and dark mode; text stays on the system's own
/// label colours, so increased contrast and the accent colour keep working.
enum PanelTheme {
    private static func dynamic(light: NSColor, dark: NSColor) -> Color {
        Color(nsColor: NSColor(name: nil) { $0.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? dark : light })
    }

    /// Cool slate behind the navigation.
    static let sidebar = dynamic(light: NSColor(srgbRed: 0.91, green: 0.93, blue: 0.96, alpha: 1),
                                 dark: NSColor(srgbRed: 0.10, green: 0.13, blue: 0.19, alpha: 1))
    /// Opaque graphite behind the lists: nothing shows through a pinned header.
    static let content = dynamic(light: NSColor(srgbRed: 0.98, green: 0.98, blue: 0.99, alpha: 1),
                                 dark: NSColor(srgbRed: 0.08, green: 0.09, blue: 0.11, alpha: 1))
    /// A heading band over the content: category and subscription rows.
    static let band = dynamic(light: NSColor(srgbRed: 0.93, green: 0.94, blue: 0.96, alpha: 1),
                              dark: NSColor(srgbRed: 0.13, green: 0.15, blue: 0.19, alpha: 1))
    /// The selected sidebar row: the accent, tinted rather than solid.
    static let selection = Color.accentColor.opacity(0.28)
    static let separator = Color.primary.opacity(0.10)
    static let field = Color.primary.opacity(0.05)
    static let fieldBorder = Color.primary.opacity(0.22)
    /// Access in effect, and the same green for its counts.
    static let active = dynamic(light: NSColor(srgbRed: 0.05, green: 0.55, blue: 0.36, alpha: 1),
                                dark: NSColor(srgbRed: 0.24, green: 0.86, blue: 0.62, alpha: 1))
    /// Ten minutes or less: the existing expiry threshold.
    static let expiring = Color.orange
    static let urgentSeconds: TimeInterval = 600
}

/// A tenant's two letters on its own colour. Both come from the tenant alone, so the same tenant
/// looks the same in the sidebar, in a heading and across launches.
struct TenantMonogram: View {
    let name: String
    let tenantId: String
    var size: CGFloat = 20

    private static let palette: [Color] = [.purple, .blue, .teal, .indigo, .pink, .orange, .green, .brown]

    static func initials(_ name: String) -> String {
        let words = name.split { !$0.isLetter && !$0.isNumber }
        let letters = words.count >= 2 ? [words[0].first, words[1].first].compactMap { $0 } : Array(name.filter { $0.isLetter || $0.isNumber }.prefix(2))
        return String(letters).uppercased()
    }

    /// FNV-1a: `hashValue` changes between launches, and the colour must not.
    static func colorIndex(_ tenantId: String) -> Int {
        var hash: UInt32 = 2_166_136_261
        for byte in tenantId.lowercased().utf8 { hash = (hash ^ UInt32(byte)) &* 16_777_619 }
        return Int(hash % UInt32(palette.count))
    }

    var body: some View {
        Text(Self.initials(name))
            .font(.system(size: size * 0.46, weight: .semibold, design: .rounded))
            .foregroundStyle(.white)
            .frame(width: size, height: size)
            .background(Self.palette[Self.colorIndex(tenantId)].gradient, in: RoundedRectangle(cornerRadius: size * 0.26, style: .continuous))
            .accessibilityHidden(true)
    }
}

/// Time left as a small ring and text. Every ring reads the same whole-second schedule, so they
/// tick together and only this view redraws. With no end time there is no ring to mislead: the
/// text says so.
struct RemainingTime: View {
    let assignment: ActiveAssignment
    /// Whole seconds from a fixed origin: one clock for every row.
    static let clock = PeriodicTimelineSchedule(from: Date(timeIntervalSinceReferenceDate: 0), by: 1)

    var body: some View {
        if let end = assignment.endDateTime {
            TimelineView(Self.clock) { context in
                let seconds = max(0, end.timeIntervalSince(context.date))
                let total = end.timeIntervalSince(assignment.startDateTime)
                let urgent = seconds <= PanelTheme.urgentSeconds
                HStack(spacing: 6) {
                    if total > 0 {
                        ZStack {
                            Circle().stroke(Color.primary.opacity(0.14), lineWidth: 2)
                            Circle().trim(from: 0, to: min(1, seconds / total))
                                .stroke(urgent ? PanelTheme.expiring : PanelTheme.active, style: StrokeStyle(lineWidth: 2, lineCap: .round))
                                .rotationEffect(.degrees(-90))
                        }
                        .frame(width: 13, height: 13)
                        .accessibilityHidden(true)
                    }
                    Text(Countdown.remaining(until: end, now: context.date).map(Countdown.label) ?? "ended")
                        .font(.callout.monospacedDigit())
                        // Colour is paired with the words: the urgent state also reads "left".
                        .foregroundStyle(urgent ? AnyShapeStyle(PanelTheme.expiring) : AnyShapeStyle(.primary))
                        .fixedSize()
                }
                .accessibilityElement(children: .combine)
                .accessibilityLabel(urgent ? "Ends soon" : "Time remaining")
            }
        } else {
            Text("No end time").font(.caption).foregroundStyle(.secondary).fixedSize()
                .help("The service reported no end for this assignment")
        }
    }
}

/// A small rounded label: a scope's type, a policy requirement.
struct PanelPill: View {
    let text: String
    var body: some View {
        Text(text).font(.caption2.weight(.medium)).foregroundStyle(.secondary)
            .padding(.horizontal, 6).padding(.vertical, 1.5)
            .background(Color.primary.opacity(0.09), in: RoundedRectangle(cornerRadius: 5, style: .continuous))
            .fixedSize()
    }
}

/// The privilege mark, in a fixed column so names line up whether or not a role carries it.
struct PrivilegeMark: View {
    let isPrivileged: Bool
    var body: some View {
        Image(systemName: "shield.lefthalf.filled")
            .font(.callout).foregroundStyle(.orange)
            .opacity(isPrivileged ? 1 : 0)
            .frame(width: 18)
            .help(isPrivileged ? "Privileged role" : "")
            .accessibilityHidden(true)
    }
}

/// The favourite star: filled and always shown for a favourite; otherwise it appears while the
/// row is hovered or the star has keyboard focus. Its space is always reserved, so nothing shifts.
struct FavoriteStar: View {
    @Environment(AppModel.self) private var model
    let role: EligibleRole
    let rowHovered: Bool
    @FocusState private var focused: Bool

    var body: some View {
        let favorite = model.isFavorite(role.key)
        let full = !favorite && !model.canPinAnotherProfile
        let title = favorite ? "Remove from favorites" : "Add to favorites"
        Button {
            let name = role.detail.map { "\(role.displayName) · \($0)" } ?? role.displayName
            model.setFavorite(role.key, name: name, !favorite)
        } label: {
            Image(systemName: favorite ? "star.fill" : "star")
                .foregroundStyle(favorite ? Color.orange : Color.secondary)
                .frame(width: 20, height: 22).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .focused($focused)
        .opacity(favorite || rowHovered || focused ? 1 : 0)
        .disabled(full)
        .help(full ? "The sidebar holds \(ProfilePins.limit) favorites and pinned profiles in total. Remove one first." : title)
        .accessibilityLabel("\(title), \(role.displayName)")
    }
}
