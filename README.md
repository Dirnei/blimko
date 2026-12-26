<p align="center"><img src="assets/logo/blimko-icon.svg" width="160" alt="Blimko, a small teal security key with one big eye"></p>

# Blimko

Your YubiKey for SSH, on Windows, WSL, Linux and macOS.

## Windows

You need [Gpg4win](https://www.gpg4win.org) with `enable-putty-support` in `gpg-agent.conf`.

Download `Blimko-win-Setup.exe` from the [latest release](https://github.com/Dirnei/blimko/releases/latest) and run it. No admin rights needed.

The files are not signed for Windows yet, so SmartScreen may warn. Check the download, then choose "More info" and "Run anyway".

```powershell
blimko doctor      # when SSH does not work, in %LOCALAPPDATA%\Programs\Blimko\bin
blimko uninstall   # or in the Windows settings
```

To use it in WSL, switch your system on in Blimko's settings.

## Linux

You need GnuPG, its package `scdaemon` (Fedora: `gnupg2-scdaemon`), systemd and FUSE (package `fuse3`).

Download `Blimko.AppImage` from the [latest release](https://github.com/Dirnei/blimko/releases/latest), make it executable and run it.

```sh
~/.local/share/blimko/bin/blimko doctor      # when SSH does not work
~/.local/share/blimko/bin/blimko uninstall   # then delete the AppImage
```

## macOS

You need a Mac with an Apple chip and GnuPG, for example from [Homebrew](https://brew.sh): `brew install gnupg`

Download `Blimko-osx-Setup.pkg` from the [latest release](https://github.com/Dirnei/blimko/releases/latest) and open it. It is not signed by Apple yet, so macOS blocks it. Check the download, then choose "Open Anyway" in System Settings, "Privacy & Security".

```sh
~/Library/Application\ Support/Blimko/bin/blimko doctor      # when SSH does not work
~/Library/Application\ Support/Blimko/bin/blimko uninstall   # then delete the app
```

## PIN window

Switch on "Use Blimko for the PIN window" in the settings to see which program needs your PIN. Never enter the PIN when you did not start anything.

To go back without Blimko, remove the line `pinentry-program ...blimko-pin` from `gpg-agent.conf` and run `gpgconf --reload gpg-agent`.

## Updates

Blimko asks GitHub once a day for a new version. Nothing is installed without you. You can switch this off in the settings.

## Check a download

Put `Blimko-win-Setup.exe`, `checksums.txt` and `checksums.txt.sig` from the release and [release-keys](release-keys) from this repository into one folder:

```powershell
cmd /c "ssh-keygen -Y verify -f release-keys -I release@blimko -n blimko-release -s checksums.txt.sig < checksums.txt"
(Get-FileHash Blimko-win-Setup.exe).Hash -in (-split (Get-Content checksums.txt -Raw))
```

The first command must say "Good", the second "True".

## Build

Windows: `.\build.ps1`, then `.\publish\bin\blimko.exe install`

Linux and macOS: `sh build-unix.sh "$PWD/publish" 0.1.0`, then `publish/bin/blimko install`

## Licence

[AGPL-3.0](LICENSE)

Inspired by [wsl-ssh-pageant](https://github.com/benpye/wsl-ssh-pageant).
