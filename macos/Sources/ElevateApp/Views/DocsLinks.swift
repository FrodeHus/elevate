import SwiftUI

/// The user guides on GitHub that the setup panel and Settings point to.
enum DocsLinks {
    static let gettingStarted = URL(string: "https://github.com/FrodeHus/elevate/blob/main/docs/getting-started.md#2-choose-how-to-sign-in")!
    static let appRegistration = URL(string: "https://github.com/FrodeHus/elevate/blob/main/docs/entra-app-registration.md")!
    static let website = URL(string: "https://frodehus.github.io/elevate/")!
    static let repository = URL(string: "https://github.com/FrodeHus/elevate")!
    static let releases = URL(string: "https://github.com/FrodeHus/elevate/releases")!
    static let issues = URL(string: "https://github.com/FrodeHus/elevate/issues")!
    static let license = URL(string: "https://github.com/FrodeHus/elevate/blob/main/LICENSE")!
}

/// A caption-sized row of the two guide links, separated by a middle dot.
struct DocsLinksRow: View {
    var body: some View {
        HStack(spacing: 4) {
            Link("Getting started", destination: DocsLinks.gettingStarted)
            Text("·").foregroundStyle(.tertiary)
            Link("App registration guide", destination: DocsLinks.appRegistration)
        }
        .font(.caption)
    }
}

/// The About section's links: where Elevate lives and where to report a problem.
struct AboutLinksRow: View {
    var body: some View {
        HStack(spacing: 4) {
            Link("Website", destination: DocsLinks.website)
            Text("·").foregroundStyle(.tertiary)
            Link("GitHub", destination: DocsLinks.repository)
            Text("·").foregroundStyle(.tertiary)
            Link("Report an issue", destination: DocsLinks.issues)
            Text("·").foregroundStyle(.tertiary)
            Link("License", destination: DocsLinks.license)
        }
        .font(.caption)
    }
}
