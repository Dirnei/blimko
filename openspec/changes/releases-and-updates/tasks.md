# Tasks

## 1. Preparation with the user

- [x] 1.1 (with the user) Settle the licence, add it and the third-party notices, and verify both are part of the published files
- [x] 1.2 (with the user) Check the repository for private data, such as server names, key details and paths, before anything is pushed, and verify the user has seen the result
- [x] 1.3 (with the user) The user creates the public repository and both release keys; verify that a test file signed with each key passes the check

## 2. Workflow

- [x] 2.1 Add a workflow that builds and tests every push and pull request, and verify it fails with a failing test
- [x] 2.2 Add version information from the tag to all programs and verify it in the file properties and `blimko --version`
- [x] 2.3 Add the release workflow up to the draft with checksums and source link, and verify it with a test tag
- [x] 2.4 Write `release.ps1` and verify that it stops when a file does not match its checksum

## 3. Setup

- [x] 3.1 Package Blimko with Velopack and connect the install and uninstall hooks, and verify both on the fresh Windows machine of the release workflow (the user decided against a second account on this PC)
- [x] 3.2 Ask the open setup questions at the first start and verify with an existing `SSH_AUTH_SOCK`
- [x] 3.3 Verify silent setup, and the move from the version built from source without losing settings or history

## 4. Updates

- [x] 4.1 Implement the signature and version check and verify a valid, changed, unsigned, wrongly signed and older release, and one signed with the spare key
- [x] 4.2 Implement the daily check with setting and verify offline, switched off and "Later"
- [x] 4.3 Implement the update page as in the mockup, with notes shown as plain formatted text and the link to the changes, and verify that notes cannot run code or load content
- [x] 4.4 Add the curious mood to the tray order and verify that urgent states come first
- [x] 4.5 Implement replacing the bridge, commands and WSL helper, and verify with an open request, running relays and a bridge that does not start
- [x] 4.6 Add an automated test that updates between two real packages and verify that SSH answers again within 10 seconds
- [x] 4.7 Offer a test version the stable version with the same number, and verify with unit tests and an update between two real packages
- [x] 4.8 Show a login that the user cancels in the PIN window as stopped, and verify with unit tests that let gpg-agent answer at once

## 5. Publishing

- [x] 5.1 Document download, checking a file, the SmartScreen warning and the update check in the README, and verify the steps as written
- [ ] 5.2 (with the user) With the user's go-ahead, publish 0.1.0 and 0.1.1 and verify the update between them on this PC
- [ ] 5.3 (with the user) Create the winget manifest, verify it with winget's own validation and a local install, upgrade and uninstall, and let the user submit it
- [ ] 5.4 (with the user) Prepare the signing policy page and the SignPath application for the user, and verify the page against SignPath's current conditions

## Workflow follow-up

- After SignPath accepts the project: add Windows signing to the release workflow in a change of its own.
- After winget accepts the first version: submit new versions as part of each release.
