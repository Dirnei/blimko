# Proposal

## Why

The YubiKey is also used on a Mac and on Linux PCs. There gpg-agent can serve SSH by itself, but nobody sees which program asks, a stuck agent has to be repaired by hand, and the PIN prompt does not say why it is there.

## What Changes

- Bridge, commands, app and PIN window run on Linux and macOS, with the same pages and texts.
- SSH reaches Blimko through a Unix socket. Blimko passes requests on to gpg-agent's own SSH socket.
- Blimko starts at sign-in and after a crash with systemd or launchd, without root.
- `SSH_AUTH_SOCK` is set in Blimko's marked block in the shell files, as in WSL.
- Linux gets an AppImage that updates itself. macOS gets an app, first without Apple's signature.
- New command `blimko stop`, because not every Linux desktop has a tray.
- WSL support and everything about PuTTY, the registry and scheduled tasks stay in Windows.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `ssh-bridge`: Unix socket.
- `background-service`: sign-in, crash, Quit and shell files on Linux and macOS.
- `pin-entry`: PIN window on Linux and macOS.
- `setup-check`: checks that fit the system.
- `desktop-app`: use without a tray.
- `distribution`: packages for Linux and macOS.

## Impact

All slices except `Wsl`, plus build scripts and workflows. New tests run in a Linux container. macOS code cannot be run on the development PC: its tasks stay open until a Mac has tested them.
