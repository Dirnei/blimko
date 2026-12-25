# ssh-bridge Specification Delta

## ADDED Requirements

### Requirement: Agent for Linux and macOS programs
On Linux and macOS the bridge SHALL offer an SSH agent on a Unix socket in the user's own Blimko folder and forward requests to gpg-agent unchanged, returning its answers unchanged.

#### Scenario: List keys
- **WHEN** `ssh-add -l` runs with `SSH_AUTH_SOCK` set to Blimko's socket
- **THEN** it lists the same keys as gpg-agent's own SSH socket

#### Scenario: Sign in
- **WHEN** `ssh` signs in to a server with a key of gpg-agent
- **THEN** the login succeeds and the activity names `ssh`, the server and the login user

### Requirement: Socket for one user
The socket MUST be usable only by the user the bridge runs as.

#### Scenario: Another user
- **WHEN** a process of another user without root rights connects to the socket
- **THEN** the connection is refused

### Requirement: Left-over socket
A bridge that starts after a crash SHALL serve clients under the same path without manual cleaning.

#### Scenario: Killed before
- **WHEN** the previous bridge was killed and left its socket file
- **THEN** the new bridge serves clients
