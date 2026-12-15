/// The bulk selection in numbers: what is checked, how much of it the search or filters keep out
/// of view, and how much a bulk activation would act on (the rest is already active or on its way).
struct SelectionSummary: Equatable {
    var selected: Int
    var hidden: Int
    var ready: Int

    var text: String {
        hidden > 0 ? "\(selected) selected · \(hidden) hidden · \(ready) ready" : "\(selected) selected · \(ready) ready"
    }
}
