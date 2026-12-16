import Foundation
import Testing
import ElevateCore
@testable import Elevate

@MainActor
struct AppModelUpdatesTests {
    @Test func thePanelWidthIsRememberedAndClamped() {
        let defaults = UserDefaults(suiteName: "elevate-tests-\(UUID().uuidString)")!
        let settings = AppSettings(defaults: defaults, managed: .none)
        #expect(settings.panelWidth == 630)
        settings.panelWidth = 700
        #expect(AppSettings(defaults: defaults, managed: .none).panelWidth == 700)
        settings.panelWidth = 5000
        #expect(settings.panelWidth == AppSettings.panelWidthRange.upperBound)
        settings.panelWidth = 10
        #expect(AppSettings(defaults: defaults, managed: .none).panelWidth == AppSettings.panelWidthRange.lowerBound)
    }

    @Test func panelHeightPersistsIndependentlyOfScreenSize() {
        let suite = "panel-size-\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        defaults.set(745, forKey: AppSettings.panelWidthKey)
        let settings = AppSettings(defaults: defaults, managed: ManagedConfiguration.none)
        #expect(settings.panelWidth == 745)
        #expect(settings.panelHeight == 650)
        settings.panelHeight = 930
        #expect(AppSettings.fittedPanelHeight(settings.panelHeight, visibleHeight: 800) == 680)
        #expect(AppSettings.fittedPanelHeight(settings.panelHeight, visibleHeight: 1200) == 930)
        #expect(AppSettings.fittedPanelHeight(650, visibleHeight: 450) == 382)
        #expect(AppSettings(defaults: defaults, managed: ManagedConfiguration.none).panelHeight == 930)
        settings.panelHeight = 20
        #expect(settings.panelHeight == 420)
        #expect(AppSettings(defaults: defaults, managed: ManagedConfiguration.none).panelHeight == 420)
    }

    @Test func automaticCheckIsThrottledToOnceADay() async {
        let http = StubHTTPClient()
        await http.on("GET", "api.github.com", status: 404)
        // Online, so only the 24 h throttle can hold the check back. The timestamp is set before
        // bootstrap because bootstrap fires an automatic check of its own.
        let settings = makeSettings()
        settings.lastUpdateCheck = .now
        let model = await makeModel(http: http, online: true, settings: settings)

        await model.checkForUpdates()

        #expect(await http.requests(matching: "api.github.com").isEmpty)
        #expect(model.updateCheckMessage == nil)
        cleanup(model)
    }

    @Test func forcedCheckAsksGitHubEvenWhenThrottledAndReportsNoReleases() async {
        let http = StubHTTPClient()
        await http.on("GET", "api.github.com", status: 404)
        let model = await makeModel(http: http)
        model.settings.lastUpdateCheck = .now

        await model.checkForUpdates(force: true)

        let requests = await http.requests(matching: "api.github.com")
        #expect(requests.count == 1)
        #expect(requests.first?.url == UpdateChecker.latestReleaseURL)
        #expect(requests.first?.headers["Accept"] == "application/vnd.github+json")
        #expect(requests.first?.headers["User-Agent"] == "Elevate")
        // 404 is "no release published yet", not a failure.
        #expect(model.updateCheckMessage == "No releases yet")
        #expect(model.updateAvailable == nil)
        cleanup(model)
    }

    @Test func aNewerReleaseRaisesTheBannerUntilItIsDismissed() async {
        let http = StubHTTPClient()
        let body = Data(#"{"tag_name":"v999.0.0","html_url":"https://example.com/release"}"#.utf8)
        await http.on("GET", "api.github.com", status: 200, body: body)
        let model = await makeModel(http: http)

        await model.checkForUpdates(force: true)

        #expect(model.updateCheckMessage == "Elevate 999.0.0 is available")
        #expect(model.updateAvailable?.version == "999.0.0")

        model.dismissUpdate()
        #expect(model.updateAvailable == nil)
        #expect(model.settings.dismissedUpdateVersion == "999.0.0")
        cleanup(model)
    }

    /// One global banner at a time: startup failure, offline, sign-in needed, then update.
    @Test func onlyOneGlobalBannerShowsInPriorityOrder() {
        let update = (version: "9.9.9", url: URL(string: "https://example.com")!)
        func banner(startup: Bool = false, online: Bool = true, notice: String? = nil, signIn: Bool = false) -> AppModel.GlobalBanner? {
            AppModel.globalBanner(startupFailed: startup, online: online, notice: notice, isSignInReminder: signIn, update: update)
        }
        #expect(banner() == .update(version: "9.9.9", url: update.url))
        #expect(banner(online: false) == nil)
        #expect(banner(startup: true) == nil)
        #expect(banner(notice: "Sign in", signIn: true) == .notice("Sign in"))
        #expect(banner(online: false, notice: "Sign in", signIn: true) == nil)
        #expect(banner(startup: true, notice: "Sign in", signIn: true) == nil)
        // Any other notice is feedback the user must see, whatever else is going on.
        #expect(banner(online: false, notice: "Could not save") == .notice("Could not save"))
    }
}
