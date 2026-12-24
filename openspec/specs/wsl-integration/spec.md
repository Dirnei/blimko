# wsl-integration Specification

## Purpose

Makes the YubiKey usable for SSH inside chosen WSL 2 systems without extra packages or hand-written scripts.

## Requirements

### Requirement: Switch on per system
The user SHALL be able to switch Blimko on and off for each installed WSL 2 system. It MUST NOT need root or extra packages in that system.

#### Scenario: Switch on
- **WHEN** the user switches on a system and opens a new shell there
- **THEN** `ssh-add -l` lists the YubiKey key

#### Scenario: Switch off
- **WHEN** the user switches it off
- **THEN** Blimko's files and shell entries are removed from that system

### Requirement: Leave existing setup alone
Blimko SHALL change shell files only inside its own marked block. If the shell files already set `SSH_AUTH_SOCK` themselves, it MUST warn and name the file and line.

#### Scenario: Own script present
- **WHEN** `.bashrc` already starts a relay for another agent
- **THEN** Blimko shows the line and does not change it

### Requirement: Private socket
The socket in WSL MUST be accessible only to the user who owns it.

#### Scenario: Other Linux user
- **WHEN** another non-root user in the system tries to connect
- **THEN** access is denied

### Requirement: Recover by itself
WSL connections SHALL work again without user action after the WSL system or the bridge restarted.

#### Scenario: WSL restarted
- **WHEN** WSL is shut down and a new shell is opened
- **THEN** `ssh-add -l` lists the key

### Requirement: Name the origin
Requests from WSL SHALL show the system's name and the requesting program.

#### Scenario: Login from Debian
- **WHEN** `ssh` runs in Debian
- **THEN** the activity entry names Debian and ssh
