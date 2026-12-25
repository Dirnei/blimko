# desktop-app Specification Delta

## ADDED Requirements

### Requirement: Menu bar icon like the system's
On macOS the tray icon SHALL be a monochrome template image that the system draws in the color of the other menu bar icons, and every state SHALL stay recognizable by its shape alone.

#### Scenario: Dark menu bar
- **WHEN** the menu bar is dark
- **THEN** the icon is drawn in white like the icons beside it

#### Scenario: Waiting without color
- **WHEN** a request is waiting for a touch
- **THEN** the icon's shape differs from the calm one
