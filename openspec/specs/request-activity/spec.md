# request-activity Specification

## Purpose

Tells the user which program uses the YubiKey or waits for it, now and in the recent past, and stores no secret data.

## Requirements

### Requirement: Describe a login
For each signature request, the bridge SHALL record the time, the result and the origin. It also records the login user and the server if SSH gives them.

#### Scenario: Git on Windows
- **WHEN** Git starts OpenSSH 8.9 or later to reach a server listed in `known_hosts`
- **THEN** the entry names Git, the login user and the server

#### Scenario: Older SSH version
- **WHEN** the client does not send the server's key
- **THEN** the entry says that the server is unknown

#### Scenario: Not a login
- **WHEN** a file is signed with the SSH key
- **THEN** the entry says that it was a file signature

### Requirement: Origin is information only
The bridge MUST NOT allow or refuse requests based on the detected origin.

#### Scenario: Unknown program
- **WHEN** the bridge cannot find the origin
- **THEN** the bridge handles the request normally, and the entry names an unknown program

### Requirement: Show waiting requests
A request SHALL count as waiting for the user when a PIN window of gpg-agent opens for it, or after 2 seconds without an answer.

#### Scenario: Cached PIN
- **WHEN** a signature finishes within 2 seconds without a PIN window
- **THEN** Blimko shows no waiting state

#### Scenario: PIN needed
- **WHEN** gpg-agent opens its PIN window
- **THEN** the waiting state appears within 1 second

### Requirement: Cancel while the PIN window is open
The user SHALL be able to cancel a request while its PIN window is open. A cancelled request MUST NOT stop gpg-agent.

#### Scenario: Cancel
- **WHEN** the user cancels a request with an open PIN window
- **THEN** the PIN window closes, the client gets a failure and the next request works

### Requirement: Limited local history
Blimko SHALL keep the last 500 entries on this PC, and the user SHALL be able to clear them.

#### Scenario: Restart
- **WHEN** Blimko restarts
- **THEN** the list still has the earlier entries

### Requirement: No secrets stored
History and logs MUST NOT contain PINs, data to sign or signatures.

#### Scenario: Look into the files
- **WHEN** the YubiKey has signed a login
- **THEN** neither the signed data nor the signature is in the history or log
