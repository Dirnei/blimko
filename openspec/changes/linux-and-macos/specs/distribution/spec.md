# distribution Specification Delta

## ADDED Requirements

### Requirement: Packages for Linux and macOS
Each release SHALL offer an AppImage for 64-bit Linux and an app for Macs with Apple chips. The first start SHALL install Blimko for the current user without root or an installed .NET.

#### Scenario: First start on Linux
- **WHEN** the user starts the AppImage for the first time
- **THEN** the bridge serves clients, starts with the next sign-in, and an existing `SSH_AUTH_SOCK` stays unchanged until the user agrees

#### Scenario: Update on Linux
- **WHEN** the user installs an update
- **THEN** Blimko checks the signature and replaces the AppImage. Then it updates the bridge as on Windows

#### Scenario: First start and update on macOS
- **WHEN** the user opens the installer and later installs an update
- **THEN** the bridge serves clients after the first start, and after the update app and bridge have the new version
