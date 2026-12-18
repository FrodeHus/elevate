import SwiftUI
import ElevateCore

struct RouteWindow: View {
    @Environment(AppModel.self) private var model
    let route: PanelRoute

    var body: some View {
        page.elevateTheme(model.settings.themePolicy)
    }

    @ViewBuilder private var page: some View {
        // A form from before a reset must not act on anything: everything it shows is being removed.
        if model.resetPhase != nil {
            Text("Resetting Elevate…").padding(24)
        } else {
            content
        }
    }

    @ViewBuilder private var content: some View {
        switch route {
        case .activate(let keys): ActivationView(keys: keys)
        case .runProfile(let id): RunProfileView(profileId: id)
        }
    }
}
