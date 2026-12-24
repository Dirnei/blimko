# request-activity Specification

## Purpose

Tells the user which program is using or waiting for the key, now and in the recent past, without storing anything secret.

## Requirements

### Requirement: Describe a login
For each signature request the bridge SHALL record the time, result, origin and, where SSH reveals them, the login user and the server.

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
- **WHEN** the origin cannot be determined
- **THEN** the request is handled normally and shown as coming from an unknown program

### Requirement: Show waiting requests
A request SHALL count as waiting for the user as soon as a PIN window of gpg-agent opens for it, or after 2 seconds without an answer.

#### Scenario: Cached PIN
- **WHEN** a signature finishes within 2 seconds without a PIN window
- **THEN** no waiting state is shown

#### Scenario: PIN needed
- **WHEN** gpg-agent opens its PIN window
- **THEN** the waiting state appears within 1 second

### Requirement: Cancel while the PIN window is open
The user SHALL be able to cancel a request while its PIN window is open. Cancelling MUST NOT stop gpg-agent.

#### Scenario: Cancel
- **WHEN** the user cancels a request with an open PIN window
- **THEN** the PIN window closes, the client gets a failure and the next request works

### Requirement: Limited local history
Blimko SHALL keep the last 500 entries on this PC, and the user SHALL be able to clear them.

#### Scenario: Restart
- **WHEN** Blimko restarts
- **THEN** earlier entries are still listed

### Requirement: No secrets stored
History and logs MUST NOT contain PINs, data to sign or signatures.

#### Scenario: Look into the files
- **WHEN** a login was signed
- **THEN** neither the signed data nor the signature is in the history or log
