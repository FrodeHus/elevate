import Testing
import Foundation
@testable import ElevateCore

/// The Swift constants are a copy of tokens.json: this is what keeps them one.
@Suite struct DesignTokensTests {
    let json: [String: Any]

    init() throws {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        let data = try Data(contentsOf: root.appendingPathComponent("docs/design/Elevate-UI-Design-System-v1.0/tokens.json"))
        json = try #require(JSONSerialization.jsonObject(with: data) as? [String: Any])
    }

    private func hex(_ value: UInt32) -> String { String(format: "#%06X", value) }

    @Test func coloursMatchBothThemes() throws {
        let themes = try #require(json["themes"] as? [String: [String: String]])
        let light = try #require(themes["light"]), dark = try #require(themes["dark"])
        #expect(Set(light.keys) == Set(DesignTokens.ColorRole.allCases.map(\.rawValue)))
        #expect(Set(dark.keys) == Set(light.keys))
        for role in DesignTokens.ColorRole.allCases {
            #expect(hex(role.rgb.light) == light[role.rawValue], "light \(role.rawValue)")
            #expect(hex(role.rgb.dark) == dark[role.rawValue], "dark \(role.rawValue)")
        }
    }

    @Test func numbersMatch() throws {
        #expect(json["version"] as? String == "1.0")
        #expect(json["spacing"] as? [Double] == DesignTokens.spacing)
        #expect(json["radius"] as? [String: Double] == ["control": DesignTokens.Radius.control, "row": DesignTokens.Radius.row, "surface": DesignTokens.Radius.surface])
        #expect(json["motionMs"] as? [String: Double] == ["feedback": DesignTokens.Motion.feedback * 1000, "transition": DesignTokens.Motion.transition * 1000, "reduced": 0])

        let metrics = try #require(json["metrics"] as? [String: Any])
        let m = DesignTokens.Metrics.self
        let scalars = ["inset": m.inset, "roleInset": m.roleInset, "controlMin": m.controlMin, "rowMin": m.rowMin, "detailRowMin": m.detailRowMin, "icon": m.icon, "focusWidth": m.focusWidth]
        #expect(metrics.count == scalars.count + 1)
        for (name, value) in scalars { #expect(metrics[name] as? Double == value, "\(name)") }
        #expect(metrics["panelDefault"] as? [Double] == [m.panelDefault.width, m.panelDefault.height])

        let type = try #require(json["type"] as? [String: [Double]])
        #expect(Set(type.keys) == Set(DesignTokens.TypeRole.allCases.map(\.rawValue)))
        for role in DesignTokens.TypeRole.allCases {
            #expect(type[role.rawValue] == [role.style.size, role.style.lineHeight, role.style.weight], "\(role.rawValue)")
        }
    }
}
