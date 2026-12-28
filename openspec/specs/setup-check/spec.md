# setup-check Specification

## Purpose

Explains in simple words why SSH with the YubiKey does not work, and how to repair it.

## Requirements

### Requirement: Quick status
`blimko status` SHALL report the state of bridge, gpg-agent, YubiKey and WSL systems and exit with 0 only when SSH on Windows can work.

#### Scenario: Bridge stopped
- **WHEN** the bridge is not running
- **THEN** the command says so and exits with a non-zero code

### Requirement: Doctor
`blimko doctor` SHALL check installation, `SSH_AUTH_SOCK`, GnuPG version and settings, key access, which SSH program Git uses, and WSL systems. Each problem SHALL have a next step.

#### Scenario: Agent setting missing
- **WHEN** gpg-agent's PuTTY support is not enabled
- **THEN** doctor names the file and the line to add

#### Scenario: Git uses its own SSH
- **WHEN** Git for Windows uses its bundled SSH, which cannot reach the pipe
- **THEN** doctor explains this and shows the command to change it

#### Scenario: Old variable in a terminal
- **WHEN** the current terminal has a different `SSH_AUTH_SOCK` than the user setting
- **THEN** doctor says to open a new terminal

### Requirement: Checks change nothing
Neither `status` nor `doctor` SHALL change settings or cause a PIN prompt.

#### Scenario: Run doctor
- **WHEN** doctor finds problems
- **THEN** all files and settings are as before

### Requirement: Explain touch
Doctor SHALL report if the YubiKey needs a touch for SSH, and what this means. If doctor cannot find this out, it says so.

#### Scenario: Touch off
- **WHEN** touch is off for SSH
- **THEN** doctor explains that programs can use the YubiKey without a touch after the user enters the PIN

### Requirement: Shareable diagnosis
The copied diagnosis MUST NOT contain server names, user names, key serial numbers or key data.

#### Scenario: Copy diagnosis
- **WHEN** the user copies the diagnosis
- **THEN** it contains versions and check results, and none of these details
