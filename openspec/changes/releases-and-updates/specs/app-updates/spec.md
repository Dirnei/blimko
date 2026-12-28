# Spec Delta

## Purpose

Brings new versions to the user safely, and only if the user agrees.

## ADDED Requirements

### Requirement: Look for updates
Blimko SHALL look for a new version once a day and on request. The user SHALL be able to switch the daily check off.

#### Scenario: Switched off
- **WHEN** the daily check is off
- **THEN** Blimko contacts GitHub only when the user asks for a check

#### Scenario: Offline
- **WHEN** Blimko cannot connect to GitHub
- **THEN** SSH works as usual and Blimko shows no error message

### Requirement: Test versions
Blimko SHALL show the complete name of a test version, such as 1.3.0-test.1. A test version SHALL get stable versions as updates, also the one with the same number. Blimko MUST NOT offer a test version as an update.

#### Scenario: Stable version of the same number
- **WHEN** 1.3.0-test.1 is installed and 1.3.0 is available
- **THEN** Blimko offers 1.3.0

#### Scenario: Older stable version
- **WHEN** 1.3.0-test.1 is installed and the latest stable version is 1.2.0
- **THEN** Blimko offers no update

### Requirement: Show what is new
Blimko SHALL show an available version with its release notes and a link to the changes between the installed and the new version on GitHub. The tray SHALL use the curious mood if no other state is more important.

#### Scenario: New version
- **WHEN** version 1.3 is available and 1.2 is installed
- **THEN** the window shows the notes for 1.3 and a link that opens the changes from 1.2 to 1.3

### Requirement: Install only with consent
Blimko MUST NOT install an update if the user did not agree. "Later" SHALL hide the version until the next day.

#### Scenario: Ignored update
- **WHEN** the user does nothing
- **THEN** the installed version stays

### Requirement: Check the signature
Before the installation, Blimko MUST verify the update. It must have a signature from one of the release keys in the installed version, and it must be newer than that version.

#### Scenario: Changed file
- **WHEN** somebody replaced a release file and there is no valid signature
- **THEN** Blimko installs nothing and tells the user that the signature is not valid

#### Scenario: Older version offered
- **WHEN** an older version with a valid signature comes as an update
- **THEN** Blimko refuses it

### Requirement: Do not interrupt logins
An update SHALL wait until no request is open. If one stays open for 2 minutes, Blimko SHALL postpone the update and tell the user.

#### Scenario: PIN prompt open
- **WHEN** the user starts an update while a login waits for the PIN
- **THEN** the user can complete the login first

### Requirement: Short interruption
SSH SHALL be available again within 10 seconds after the update starts to replace the bridge. The update SHALL keep the settings, the history and the WSL setup.

#### Scenario: Update done
- **WHEN** an update is complete
- **THEN** SSH works from Windows and WSL without new terminals

### Requirement: Undo a broken update
If the new bridge does not answer within 30 seconds, Blimko SHALL restore the previous bridge and tell the user.

#### Scenario: New bridge does not start
- **WHEN** the updated bridge exits at once
- **THEN** the previous bridge runs again and SSH works
