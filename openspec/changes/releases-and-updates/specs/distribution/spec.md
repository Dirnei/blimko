# Spec Delta

## Purpose

Defines how Blimko reaches users and how they can check where it comes from.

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
- **THEN** task, autostart, WSL setup and variable are cleaned up

### Requirement: winget
Stable releases SHALL be installable, upgradable and removable with winget under the ID `Dirnei.Blimko`.

#### Scenario: Install with winget
- **WHEN** a user runs `winget install Dirnei.Blimko`
- **THEN** the same setup program as on GitHub is installed

### Requirement: Releases come from public source
Release files SHALL be built by the public workflow from a version tag, after all automated tests passed. Each release SHALL link to its source and list the checksums of its files.

#### Scenario: Failing test
- **WHEN** a test fails for a version tag
- **THEN** no release is prepared

### Requirement: A person approves each release
A release MUST NOT become visible to Blimko's update check before the maintainer signed it with the release key. That key MUST NOT be stored at GitHub.

#### Scenario: Workflow finished
- **WHEN** the workflow has built a version
- **THEN** it stays a draft until the maintainer signs and publishes it

### Requirement: Verifiable by users
The public release keys and the steps to check a download SHALL be documented.

#### Scenario: Check a download
- **WHEN** a user follows the documented steps with an unchanged release
- **THEN** the check succeeds
