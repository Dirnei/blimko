# pin-entry Specification Delta

## ADDED Requirements

### Requirement: PIN window on Linux and macOS
All requirements for Blimko's PIN window SHALL also hold on Linux and macOS. Where the system decides which window gets the focus, the window SHALL at least be visible above others.

#### Scenario: Login on Linux
- **WHEN** `ssh` needs the PIN and Blimko's PIN window is switched on
- **THEN** the window names `ssh` and the server, and the login succeeds after the PIN was entered

#### Scenario: No graphical session
- **WHEN** the PIN is needed and no display can be reached
- **THEN** the original PIN program is used

### Requirement: Prompts reach the current desktop
On Linux a PIN prompt SHALL open on the desktop the user signed in to last, also after gpg-agent was restarted.

#### Scenario: Agent started before the desktop
- **WHEN** gpg-agent was started before the desktop and SSH needs the PIN
- **THEN** the PIN window opens on the desktop
