import Foundation
import SwiftUI
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct ThemeSettingsTests {
    private func freshDefaults() -> (UserDefaults, String) {
        let suite = "elevate-theme-\(UUID().uuidString)"
        return (UserDefaults(suiteName: suite)!, suite)
    }

    /// Every saved theme and appearance, including values this version does not know.
    @Test func policyCoversEveryCombination() {
        var count = 0
        for theme in [nil, "system", "light", "dark", "liquidGlass", "neumorphism", "invalid"] as [String?] {
            for neo in [nil, "system", "light", "dark", "invalid"] as [String?] {
                let policy = ThemePolicy(
                    theme: theme.flatMap(ElevateTheme.init(rawValue:)) ?? .system,
                    neumorphismAppearance: neo.flatMap(ThemeAppearance.init(rawValue:)) ?? .system)
                #expect((policy.style == .neumorphism) == (theme == "neumorphism"))
                let value = theme == "neumorphism" ? neo : theme
                let expected: ColorScheme? = value == "light" ? .light : value == "dark" ? .dark : nil
                #expect(policy.colorScheme == expected)
                count += 1
            }
        }
        #expect(count == 35)
    }

    @Test func absentOrInvalidValuesFollowTheSystemAndLeaveOtherSettingsAlone() {
        let (defaults, suite) = freshDefaults()
        defer { defaults.removePersistentDomain(forName: suite) }
        defaults.set(745, forKey: AppSettings.panelWidthKey)
        defaults.set("liquidGlass", forKey: AppSettings.themeKey)   // dropped before release
        defaults.set("bright", forKey: AppSettings.neumorphismAppearanceKey)
        let settings = AppSettings(defaults: defaults, managed: .none)
        #expect(settings.theme == .system && settings.neumorphismAppearance == .system)
        #expect(settings.panelWidth == 745)
        #expect(settings.themePolicy.colorScheme == nil)
        // Reading never rewrites what is stored.
        #expect(defaults.string(forKey: AppSettings.themeKey) == "liquidGlass")
        #expect(AppSettings(defaults: freshDefaults().0, managed: .none).theme == .system)
    }

    @Test func neumorphismRemembersItsOwnAppearance() {
        let (defaults, suite) = freshDefaults()
        defer { defaults.removePersistentDomain(forName: suite) }
        let settings = AppSettings(defaults: defaults, managed: .none)
        // Neumorphism Dark, then Light, then Neumorphism again: dark Neumorphism.
        settings.theme = .neumorphism
        settings.neumorphismAppearance = .dark
        settings.theme = .light
        #expect(settings.themePolicy.colorScheme == .light && settings.themePolicy.style == .standard)
        settings.theme = .neumorphism
        #expect(settings.themePolicy.colorScheme == .dark && settings.themePolicy.style == .neumorphism)
        // Follow system brings the standard layout back and hands appearance to macOS.
        settings.theme = .system
        #expect(settings.themePolicy.colorScheme == nil && settings.themePolicy.style == .standard)

        settings.theme = .neumorphism
        let relaunched = AppSettings(defaults: defaults, managed: .none)
        #expect(relaunched.theme == .neumorphism && relaunched.neumorphismAppearance == .dark)
        #expect(defaults.string(forKey: AppSettings.themeKey) == "neumorphism")
    }

    @Test func resetClearsEveryThemeValue() {
        let (defaults, suite) = freshDefaults()
        defer { defaults.removePersistentDomain(forName: suite) }
        let settings = AppSettings(defaults: defaults, managed: .none)
        settings.theme = .neumorphism
        settings.neumorphismAppearance = .light
        #expect(settings.removeOwnedKeys().isEmpty)
        let fresh = AppSettings(defaults: defaults, managed: .none)
        #expect(fresh.theme == .system && fresh.neumorphismAppearance == .system)
    }

    @Test func clearCacheKeepsTheTheme() async {
        let model = await makeModel()
        defer { cleanup(model) }
        model.settings.theme = .neumorphism
        model.settings.neumorphismAppearance = .dark
        await model.clearCache()
        let reread = AppSettings(defaults: model.settings.defaults, managed: .none)
        #expect(reread.theme == .neumorphism && reread.neumorphismAppearance == .dark)
    }
}
