# desktop-app Specification Delta

## ADDED Requirements

### Requirement: Quick window
The window SHALL be visible within 2 seconds after the user starts Blimko or clicks its tray icon.

#### Scenario: Start from the Start menu
- **WHEN** the user starts Blimko from the Start menu
- **THEN** the window with the current state is visible within 2 seconds

### Requirement: From notification to window
A click on a notification SHALL open the status page.

#### Scenario: Missing key
- **WHEN** the user clicks the notification that the YubiKey is missing
- **THEN** the window opens on the status page
