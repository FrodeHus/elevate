import Foundation
import ElevateCore

extension AppModel {
    /// Turns private previews on or off and rebuilds every scheduled alert, so content already
    /// waiting in the schedule follows the new choice even when its time is unchanged.
    func setHideNotificationDetails(_ hide: Bool) {
        settings.hideNotificationDetails = hide
        notifier.setHidesDetails(hide)
        Task { await rescheduleNotifications() }
    }

    /// Reads the system's notification permission again, for Settings after a visit to System Settings.
    func recheckNotificationPermission() async {
        notificationsDenied = await notifier.isDenied()
    }

    /// A click on a role alert. An "expires in 5 minutes" alert (`expectedEnd` set) is checked
    /// against the live assignment first: if that assignment ended, the alert is out of date and
    /// the panel says so instead of opening a form for a same-named role.
    func openRoleAlert(_ key: RoleKey, expectedEnd: Date?) {
        if expectedEnd != nil, ExpiryAlert.isOutdated(current: active[key], now: .now) {
            notice = "\(summaryName(for: key)) in \(tenant(key.tenantKey)?.displayName ?? key.tenantId) has already ended; that alert is out of date. Activate it again from the role list if you still need it."
            if !panelIsOpen { PanelOpener.open() }  // the status item click toggles
            return
        }
        guard role(for: key) != nil else {
            // A role that is not listed (its tenant has not been read yet) has no form to show.
            notice = "\(summaryName(for: key)) is not loaded yet. Open it from the role list once the tenant has refreshed."
            if !panelIsOpen { PanelOpener.open() }  // the status item click toggles
            return
        }
        pendingExtend = key
    }
}
