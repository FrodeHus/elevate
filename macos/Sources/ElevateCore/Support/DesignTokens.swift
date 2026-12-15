import Foundation

/// Elevate UI Design System v1.0: the values of `docs/design/Elevate-UI-Design-System-v1.0/tokens.json`
/// under their names there. `DesignTokensTests` fails when the two drift. The Windows copy is the
/// `Elevate…Brush` resources in `App.xaml` and `DesignTokens.cs`.
public enum DesignTokens {
    /// A semantic colour, as 0xRRGGBB for each appearance.
    public enum ColorRole: String, CaseIterable, Sendable {
        case canvas, surface, sidebar, raised, hover, selected, divider, border, text, muted
        case accent, primary, primaryHover, onPrimary, active, attention, danger, profile, favorite, critical

        public var rgb: (light: UInt32, dark: UInt32) {
            switch self {
            case .canvas: (0xE9EFF6, 0x101317)
            case .surface: (0xFFFFFF, 0x191C21)
            case .sidebar: (0xF1F5FA, 0x202630)
            case .raised: (0xF5F7FB, 0x262C35)
            case .hover: (0xE6EDF6, 0x303945)
            case .selected: (0xDCEBFF, 0x183B5D)
            case .divider: (0xD0D9E4, 0x3B434F)
            case .border: (0x697787, 0x8593A5)
            case .text: (0x17202E, 0xF1F4F9)
            case .muted: (0x46566B, 0xB2BFCE)
            case .accent: (0x0053AF, 0x79BCFF)
            case .primary: (0x1265CD, 0x1265CD)
            case .primaryHover: (0x095ABF, 0x095ABF)
            case .onPrimary: (0xFFFFFF, 0xFFFFFF)
            case .active: (0x00634B, 0x55E1AF)
            case .attention: (0x824600, 0xFFCA72)
            case .danger: (0xA51D35, 0xFF979C)
            case .profile: (0x6B30A8, 0xCCA3FF)
            case .favorite: (0x844900, 0xFFD372)
            case .critical: (0xB32439, 0xB32439)
            }
        }
    }

    /// Points.
    public static let spacing: [Double] = [4, 8, 12, 16, 20, 24, 32]

    public enum Radius {
        public static let control = 6.0, row = 8.0, surface = 12.0
    }

    public enum Metrics {
        public static let inset = 12.0, roleInset = 28.0, controlMin = 28.0, rowMin = 36.0, detailRowMin = 48.0
        public static let icon = 16.0, focusWidth = 2.0
        public static let panelDefault = (width: 630.0, height: 650.0)
    }

    public enum TypeRole: String, CaseIterable, Sendable {
        case title, section, body, action, detail, caption

        public var style: (size: Double, lineHeight: Double, weight: Double) {
            switch self {
            case .title: (20, 26, 650)
            case .section: (15, 20, 600)
            case .body: (13, 18, 400)
            case .action: (13, 18, 600)
            case .detail: (12, 16, 400)
            case .caption: (11, 15, 600)
            }
        }
    }

    /// Seconds; zero when the system asks for reduced motion.
    public enum Motion {
        public static let feedback = 0.12, transition = 0.16
    }
}
