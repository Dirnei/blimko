# background-service Specification

## Purpose

Keeps Blimko available after sign-in without administrator rights, and removes it completely.

## Requirements

### Requirement: Install for the current user
`blimko install` SHALL set up and start Blimko for the current user without administrator rights. A second run SHALL replace the installation and keep the settings.

#### Scenario: First install
- **WHEN** a user without administrator rights runs `blimko install`
- **THEN** the bridge serves clients and the tray icon appears, without a console window

### Requirement: Take over SSH_AUTH_SOCK with consent
Install SHALL point the user's `SSH_AUTH_SOCK` to Blimko. If it already has another value, Blimko MUST ask first and remember the old value.

#### Scenario: Already set
- **WHEN** `SSH_AUTH_SOCK` points to another agent and the user declines
- **THEN** the variable does not change, and the output explains how to use Blimko without it

### Requirement: Start at sign-in
The bridge SHALL serve clients within 60 seconds after sign-in, and the tray icon SHALL appear.

#### Scenario: Sign-in
- **WHEN** the user signs in to Windows
- **THEN** SSH works within 60 seconds without any action

### Requirement: Restart after a crash
The bridge SHALL be running again within 90 seconds after a crash or after a program ends it. This applies on mains and on battery power. The number of restarts SHALL have no limit.

#### Scenario: Killed
- **WHEN** the user ends the bridge in Task Manager
- **THEN** SSH works again within 90 seconds

### Requirement: App and bridge are independent
A crash or exit of the app MUST NOT interrupt SSH.

#### Scenario: App killed
- **WHEN** a program ends the app during a login
- **THEN** the login completes

### Requirement: Respect Quit
After Quit, the app and the bridge SHALL not run until the next sign-in, or until the user starts Blimko.

#### Scenario: Quit
- **WHEN** the user chooses Quit and waits three minutes
- **THEN** Blimko is not running

### Requirement: Uninstall
`blimko uninstall` SHALL stop Blimko, remove its autostart and WSL setup, and restore the previous `SSH_AUTH_SOCK` value if Blimko's is still set.

#### Scenario: Uninstall
- **WHEN** the user runs `blimko uninstall`
- **THEN** nothing of Blimko starts at the next sign-in and the earlier variable value is back

### Requirement: Log file
Blimko SHALL write a size-limited log with version, start, stop reason, repairs and crash details.

#### Scenario: Crash
- **WHEN** the bridge crashes
- **THEN** the log contains the reason
