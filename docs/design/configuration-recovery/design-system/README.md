# Elevate UI design system · 1.0

Shared design reference for the macOS and Windows desktop apps. Open [Elevate-Design-System.html](Elevate-Design-System.html) locally to inspect the components, switch appearance and copy token names. [tokens.json](tokens.json) contains the machine-readable values. Examples use synthetic data. No external assets, libraries or network access are required.


## Reference this package in an agent brief

> Follow Elevate UI Design System v1.0 for all shared components and interaction states. Read README.md, use the semantic names in tokens.json and check both appearances in Elevate-Design-System.html. Keep platform-native behavior. Report any deviations and the reasons for them.

This is a versioned snapshot. Reference the version explicitly when assigning work. When changing tokens, update the embedded catalogue snapshot and verify that it matches the JSON file.

## What takes precedence

Preserve provider behavior, organizational policy, system accessibility and user preferences. Use this document for shared visuals and interaction defaults. Use feature specifications for workflow details when available. Keep one unified toolbar as specified here. When an older picture omits a scope, a capability restriction or an active selection, follow the written behavior. Review any conflict affecting authorization before shipping.

## Layout and density

- Keep the existing 630 × 650 logical default, remembered user size and platform work-area limits. Respect the current host minimum. Test at 516 × 420, default and 900 wide. Never recompute the host height from scroll content or a lazy list.
- At default size use a roughly 176–192 wide sidebar. Below 600, wrap toolbar controls or offer sidebar collapse. Keep identity and context readable. Let long names wrap before sacrificing action names. Keep primary actions reachable via scrolling at very large text sizes.
- Use 12 horizontal insets, 28 role-leading inset where the status gutter is present, 8 between related controls, 16 between sections, 24 between major regions. Use 4 for icon-to-label gaps. A one-line row starts at 36 and a two-line row at 48. These are minimums. A control has at least 28 logical units of hit height and a visible focus indicator.
- Prefer flat lists with subtle separators and one expanded editor. Use raised surfaces for an editor or summary. Reserve sidebar tint for navigation. Keep text on opaque surfaces. Pin context and actions to the viewport without nested sticky-header feedback. Do not add a card around every item.
- Type tokens are [size, line height, weight]. Use system fonts, tabular countdowns and monospaced identifiers only. Match semantic roles at the user's text scale. Captions are for nonessential metadata. Account, scope and duration need at least detail size. Allow wrapping and localization.

## Color and visual language

| Meaning | Token and symbol | Rule |
| --- | --- | --- |
| Action | primary fill + onPrimary, accent for links and focus | One main commit per form. Resting row buttons remain neutral until hover or focus. |
| Selection | selected + checkbox or navigation marker | A selected row can also be active. Keep both cues. |
| Active | active + check or partial ring and time | Show remaining time in text. Unknown duration has no fabricated ring. |
| Pending or expiring | attention + clock | Say which condition and give a date or time when known. |
| Scheduled or checking | accent + calendar or progress | State the start or explain the check. Avoid implying usable access. |
| Failure | danger + alert | Give the next safe step. Use critical fill for confirmed destructive actions only. |
| Favorite / privileged / profile | favorite star / attention shield / profile bolt | Distinct meanings. A star never replaces a privilege indicator. |

Use semantic colors from tokens.json. Text uses text or muted on surface, sidebar, raised, hover or selected. Use onPrimary on primary, primaryHover and critical. Divider is decorative. Use border for control boundaries. Disabled controls need adjacent explanatory text. Design targets are 4.5:1 for normal text and 3:1 for meaningful graphical boundaries. Recheck actual platform rendering. Honor system high contrast and reduced transparency. Never rely on color alone.

## Components and behaviors

| Component | Required behavior |
| --- | --- |
| Shell | Active access with global count, All tenants, Quick access, Tenants grouped by signed-in account. Keep Add account and Settings reachable. Show a favorite once. |
| Tenant header | Stable monogram, tenant, full account, Packages when available, Select, refresh and More. Show refresh state separately from errors. Keep the context visible on scroll. |
| Browse controls | Persistent search, resource tabs All / Entra / Azure / Groups / Apps, separate Status menu. Azure alone adds a subscription picker. Combine filters, show Clear filters and preserve selection when search changes. |
| Assignment row | Role, typed scope, assignment path when known, requirements and action. Group by account + tenant and subscription. Include the parent path for nested scopes. Disambiguate duplicate labels with identifiers. Active access and browse share the same assignment identity. |
| Row actions | Idle, hover, pressed, focused, disabled and busy states reserve the same width. Use a quiet button at rest, blue on hover, a contrasting focus ring for keyboard, inset feedback while pressed. Keep the button label stable while busy where feasible. Show star on focus or hover, filled when saved. No role context menu or tooltip-dependent action. |
| Selection | Replace row actions with checkboxes. Show an off-view count and Review selection. Save includes active eligible entries, Activate skips them. Count both independently. Give Save priority when all eligible entries are active. |
| Forms | Persistent labels, visible optional/required states, policy-driven fields, help adjacent to errors. Show target above input. Keep entered values on retriable failure. Use labeled Cancel and a precise commit verb. Prevent duplicate submission. |
| Packages | Available, Requested, Assigned, Declined. Use Request, Cancel request or Request again only when allowed. Package delivery is distinct from PIM activation. |
| Account | Lead with the configured permitted sign-in. Alternatives and custom ID forms occupy the same footprint. State limitations before sign-in. Use real configuration and capabilities. |
| Feedback | Distinguish loading, no access, filtered empty, offline, stale, consent blocked and failed. Explain scope and next action. Keep last successful sync time on stale data. Keep critical failures visible until acknowledged. |
| Dialogs | Back preserves drafts. Escape dismisses the nearest transient layer first. Avoid automatic submission on route, refresh or focus change. With a destructive confirmation open, default focus is Cancel. |

## Platform implementation

| Concern | SwiftUI / AppKit | WinUI 3 |
| --- | --- | --- |
| Shared values | Map semantic roles to adaptive asset colors, system fonts and PanelMetrics. | Map roles to ThemeDictionaries and reusable styles, including HighContrast resources. |
| Icons | SF Symbols with explicit accessibility labels | Fluent system icons with automation names |
| Controls | Native Picker, Toggle, Button and DatePicker | Native ComboBox, CheckBox, Button, DatePicker and TimePicker |
| Interaction | Respect VoiceOver, Full Keyboard Access, Reduce Motion and native popover focus | Respect Narrator, keyboard focus visuals, scaling, animation preference and WAM focus return |
| Hosting | Keep ephemeral editor state above lazy rows. Preserve focus after browser sign-in. | Reconcile by stable identity. Preserve focus and scroll anchors when recycling rows. |

Use shared semantics with native geometry. Do not ship the HTML as the production UI. Keep platform window chrome and familiar keyboard conventions. Preserve existing shortcut bindings. Space toggles selection, Enter activates only the intended enabled control and Escape backs out one layer. Never let a keyboard highlight silently retarget after a filter change. Announce status changes once per meaningful transition. Avoid per-second screen reader announcements. Use 120 ms feedback and 160 ms transitions, reduced to zero when requested. Avoid animated window resizing.

## Adoption and quality gates

1. Map tokens into one resource layer per host. Verify dark, light and high contrast before migrating screens. Keep the JSON as the common source. The offline prototype embeds a snapshot for portability.
2. Migrate shared identity headers, status labels, role rows, forms and action footers. Preserve stable IDs, routing, drafts and selection. Avoid simultaneous competing styles in a single workflow.
3. Check the same synthetic data on both platforms at minimum/default/large sizes and enlarged text. Include long names, duplicate names, 100 subscriptions, no assignments, partial failures and lost connectivity.
4. Exercise fast scroll, hover, favorite, secondary click, switch tenant, expand editor, background/foreground, display wake, authentication return and repeated submit. No stalls, jump in window size, accidental requests, lost drafts or focus theft.
5. Capture sanitized screenshots by state and platform. Record keyboard and assistive technology results independently of automated tests. Identify any untested host.

## Elevate artwork

Use the existing blue double-chevron app icon. The catalogue embeds the original `macos/Sources/ElevateApp/Assets.xcassets/AppIcon.appiconset/icon_128.png` from the repository. Use the corresponding packaged asset for each platform and retain the native menu bar template icon. This rule supersedes any substitute branding in earlier mockups. Never redraw the mark.
