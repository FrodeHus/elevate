import Foundation
import os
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
    /// Private previews carry no quick action: the body click opens Elevate.
    static let privateCategoryId = "PIMTRAY_PRIVATE"

    /// Set by the app on launch; receives the role and, for an "expires in 5 minutes" alert, the
    /// end time and assignment it announced, so an outdated alert can be recognised before anything opens.
    @MainActor var onExtend: ((RoleKey, Date?, String?) -> Void)?
    /// A click on an approval notification.
    @MainActor var onReview: ((ApprovalKey) -> Void)?
    /// Called when the user has refused notification permission, so the panel can explain the silence.
    @MainActor var onAuthorizationDenied: (() -> Void)?
    /// Access package end dates, re-added after every `reschedule` (which clears the center).
    private let packageExpiries = PackageExpiryStore()
    private let hidesDetails = OSAllocatedUnfairLock(initialState: false)
    /// Set by `removeAll()`: a late reschedule from before a reset must not bring alerts back.
    private let closed = OSAllocatedUnfairLock(initialState: false)
    private var isClosed: Bool { closed.withLock { $0 } }

    func removeAll() async {
        closed.withLock { $0 = true }
        _ = await packageExpiries.replace([])
        let center = UNUserNotificationCenter.current()
        center.removeAllPendingNotificationRequests()
        center.removeAllDeliveredNotifications()
    }

    func setHidesDetails(_ hide: Bool) {
        hidesDetails.withLock { $0 = hide }
        // Alerts already in Notification Center keep the text they were posted with; take them away.
        if hide { UNUserNotificationCenter.current().removeAllDeliveredNotifications() }
    }

    /// Whether the user refused (or later turned off) Elevate's notifications.
    func isDenied() async -> Bool {
        await UNUserNotificationCenter.current().notificationSettings().authorizationStatus == .denied
    }
    private var isPrivate: Bool { hidesDetails.withLock { $0 } }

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
            UNNotificationCategory(identifier: Self.privateCategoryId, actions: [], intentIdentifiers: []),
        ])
        center.requestAuthorization(options: [.alert, .sound]) { [weak self] granted, _ in
            guard !granted else { return }
            Task { @MainActor in self?.onAuthorizationDenied?() }
        }
    }

    func reschedule(assignments: [ActiveAssignment], names: [RoleKey: String], tenantNames: [TenantKey: String]) async {
        guard !isClosed else { return }
        let center = UNUserNotificationCenter.current()
        center.removeAllPendingNotificationRequests()
        for a in assignments where a.status == .active {
            guard let end = a.endDateTime else { continue }
            let assignmentId = ExpiryAlert.identity(of: a)
            let name = names[a.roleKey] ?? "PIM role"
            let tenant = tenantNames[a.roleKey.tenantKey] ?? a.roleKey.tenantId
            let hide = isPrivate
            await add(
                center,
                id: "expiry-" + assignmentId,
                title: hide ? ExpiryAlert.privateWarningTitle : "\(name) expires in 5 minutes",
                body: hide ? ExpiryAlert.privateBody : "Tenant \(tenant)",
                category: hide ? Self.privateCategoryId : Self.categoryId,
                key: a.roleKey,
                assignment: assignmentId,
                expectedEnd: end,
                at: end.addingTimeInterval(-Self.leadTime)
            )
            await add(
                center,
                id: "expired-" + assignmentId,
                title: hide ? ExpiryAlert.privateExpiredTitle : "\(name) expired",
                body: hide ? ExpiryAlert.privateBody : "Tenant \(tenant)",
                category: hide ? Self.privateCategoryId : Self.expiredCategoryId,
                key: a.roleKey,
                assignment: assignmentId,
                expectedEnd: nil,
                at: end.addingTimeInterval(Self.expiredDelay)
            )
        }
        for e in await packageExpiries.all() { await addPackageExpiry(center, e) }
    }

    func setPackageExpiries(_ expiries: [PackageExpiry]) async {
        guard !isClosed else { return }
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
        guard delay > 1, !isClosed else { return }
        let content = UNMutableNotificationContent()
        let hide = isPrivate
        content.title = hide ? ExpiryAlert.privatePackageTitle : "\(e.packageName) expired"
        content.body = hide ? ExpiryAlert.privateBody : "Access package in \(e.tenantName)"
        content.categoryIdentifier = hide ? Self.privateCategoryId : Self.packageExpiredCategoryId
        content.sound = .default
        let trigger = UNTimeIntervalNotificationTrigger(timeInterval: delay, repeats: false)
        try? await center.add(UNNotificationRequest(identifier: "package-expired-" + e.id, content: content, trigger: trigger))
    }

    /// Immediate, untriggered notification reporting the outcome of a quick activation.
    func notify(title: String, body: String) async { await post(title: title, body: body, privateTitle: ExpiryAlert.privateUpdateTitle) }

    func notifyApproval(title: String, body: String, request: ApprovalKey) async {
        let data = try? JSONEncoder().encode(request)
        await post(title: title, body: body, privateTitle: "Approval requested",
                   userInfo: data.map { ["approval": String(decoding: $0, as: UTF8.self)] } ?? [:])
    }

    private func post(title: String, body: String, privateTitle: String, userInfo: [String: String] = [:]) async {
        guard !isClosed else { return }
        let content = UNMutableNotificationContent()
        let hide = isPrivate
        content.title = hide ? privateTitle : title
        content.body = hide ? ExpiryAlert.privateBody : body
        content.userInfo = userInfo
        content.sound = .default
        let request = UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil)
        try? await UNUserNotificationCenter.current().add(request)
    }

    private func add(_ center: UNUserNotificationCenter, id: String, title: String, body: String, category: String, key: RoleKey, assignment: String, expectedEnd: Date?, at fireAt: Date) async {
        let delay = fireAt.timeIntervalSinceNow
        guard delay > 1, !isClosed else { return }
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.categoryIdentifier = category
        content.sound = .default
        var info: [String: Any] = [:]
        if let data = try? JSONEncoder().encode(key) { info["roleKey"] = String(decoding: data, as: UTF8.self) }
        info["assignment"] = assignment
        if let expectedEnd { info["expectedEnd"] = expectedEnd.timeIntervalSince1970 }
        content.userInfo = info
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
        let expectedEnd = (response.notification.request.content.userInfo["expectedEnd"] as? Double).map(Date.init(timeIntervalSince1970:))
        let assignment = response.notification.request.content.userInfo["assignment"] as? String
        await MainActor.run { onExtend?(key, expectedEnd, assignment) }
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
