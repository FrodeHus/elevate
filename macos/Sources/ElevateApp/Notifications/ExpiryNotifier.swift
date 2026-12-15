import Foundation
import UserNotifications
import ElevateCore

final class ExpiryNotifier: NSObject, ExpiryNotifying, UNUserNotificationCenterDelegate, @unchecked Sendable {
    static let categoryId = "PIMTRAY_EXPIRY"
    static let extendAction = "PIMTRAY_EXTEND"
    static let leadTime: TimeInterval = 5 * 60
    static let expiredCategoryId = "PIMTRAY_EXPIRED"
    static let activateAgainAction = "PIMTRAY_ACTIVATE_AGAIN"
    static let expiredDelay: TimeInterval = 5
    static let packageExpiredCategoryId = "PIMTRAY_PACKAGE_EXPIRED"

    /// Set by the app on launch; receives the role to re-activate.
    @MainActor var onExtend: ((RoleKey) -> Void)?
    /// The notification's Extend button, as against a click on its body.
    @MainActor var onQuickExtend: ((RoleKey) -> Void)?
    /// A click on an approval notification.
    @MainActor var onReview: ((ApprovalKey) -> Void)?
    /// Called when the user has refused notification permission, so the panel can explain the silence.
    @MainActor var onAuthorizationDenied: (() -> Void)?
    /// Access package end dates, re-added after every `reschedule` (which clears the center).
    private let packageExpiries = PackageExpiryStore()

    override init() {
        super.init()
        let center = UNUserNotificationCenter.current()
        center.delegate = self
        let extend = UNNotificationAction(identifier: Self.extendAction, title: "Extend", options: [.foreground])
        let again = UNNotificationAction(identifier: Self.activateAgainAction, title: "Activate again", options: [.foreground])
        center.setNotificationCategories([
            UNNotificationCategory(identifier: Self.categoryId, actions: [extend], intentIdentifiers: []),
            UNNotificationCategory(identifier: Self.expiredCategoryId, actions: [again], intentIdentifiers: []),
            UNNotificationCategory(identifier: Self.packageExpiredCategoryId, actions: [], intentIdentifiers: []),
        ])
        center.requestAuthorization(options: [.alert, .sound]) { [weak self] granted, _ in
            guard !granted else { return }
            Task { @MainActor in self?.onAuthorizationDenied?() }
        }
    }

    func reschedule(assignments: [ActiveAssignment], names: [RoleKey: String], tenantNames: [TenantKey: String]) async {
        let center = UNUserNotificationCenter.current()
        center.removeAllPendingNotificationRequests()
        for a in assignments where a.status == .active {
            guard let end = a.endDateTime else { continue }
            let assignmentId = a.assignmentId ?? UUID().uuidString
            let name = names[a.roleKey] ?? "PIM role"
            let tenant = tenantNames[a.roleKey.tenantKey] ?? a.roleKey.tenantId
            await add(
                center,
                id: "expiry-" + assignmentId,
                title: "\(name) expires in 5 minutes",
                body: "Tenant \(tenant)",
                category: Self.categoryId,
                key: a.roleKey,
                at: end.addingTimeInterval(-Self.leadTime)
            )
            await add(
                center,
                id: "expired-" + assignmentId,
                title: "\(name) expired",
                body: "Tenant \(tenant)",
                category: Self.expiredCategoryId,
                key: a.roleKey,
                at: end.addingTimeInterval(Self.expiredDelay)
            )
        }
        for e in await packageExpiries.all() { await addPackageExpiry(center, e) }
    }

    func setPackageExpiries(_ expiries: [PackageExpiry]) async {
        let previous = await packageExpiries.replace(expiries)
        let center = UNUserNotificationCenter.current()
        let stale = Self.staleIds(previous: previous.map(\.id), current: expiries.map(\.id))
        if !stale.isEmpty {
            center.removePendingNotificationRequests(withIdentifiers: stale.map { "package-expired-" + $0 })
        }
        for e in expiries { await addPackageExpiry(center, e) }
    }

    /// The ids present in `previous` but not `current`: the notifications that must be cancelled
    /// because their assignment disappeared (e.g. the access package was revoked).
    static func staleIds(previous: [String], current: [String]) -> [String] {
        let currentSet = Set(current)
        return previous.filter { !currentSet.contains($0) }
    }

    private func addPackageExpiry(_ center: UNUserNotificationCenter, _ e: PackageExpiry) async {
        let delay = e.at.addingTimeInterval(Self.expiredDelay).timeIntervalSinceNow
        guard delay > 1 else { return }
        let content = UNMutableNotificationContent()
        content.title = "\(e.packageName) expired"
        content.body = "Access package in \(e.tenantName)"
        content.categoryIdentifier = Self.packageExpiredCategoryId
        content.sound = .default
        let trigger = UNTimeIntervalNotificationTrigger(timeInterval: delay, repeats: false)
        try? await center.add(UNNotificationRequest(identifier: "package-expired-" + e.id, content: content, trigger: trigger))
    }

    /// Immediate, untriggered notification reporting the outcome of a quick activation.
    func notify(title: String, body: String) async { await post(title: title, body: body) }

    func notifyApproval(title: String, body: String, request: ApprovalKey) async {
        let data = try? JSONEncoder().encode(request)
        await post(title: title, body: body, userInfo: data.map { ["approval": String(decoding: $0, as: UTF8.self)] } ?? [:])
    }

    private func post(title: String, body: String, userInfo: [String: String] = [:]) async {
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.userInfo = userInfo
        content.sound = .default
        let request = UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil)
        try? await UNUserNotificationCenter.current().add(request)
    }

    private func add(_ center: UNUserNotificationCenter, id: String, title: String, body: String, category: String, key: RoleKey, at fireAt: Date) async {
        let delay = fireAt.timeIntervalSinceNow
        guard delay > 1 else { return }
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.categoryIdentifier = category
        content.sound = .default
        if let data = try? JSONEncoder().encode(key) { content.userInfo = ["roleKey": String(decoding: data, as: UTF8.self)] }
        let trigger = UNTimeIntervalNotificationTrigger(timeInterval: delay, repeats: false)
        try? await center.add(UNNotificationRequest(identifier: id, content: content, trigger: trigger))
    }

    func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse) async {
        if response.actionIdentifier == UNNotificationDefaultActionIdentifier,
           let json = response.notification.request.content.userInfo["approval"] as? String,
           let key = try? JSONDecoder().decode(ApprovalKey.self, from: Data(json.utf8)) {
            await MainActor.run { onReview?(key) }
            return
        }
        guard response.actionIdentifier == Self.extendAction || response.actionIdentifier == Self.activateAgainAction || response.actionIdentifier == UNNotificationDefaultActionIdentifier,
              let json = response.notification.request.content.userInfo["roleKey"] as? String,
              let key = try? JSONDecoder().decode(RoleKey.self, from: Data(json.utf8)) else { return }
        let quick = response.actionIdentifier == Self.extendAction
        await MainActor.run { (quick ? onQuickExtend ?? onExtend : onExtend)?(key) }
    }

    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification) async -> UNNotificationPresentationOptions {
        [.banner, .sound]
    }
}

/// Serialises access to the package expiry list from the notifier's nonisolated methods.
private actor PackageExpiryStore {
    private var items: [PackageExpiry] = []
    /// Replaces the stored list and returns what it held before, so the caller can cancel
    /// notifications for ids that dropped out.
    @discardableResult
    func replace(_ new: [PackageExpiry]) -> [PackageExpiry] {
        let previous = items
        items = new
        return previous
    }
    func all() -> [PackageExpiry] { items }
}
