# Spec Delta

## Purpose

Brings new versions to the user safely and only with their consent.

## ADDED Requirements

### Requirement: Look for updates
Blimko SHALL look for a new version once a day and on request. The user SHALL be able to switch the daily check off.

#### Scenario: Switched off
- **WHEN** the daily check is off
- **THEN** Blimko contacts GitHub only when the user asks for a check

#### Scenario: Offline
- **WHEN** GitHub cannot be reached
- **THEN** SSH works as usual and no error message pops up

### Requirement: Show what is new
An available version SHALL be shown with its release notes and a link to the changes between the installed and the new version on GitHub. The tray SHALL use the curious mood when no more urgent state applies.

#### Scenario: New version
- **WHEN** version 1.3 is available and 1.2 is installed
- **THEN** the window shows the notes for 1.3 and a link that opens the changes from 1.2 to 1.3

### Requirement: Install only with consent
Blimko MUST NOT install an update unless the user chose to. "Later" SHALL hide the version until the next day.

#### Scenario: Ignored update
- **WHEN** the user does nothing
- **THEN** the installed version stays

### Requirement: Check the signature
Before installing, Blimko MUST verify that the update was signed with one of the release keys built into the installed version, and that it is newer than that version.

#### Scenario: Changed file
- **WHEN** a release file was replaced without a valid signature
- **THEN** nothing is installed and the user is told that the update could not be verified

#### Scenario: Older version offered
- **WHEN** a correctly signed older version is offered as an update
- **THEN** it is refused

### Requirement: Do not interrupt logins
An update SHALL wait until no request is open. If one stays open for 2 minutes, Blimko SHALL postpone the update and say so.

#### Scenario: PIN prompt open
- **WHEN** the user starts an update while a login waits for the PIN
- **THEN** the login can be finished first

### Requirement: Short interruption
SSH SHALL be available again within 10 seconds after the update starts replacing the bridge, and settings, history and WSL setup SHALL be kept.

#### Scenario: Update done
- **WHEN** an update was installed
- **THEN** SSH works from Windows and WSL without opening new terminals

### Requirement: Undo a broken update
If the new bridge does not answer within 30 seconds, Blimko SHALL restore the previous bridge and tell the user.

#### Scenario: New bridge does not start
- **WHEN** the updated bridge exits at once
- **THEN** the previous one runs again and SSH works
