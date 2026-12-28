## MODIFIED Requirements

### Requirement: Cancel while the PIN window is open
The user SHALL be able to cancel a request while its PIN window is open. A cancelled request MUST NOT stop gpg-agent. When it is certain which request the PIN window belongs to, the list SHALL show the request as stopped by the user, not as failed.

#### Scenario: Cancel
- **WHEN** the user cancels a request with an open PIN window
- **THEN** the PIN window closes, the client gets a failure and the next request works

#### Scenario: Cancel in the PIN window
- **WHEN** the user clicks Cancel in the PIN window of the only open login
- **THEN** the list shows "You stopped a login"

#### Scenario: Timeout
- **WHEN** the PIN window closes at the timeout of gpg-agent
- **THEN** the list shows the login as failed
