# pin-entry Specification

## Purpose

Asks the user for PINs on behalf of gpg-agent, explains why the PIN is needed, and handles it without leaving traces.

## Requirements

### Requirement: Opt in
Blimko SHALL become gpg-agent's PIN program only after the user switches it on. It SHALL change only the `pinentry-program` setting and remember the previous value.

#### Scenario: Switch on
- **WHEN** the user switches the setting on
- **THEN** the next PIN prompt is Blimko's, and all other lines of `gpg-agent.conf` are unchanged

#### Scenario: Switch off
- **WHEN** the user switches it off or uninstalls Blimko
- **THEN** the previous value is back, or the line is gone if there was none

#### Scenario: Changed by someone else
- **WHEN** the setting no longer points to Blimko
- **THEN** switching off leaves it as it is

### Requirement: Say why
For a request that came through Blimko, the window SHALL show the program, the WSL system if any, and the server and login user if known. It SHALL show the icon of that program or WSL system only when it is certain which request the window belongs to.

#### Scenario: Git login
- **WHEN** Git signs in to a known server and the PIN is needed
- **THEN** the window names Git and the server

#### Scenario: Other GPG use
- **WHEN** the PIN is needed for something that did not come through Blimko
- **THEN** the window shows gpg-agent's own text and does not name a program

#### Scenario: Several requests
- **WHEN** more than one request is waiting
- **THEN** the window says so and does not present one of them as certain

### Requirement: Show gpg-agent's messages
The window SHALL show the text and errors that gpg-agent sends, including wrong PIN and remaining tries.

#### Scenario: Wrong PIN
- **WHEN** the user entered a wrong PIN
- **THEN** the next window says so and shows the remaining tries if gpg-agent gives them

### Requirement: Support all prompts
Prompts for a PIN, a new password with repetition, confirmations and messages SHALL work, either in Blimko's window or in the original one.

#### Scenario: New key
- **WHEN** the user creates a key with a password in GnuPG
- **THEN** the password can be entered and repeated

### Requirement: Never block the user out
If Blimko's window cannot be shown, the original PIN program SHALL open instead. The window MUST work while the app or the bridge is not running.

#### Scenario: Bridge stopped
- **WHEN** the PIN is needed while the bridge is not running
- **THEN** the window opens without the origin and accepts the PIN

#### Scenario: Window fails
- **WHEN** Blimko's window fails to open
- **THEN** the original PIN window appears for the same request

### Requirement: Protect the PIN
The PIN MUST be passed only to gpg-agent. It MUST NOT be logged, stored, put on the clipboard or sent to another Blimko program, and its memory SHALL be cleared after use.

#### Scenario: After entry
- **WHEN** the PIN was entered
- **THEN** it appears in no file, log or message of Blimko

### Requirement: Cancel and time out
Cancel, closing the window, Escape and gpg-agent's timeout SHALL end the prompt with a cancelled answer.

#### Scenario: Escape
- **WHEN** the user presses Escape
- **THEN** the login fails and no second prompt appears

### Requirement: Usable at once
The window SHALL appear within 500 milliseconds above all other windows with the PIN field focused, or draw attention in the taskbar if Windows refuses the focus. It SHALL be usable by keyboard and screen reader.

#### Scenario: Typing
- **WHEN** the window opens in front
- **THEN** the user can type the PIN and press Enter without the mouse
