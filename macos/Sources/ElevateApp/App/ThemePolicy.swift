import SwiftUI
import AppKit
import ElevateCore

/// Settings → General → Theme. The raw values are what UserDefaults stores, never the labels. The
/// 13.1 handoff's Liquid Glass theme was dropped; a stored "liquidGlass" reads as Follow system.
enum ElevateTheme: String, CaseIterable, Identifiable {
    case system, light, dark, neumorphism
    var id: Self { self }

    var label: String {
        switch self {
        case .system: "Follow system"
        case .light: "Light"
        case .dark: "Dark"
        case .neumorphism: "Neumorphism"
        }
    }

    var summary: String {
        switch self {
        case .system: "Match the macOS appearance, and follow it when it changes."
        case .light: "Keep Elevate light when macOS switches to dark mode."
        case .dark: "Keep Elevate dark when macOS switches to light mode."
        case .neumorphism: "Use soft shadows and recessed controls."
        }
    }

    /// The theme with an Appearance choice of its own.
    var isCustom: Bool { self == .neumorphism }
}

/// Neumorphism's Appearance choice, remembered while another theme is in use.
enum ThemeAppearance: String, CaseIterable, Identifiable {
    case system, light, dark
    var id: Self { self }
    var label: String {
        switch self {
        case .system: "Follow system"
        case .light: "Light"
        case .dark: "Dark"
        }
    }
}

/// How the panel's shared chrome is drawn; colours are resolved separately.
enum PanelStyle { case standard, neumorphism }

/// Saved values to what is drawn. Pure, so every combination can be tested.
struct ThemePolicy: Equatable {
    let theme: ElevateTheme
    let neumorphismAppearance: ThemeAppearance

    var style: PanelStyle { theme == .neumorphism ? .neumorphism : .standard }

    /// Nil leaves the window to follow macOS. Never derived from what the window currently shows.
    var colorScheme: ColorScheme? {
        let appearance: ThemeAppearance = switch theme {
        case .system: .system
        case .light: .light
        case .dark: .dark
        case .neumorphism: neumorphismAppearance
        }
        return switch appearance {
        case .system: nil
        case .light: .light
        case .dark: .dark
        }
    }

    var appearanceName: NSAppearance.Name? {
        colorScheme.map { $0 == .dark ? .darkAqua : .aqua }
    }
}

extension EnvironmentValues {
    @Entry var panelStyle: PanelStyle = .standard
}

extension View {
    /// The theme at a presentation root (the panel, a route window): the window's own appearance
    /// and the chrome style for everything inside.
    func elevateTheme(_ policy: ThemePolicy) -> some View {
        environment(\.panelStyle, policy.style)
            .modifier(DefaultButtons(style: policy.style))
            .background(WindowAppearance(name: policy.appearanceName))
    }
}

/// Neumorphism raises every button that does not pick its own style; explicit styles are kept.
private struct DefaultButtons: ViewModifier {
    let style: PanelStyle
    func body(content: Content) -> some View {
        if style == .neumorphism { content.buttonStyle(NeumorphicButtonStyle()) } else { content }
    }
}

/// Sets `appearance` on the hosting window only. `.preferredColorScheme(nil)` does not reliably hand
/// a window back to the system after an explicit choice; nil here does. Never touches NSApp.
private struct WindowAppearance: NSViewRepresentable {
    let name: NSAppearance.Name?

    func makeNSView(context: Context) -> Applier { Applier() }

    func updateNSView(_ view: Applier, context: Context) {
        view.name = name
        view.apply()
    }

    final class Applier: NSView {
        var name: NSAppearance.Name?
        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            apply()
        }
        func apply() {
            guard let window, window.appearance?.name != name else { return }
            window.appearance = name.flatMap { NSAppearance(named: $0) }
        }
    }
}

// MARK: Colours

/// A surface colour that follows the theme as well as light and dark mode. Text, accents and status
/// colours stay on `PanelTheme`'s shared tokens in every theme.
struct PanelSurface: ShapeStyle {
    enum Role { case surface, sidebar, raised, hover, selected, clear }
    let role: Role

    static let clear = PanelSurface(role: .clear)

    func resolve(in environment: EnvironmentValues) -> Color.Resolved {
        let dark = environment.colorScheme == .dark
        func rgb(_ value: (light: UInt32, dark: UInt32)) -> Color.Resolved {
            let v = dark ? value.dark : value.light
            return Color.Resolved(red: Float(v >> 16 & 0xFF) / 255, green: Float(v >> 8 & 0xFF) / 255, blue: Float(v & 0xFF) / 255)
        }
        switch (environment.panelStyle, role) {
        case (_, .clear): return Color.Resolved(red: 0, green: 0, blue: 0, opacity: 0)
        case (.neumorphism, .surface), (.neumorphism, .sidebar): return rgb(Neumorphism.base)
        case (.neumorphism, .raised): return rgb(Neumorphism.input)
        case (.neumorphism, .hover): return rgb(Neumorphism.hover)
        case (.neumorphism, .selected): return rgb(Neumorphism.selected)
        case (_, .surface): return rgb(DesignTokensRGB.surface)
        case (_, .sidebar): return rgb(DesignTokensRGB.sidebar)
        case (_, .raised): return rgb(DesignTokensRGB.raised)
        case (_, .hover): return rgb(DesignTokensRGB.hover)
        case (_, .selected): return rgb(DesignTokensRGB.selected)
        }
    }
}

private enum DesignTokensRGB {
    static let surface = DesignTokens.ColorRole.surface.rgb
    static let sidebar = DesignTokens.ColorRole.sidebar.rgb
    static let raised = DesignTokens.ColorRole.raised.rgb
    static let hover = DesignTokens.ColorRole.hover.rgb
    static let selected = DesignTokens.ColorRole.selected.rgb
}

/// Handoff 13.1 NEUMORPHISM.md reference values (sRGB).
enum Neumorphism {
    static let base: (light: UInt32, dark: UInt32) = (0xE6ECF4, 0x29303D)
    static let input: (light: UInt32, dark: UInt32) = (0xE1E9F3, 0x242C38)
    static let selected: (light: UInt32, dark: UInt32) = (0xD2E3F6, 0x202D42)
    static let hover: (light: UInt32, dark: UInt32) = (0xDCE4EE, 0x303846)

    static func highlight(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(red: 0x64 / 255, green: 0x6F / 255, blue: 0x84 / 255).opacity(0.38) : .white.opacity(0.9)
    }
    static func shadow(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(red: 0x04 / 255, green: 0x09 / 255, blue: 0x12 / 255).opacity(0.70) : Color(red: 0x86 / 255, green: 0x9B / 255, blue: 0xB5 / 255).opacity(0.52)
    }
}

// MARK: Chrome

/// Raised depth for Neumorphism: one light from the upper left. Shadows draw outside the layout.
/// Increased contrast swaps the shadows for an outline.
private struct Raised<S: InsettableShape>: ViewModifier {
    let shape: S
    var depth: CGFloat = 3
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast

    func body(content: Content) -> some View {
        if contrast == .increased {
            content.background(PanelSurface(role: .surface), in: shape)
                .overlay(shape.strokeBorder(PanelTheme.border))
        } else {
            content.background {
                shape.fill(PanelSurface(role: .surface))
                    .shadow(color: Neumorphism.highlight(scheme), radius: depth, x: -depth, y: -depth)
                    .shadow(color: Neumorphism.shadow(scheme), radius: depth, x: depth, y: depth)
            }
        }
    }
}

/// Recessed: a clipped inner shadow, for fields and tracks.
private struct Inset<S: InsettableShape>: ViewModifier {
    let shape: S
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast

    func body(content: Content) -> some View {
        content.background {
            ZStack {
                shape.fill(PanelSurface(role: .raised))
                if contrast == .increased {
                    shape.strokeBorder(PanelTheme.border)
                } else {
                    shape.strokeBorder(Neumorphism.shadow(scheme), lineWidth: 2).blur(radius: 1.5).offset(x: 1, y: 1).clipShape(shape)
                    shape.strokeBorder(Neumorphism.highlight(scheme), lineWidth: 2).blur(radius: 1.5).offset(x: -1, y: -1).clipShape(shape)
                }
            }
        }
    }
}

extension View {
    /// The panel's navigation column: a raised card in Neumorphism.
    func navigationChrome() -> some View { modifier(NavigationChrome()) }

    /// A search field's frame: the standard outline, or recessed in Neumorphism.
    func fieldChrome(cornerRadius: CGFloat = 8) -> some View { modifier(FieldChrome(cornerRadius: cornerRadius)) }

    /// A bordered action; a raised pill in Neumorphism.
    func panelBordered() -> some View { modifier(PanelBordered()) }

    /// The solid primary action: a raised accent capsule in Neumorphism, `.borderedProminent` otherwise.
    func panelProminent() -> some View { modifier(PanelProminent()) }

    /// Refresh and the place's menu, grouped in one raised capsule in Neumorphism.
    func utilityGroupChrome() -> some View { modifier(UtilityGroupChrome()) }

    /// The selection bar: a raised card in Neumorphism, else the standard flat bar.
    func contextualBarChrome() -> some View { modifier(ContextualBarChrome()) }
}

private struct NavigationChrome: ViewModifier {
    @Environment(\.panelStyle) private var style
    func body(content: Content) -> some View {
        let shape = RoundedRectangle(cornerRadius: 14, style: .continuous)
        switch style {
        case .standard: content
        // Inset well clear of the window's own outline, so the highlight does not read as a frame.
        case .neumorphism: content.clipShape(shape).modifier(Raised(shape: shape))
            .padding(EdgeInsets(top: 10, leading: 10, bottom: 10, trailing: 4))
        }
    }
}

private struct FieldChrome: ViewModifier {
    let cornerRadius: CGFloat
    @Environment(\.panelStyle) private var style
    func body(content: Content) -> some View {
        let shape = RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
        if style == .neumorphism {
            content.modifier(Inset(shape: shape))
        } else {
            content.background(PanelSurface(role: .raised), in: shape).overlay(shape.strokeBorder(PanelTheme.border))
        }
    }
}

private struct PanelBordered: ViewModifier {
    @Environment(\.panelStyle) private var style
    func body(content: Content) -> some View {
        if style == .neumorphism { content.buttonStyle(NeumorphicButtonStyle()) } else { content.buttonStyle(.bordered) }
    }
}

private struct UtilityGroupChrome: ViewModifier {
    @Environment(\.panelStyle) private var style
    func body(content: Content) -> some View {
        switch style {
        case .standard: content
        case .neumorphism: content.padding(.horizontal, 10).padding(.vertical, 5).modifier(Raised(shape: Capsule(), depth: 2))
        }
    }
}

private struct ContextualBarChrome: ViewModifier {
    @Environment(\.panelStyle) private var style
    func body(content: Content) -> some View {
        let shape = RoundedRectangle(cornerRadius: 16, style: .continuous)
        switch style {
        case .standard: content
        case .neumorphism: content.modifier(Raised(shape: shape)).padding(.horizontal, 10).padding(.bottom, 8)
        }
    }
}

/// A raised capsule that sinks while pressed. Disabled, focus and keyboard behaviour stay the system's.
struct NeumorphicButtonStyle: ButtonStyle {
    @Environment(\.controlSize) private var size
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        let small = size == .small || size == .mini
        AtLeastIdeal { configuration.label }
            .font(small ? .callout : .body)
            .lineLimit(1)
            .padding(.horizontal, small ? 10 : 12)
            .padding(.vertical, small ? 3 : 5)
            .foregroundStyle(enabled ? AnyShapeStyle(.primary) : AnyShapeStyle(.tertiary))
            .modifier(Raised(shape: Capsule(), depth: configuration.isPressed || !enabled ? 1 : (small ? 2 : 3)))
            .contentShape(Capsule())
    }
}

/// The panel's segmented filters. The native segmented control in standard themes; in Neumorphism a
/// recessed track with the chosen segment raised in the accent. The label is for accessibility only.
struct SegmentedChoice<Value: Hashable>: View {
    let title: String
    @Binding var selection: Value
    let options: [(value: Value, label: String)]
    @Environment(\.panelStyle) private var style

    var body: some View {
        if style == .neumorphism {
            HStack(spacing: 2) {
                ForEach(options.indices, id: \.self) { i in segment(options[i]) }
            }
            .padding(3)
            .modifier(Inset(shape: Capsule()))
            .accessibilityElement(children: .contain)
            .accessibilityLabel(title)
        } else {
            Picker(title, selection: $selection) {
                ForEach(options.indices, id: \.self) { i in Text(options[i].label).tag(options[i].value) }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
        }
    }

    private func segment(_ option: (value: Value, label: String)) -> some View {
        let chosen = option.value == selection
        return Button { selection = option.value } label: {
            Text(option.label)
                .font(.callout.weight(chosen ? .semibold : .regular))
                .lineLimit(1)
                .fixedSize()
                .foregroundStyle(chosen ? AnyShapeStyle(PanelTheme.accent) : AnyShapeStyle(.primary))
                .padding(.horizontal, 8).padding(.vertical, 3)
                .frame(maxWidth: .infinity)
                .background { if chosen { Color.clear.modifier(Raised(shape: Capsule(), depth: 2)) } }
                .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(chosen ? .isSelected : [])
    }
}

extension View {
    /// Settings' grouped forms sit on the Neumorphism base instead of the system's grey.
    func panelFormBackground() -> some View { modifier(PanelFormBackground()) }

    /// A pull-down filter menu: raised like the buttons in Neumorphism, the standard menu otherwise.
    @ViewBuilder func panelMenu() -> some View { modifier(PanelMenu()) }
}

private struct PanelFormBackground: ViewModifier {
    @Environment(\.panelStyle) private var style
    func body(content: Content) -> some View {
        content.scrollContentBackground(style == .neumorphism ? .hidden : .automatic)
    }
}

private struct PanelMenu: ViewModifier {
    @Environment(\.panelStyle) private var style
    func body(content: Content) -> some View {
        if style == .neumorphism { content.menuStyle(.button).buttonStyle(NeumorphicButtonStyle()) } else { content }
    }
}

private struct PanelProminent: ViewModifier {
    @Environment(\.panelStyle) private var style
    func body(content: Content) -> some View {
        if style == .neumorphism { content.buttonStyle(NeumorphicProminentButtonStyle()) } else { content.buttonStyle(.borderedProminent) }
    }
}

/// Solid fill in the tint (the accent, or a tint such as critical) with white text and one soft
/// shadow; pressing flattens it. Increased contrast drops the shadow for an outline.
struct NeumorphicProminentButtonStyle: ButtonStyle {
    @Environment(\.controlSize) private var size
    @Environment(\.isEnabled) private var enabled
    @Environment(\.colorScheme) private var scheme
    @Environment(\.colorSchemeContrast) private var contrast

    func makeBody(configuration: Configuration) -> some View {
        let small = size == .small || size == .mini
        let depth: CGFloat = configuration.isPressed || !enabled ? 0.5 : (small ? 2 : 3)
        AtLeastIdeal { configuration.label }
            .font((small ? Font.callout : .body).weight(.medium))
            .lineLimit(1)
            .padding(.horizontal, small ? 10 : 14)
            .padding(.vertical, small ? 3 : 5)
            .foregroundStyle(.white)
            .background {
                Capsule().fill(.tint)
                    .brightness(configuration.isPressed ? -0.08 : 0)
                    .shadow(color: contrast == .increased ? .clear : Neumorphism.shadow(scheme), radius: depth, x: depth, y: depth)
            }
            .overlay { if contrast == .increased { Capsule().strokeBorder(PanelTheme.border) } }
            .opacity(enabled ? 1 : 0.45)
            .contentShape(Capsule())
    }
}

/// Never narrower than the label's one-line width, as a native button, yet free to stretch when
/// the label asks for it (a full-width action).
private struct AtLeastIdeal<Content: View>: View {
    @ViewBuilder let content: () -> Content
    var body: some View {
        ZStack {
            content().fixedSize().hidden()
            content()
        }
    }
}
