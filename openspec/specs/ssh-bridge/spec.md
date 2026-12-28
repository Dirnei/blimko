# ssh-bridge Specification

## Purpose

Offers the keys of gpg-agent to Windows SSH programs through a local address. The address stays available when clients or gpg-agent have a problem.

## Requirements

### Requirement: Agent for Windows programs
The bridge SHALL offer an SSH agent on the named pipe `\\.\pipe\blimko-ssh-<user ID>` and send requests and answers between the client and gpg-agent without a change.

#### Scenario: List keys
- **WHEN** a Windows OpenSSH client lists keys through the pipe
- **THEN** it gets the same keys that gpg-agent offers

#### Scenario: Sign in
- **WHEN** a client asks for a signature with the YubiKey key
- **THEN** the signature is valid for that key

### Requirement: Only the current user
The bridge MUST accept connections only from its own user.

#### Scenario: Another user
- **WHEN** a process of another non-administrator user connects to the pipe
- **THEN** the bridge refuses the connection

### Requirement: Clients at the same time
The bridge SHALL accept at least 10 clients that connect at the same moment.

#### Scenario: Burst of clients
- **WHEN** 10 clients connect at once and list keys
- **THEN** all of them get an answer

### Requirement: Survive bad clients
The bridge SHALL close connections with requests above the agent limit of 8192 bytes or with incomplete data. This has no effect on other clients.

#### Scenario: Garbage length
- **WHEN** a client says that it sends a request of 4 GB
- **THEN** the bridge closes this connection and still serves other clients

### Requirement: Answer when gpg-agent cannot
The bridge SHALL answer with the agent failure message when it cannot complete a request.

#### Scenario: GnuPG missing
- **WHEN** the bridge cannot start gpg-agent
- **THEN** the client gets a failure answer and can use the connection again

### Requirement: Single instance
A second bridge for the same user SHALL exit, without an effect on the first.

#### Scenario: Started twice
- **WHEN** a second bridge starts
- **THEN** it exits and the first still serves clients
