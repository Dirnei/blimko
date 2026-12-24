# ssh-bridge Specification

## Purpose

Offers the keys of gpg-agent to Windows SSH programs through a local endpoint that stays available when clients or gpg-agent misbehave.

## Requirements

### Requirement: Agent for Windows programs
The bridge SHALL offer an SSH agent on the named pipe `\\.\pipe\blimko-ssh-<user ID>` and forward requests to gpg-agent unchanged, returning its answers unchanged.

#### Scenario: List keys
- **WHEN** a Windows OpenSSH client lists keys through the pipe
- **THEN** it gets the same keys that gpg-agent offers

#### Scenario: Sign in
- **WHEN** a client asks for a signature with the YubiKey key
- **THEN** the signature is valid for that key

### Requirement: Only the current user
The bridge MUST accept connections only from the user it runs as.

#### Scenario: Another user
- **WHEN** a process of another non-administrator user connects to the pipe
- **THEN** the connection is refused

### Requirement: Clients at the same time
The bridge SHALL accept at least 10 clients that connect at the same moment.

#### Scenario: Burst of clients
- **WHEN** 10 clients connect at once and list keys
- **THEN** all of them get an answer

### Requirement: Survive bad clients
The bridge SHALL close connections with requests above the agent limit of 8192 bytes or with incomplete data, without affecting other clients.

#### Scenario: Garbage length
- **WHEN** a client announces a 4 GB request
- **THEN** its connection is closed and other clients are still served

### Requirement: Answer when gpg-agent cannot
The bridge SHALL answer with the agent failure message when a request cannot be completed.

#### Scenario: GnuPG missing
- **WHEN** gpg-agent cannot be started
- **THEN** the client gets a failure answer and the connection stays usable

### Requirement: Single instance
A second bridge for the same user SHALL exit without disturbing the first.

#### Scenario: Started twice
- **WHEN** a second bridge starts
- **THEN** it exits and the first still serves clients
