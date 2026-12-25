# setup-check Specification Delta

## ADDED Requirements

### Requirement: Checks fit the system
`blimko status` and `blimko doctor` SHALL check only what exists on the system they run on, and their next steps SHALL work there.

#### Scenario: SSH support missing on Linux
- **WHEN** gpg-agent does not offer its SSH socket
- **THEN** doctor names the file and the line `enable-ssh-support` to add

#### Scenario: No Windows advice
- **WHEN** doctor runs on Linux
- **THEN** it does not mention Windows, PuTTY or WSL
