# desktop-app Specification Delta

## ADDED Requirements

### Requirement: Usable without a tray
On a desktop that shows no tray icons, starting Blimko again SHALL open the window, and all actions of the tray menu except Quit SHALL be reachable in the window.

#### Scenario: GNOME without an extension
- **WHEN** the window was closed and the user starts Blimko from the application menu
- **THEN** the window opens again

### Requirement: Names of the system
Texts SHALL name the system Blimko runs on.

#### Scenario: Linux
- **WHEN** the status page is open on Linux
- **THEN** it says "Linux SSH" and does not mention Windows
