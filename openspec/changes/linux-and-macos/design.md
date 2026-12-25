# Design

## Context

The code is one library, a command line program and the app. Everything that belongs to one system is called in a few places: pipes, processes, the reader of the key, registration, the PIN window and the tray.

## Goals / Non-Goals

**Goals:** the same behaviour on three systems, one code base, tests on Linux that need no YubiKey.

**Non-Goals:** Linux without systemd, ARM Linux and Intel Macs, fish, program icons on Linux and macOS (a symbol is shown), PIN prompts in a terminal without a desktop, Apple's signature.

## Decisions

### Files per system, few interfaces
Code for one system is in files named `X.Windows.cs`, `X.Linux.cs` or `X.Mac.cs`, chosen with `OperatingSystem.IsWindows()`. The native compiler knows the answer and drops the other branches. An interface exists only where two implementations with state are needed. Rejected: one project or one target framework per system, because each slice would be spread over several projects.

### Pipes stay, with a path as the name
On Linux and macOS a .NET named pipe is a Unix socket, and its name may be a path. So bridge, app and commands keep one implementation, and SSH clients can use the same socket. .NET replaces a socket file that exists, so a lock file decides which bridge is the first.

### The folder
Everything is in `~/.local/share/blimko` or `~/Library/Application Support/Blimko`: programs, data, and `run` with the sockets, all only for the user. One path without variables works in every shell and program. Rejected: `$XDG_RUNTIME_DIR`, which is not set everywhere and does not exist on macOS.

### gpg-agent through its own SSH socket
`gpgconf` names the socket. If it cannot be reached, gpg-agent is not running or has no SSH support. The process at the other end of the socket is not reliable, because systemd may have created it, so gpg-agent itself is asked for its process ID.

### Which desktop shows the PIN
gpg-agent opens prompts for SSH on the display it was started with. The app tells systemd about its display if systemd does not know it, and tells gpg-agent to use it. The bridge takes the display from systemd when it starts gpg-agent.

### Quit without a marker
systemd and launchd restart the bridge unless it ended with 0, and Quit ends it with 0. The marker in the registry stays for Windows, where the task starts the bridge every minute.

### SSH_AUTH_SOCK
`.bashrc` and `.zshrc` get one line that loads `env.sh` from Blimko's folder, also in WSL. The shell files stay tidy, Blimko can change what happens without touching them again, and the line does nothing when the folder is gone. Each instance finds its line by its path. The block that WSL systems had before is replaced in its place. Rejected: a file in the home folder like `.blimkorc`, because nobody edits it and everything else is in Blimko's folder. On Linux a file in `environment.d` covers programs started from the desktop, on macOS the bridge tells launchd. Another agent is only replaced after the user agreed.

### PIN window made with Avalonia
On Linux and macOS there are no controls like those of Windows, so the window is drawn by Avalonia and lives in a copy of the app named `blimko-pin`. A text box would keep the PIN in strings, so the field is a control of its own: it gets single characters and puts them into memory that is overwritten. The single characters exist as strings for a short time. That is the limit of any .NET user interface and accepted here. Windows keeps its own window, which does not have this limit.

### Tray
Avalonia's tray icon on Linux and macOS. Notifications go through `notify-send` and `osascript`; a click on them does nothing there.

### Packages
Velopack makes an AppImage. It has no installer, so the app installs the other programs at its first start and keeps a link to itself, because the user may move the file. The version of the programs is in a file beside them, because Linux programs carry none.

### An installer for macOS
The release has the `.pkg` of Velopack. macOS runs an app from a downloaded zip in a temporary, read-only folder until the user moves it, and Blimko's start entries would point there. Files from an installer do not have this problem. The Mac job of the test workflow has to pass before a release.

### Restart in the window
GNOME shows no tray icons by default, so on Linux and macOS the status page also has "Restart GPG agent".

## Tested

In a container with Debian 13, systemd, X11 and a key made of software (`tests/linux-test.ps1`):

- systemd's user manager runs there without extra rights except mounting, so installation, crash and Quit can be tested automatically.
- The other end of gpg-agent's SSH socket is systemd in Debian 13, not gpg-agent. gpg-agent also hides its open files from its own user, so its owner is read from `/proc/<id>/status`.
- Logins with activity, other users refused, a killed bridge, an ended and a frozen gpg-agent.
- The PIN window with a password-protected key, also when gpg-agent started before the desktop, and the original program without a display. The password was not found in the memory of the PIN program afterwards, while the same search found it when the window was open.
- The AppImage installs at its first start and updates itself. SSH was away for about 2 seconds.
- The AppImage needs `fusermount` (package `fuse3`), not the library of FUSE 2. Without it, it says so and ends.

On Windows, installation and the update between two packages work as before.

## Assumed

- The installer on macOS: the test takes the app out of it, because the installer would start it as the user's own Blimko. The first start and the update from a package have not run yet.
- The YubiKey on Linux: noticing it was only tested with a folder that looks like `/sys/bus/usb/devices`, using it through scdaemon not at all.
- Wayland desktops, tray icons and the focus of the PIN window on GNOME and KDE. The container only has X11 with a small window manager.
- The workflows. They have not run on GitHub yet.

## Risks / Trade-offs

- [A desktop sets `SSH_AUTH_SOCK` after `environment.d`, as GNOME does] → Shells use Blimko anyway. Doctor shows the difference.
- [The PIN program brings the drawing libraries, about 40 MB] → Accepted, it is a copy of files that are there anyway.
- [macOS blocks an app without Apple's signature] → The user has to allow it once. Signing is a decision about an Apple account.
