# Inline Settings in the panel

## Intent
Settings opens as a separate window/dialog today. It should open inside the tray panel instead, so the app stays in one place.

## Design
- Settings is a sidebar destination, like a tenant or a profile. Selecting the sidebar's Settings row highlights it and the main pane shows the settings form, scrolling inside the panel.
- Selecting anything else in the sidebar leaves Settings. No Close button. Not persisted: the panel never reopens on Settings by itself.
- Every other entry point (tray menu, Cmd+, / Ctrl+,, the Manage Profiles link) shows the panel with Settings selected.
- The form's content and behaviour are unchanged (client ID confirmations, hotkey recorder, launch at login, updates, diagnostics).

## Non-goals
- No change to what the settings are. No CLI change (it has no settings UI).

## Approaches
1. **Sidebar destination (chosen).** Fits the existing selection model; sidebar stays visible.
2. Pushed page with a back button over the whole panel. More width for the form, but hides the sidebar and adds a second navigation idea.
3. Keep the window. Rejected: it is what the request replaces.

## How
- macOS: `.settings` case on `PanelSelection` and `PanelContent`; `SettingsView` hosted in the panel's main pane; the `Settings` scene is removed.
- Windows: `SettingsWindow` becomes a UserControl hosted in `PanelView`; `App.OpenSettings()` shows the flyout with Settings selected.

## Known consequence
The panel closes when it loses focus, so switching to the Azure portal mid-setup dismisses Settings (the window used to stay open).
