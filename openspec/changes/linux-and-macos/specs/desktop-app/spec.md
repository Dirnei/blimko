# desktop-app Specification Delta

## ADDED Requirements

### Requirement: Usable without a tray
On a desktop that shows no tray icons, a second start of Blimko SHALL open the window. The window SHALL have all actions of the tray menu except Quit.

#### Scenario: GNOME without an extension
- **WHEN** the window is closed and the user starts Blimko from the application menu
- **THEN** the window opens again

### Requirement: Names of the system
Texts SHALL name the system on which Blimko runs.

#### Scenario: Linux
- **WHEN** the status page is open on Linux
- **THEN** it says "Linux SSH" and does not mention Windows
