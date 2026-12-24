# Proposal

## Why

Blimko can so far only be built and installed from source. People need a normal download, and a tool that handles SSH access needs a safe and simple way to get fixes.

## What Changes

- GitHub Actions build and test every change, and prepare a release for each version tag.
- A setup program installs Blimko for the current user. winget offers the same version.
- Blimko looks for new versions once a day and shows them with release notes and a link to the changes on GitHub. It installs only after the user agrees.
- Every update must carry a valid signature made with a key that is not stored at GitHub.
- An update that does not start is undone.
- Windows code signing through SignPath Foundation, if they accept the project.

## Capabilities

### New Capabilities
- `app-updates`: Finding, showing, checking and installing new versions.
- `distribution`: Release files, setup program, winget and how releases are made.

### Modified Capabilities

None. The change builds on `first-version`, which must be finished first.

## Impact

- New dependency: Velopack in the app, and its command-line tool in the build.
- The app moves to Velopack's folder. Bridge, command-line tool and WSL helper stay in the fixed folder.
- GitHub: a public repository, workflows and releases. The user creates the repository and accounts.
- Blimko contacts GitHub once a day. This is new and can be switched off.
- README: download, winget and update notes.
