import SwiftUI
import ElevateCore

struct RouteWindow: View {
    let route: PanelRoute

    var body: some View {
        switch route {
        case .activate(let keys): ActivationView(keys: keys)
        case .runProfile(let id): RunProfileView(profileId: id)
        }
    }
}
