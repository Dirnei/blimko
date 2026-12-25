# desktop-app Specification

## Purpose

Shows at a glance whether SSH with the YubiKey works and lets the user act when it does not. The look follows `docs/mockups/app.html`.

## Requirements

### Requirement: Mood in the tray
The tray icon SHALL show one of these states, the first that applies: waiting for you, asleep (bridge or gpg-agent not working), YubiKey missing, calm. It MUST NOT blink or animate.

#### Scenario: Key unplugged
- **WHEN** the YubiKey is unplugged
- **THEN** the icon shows the missing state within 5 seconds

#### Scenario: Two states at once
- **WHEN** a request is waiting and gpg-agent is not answering
- **THEN** the icon shows waiting for you

### Requirement: Meaning without the picture
The tray tooltip and the window SHALL state the same condition in words.

#### Scenario: Tooltip
- **WHEN** the YubiKey is missing and the user points at the icon
- **THEN** the tooltip says that the YubiKey was not found

### Requirement: Status without side effects
Showing the status MUST NOT cause a PIN prompt or a request to the YubiKey.

#### Scenario: Window open
- **WHEN** the window stays open for an hour without SSH use
- **THEN** no request is sent to the YubiKey

### Requirement: Status page
The window SHALL show the state of YubiKey, GPG agent, Windows SSH and each switched-on WSL system, and offer the fitting action when something is wrong.

#### Scenario: Agent stuck
- **WHEN** gpg-agent does not answer
- **THEN** the page says so and offers "Fix it"

### Requirement: Activity page
The window SHALL list recent requests, newest first, and offer to open the log and to copy a diagnosis.

#### Scenario: New login
- **WHEN** a login finishes while the page is open
- **THEN** it appears at the top without a reload

### Requirement: Settings page
The window SHALL let the user change start with Windows, notifications and each WSL system. Changes SHALL take effect without a restart.

#### Scenario: Notifications off
- **WHEN** the user switches notifications off
- **THEN** no further notification appears

### Requirement: Tray menu
The tray menu SHALL offer Open Blimko, Activity, Restart GPG agent, Settings and Quit. Closing the window SHALL keep Blimko running.

#### Scenario: Close window
- **WHEN** the user closes the window
- **THEN** the tray icon stays and SSH keeps working

### Requirement: Notifications
Blimko SHALL notify the user when a request failed because the YubiKey is missing or a repair did not help, at most once per incident.

#### Scenario: Several failures
- **WHEN** three logins fail while the YubiKey is unplugged
- **THEN** one notification appears

### Requirement: Accessible and theme aware
The window SHALL follow the Windows light or dark theme and be fully usable by keyboard and screen reader. Tray icons SHALL be readable on light and dark taskbars.

#### Scenario: Dark theme
- **WHEN** Windows uses the dark theme
- **THEN** window and tray icon are clearly readable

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

### Requirement: Menu bar icon like the system's
On macOS the tray icon SHALL be a monochrome template image that the system draws in the color of the other menu bar icons, and every state SHALL stay recognizable by its shape alone.

#### Scenario: Dark menu bar
- **WHEN** the menu bar is dark
- **THEN** the icon is drawn in white like the icons beside it

#### Scenario: Waiting without color
- **WHEN** a request is waiting for a touch
- **THEN** the icon's shape differs from the calm one
