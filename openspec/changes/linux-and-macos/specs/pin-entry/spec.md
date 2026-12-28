# pin-entry Specification Delta

## ADDED Requirements

### Requirement: PIN window on Linux and macOS
All requirements for Blimko's PIN window SHALL also apply on Linux and macOS. If the system decides which window gets the focus, the window SHALL be visible above other windows.

#### Scenario: Login on Linux
- **WHEN** `ssh` needs the PIN and Blimko's PIN window is switched on
- **THEN** the window names `ssh` and the server, and the login succeeds after the user enters the PIN

#### Scenario: No graphical session
- **WHEN** gpg-agent needs the PIN and there is no display
- **THEN** the original PIN program asks for it

### Requirement: Prompts reach the current desktop
On Linux a PIN prompt SHALL open on the desktop of the last sign-in, also after a restart of gpg-agent.

#### Scenario: Agent started before the desktop
- **WHEN** gpg-agent started before the desktop and SSH needs the PIN
- **THEN** the PIN window opens on the desktop
