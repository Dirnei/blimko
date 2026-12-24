<p align="center"><img src="assets/logo/blimko-icon.svg" width="160" alt="Blimko, a small teal security key with one big eye"></p>

# Blimko

Your YubiKey for SSH, on Windows and WSL.

You need [Gpg4win](https://www.gpg4win.org) with `enable-putty-support` in `gpg-agent.conf`.

There are no releases yet. Build it with `.\build.ps1`, then:

```powershell
.\publish\bin\blimko.exe install     # no admin rights needed
.\publish\bin\blimko.exe doctor      # when SSH does not work
.\publish\bin\blimko.exe uninstall
```

To use it in WSL, switch your system on in Blimko's settings.

## PIN window

Switch on "Use Blimko for the PIN window" in the settings to see which program needs your PIN. Never enter the PIN when you did not start anything.

To go back without Blimko, remove the line `pinentry-program ...blimko-pin.exe` from `gpg-agent.conf` and run `gpgconf --reload gpg-agent`.

Inspired by [wsl-ssh-pageant](https://github.com/benpye/wsl-ssh-pageant).
