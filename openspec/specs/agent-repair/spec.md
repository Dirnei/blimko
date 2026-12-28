# agent-repair Specification

## Purpose

Brings gpg-agent and the connection to the YubiKey back without a manual restart.

## Requirements

### Requirement: Start a missing agent
When gpg-agent is not running, the bridge SHALL start it. Then it SHALL repeat the waiting request once.

#### Scenario: Agent not running
- **WHEN** a client lists keys while gpg-agent is not running
- **THEN** the bridge starts gpg-agent and the client gets the keys

### Requirement: Reconnect the key
This requirement applies when the YubiKey does not answer, and a client gets no keys or no signature. The bridge SHALL restart scdaemon. If this does not help, it SHALL restart gpg-agent. Then it SHALL repeat the request once.

#### Scenario: Lost connection to the key
- **WHEN** a client lists keys after scdaemon lost the plugged-in YubiKey
- **THEN** the bridge repairs the connection and the client gets the keys

### Requirement: Do not repeat a declined signature
When signing fails although the YubiKey answers, the bridge MUST return the failure without repeating the request.

#### Scenario: PIN prompt cancelled
- **WHEN** the user cancels the PIN prompt
- **THEN** the client gets a failure and no second PIN prompt appears

### Requirement: No repair loop
After a failed repair, the bridge SHALL wait at least 10 seconds before it tries again. Requests at the same time SHALL share one repair.

#### Scenario: Key unplugged
- **WHEN** five clients ask within 10 seconds while the YubiKey is unplugged
- **THEN** at most one repair runs

### Requirement: Repair on demand
The user SHALL be able to start a repair at any time, also during the waiting time.

#### Scenario: Fix it
- **WHEN** the user chooses "Fix it" or "Restart GPG agent"
- **THEN** Blimko restarts gpg-agent and scdaemon and shows the result
