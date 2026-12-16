import Foundation

/// A requested start chosen as a local wall-clock time. A time the clock change skips, or one it
/// repeats, is refused until another is chosen: the form must not guess which instant was meant.
public enum LocalStart {
    public static let skipped = "That local time is skipped when the clocks change. Choose another start."
    public static let repeated = "That local time occurs twice when the clocks change. Choose another start."

    /// Why the wall clock `date` shows in `zone` names no single instant; nil when it does.
    /// A date picker resolves a repeated time to one of its instants without saying so.
    public static func problem(_ date: Date, in zone: TimeZone = .current) -> String? {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        return problem(calendar.dateComponents([.year, .month, .day, .hour, .minute], from: date), in: zone)
    }

    /// Why the wall-clock `local` names no single instant in `zone`; nil when it does.
    public static func problem(_ local: DateComponents, in zone: TimeZone) -> String? {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        let fields: Set<Calendar.Component> = [.year, .month, .day, .hour, .minute]
        guard let instant = calendar.date(from: local) else { return nil }
        // Foundation moves a skipped time past the gap, so it no longer reads back as chosen.
        if fields.contains(where: { field in local.value(for: field).map { $0 != calendar.component(field, from: instant) } ?? false }) {
            return skipped
        }
        // Repeated: under a neighbouring offset the same wall clock is another, real instant.
        let offset = zone.secondsFromGMT(for: instant)
        for neighbour in [instant.addingTimeInterval(-3 * 3600), instant.addingTimeInterval(3 * 3600)] {
            let other = zone.secondsFromGMT(for: neighbour)
            guard other != offset else { continue }
            let twin = instant.addingTimeInterval(TimeInterval(offset - other))
            if zone.secondsFromGMT(for: twin) == other { return repeated }
        }
        return nil
    }
}
