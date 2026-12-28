# wsl-integration Specification

## Purpose

Lets SSH use the YubiKey in the WSL 2 systems that the user selects, without more packages or own scripts.

## Requirements

### Requirement: Switch on per system
The user SHALL be able to switch Blimko on and off for each installed WSL 2 system. It MUST NOT need root or more packages in that system.

#### Scenario: Switch on
- **WHEN** the user switches on a system and opens a new shell there
- **THEN** `ssh-add -l` lists the YubiKey key

#### Scenario: Switch off
- **WHEN** the user switches it off
- **THEN** Blimko removes its files and shell entries from that system

### Requirement: Leave existing setup alone
Blimko SHALL change shell files only inside its own marked block. If the shell files already set `SSH_AUTH_SOCK`, it MUST show a warning with the file and the line.

#### Scenario: Own script present
- **WHEN** `.bashrc` already starts a relay for another agent
- **THEN** Blimko shows the line and does not change it

### Requirement: Private socket
Only the owner of the socket in WSL MUST have access to it.

#### Scenario: Other Linux user
- **WHEN** another non-root user in the system tries to connect
- **THEN** the system refuses access

### Requirement: Recover by itself
WSL connections SHALL work again after a restart of the WSL system or the bridge, without an action by the user.

#### Scenario: WSL restarted
- **WHEN** the user shuts down WSL and opens a new shell
- **THEN** `ssh-add -l` lists the key

### Requirement: Name the origin
Requests from WSL SHALL show the system's name and the requesting program.

#### Scenario: Login from Debian
- **WHEN** `ssh` runs in Debian
- **THEN** the activity entry names Debian and ssh
