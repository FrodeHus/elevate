import SwiftUI
import AppKit
import ElevateCore

/// The panel's colours: Elevate UI Design System v1.0, by its names (`DesignTokens.ColorRole`). Each
/// follows light and dark mode. Text stays on the system's own label colours and controls on the
/// system accent, so increased contrast and the user's accent colour keep working.
enum PanelTheme {
    private static func color(_ role: DesignTokens.ColorRole) -> Color {
        func ns(_ rgb: UInt32) -> NSColor {
            NSColor(srgbRed: CGFloat(rgb >> 16 & 0xFF) / 255, green: CGFloat(rgb >> 8 & 0xFF) / 255, blue: CGFloat(rgb & 0xFF) / 255, alpha: 1)
        }
        let light = ns(role.rgb.light), dark = ns(role.rgb.dark)
        return Color(nsColor: NSColor(name: nil) { $0.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? dark : light })
    }

    static let canvas = color(.canvas)
    /// Opaque behind the lists: nothing shows through a pinned header.
    static let surface = PanelSurface(role: .surface)
    /// Behind the navigation only.
    static let sidebar = PanelSurface(role: .sidebar)
    /// A heading band, a field, an editor: one step above the surface.
    static let raised = PanelSurface(role: .raised)
    static let hover = PanelSurface(role: .hover)
    static let selected = PanelSurface(role: .selected)
    /// Decorative lines; `border` is the one that marks a control's edge.
    static let divider = color(.divider)
    static let border = color(.border)
    static let text = color(.text)
    static let muted = color(.muted)
    static let accent = color(.accent)
    static let primary = color(.primary)
    static let primaryHover = color(.primaryHover)
    static let onPrimary = color(.onPrimary)
    /// Access in effect, and the same green for its counts.
    static let active = color(.active)
    /// Pending, expiring, privileged, needs sign-in.
    static let attention = color(.attention)
    static let danger = color(.danger)
    static let profile = color(.profile)
    static let favorite = color(.favorite)
    /// The fill of a confirmed destructive action, nothing else.
    static let critical = color(.critical)

    /// Ten minutes or less: the existing expiry threshold.
    static let urgentSeconds: TimeInterval = 600
}

/// A tenant's company-branding logo when it has one, else its two letters on its own colour. Both
/// come from the tenant alone, so the same tenant looks the same in the sidebar, in a heading and
/// across launches.
struct TenantMonogram: View {
    let name: String
    let tenantId: String
    var size: CGFloat = 20
    var logo: URL? = nil
    /// The logo drawn for a dark background; preferred in dark mode, and the fallback in light mode.
    var darkLogo: URL? = nil
    @Environment(\.colorScheme) private var colorScheme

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
        // Most tenants draw their logo for the white sign-in page, so dark mode needs the dark one.
        if let shown = colorScheme == .dark ? darkLogo ?? logo : logo ?? darkLogo {
            // The monogram stands in while loading and when the image cannot be read.
            AsyncImage(url: shown) { phase in
                if let image = phase.image {
                    image.resizable().scaledToFit()
                        .frame(width: size, height: size)
                        .clipShape(RoundedRectangle(cornerRadius: size * 0.26, style: .continuous))
                        .accessibilityHidden(true)
                } else {
                    letters
                }
            }
        } else {
            letters
        }
    }

    private var letters: some View {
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
                                .stroke(urgent ? PanelTheme.attention : PanelTheme.active, style: StrokeStyle(lineWidth: 2, lineCap: .round))
                                .rotationEffect(.degrees(-90))
                        }
                        .frame(width: 13, height: 13)
                        .accessibilityHidden(true)
                    }
                    Text(Countdown.remaining(until: end, now: context.date).map(Countdown.label) ?? "ended")
                        .font(.callout.monospacedDigit())
                        // Colour is paired with the words: the urgent state also reads "left".
                        .foregroundStyle(urgent ? AnyShapeStyle(PanelTheme.attention) : AnyShapeStyle(.primary))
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
            .font(.callout).foregroundStyle(PanelTheme.attention)
            .opacity(isPrivileged ? 1 : 0)
            .frame(width: 18)
            .help(isPrivileged ? "Privileged role" : "")
            .accessibilityHidden(true)
    }
}

/// The favourite star: filled and always shown for a favourite; otherwise it appears while the
/// row is hovered or the star has keyboard focus. Its space is always reserved, so nothing shifts.
/// A role that cannot be activated gets no star, unless it is already a favourite (so it can go).
struct FavoriteStar: View {
    @Environment(AppModel.self) private var model
    let role: EligibleRole
    let rowHovered: Bool
    /// Scope, tenant and account, so the label names the exact target without the headings around it.
    let context: String
    @FocusState private var focused: Bool

    var body: some View {
        let favorite = model.isFavorite(role.key)
        let full = !favorite && !model.canPinAnotherProfile
        let title = favorite ? "Remove from favorites" : "Add to favorites"
        let fullReason = "The sidebar holds \(ProfilePins.limit) favorites and pinned profiles in total. Remove one first."
        if favorite || model.canSelect(role.key) {
            Button {
                let name = role.detail.map { "\(role.displayName) · \($0)" } ?? role.displayName
                model.setFavorite(role.key, name: name, !favorite)
            } label: {
                Image(systemName: favorite ? "star.fill" : "star")
                    .foregroundStyle(favorite ? PanelTheme.favorite : Color.secondary)
                    .frame(width: 20, height: 22).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .focused($focused)
            .opacity(favorite || rowHovered || focused ? 1 : 0)
            .disabled(full)
            .help(full ? fullReason : title)
            .accessibilityLabel("\(title), \(role.displayName), \(context)\(full ? ". \(fullReason)" : "")")
        } else {
            Color.clear.frame(width: 20, height: 22).accessibilityHidden(true)
        }
    }
}
