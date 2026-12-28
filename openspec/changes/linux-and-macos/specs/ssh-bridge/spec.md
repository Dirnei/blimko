# ssh-bridge Specification Delta

## ADDED Requirements

### Requirement: Agent for Linux and macOS programs
On Linux and macOS the bridge SHALL offer an SSH agent on a Unix socket in the user's own Blimko folder and send requests and answers between the client and gpg-agent without a change.

#### Scenario: List keys
- **WHEN** `ssh-add -l` runs with `SSH_AUTH_SOCK` set to Blimko's socket
- **THEN** it lists the same keys as gpg-agent's own SSH socket

#### Scenario: Sign in
- **WHEN** `ssh` signs in to a server with a key of gpg-agent
- **THEN** the login succeeds and the activity names `ssh`, the server and the login user

### Requirement: Socket for one user
Only the user of the bridge MUST be able to use the socket.

#### Scenario: Another user
- **WHEN** a process of another user without root rights connects to the socket
- **THEN** the bridge refuses the connection

### Requirement: Left-over socket
A bridge that starts after a crash SHALL serve clients under the same path. The user does not have to remove files.

#### Scenario: Killed before
- **WHEN** a program ended the previous bridge and its socket file is still there
- **THEN** the new bridge serves clients
