# Spec Delta

## Purpose

Defines how users get Blimko, and how they can check its origin.

## ADDED Requirements

### Requirement: Setup program
Each release SHALL offer one setup program that installs Blimko for the current user without administrator rights or an installed .NET.

#### Scenario: New PC
- **WHEN** a user runs the setup program on a supported PC without .NET
- **THEN** Blimko starts and guides them through the open setup steps

#### Scenario: Silent setup
- **WHEN** the setup program runs in silent mode
- **THEN** it asks nothing, leaves an existing `SSH_AUTH_SOCK` unchanged and exits with 0

### Requirement: Normal uninstall
Blimko SHALL appear in the Windows list of installed apps. Uninstalling there SHALL have the same result as `blimko uninstall`.

#### Scenario: Uninstall from Windows
- **WHEN** the user uninstalls Blimko in the Windows settings
- **THEN** Blimko removes the task, the autostart, the WSL setup and the variable

### Requirement: winget
Users SHALL be able to install, upgrade and remove stable releases with winget. The ID is `Dirnei.Blimko`.

#### Scenario: Install with winget
- **WHEN** a user runs `winget install Dirnei.Blimko`
- **THEN** winget installs the same setup program as on GitHub

### Requirement: Releases come from public source
The public workflow SHALL build the release files from a version tag, after all automated tests pass. Each release SHALL have a link to its source and the checksums of its files.

#### Scenario: Failing test
- **WHEN** a test fails for a version tag
- **THEN** the workflow prepares no release

### Requirement: A person approves each release
A release MUST NOT become visible to Blimko's update check before the maintainer signed it with the release key. GitHub MUST NOT have that key.

#### Scenario: Workflow finished
- **WHEN** the workflow has built a version
- **THEN** it stays a draft until the maintainer signs and publishes it

### Requirement: Verifiable by users
The documentation SHALL contain the public release keys and the steps to check a download.

#### Scenario: Check a download
- **WHEN** a user follows the documented steps with an unchanged release
- **THEN** the check succeeds
