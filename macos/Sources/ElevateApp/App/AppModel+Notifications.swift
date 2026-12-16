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
    /// against the assignment it announced first: if that assignment ended, the alert is out of date
    /// and the panel says so instead of opening a form for a same-named role. Before the tenant has
    /// been read this session nothing is known to have ended, so the alert waits for that read.
    /// `assignment` is nil for alerts posted before it was carried; those check the role as a whole.
    func openRoleAlert(_ key: RoleKey, expectedEnd: Date?, assignment: String? = nil) {
        guard resetPhase == nil else { return }   // an alert from before a reset opens nothing
        if expectedEnd != nil, rolesReadAt[key.tenantKey] == nil {
            pendingRoleAlert = (key, expectedEnd, assignment)
            if !panelIsOpen { PanelOpener.open() }  // the status item click toggles
            return
        }
        let current = if let assignment { active.instances(for: key).first { ExpiryAlert.identity(of: $0) == assignment } } else { active[key] }
        if expectedEnd != nil, ExpiryAlert.isOutdated(current: current, now: .now) {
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

    /// The tenant's first read this session landed: answer an alert that was waiting for it.
    func resolvePendingRoleAlert(_ tenant: TenantKey) {
        guard let alert = pendingRoleAlert, alert.key.tenantKey == tenant, rolesReadAt[tenant] != nil else { return }
        pendingRoleAlert = nil
        openRoleAlert(alert.key, expectedEnd: alert.expectedEnd, assignment: alert.assignment)
    }
}
