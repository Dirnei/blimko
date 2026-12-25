# background-service Specification Delta

## ADDED Requirements

### Requirement: Linux and macOS
Installing, starting at sign-in, restarting after a crash, Quit and uninstalling SHALL work on Linux with systemd and on macOS as they do on Windows, within the same times and without root.

#### Scenario: Killed
- **WHEN** the bridge is killed on Linux
- **THEN** SSH works again within 90 seconds

#### Scenario: Quit
- **WHEN** the user chooses Quit and waits three minutes
- **THEN** Blimko is not running, and it is back after the next sign-in

#### Scenario: Without systemd
- **WHEN** the user installs Blimko on a Linux system without systemd
- **THEN** the command says that systemd is needed and changes nothing

### Requirement: Shell files
On Linux, macOS and in WSL Blimko SHALL add only one line to each shell file, which loads a file of its own. Without that file the line SHALL do nothing. Uninstalling SHALL leave the shell files as they were before.

#### Scenario: Uninstall
- **WHEN** the user installs and uninstalls Blimko
- **THEN** `.bashrc` and `.zshrc` are byte for byte the same as before

#### Scenario: Blimko's folder is deleted by hand
- **WHEN** the user deletes Blimko's folder and opens a new shell
- **THEN** the shell starts without an error and `SSH_AUTH_SOCK` is not set by Blimko

#### Scenario: Update of a WSL system with the old block
- **WHEN** Blimko is updated and the system's `.bashrc` has the block of an earlier version
- **THEN** the block is replaced by the line

### Requirement: Stop command
`blimko stop` SHALL do the same as Quit.

#### Scenario: Desktop without a tray
- **WHEN** the user runs `blimko stop`
- **THEN** app and bridge end and stay stopped until the next sign-in or `blimko start`
