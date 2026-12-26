# setup-check Specification Delta

## ADDED Requirements

### Requirement: Checks fit the system
`blimko status` and `blimko doctor` SHALL check only what exists on the system they run on, and their next steps SHALL work there.

#### Scenario: SSH support missing on Linux
- **WHEN** gpg-agent does not offer its SSH socket
- **THEN** doctor names the file and the line `enable-ssh-support` to add

#### Scenario: scdaemon missing
- **WHEN** GnuPG is installed without scdaemon
- **THEN** the app, `status` and `doctor` name the package to install, before any login was tried and without restarting gpg-agent

#### Scenario: scdaemon installed later
- **WHEN** the package is installed while Blimko runs
- **THEN** the message goes away and logins work without a restart

#### Scenario: No Windows advice
- **WHEN** doctor runs on Linux
- **THEN** it does not mention Windows, PuTTY or WSL
