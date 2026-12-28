# background-service Specification Delta

## ADDED Requirements

### Requirement: Linux and macOS
Installation, start at sign-in, restart after a crash, Quit and removal SHALL work on Linux with systemd and on macOS as on Windows. The same times apply, and root is not necessary.

#### Scenario: Killed
- **WHEN** a program ends the bridge on Linux
- **THEN** SSH works again within 90 seconds

#### Scenario: Quit
- **WHEN** the user chooses Quit and waits three minutes
- **THEN** Blimko is not running, and it starts at the next sign-in

#### Scenario: Without systemd
- **WHEN** the user installs Blimko on a Linux system without systemd
- **THEN** the command says that Blimko needs systemd, and changes nothing

### Requirement: Shell files
On Linux, macOS and in WSL Blimko SHALL add only one line to each shell file. The line loads a file of Blimko. Without that file, the line SHALL do nothing. After the removal, the shell files SHALL be the same as before.

#### Scenario: Uninstall
- **WHEN** the user installs and uninstalls Blimko
- **THEN** `.bashrc` and `.zshrc` are byte for byte the same as before

#### Scenario: Blimko's folder is deleted by hand
- **WHEN** the user deletes Blimko's folder and opens a new shell
- **THEN** the shell starts without an error and Blimko does not set `SSH_AUTH_SOCK`

#### Scenario: Update of a WSL system with the old block
- **WHEN** the user updates Blimko and the `.bashrc` of the system has the block of an earlier version
- **THEN** the line replaces the block

### Requirement: Stop command
`blimko stop` SHALL do the same as Quit.

#### Scenario: Desktop without a tray
- **WHEN** the user runs `blimko stop`
- **THEN** the app and the bridge end and do not run until the next sign-in or `blimko start`
