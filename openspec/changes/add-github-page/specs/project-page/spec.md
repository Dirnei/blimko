# Spec Delta

## Purpose

Shows Blimko to people who do not know it yet and gives them the latest version for their system.

## ADDED Requirements

### Requirement: Download the latest version
The page SHALL show the version of the latest stable release and offer its files for Windows, Linux and macOS. The system of the visitor SHALL come first.

#### Scenario: Release exists
- **WHEN** a visitor with Linux opens the page and clicks the first download
- **THEN** the browser downloads the AppImage of the latest release

#### Scenario: No release yet
- **WHEN** there are only test versions
- **THEN** the page says that the download will be available soon and shows no download link

### Requirement: Show the newest test version
The page SHALL name the newest test version, say that it can have bugs, and link to its release on GitHub. It SHALL do this only while the stable version with the same or a higher number is not out.

#### Scenario: Test version of the next release
- **WHEN** 1.2.0 is the latest stable release and 1.3.0-test.1 is out
- **THEN** the page offers the files of 1.2.0 and links to 1.3.0-test.1 below them

#### Scenario: Stable version is out
- **WHEN** the maintainer publishes 1.3.0
- **THEN** the page shows 1.3.0 and no test version

### Requirement: Keep the page current
The system SHALL update the page after each push to `main` and after each published release.

#### Scenario: New release
- **WHEN** the maintainer publishes a release
- **THEN** the page shows the new version without a push

#### Scenario: Release cannot be read
- **WHEN** an error prevents the system from finding the latest release
- **THEN** the update fails visibly and the previous page stays online

### Requirement: Try Blimko
The page SHALL let visitors start a `git push`, answer the PIN window, and unplug the YubiKey, on a dark and a light desktop. It MUST NOT accept a PIN.

#### Scenario: Login
- **WHEN** the visitor starts a `git push` and clicks OK in the PIN window
- **THEN** the terminal shows a successful push and Blimko is calm again

#### Scenario: Cancelled
- **WHEN** the visitor clicks Cancel
- **THEN** the terminal shows that the login failed

#### Scenario: YubiKey unplugged
- **WHEN** the visitor unplugs the YubiKey and starts a `git push`
- **THEN** Blimko shows that the YubiKey is missing, and the login fails without a PIN window

### Requirement: Explain the installation
The page SHALL name what each system needs before the installation. It SHALL explain the warnings of Windows and macOS about programs without a signature.

#### Scenario: Windows warns
- **WHEN** a visitor reads the installation notes
- **THEN** the notes say why the warning can appear and how to continue

### Requirement: German and English
The page, the imprint and the privacy notice SHALL be available in German and English. Visitors whose browser does not list German SHALL get the English page. Each page SHALL link to the other language.

#### Scenario: English browser
- **WHEN** a visitor without German in the browser settings opens the page address
- **THEN** the English page opens

#### Scenario: Language changed by hand
- **WHEN** this visitor changes to German
- **THEN** the German page opens and stays

### Requirement: Imprint and privacy
The page SHALL link to an imprint with the name, address and email of the responsible person, and to a privacy notice about the page and the update check of Blimko.

#### Scenario: Contact details missing
- **WHEN** the build has no name, address or email
- **THEN** the update fails visibly and publishes nothing

### Requirement: No third-party requests
The page SHALL load all its content from its own address.

#### Scenario: Page opened
- **WHEN** a visitor opens the page
- **THEN** the browser contacts no other server until the visitor clicks a link

### Requirement: Usable on every device
The page SHALL work on phones and with a keyboard.

#### Scenario: Phone
- **WHEN** a visitor opens the page on a screen with a width of 360 pixels
- **THEN** the visitor can read everything and does not have to scroll sideways

#### Scenario: Keyboard
- **WHEN** a visitor uses only the keyboard
- **THEN** the visitor can operate all controls, and the focus is visible
