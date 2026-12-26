# Tasks

## 1. Risky assumptions

- [x] 1.1 Serve SSH clients through a pipe with a path as its name, get the asking process, replace a left-over socket and refuse a second bridge, verified with tests on Linux
- [x] 1.2 Draw a PIN field that never keeps the PIN in a string, verified by searching the memory it used after a prompt
- [x] 1.3 Build an AppImage and start it in a container

## 2. Bridge and commands on Linux

- [x] 2.1 Reach, start, restart and find gpg-agent, verified in a container with a real gpg-agent and a key made of software
- [x] 2.2 Name program, server and user of a login, verified with `ssh` against a server in the container
- [x] 2.3 Notice the YubiKey, verified with a folder that looks like `/sys/bus/usb/devices`
- [x] 2.4 Install, start at sign-in, restart after a crash, stop and uninstall with systemd, verified in the container, including unchanged shell files
- [x] 2.5 Make `status` and `doctor` fit the system and verify that no text mentions Windows
- [x] 2.6 Replace the block in the shell files by one line that loads `env.sh`, on Linux, macOS and in WSL, verified in the container and in WSL, including old blocks
- [x] 2.7 Say in the app, `status` and `doctor` that scdaemon is missing, verified in the container without it

## 3. App and PIN window on Linux

- [x] 3.1 Run the app with tray, single instance and system names, verified with pictures on a virtual screen
- [x] 3.2 Connect the PIN window with gpg-agent, verified with a login that needs a password in the container, also without a display and with an agent started before the desktop
- [x] 3.3 Install at the first start of the AppImage and update it, verified between two packages in the container

## 4. macOS

- [x] 4.1 Write sockets, process information, YubiKey, launchd, environment and notifications, verified by compiling
- [x] 4.2 Test the same steps as on Linux on a Mac, starting with the "mac" job of the test workflow and `tests/mac-test.sh` (needs a Mac)
- [x] 4.3 Add the app for macOS to the release workflow, checksums, release notes and README, and test the first start and the update from a package, verified by a run on GitHub (needs a push)

## 5. Leftovers

- [x] 5.1 Run all tests on Windows again and the ones that fit on Linux
- [x] 5.2 Extend workflows, checksums, release notes and README to Linux, verified by a run on GitHub (needs a push)
- [x] 5.3 Test with the YubiKey on a Linux desktop (needs the user and the key)
- [ ] 5.4 Decide about Apple's signature (needs the user)
