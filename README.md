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

Inspired by [wsl-ssh-pageant](https://github.com/benpye/wsl-ssh-pageant).
