# agent-repair Specification

## Purpose

Brings gpg-agent and the connection to the YubiKey back without the user having to restart anything by hand.

## Requirements

### Requirement: Start a missing agent
When gpg-agent is not running, the bridge SHALL start it and repeat the waiting request once.

#### Scenario: Agent not running
- **WHEN** a client lists keys while gpg-agent is not running
- **THEN** gpg-agent is started and the client gets the keys

### Requirement: Reconnect the key
When listing keys returns none or fails, or signing fails, and the YubiKey does not answer, the bridge SHALL restart scdaemon, then gpg-agent if that was not enough, and repeat the request once.

#### Scenario: Lost connection to the key
- **WHEN** a client lists keys after scdaemon lost the plugged-in YubiKey
- **THEN** the connection is repaired and the client gets the keys

### Requirement: Do not repeat a declined signature
When signing fails although the YubiKey answers, the bridge MUST return the failure without repeating the request.

#### Scenario: PIN prompt cancelled
- **WHEN** the user cancels the PIN prompt
- **THEN** the client gets a failure and no second PIN prompt appears

### Requirement: No repair loop
After a failed repair the bridge SHALL wait at least 10 seconds before trying again, and simultaneous requests SHALL share one repair.

#### Scenario: Key unplugged
- **WHEN** five clients ask within 10 seconds while the YubiKey is unplugged
- **THEN** at most one repair runs

### Requirement: Repair on demand
The user SHALL be able to start a repair at any time, regardless of the waiting time.

#### Scenario: Fix it
- **WHEN** the user chooses "Fix it" or "Restart GPG agent"
- **THEN** gpg-agent and scdaemon are restarted and the result is shown
