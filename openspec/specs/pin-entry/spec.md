# pin-entry Specification

## Purpose

Asks the user for PINs for gpg-agent, tells the user why, and leaves no copy of the PIN.

## Requirements

### Requirement: Opt in
Blimko SHALL become gpg-agent's PIN program only after the user switches it on. It SHALL change only the `pinentry-program` setting and remember the previous value.

#### Scenario: Switch on
- **WHEN** the user switches the setting on
- **THEN** the next PIN prompt is Blimko's, and all other lines of `gpg-agent.conf` are unchanged

#### Scenario: Switch off
- **WHEN** the user switches it off or uninstalls Blimko
- **THEN** the file has the previous value again, or no such line if there was none

#### Scenario: Changed by someone else
- **WHEN** the setting no longer points to Blimko
- **THEN** Blimko does not change it when the user switches the setting off

### Requirement: Say why
For a request that uses Blimko, the window SHALL show the program, the WSL system if any, and the server and login user if known. It SHALL show the icon of that program or WSL system only when it knows the request of the window.

#### Scenario: Git login
- **WHEN** Git signs in to a known server and needs the PIN
- **THEN** the window names Git and the server

#### Scenario: Other GPG use
- **WHEN** a request that does not use Blimko needs the PIN
- **THEN** the window shows gpg-agent's own text and does not name a program

#### Scenario: Several requests
- **WHEN** more than one request waits
- **THEN** the window says this, and does not show one of them as the correct one

### Requirement: Show gpg-agent's messages
The window SHALL show the text and errors that gpg-agent sends, also for an incorrect PIN and the number of tries that are left.

#### Scenario: Wrong PIN
- **WHEN** the user enters an incorrect PIN
- **THEN** the next window says this. It shows how many tries are left if gpg-agent gives the number

### Requirement: Support all prompts
Prompts for a PIN, a new password with its repetition, a confirmation and a message SHALL work, either in Blimko's window or in the original one.

#### Scenario: New key
- **WHEN** the user creates a key with a password in GnuPG
- **THEN** the user can enter and repeat the password

### Requirement: Never block the user out
If Blimko's window cannot open, the original PIN program SHALL open. The window MUST work when the app or the bridge does not run.

#### Scenario: Bridge stopped
- **WHEN** gpg-agent needs the PIN and the bridge is not running
- **THEN** the window opens without the origin and accepts the PIN

#### Scenario: Window fails
- **WHEN** Blimko's window fails to open
- **THEN** the original PIN window appears for the same request

### Requirement: Protect the PIN
Blimko MUST give the PIN only to gpg-agent. It MUST NOT write the PIN to a log, a file or the clipboard, or send it to another program of Blimko. It SHALL clear the memory of the PIN after use.

#### Scenario: After entry
- **WHEN** the user has entered the PIN
- **THEN** it appears in no file, log or message of Blimko

### Requirement: Cancel and time out
The prompt SHALL end with the answer "cancelled" when the user clicks Cancel, closes the window or presses Escape, and at the timeout of gpg-agent.

#### Scenario: Escape
- **WHEN** the user presses Escape
- **THEN** the login fails and no second prompt appears

### Requirement: Usable at once
The window SHALL appear within 500 milliseconds above all other windows, with the focus in the PIN field. If Windows refuses the focus, the taskbar shows that the window waits. All its functions SHALL work with a keyboard and a screen reader.

#### Scenario: Typing
- **WHEN** the window opens in front
- **THEN** the user can type the PIN and press Enter without the mouse
